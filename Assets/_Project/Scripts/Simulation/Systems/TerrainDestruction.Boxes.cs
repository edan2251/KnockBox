using System.Collections.Generic;

namespace Knockbox.Simulation
{
    public static partial class TerrainDestruction
    {
        // Geometry is evaluated in the original box's axes. Only impacts and residual bodies are
        // converted to world coordinates. This lets moving and rotated boxes use exactly CellImpact.
        readonly struct BoxCut
        {
            public readonly ArenaDef World;
            public readonly BoxFractureLayout Layout;
            public readonly int Body, Source;
            public readonly ulong Mask;
            public readonly PropBody Frame;

            public BoxCut(in PropState props, ArenaDef arena, int body)
            {
                Body = body;
                World = arena;
                var current = PropState.At(props, body);
                Source = current.BoxSource == 0 ? body : current.BoxSource - 1;
                Layout = arena.Layout(Source);
                Mask = current.BoxSource == 0 ? Layout.Full : current.BoxCells;
                current.Position = current.ToWorld(-arena.BoxOffset(body));
                Frame = current;
            }

            public Vec2 Point(Vec2 p) => World == null ? p : Frame.ToWorld(p);
            public Vec2 Direction(Vec2 d) => World == null ? d : PropBody.Rotate(Frame.Rotation, d);
            public bool Missing(in TerrainState terrain, int cell) => World == null
                ? terrain.GetCell(cell) == TerrainState.CellRemoved : (Mask & (1UL << cell)) == 0;

            public void ToWorld(Vec2[] hull, int count)
            {
                if (World != null)
                    for (int i = 0; i < count; i++) hull[i] = Frame.ToWorld(hull[i]);
            }
        }

        internal static ulong PiercingShotBodies(in SimState state, SimConfig config, ArenaDef arena)
        {
            if (!arena.HasBreakableBoxes || !config.Match.PowerCards) return 0;
            ulong shots = 0;
            for (int k = 0; k < arena.FragmentBodyCount; k++)
            {
                var shard = state.Terrain.GetFragment(k);
                if (shard.Mode == FragmentMode.Shot && (uint)shard.Holder < 2 &&
                    Augments.PierceWidth(state.GetFighter(shard.Holder).Augments, config) > 0)
                    shots |= 1UL << arena.FragmentBody(k);
            }
            return shots;
        }

        static bool BoxFace(in SimState s, ArenaDef world, int body, Vec2 at, float half, out Vec2 point, out Vec2 normal)
        {
            point = normal = Vec2.Zero;
            if (s.Props.IsDestroyed(body) || !world.IsBoxBody(body)) return false;
            ref readonly var b = ref PropState.At(s.Props, body);
            ref readonly var def = ref world.GetProp(world.DynamicProp(body));
            var local = b.ToLocal(at);
            float reach = half * (SimMath.Abs(b.Rotation.X) + SimMath.Abs(b.Rotation.Y));
            if (def.PlayerPassThrough || SimMath.Abs(local.X) >= def.HalfSize.X + reach ||
                SimMath.Abs(local.Y) >= def.HalfSize.Y + reach ||
                !PropInteraction.Overlap(at, at, half, b, def.HalfSize, out _, out _)) return false;
            if (!def.HasShape)
            {
                point = ClosestBoxFace(local, def.HalfSize, out normal);
            }
            else
            {
                float best = float.MaxValue;
                foreach (var piece in def.Shape)
                {
                    if (!PropInteraction.OverlapPiece(at, at, half, b, piece, out _, out _)) continue;
                    var face = piece.ClosestBoundary(local, out var n);
                    float distance = (face - local).LengthSquared;
                    if (distance >= best) continue;
                    best = distance;
                    point = face;
                    normal = n;
                }
                if (best == float.MaxValue) return false;
            }
            point = b.ToWorld(point);
            normal = PropBody.Rotate(b.Rotation, normal);
            return true;
        }

        static bool BoxAt(in SimState s, ArenaDef arena, Vec2 at, float half)
        {
            if (arena.HasBreakableBoxes)
                for (int b = 0; b < s.Props.Count; b++)
                    if (BoxFace(s, arena, b, at, half, out _, out _)) return true;
            return false;
        }

