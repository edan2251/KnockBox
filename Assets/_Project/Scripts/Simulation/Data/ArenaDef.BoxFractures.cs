using System;
using System.Collections.Generic;

namespace Knockbox.Simulation
{
    public sealed partial class ArenaDef
    {
        public bool BoxAndBoundaryRules { get; private set; }
        public bool HasBreakableBoxes => boxLayouts != null;
        public int BoxShadowParts { get; private set; }
        internal int SplitStart { get; private set; }
        internal BoxFractureLayout Layout(int source) => boxLayouts[source];
        internal Vec2 BoxOffset(int body) => boxOffsets[body];
        internal bool IsSplitSlot(int body) => HasBreakableBoxes && body >= SplitStart;
        public bool IsBoxBody(int body) => HasBreakableBoxes && (IsSplitSlot(body) ||
            ((uint)body < (uint)boxLayouts.Length && boxLayouts[body] != null));

        BoxFractureLayout[] boxLayouts;
        PropDef[] initialBodies;
        PropJoint[] initialJoints;
        GraphRope[] initialEdges;
        Vec2[] boxOffsets;
        byte[] projectedSource;
        ulong[] projectedMask;
        float boxDensity;
        uint? fractureGeometryHash;

        internal ArenaDef WithBoxFractures(SimConfig config, int fragments)
        {
            // A props-only map still needs the same fragment pool, with no synthetic wall.
            var world = this;
            if (PieceCount == 0)
            {
                bool anyBox = Array.Exists(dynamicProps, index => IsOrdinaryBox(props[index]));
                world = anyBox ? WithPieceBoxes(new List<int>(), Array.Empty<ArenaBox>(), fragments)
                    : new ArenaDef(Name, Columns, Rows, HasBoundary, boxes, SpawnFoot0, SpawnFoot1, props, staticProps, dynamicProps, joints, graphRopes)
                        { BoundaryInset = BoundaryInset, PreparationSource = this };
            }
            world.BoxAndBoundaryRules = true;
            world.InstallBoxLayouts(config);
            return world;
        }

        static bool IsOrdinaryBox(in PropDef def) =>
            def.Kind == PropKind.LooseBox && !def.IsConnector && !def.HasShape && def.ScoreSlot == 0;

        void InstallBoxLayouts(SimConfig config)
        {
            int originalBodies = FragmentBodyStart;
            var layouts = new BoxFractureLayout[originalBodies];
            int possibleSplits = 0;
            for (int i = 0; i < originalBodies; i++)
            {
                var def = props[dynamicProps[i]];
                if (!IsOrdinaryBox(def)) continue;
                BoxFractureLayout layout = null;
                for (int j = 0; j < i; j++)
                {
                    if (layouts[j] == null) continue;
                    var size = props[dynamicProps[j]].HalfSize;
                    if (size.X != def.HalfSize.X || size.Y != def.HalfSize.Y) continue;
                    layout = layouts[j];
                    break;
                }
                if (layout == null)
                {
                    var cells = TerrainDestruction.BoxCells(def.HalfSize, config);
                    if (!cells.HasCells) continue;
                    layout = new BoxFractureLayout(cells);
                }
                layouts[i] = layout;
                possibleSplits += layout.Cells.CellCount - 1;
                BoxShadowParts += layout.Cells.CellCount;
            }
            if (BoxShadowParts == 0) return;
            boxLayouts = layouts;
            boxDensity = config.Combat.Props.Density;
            SplitStart = dynamicProps.Length;
            int extra = SimMath.Min(possibleSplits, PropState.Capacity - SplitStart);
            int nextProp = props.Length;
            props = (PropDef[])props.Clone();
            joints = (PropJoint[])joints.Clone();
            Array.Resize(ref props, nextProp + extra);
            Array.Resize(ref dynamicProps, SplitStart + extra);
            Array.Resize(ref joints, SplitStart + extra);
            for (int k = 0; k < extra; k++)
            {
                int body = SplitStart + k;
                dynamicProps[body] = nextProp + k;
                props[nextProp + k] = new PropDef { Kind = PropKind.LooseBox, Center = FragmentPark(FragmentBodyCount + k),
                    HalfSize = new Vec2(.1f, .1f), Group = -body - 1, AnchorProp = -1 };
                joints[body] = new PropJoint { OtherBody = -1 };
            }
            initialEdges = graphRopes;
            graphRopes = (GraphRope[])initialEdges.Clone();
            initialJoints = (PropJoint[])joints.Clone();
            initialBodies = (PropDef[])props.Clone();
            boxOffsets = new Vec2[dynamicProps.Length];
            projectedSource = new byte[dynamicProps.Length];
            projectedMask = new ulong[dynamicProps.Length];
            fractureGeometryHash = ComputeGeometryChecksum();
        }

