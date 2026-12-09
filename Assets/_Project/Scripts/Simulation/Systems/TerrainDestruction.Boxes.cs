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

        /// <param name="config">작은 상자 조각(2026-12-09 0.3.0 QA 반영)을 켤 때만 준다. 폭발로 깎는 경로(CarveBoxes)는 부스러기만 남기므로(카드 규칙 7) 주지 않는다.</param>
        static void RemoveBoxCells(ref SimState s, in BoxCut target, List<int> take, SimConfig config = null, int index = -1, SimEventBuffer events = null, Scratch sc = null)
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
                List<ulong> shards = null;
                bool small = config != null && config.Combat.Destruct.SmallChunkShards && events != null && !BoxTied(s.Props, world, target.Body, target.Source);
                while (remaining != 0)
                {
                    ulong component = layout.Component(remaining);
                    // 작은 상자 조각(2026-12-09 0.3.0 QA 반영): 갈라진 덩어리가 충분히 작고 아무 데도 묶이지 않았으면 구조물 대신 파편으로 만든다.
                    if (small && SmallChunk(layout, component, config))
                        (shards = shards ?? new List<ulong>()).Add(component);
                    else
                        components.Add(component);
                    remaining &= ~component;
                }
                if (components.Count == 0)
                {
                    // 남은 덩어리가 모두 파편이 되면 원래 몸은 다 떨어진 상자처럼 없앤다.
                    ref var gone = ref PropState.Get(ref s.Props, target.Body);
                    gone.BoxSource = (byte)(target.Source + 1);
                    gone.BoxCells = 0;
                    s.Props.Graph.Destroy(target.Body);
                    world.SyncBoxes(s.Props);
                    SpawnChunkShards(ref s, target, shards, original, config, index, events, sc);
                    return;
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
                if (shards != null)
                {
                    world.SyncBoxes(s.Props);
                    SpawnChunkShards(ref s, target, shards, original, config, index, events, sc);
                    return;
                }
            }
            world.SyncBoxes(s.Props);
        }

        /// <summary>
        /// 줄·관절·연결체·고정점·플레이어 통과에 묶인 상자인가(작은 상자 조각 제외 기준). 갈라진 몸(분할 자리)과 원래 상자 모두 본다.
        /// </summary>
        static bool BoxTied(in PropState props, ArenaDef world, int body, int source)
        {
            for (int k = 0; k < 2; k++)
            {
                int b = k == 0 ? body : source;
                ref readonly var def = ref world.GetProp(world.DynamicProp(b));
                if (def.PlayerPassThrough || def.IsConnector || def.Rope.Enabled) return true;
                if (world.InitialJoint(b).Kind != PropJointKind.None || world.GetJoint(b).Kind != PropJointKind.None) return true;
            }
            for (int k = 0; k < world.GraphRopeCount; k++)
            {
                ref readonly var r = ref world.GetGraphRope(k);
                if (r.Body == body || r.Body == source || r.Joint.OtherBody == body || r.Joint.OtherBody == source) return true;
            }
            for (int i = 0; i < props.Count; i++)
            {
                int other = world.GetJoint(i).OtherBody;
                if (world.GetJoint(i).Kind != PropJointKind.None && (other == body || other == source)) return true;
            }
            return false;
        }

        /// <summary>덩어리의 볼록 껍질(상자 좌표, 반시계). 칸 다각형 꼭짓점 전체의 단조 사슬.</summary>
        static int ComponentHull(BoxFractureLayout layout, ulong mask, Vec2[] dst)
        {
            var pts = new List<Vec2>();
            for (int c = 0; c < layout.Area.Length; c++)
            {
                if ((mask & (1UL << c)) == 0) continue;
                var poly = layout.Polygon(c);
                for (int i = 0; i < poly.Count; i++) pts.Add(poly.Point(i));
            }
            pts.Sort((u, v) => u.X != v.X ? u.X.CompareTo(v.X) : u.Y.CompareTo(v.Y));
            int m = 0;
            var hull = new Vec2[pts.Count * 2 + 2];
            for (int i = 0; i < pts.Count; i++)
            {
                while (m >= 2 && ConvexPolygon.Cross(hull[m - 1] - hull[m - 2], pts[i] - hull[m - 1]) <= 0f) m--;
                hull[m++] = pts[i];
            }
            for (int i = pts.Count - 2, lower = m + 1; i >= 0; i--)
            {
                while (m >= lower && ConvexPolygon.Cross(hull[m - 1] - hull[m - 2], pts[i] - hull[m - 1]) <= 0f) m--;
                hull[m++] = pts[i];
            }
            m = SimMath.Max(0, m - 1);
            int n = SimMath.Min(m, Buffer);
            for (int i = 0; i < n; i++) dst[i] = hull[i];
            return Cleanup(dst, n);
        }

        /// <summary>
        /// 파편으로 바꿀 작은 덩어리인가: 넓이 FragmentMinArea ~ SmallChunkMaxArea, 껍질 가운데서 꼭짓점까지 SmallChunkMaxRadius 이하,
        /// 볼록 껍질 넓이가 실제 넓이보다 SmallChunkHullSlack(비율) 넘게 크지 않음(보이는 모양과 판정을 맞춘다).
        /// </summary>
        static bool SmallChunk(BoxFractureLayout layout, ulong mask, SimConfig config)
        {
            ref readonly var d = ref config.Combat.Destruct;
            layout.Center(mask, out float area);
            if (area < d.FragmentMinArea || area > d.SmallChunkMaxArea) return false;
            var hull = new Vec2[Buffer];
            int n = ComponentHull(layout, mask, hull);
            if (n < 3) return false;
            if (Area(hull, n) > area * (1f + d.SmallChunkHullSlack)) return false;
            var c = Centroid(hull, n);
            for (int i = 0; i < n; i++)
                if ((hull[i] - c).LengthSquared > d.SmallChunkMaxRadius * d.SmallChunkMaxRadius) return false;
            return true;
        }

        /// <summary>작은 덩어리를 그 모양(볼록 껍질) 파편으로 만든다. 처음 속도·회전은 원래 몸의 그 자리 속도 그대로다(튀어 오르지 않는다).</summary>
        static void SpawnChunkShards(ref SimState s, in BoxCut target, List<ulong> shards, in PropBody original, SimConfig config, int index, SimEventBuffer events, Scratch sc)
        {
            sc = sc ?? new Scratch();
            var hull = new Vec2[Buffer];
            foreach (ulong mask in shards)
            {
                int n = ComponentHull(target.Layout, mask, hull);
                for (int i = 0; i < n; i++) hull[i] = target.Frame.ToWorld(hull[i]);
                var c0 = Centroid(hull, n);
                // 다른 칸 모양 조각처럼 조금 줄여 이웃·구멍에 끼지 않게 한다.
                for (int i = 0; i < n; i++) hull[i] = c0 + (hull[i] - c0) * 0.92f;
                var velocity = original.PointVelocity(c0);
                int slot = SpawnFragment(ref s, hull, n, c0, velocity, index, TerrainFragment.BoxTint, config, target.World, events, sc);
                if (slot < 0) continue;
                ref var body = ref PropState.Get(ref s.Props, target.World.FragmentBody(slot));
                body.Velocity = velocity;
                body.AngularVelocity = SimMath.Clamp(original.AngularVelocity, -16f, 16f);
            }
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