        static void RemoveBoxCells(ref SimState s, in BoxCut target, List<int> take)
        {
            var world = target.World;
            var layout = target.Layout;
            ulong remaining = target.Mask;
            foreach (int c in take) remaining &= ~(1UL << c);
            var original = PropState.At(s.Props, target.Body);
            var origin = target.Frame;
            var joint = world.InitialJoint(target.Source);
            ulong anchor = joint.Kind == PropJointKind.None ? 0 : 1UL << layout.AnchorCell(joint.LocalAnchor);

            // Wake supported bodies and rope neighbors before changing the surfaces beneath them.
            ConnectorBodies.WakeNeighbors(ref s.Props, world, target.Body);
            if (remaining == 0)
            {
                ref var gone = ref PropState.Get(ref s.Props, target.Body);
                gone.BoxSource = (byte)(target.Source + 1);
                gone.BoxCells = 0;
                s.Props.Graph.Destroy(target.Body);
            }
            else
            {
                var components = new List<ulong>();
                while (remaining != 0)
                {
                    ulong component = layout.Component(remaining);
                    components.Add(component);
                    remaining &= ~component;
                }
                // Keep the legacy joint on its owner. Otherwise the largest part retains the body slot.
                int keep = 0;
                float largest = -1;
                for (int i = 0; i < components.Count; i++)
                {
                    if ((components[i] & anchor) != 0) { keep = i; break; }
                    layout.Center(components[i], out float area);
                    if (area > largest) { largest = area; keep = i; }
                }
                ulong kept = components[keep];
                for (int i = 0; i < components.Count; i++)
                {
                    if (i == keep) continue;
                    int slot = world.SplitStart;
                    while (slot < s.Props.Count && !s.Props.IsDestroyed(slot)) slot++;
                    // At the fixed simulation capacity, retain all remaining collision geometry on
                    // the original body. A full fragment pool must never erase a platform or its rope.
                    if (slot == s.Props.Count) { kept |= components[i]; continue; }
                    SetBoxComponent(ref s.Props, slot, components[i], target.Source, layout, origin, original);
                }
                SetBoxComponent(ref s.Props, target.Body, kept, target.Source, layout, origin, original);
            }
            world.SyncBoxes(s.Props);
        }

        static void SetBoxComponent(ref PropState props, int slot, ulong mask, int source, BoxFractureLayout layout,
            in PropBody origin, in PropBody original)
        {
            var piece = original;
            piece.BoxSource = (byte)(source + 1);
            piece.BoxCells = mask;
            piece.Position = origin.ToWorld(layout.Center(mask, out _));
            piece.Velocity = original.PointVelocity(piece.Position);
            piece.SleepTicks = 0;
            piece.Warm = default;
            props.Graph.Restore(slot);
            PropState.Get(ref props, slot) = piece;
        }

        static bool CarveBoxes(ref SimState s, Vec2 center, float radius, bool byCentroid, Vec2 direction, ArenaDef arena, SimEventBuffer events)
        {
            if (!arena.HasBreakableBoxes) return false;
            bool carved = false;
            Scratch scratch = null;
            // Snapshot the eligible body indices before a cut can wake another slot.
            ulong bodies = 0;
            for (int i = 0; i < s.Props.Count; i++)
                if (arena.IsBoxBody(i) && !s.Props.IsDestroyed(i)) bodies |= 1UL << i;
            for (int i = 0; i < s.Props.Count; i++)
            {
                if ((bodies & (1UL << i)) == 0) continue;
                var def = arena.GetProp(arena.DynamicProp(i));
                var body = PropState.At(s.Props, i);
                var local = body.ToLocal(center);
                if (SimMath.Abs(local.X) > def.HalfSize.X + radius || SimMath.Abs(local.Y) > def.HalfSize.Y + radius) continue;
                var target = new BoxCut(s.Props, arena, i);
                local = target.Frame.ToLocal(center);
                List<int> take = null;
                float area = 0f;
                for (int c = 0; c < target.Layout.Cells.CellCount; c++)
                {
                    if ((target.Mask & (1UL << c)) == 0 || CellDistance(target.Layout.Cells, c, local) > radius) continue;
                    if (byCentroid && (target.Layout.Center(1UL << c, out _) - local).LengthSquared > radius * radius) continue;
                    if (take == null) take = new List<int>();
                    take.Add(c);
                    area += target.Layout.Area[c];
                }
                if (take == null) continue;
                carved = true;
                RemoveBoxCells(ref s, target, take);
                if (scratch == null) scratch = new Scratch();
                foreach (int c in take)
                {
                    int n = CellHull(target.Layout.Cells, c, scratch.H);
                    target.ToWorld(scratch.H, n);
                    Debris(ref s, scratch.H, n, SimMath.Normalize(direction) * 4f, events);
                }
                events.Add(new SimEvent(s.Tick, SimEventType.TerrainBreak, SimEvent.NoFighter, center, SimMath.Normalize(direction), area));
            }
            return carved;
        }
    }
}