        internal void SyncBoxes(in PropState state)
        {
            if (!HasBreakableBoxes) return;
            bool changed = false;
            for (int body = 0; body < dynamicProps.Length; body++)
            {
                if (!IsBoxBody(body)) continue;
                var value = body < state.Count ? PropState.At(state, body) : default;
                if (value.BoxSource == projectedSource[body] && value.BoxCells == projectedMask[body]) continue;
                projectedSource[body] = value.BoxSource;
                projectedMask[body] = value.BoxCells;
                int prop = dynamicProps[body];
                boxOffsets[body] = Vec2.Zero;
                props[prop] = initialBodies[prop];
                if (value.BoxSource != 0 && value.BoxCells != 0)
                {
                    int source = value.BoxSource - 1;
                    var layout = Layout(source);
                    var def = initialBodies[dynamicProps[source]];
                    var offset = layout.Center(value.BoxCells, out float area);
                    float totalArea = def.HalfSize.X * def.HalfSize.Y * 4f;
                    def.Mass = (def.Mass > 0f ? def.Mass / totalArea : boxDensity) * area;
                    def.Shape = layout.Shape(value.BoxCells, offset, out def.HalfSize);
                    props[prop] = def;
                    boxOffsets[body] = offset;
                }
                changed = true;
            }
            if (!changed) return;
            for (int i = 0; i < graphRopes.Length; i++)
            {
                var edge = initialEdges[i];
                bool connected = ResolveBoxAnchor(ref edge.Body, ref edge.Joint.LocalAnchor);
                connected &= ResolveBoxAnchor(ref edge.Joint.OtherBody, ref edge.Joint.OtherLocal);
                edge.AnchorRemoved = !connected;
                graphRopes[i] = edge;
            }
            // Legacy fixed-anchor joints also follow their material attachment. The component owning
            // the joint keeps its original body index, including its break/tension history.
            for (int i = 0; i < joints.Length; i++)
            {
                var joint = initialJoints[i];
                if (joint.Kind != PropJointKind.None)
                {
                    int owner = i;
                    if (!ResolveBoxAnchor(ref owner, ref joint.LocalAnchor) || owner != i ||
                        !ResolveBoxAnchor(ref joint.OtherBody, ref joint.OtherLocal)) joint.Kind = PropJointKind.None;
                }
                if (joint.Kind == PropJointKind.None) joint.OtherBody = -1;
                joints[i] = joint;
            }
        }

        public ref readonly PropDef InitialBody(int body) => ref (initialBodies ?? props)[dynamicProps[body]];
        public ref readonly PropJoint InitialJoint(int body) => ref (initialJoints ?? joints)[body];

        bool ResolveBoxAnchor(ref int body, ref Vec2 local)
        {
            if (body < 0 || !IsBoxBody(body) || projectedSource[body] == 0) return true;
            int source = body;
            ulong cell = 1UL << Layout(source).AnchorCell(local);
            for (int i = 0; i < projectedSource.Length; i++)
            {
                if (projectedSource[i] != source + 1 || (projectedMask[i] & cell) == 0) continue;
                body = i;
                local -= boxOffsets[i];
                return true;
            }
            return false;
        }
    }
}
