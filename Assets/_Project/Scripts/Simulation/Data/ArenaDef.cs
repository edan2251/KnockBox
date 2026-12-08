namespace Knockbox.Simulation
{
    public enum TerrainKind : byte
    {
        Solid = 0,
        // 1~3(단방향 발판·튕김판·가시)은 2026-11-28 삭제. 번호는 맵 해시·저장 값 그대로 두려고 비워 둔다.
        /// <summary>
        /// 구조물의 임시 물체(CR-002, CP13): 아직 물리가 없는 구조물이 움직이지 않는 단단한 상자로 충돌한다.
        /// 동작은 Solid와 같고, 연출과 맵 측정만 구분한다.
        /// </summary>
        Prop = 4,
    }

    /// <summary>축 정렬 지형 상자. 좌표는 경기장 중심이 원점, 위가 +y.</summary>
    public struct ArenaBox
    {
        public TerrainKind Kind;
        public float MinX;
        public float MinY;
        public float MaxX;
        public float MaxY;
        public ConvexPolygon Polygon;
        public bool IsPolygon=>Polygon!=null;

        public ArenaBox(TerrainKind kind, float minX, float minY, float maxX, float maxY)
        {
            Kind = kind;
            Polygon = null;
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public ArenaBox(TerrainKind kind,ConvexPolygon polygon)
        {Kind=kind;Polygon=polygon;MinX=polygon.Min.X;MinY=polygon.Min.Y;MaxX=polygon.Max.X;MaxY=polygon.Max.Y;}

        /// <summary>단방향 발판을 제외한 막는 지형(옆과 아래에서도 막는다).</summary>

        /// <summary>벽 타기·벽 점프가 되는 단단한 상자(고정 지형 또는 구조물 임시 물체).</summary>
        public bool IsSolidBlock => Kind == TerrainKind.Solid || Kind == TerrainKind.Prop;

        public override string ToString() => $"{Kind} [{MinX}, {MinY}] - [{MaxX}, {MaxY}]";
    }

    /// <summary>
    /// 경기장(04-arena.md). 항상 벽으로 닫혀 있다. 크기는 맵마다: v1(테스트 고정 자료) 32 × 18, v2(경기 순환) 36 × 20.
    /// 시뮬레이션과 연출이 같은 상자 목록을 쓴다. 상태가 아니라 설정처럼 라운드 동안 바뀌지 않는다.
    /// </summary>
    public sealed partial class ArenaDef
    {
        public const int ClassicColumns = 32;
        public const int ClassicRows = 18;

        readonly ArenaBox[] boxes;
        GraphRope[] graphRopes;
        public int GraphRopeCount => graphRopes.Length;
        public ref readonly GraphRope GetGraphRope(int index) => ref graphRopes[index];
        public bool HasConnectorBodies { get { foreach(var p in props) if(p.IsConnector)return true;return false; } }
        public bool HasPropGraph => GraphRopeCount>0 || HasConnectorBodies;
        /// <summary>결과 공간 숫자 발판(모양 있는 몸·점수 몸)이 있는지(2026-11-20). 있을 때만 지형 해시에 그 모양을 더한다.</summary>
        public bool HasScoreBodies
        {
            get
            {
                if (BoxAndBoundaryRules && PreparationSource != null) return PreparationSource.HasScoreBodies;
                foreach (var p in props) if (p.HasShape || p.ScoreSlot != 0 || p.ReleaseSpeed != 0) return true;
                return false;
            }
        }

        /// <summary>두 강체가 독립 로프로 직접 이어져 있는지(결과 공간 숫자와 콜론 점은 서로 상자 접촉을 하지 않는다).</summary>
        public bool GraphLinked(int a, int b)
        {
            for(int k=0;k<graphRopes.Length;k++)
            {
                ref readonly var r=ref graphRopes[k];
                if(!r.AnchorRemoved && ((r.Body==a&&r.Joint.OtherBody==b)||(r.Body==b&&r.Joint.OtherBody==a)))return true;
            }
            return false;
        }
        bool hasConvexTerrain;
        PropDef[] props = new PropDef[0];
        /// <summary>강체로 움직이는 구조물(지금 구현된 단계 이하)의 번호와 연결. 나머지는 임시 물체 상자.</summary>
        int[] dynamicProps = new int[0];
        PropJoint[] joints = new PropJoint[0];
        /// <summary>PropBoxStart 뒤 상자 k가 어느 구조물의 임시 물체인지.</summary>
        readonly int[] staticProps = new int[0];

        /// <param name="spawnFoot0">P1 시작 칸의 가로 중심과 칸 바닥 높이. 파이터는 이 점 위에 선다.</param>
        public ArenaDef(string name, ArenaBox[] boxes, Vec2 spawnFoot0, Vec2 spawnFoot1)
            : this(name, ClassicColumns, ClassicRows, boxes, spawnFoot0, spawnFoot1)
        {
        }

        public ArenaDef(string name, int columns, int rows, ArenaBox[] boxes, Vec2 spawnFoot0, Vec2 spawnFoot1)
            : this(name, columns, rows, false, boxes, spawnFoot0, spawnFoot1)
        {
        }

        /// <param name="hasBoundary">
        /// 맵 v2(CR-002): 바깥 테두리 칸은 지형이 아니고, 테두리 안쪽 면이 경계 튕김(03-combat.md 3절)의 경계가 된다.
        /// </param>
        public ArenaDef(string name, int columns, int rows, bool hasBoundary, ArenaBox[] boxes, Vec2 spawnFoot0, Vec2 spawnFoot1)
            : this(name, columns, rows, hasBoundary, boxes, spawnFoot0, spawnFoot1, new PropDef[0], new int[0], new int[0], new PropJoint[0])
        {
        }

        ArenaDef(string name, int columns, int rows, bool hasBoundary, ArenaBox[] boxes, Vec2 spawnFoot0, Vec2 spawnFoot1, PropDef[] props,
            int[] staticProps, int[] dynamicProps, PropJoint[] joints, GraphRope[] graphRopes = null)
        {
            this.graphRopes = graphRopes ?? System.Array.Empty<GraphRope>();
            this.props = props;
            this.staticProps = staticProps;
            this.dynamicProps = dynamicProps;
            this.joints = joints;
            Name = name;
            Columns = columns;
            Rows = rows;
            HasBoundary = hasBoundary;
            this.boxes = boxes;hasConvexTerrain=System.Array.Exists(boxes,b=>b.IsPolygon);
            SpawnFoot0 = spawnFoot0;
            SpawnFoot1 = spawnFoot1;
        }

        internal ArenaDef PreparationSource { get; private set; }
        ArenaDef[] rotated;
        int[] pieceOfBox;

        /// <summary>
        /// CR-004 E(SpiderMovement)용 자료를 한 번 만든다: 90° 단위로 돌린 맵 사본 셋(중력 오른쪽·위·왼쪽이 아래가 되도록)과,
        /// 프레임에 닿지 않는 내부 고체 상자를 맞닿음으로 묶은 지형 조각 번호. Step 밖(SimWorld 생성)에서 부른다.
        /// </summary>
        public void PrepareSurfaceData()
        {
            if (rotated != null)
                return;
            rotated = new ArenaDef[4];
            rotated[0] = this;
            for (int g = 1; g < 4; g++)
            {
                var list = new ArenaBox[boxes.Length];
                for (int i = 0; i < boxes.Length; i++)
                {
                    var b = boxes[i];
                    if(b.IsPolygon)
                    {
                        var vertices=b.Polygon.CopyPoints();for(int v=0;v<vertices.Length;v++)vertices[v]=SpiderMovement.ToLocal(vertices[v],g);
                        list[i]=new ArenaBox(b.Kind,new ConvexPolygon(vertices));continue;
                    }
                    var p = SpiderMovement.ToLocal(new Vec2(b.MinX, b.MinY), g);
                    var q = SpiderMovement.ToLocal(new Vec2(b.MaxX, b.MaxY), g);
                    list[i] = new ArenaBox(b.Kind, SimMath.Min(p.X, q.X), SimMath.Min(p.Y, q.Y), SimMath.Max(p.X, q.X), SimMath.Max(p.Y, q.Y));
                }
                bool swap = g % 2 == 1;
                rotated[g] = new ArenaDef(Name, swap ? Rows : Columns, swap ? Columns : Rows, HasBoundary, list, SpawnFoot0, SpawnFoot1);
                if (BoxAndBoundaryRules) { rotated[g].BoundaryInset = BoundaryInset; rotated[g].BoxAndBoundaryRules = true; }
            }
            pieceOfBox = new int[boxes.Length];
            float fx = HalfWidth - 1f - 1e-3f, fy = HalfHeight - 1f - 1e-3f;
            for (int i = 0; i < boxes.Length; i++)
            {
                var b = boxes[i];
                bool frame = b.MinX <= -fx || b.MaxX >= fx || b.MinY <= -fy || b.MaxY >= fy;
                pieceOfBox[i] = b.IsSolidBlock && !frame ? i : -1;
            }
            // 맞닿은 내부 상자끼리 같은 조각(가장 작은 번호)으로 묶는다.
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < boxes.Length; i++)
                {
                    for (int j = 0; j < boxes.Length; j++)
                    {
                        if (pieceOfBox[i] < 0 || pieceOfBox[j] < 0 || pieceOfBox[j] <= pieceOfBox[i])
                            continue;
                        var a = boxes[i];
                        var b = boxes[j];
                        bool touch = a.MinX <= b.MaxX + 1e-3f && b.MinX <= a.MaxX + 1e-3f && a.MinY <= b.MaxY + 1e-3f && b.MinY <= a.MaxY + 1e-3f;
                        if(touch&&(a.IsPolygon||b.IsPolygon))touch=!(a.IsPolygon&&a.Polygon.SeparatedFrom(b,.001f))&&!(b.IsPolygon&&b.Polygon.SeparatedFrom(a,.001f));
                        if (touch)
                        {
                            pieceOfBox[j] = pieceOfBox[i];
                            changed = true;
                        }
                    }
                }
            }
        }

        /// <summary>중력 g가 아래가 되도록 돌린 맵(PrepareSurfaceData 뒤). g = 0이면 자기 자신.</summary>
        public ArenaDef Rotated(int g) => g == 0 || rotated == null ? this : rotated[g];

        /// <summary>상자가 속한 떠 있는 지형 조각 번호. 프레임·비고체는 −1.</summary>
        public int PieceOf(int box) => pieceOfBox == null || box < 0 || box >= pieceOfBox.Length ? -1 : pieceOfBox[box];

        public string Name { get; }
        public int Columns { get; }
        public int Rows { get; }
        public float HalfWidth => Columns * 0.5f;
        public float HalfHeight => Rows * 0.5f;
        /// <summary>경계 튕김을 쓰는 맵(테두리 벽 없음).</summary>
        public bool HasBoundary { get; }
        /// <summary>경계 사각형의 반폭·반높이: 테두리 칸의 안쪽 면. 36 × 20이면 ±17 × ±9(16:9 화면 ±17.8 × ±10 안쪽).
        /// 파괴 지형 맵(2026-11-26)에서 원래 경계가 없던 맵은 테두리 벽 바깥, 경기장 끝에 경계를 둔다(BoundaryInset 0).</summary>
        public float BoundaryHalfWidth => HalfWidth - BoundaryInset;
        public float BoundaryHalfHeight => HalfHeight - BoundaryInset;
        /// <summary>경계가 경기장 끝에서 안쪽으로 들어온 거리. 보통 1(테두리 칸), 파괴 지형으로 경계를 새로 붙인 맵은 0.</summary>
        public float BoundaryInset { get; private set; } = 1f;
        public Vec2 SpawnFoot0 { get; }
        public Vec2 SpawnFoot1 { get; }
        public int BoxCount => boxes.Length;
        public bool HasConvexTerrain=>hasConvexTerrain;

        /// <summary>구조물(짝 파일, 09-props-physics.md 5절). 상자 목록의 PropBoxStart부터 같은 순서로 임시 물체 상자가 있다.</summary>
        public int PropCount => props.Length;
        public ref readonly PropDef GetProp(int index) => ref props[index];
        public bool RequiresExtendedMapChecksum
        {
            get { if(HasPropGraph || HasConvexTerrain)return true;foreach (var p in props) if (p.HasAuthoringData) return true; return false; }
        }
        public bool HasPlayerPassThroughProps
        {
            get { foreach (var p in props) if (p.PlayerPassThrough) return true; return false; }
        }
        public bool HasAuthoredRopes
        {
            get { foreach (var p in props) if (p.Rope.Enabled) return true; return false; }
        }
        public bool HasRopeConnectors
        {
            get { foreach(var p in props) if(p.Rope.Enabled && p.Rope.RopeMode==RopeBreakMode.Connector) return true; return false; }
        }
        public bool HasRopeModes
        {
            get { foreach(var p in props) if(p.Rope.Enabled && p.Rope.RopeMode!=RopeBreakMode.LegacyTension) return true; return false; }
        }
        public int PropBoxStart => boxes.Length - staticProps.Length;

        /// <summary>임시 물체 상자(PropBoxStart 이후)가 나타내는 구조물 번호.</summary>
        public int PropOfBox(int boxIndex) => staticProps[boxIndex - PropBoxStart];

        /// <summary>강체 구조물 수와 그 구조물 번호·연결. SimState.Props의 몸 순서와 같다.</summary>
        public int DynamicPropCount => dynamicProps.Length;
        public int DynamicProp(int body) => dynamicProps[body];
        public ref readonly PropJoint GetJoint(int body) => ref joints[body];

        /// <summary>
        /// 같은 맵에 구조물을 더한 새 맵. 지금 구현된 물리 단계(PropPhysics.ImplementedStage) 이하의 종류는 강체가 되고,
        /// 나머지는 그 단계가 올 때까지 움직이지 않는 임시 물체 상자(TerrainKind.Prop)로 지형 뒤에 붙는다(D-030).
        /// </summary>
        public ArenaDef WithProps(PropDef[] newProps) => WithProps(newProps, PropPhysics.ImplementedStage);

        /// <summary>maxStage 이하의 종류를 강체로(물리 단계를 맵보다 먼저 시험하는 테스트 장면용).</summary>
        public ArenaDef WithProps(PropDef[] newProps, int maxStage)
        {
            int terrain = PropBoxStart;
            var all = new System.Collections.Generic.List<ArenaBox>(terrain + newProps.Length);
            for (int i = 0; i < terrain; i++)
                all.Add(boxes[i]);
            var statics = new System.Collections.Generic.List<int>();
            var dynamics = new System.Collections.Generic.List<int>();
            var bodyOf = new int[newProps.Length];
            for (int i = 0; i < newProps.Length; i++)
            {
                ref readonly var p = ref newProps[i];
                if (PropDef.Stage(p.Kind) <= maxStage)
                {
                    bodyOf[i] = dynamics.Count;
                    dynamics.Add(i);
                    continue;
                }
                bodyOf[i] = -1;
                statics.Add(i);
                all.Add(new ArenaBox(TerrainKind.Prop, p.MinX, p.MinY, p.MaxX, p.MaxY));
            }
            var jointList = new System.Collections.Generic.List<PropJoint>(dynamics.Count);
            foreach (int i in dynamics)
                jointList.Add(JointOf(newProps, i, bodyOf));
            if (dynamics.Count > PropState.Capacity)
                throw new System.InvalidOperationException($"{Name}: 강체 구조물 {dynamics.Count}개(용량 {PropState.Capacity})");
            return new ArenaDef(Name, Columns, Rows, HasBoundary, all.ToArray(), SpawnFoot0, SpawnFoot1, (PropDef[])newProps.Clone(),
                statics.ToArray(), dynamics.ToArray(), jointList.ToArray());
        }

        static PropJoint JointOf(PropDef[] all, int index, int[] bodyOf)
        {
            ref readonly var p = ref all[index];
            if (p.Rope.Enabled)
                return new PropJoint { Kind=PropJointKind.Rope, WorldAnchor=p.Rope.WorldAnchor,
                    LocalAnchor=p.Rope.LocalAnchor, Length=p.Rope.Length, OtherBody=-1,
                    UsesTension=true, BreakForce=p.Rope.RopeMode==RopeBreakMode.LegacyTension && p.Rope.Breakable?p.Rope.BreakForce:0,
                    RopeMode=p.Rope.RopeMode, ConnectorPosition=p.Rope.ConnectorPosition,
                    ConnectorSize=p.Rope.ConnectorSize, ConnectorSpeedLoss=p.Rope.ConnectorSpeedLoss };
            if (!p.HasAnchor)
                return new PropJoint { Kind = PropJointKind.None, OtherBody = -1 };
            if (p.HangsByRope)
            {
                var local = new Vec2(0f, p.HalfSize.Y);
                int other = p.AnchorProp >= 0 ? bodyOf[p.AnchorProp] : -1;
                // 다른 강체에 이어진 줄: 그 몸의 아랫면 가운데에서 이 몸의 윗면 가운데까지.
                var otherLocal = other >= 0 ? new Vec2(0f, -all[p.AnchorProp].HalfSize.Y) : Vec2.Zero;
                var anchor = other >= 0 ? all[p.AnchorProp].Center + otherLocal : p.Anchor;
                var d = p.Center + local - anchor;
                return new PropJoint
                {
                    Kind = PropJointKind.Rope, WorldAnchor = anchor, LocalAnchor = local, Length = SimMath.Sqrt(d.LengthSquared),
                    OtherBody = other, OtherLocal = otherLocal, BreakImpulse = p.BreakImpulse,
                };
            }
            var kind = p.Kind == PropKind.Hinged ? PropJointKind.Hinge : p.Kind == PropKind.Seesaw ? PropJointKind.Seesaw : PropJointKind.Axis;
            return new PropJoint { Kind = kind, WorldAnchor = p.Anchor, LocalAnchor = p.Anchor - p.Center, OtherBody = -1, BreakImpulse = p.BreakImpulse };
        }

        public ref readonly ArenaBox GetBox(int index) => ref boxes[index];

        // 리워크 3단계 경기장 부분 파괴(2026-11-26 모든 지형) ---------------------------------------

        ArenaBox[] pieceSources = System.Array.Empty<ArenaBox>();
        uint[] pieceKeys = System.Array.Empty<uint>();
        int[] pieceBoxes = System.Array.Empty<int>();
        int[] pieceSlotOfBox = System.Array.Empty<int>();

        /// <summary>파괴 조각 자리 수. 파괴 지형이 없는 맵은 0.</summary>
        public int PieceCount { get; private set; }
        /// <summary>맵의 원래 파괴 지형 수(라운드 시작 때 자리 0..SourceCount−1을 차지).</summary>
        public int PieceSourceCount => pieceSources.Length;
        public ref readonly ArenaBox PieceSource(int source) => ref pieceSources[source];
        /// <summary>조각 자리가 그려지는 상자 번호. 원래 지형 자리는 맵의 원래 상자 번호 그대로(시상대 같은 연출이 번호로 찾는다), 나뉜 조각 자리는 지형 뒤에 붙는다.</summary>
        public int PieceBox(int slot) => pieceBoxes[slot];
        /// <summary>상자 번호의 조각 자리. 조각이 아니면 −1.</summary>
        public int PieceSlot(int box) => (uint)box < (uint)pieceSlotOfBox.Length ? pieceSlotOfBox[box] : -1;

        /// <summary>
        /// 지금 계산하는 상태의 없어진 조각 자리. 맵 정의가 아니라 TerrainDestruction.Sync가 매 Step 시작과 끝에(연출은 그리기 전에)
        /// 그 상태로 다시 넣는다. 같은 맵을 여러 월드(예측·확정)가 함께 쓰므로 Step마다 자기 상태로 맞춘다.
        /// </summary>
        public TerrainMask Removed
        {
            get => removed;
            set
            {
                removed = value;
                // 지형 충돌은 상자마다 이 값을 묻는다. 보로노이 칸 맵은 상자가 많아(조각 포함 170개쯤) 비트 묶음 대신 상자별 표를 쓴다(2026-11-26).
                if (removedBox == null || removedBox.Length != boxes.Length)
                    removedBox = new bool[boxes.Length];
                for (int box = 0; box < removedBox.Length; box++)
                {
                    int slot = PieceSlot(box);
                    removedBox[box] = slot >= 0 && value.Get(slot);
                }
            }
        }
        TerrainMask removed;
        bool[] removedBox;
        /// <summary>조각 모양 전체의 해시(연출이 그림자를 다시 구울지 정한다). Sync가 갱신한다.</summary>
        public uint PieceShapeKey { get; private set; }

        public bool IsPiece(int box) => PieceSlot(box) >= 0;

        /// <summary>없어진 조각 자리면 참. 지형 충돌·지면 찾기는 이 상자를 건너뛴다.</summary>
        public bool IsRemoved(int box) => removedBox != null && (uint)box < (uint)removedBox.Length && removedBox[box];

        /// <summary>조각 자리의 모양을 바꾼다(TerrainDestruction.Sync 전용). key가 같으면 다시 만들지 않는다.</summary>
        public bool SetPieceShape(int slot, uint key, in ArenaBox box)
        {
            if (pieceKeys[slot] == key)
                return false;
            pieceKeys[slot] = key;
            boxes[pieceBoxes[slot]] = box;
            return true;
        }

        public uint PieceKey(int slot) => pieceKeys[slot];

        public void SetPieceShapeKey(uint key) => PieceShapeKey = key;

        /// <summary>
        /// 파괴 조각 맵(리워크 3단계, 2026-11-26 모든 지형): 선수가 닿는 단단한 지형 전부(바깥 테두리·바닥·천장 포함)가 조각이 된다.
        /// 원래 지형 자리는 맵의 원래 상자 번호를 그대로 쓰고(번호로 찾는 시상대·연출 유지), 잘려 나뉜 조각이 들어올 빈 자리는 지형 뒤·구조물 임시 상자 앞에 붙는다(처음에는 숨김).
        /// 테두리가 부서져도 선수가 경기장 밖으로 나가지 않게, 원래 경계 튕김이 없던 맵은 경기장 끝에 경계를 둔다(밖으로 나가면 피해를 입고 튕겨 들어옴).
        /// 원래 지형 수가 자리 수보다 많으면 이 맵 그대로(파괴 없음).
        /// </summary>
        public ArenaDef WithDestructiblePieces(int slots) => WithDestructiblePieces(slots, 0);

        /// <summary>
        /// 위와 같고, 떨어진 조각이 쓸 구조물 예비 몸(자유 상자)을 fragments개까지 강체 구조물 뒤에 붙인다(2026-11-25 물리 조각).
        /// 예비 몸은 경기장 아래 멀리 잠들어 있다가, 조각이 생기면 그 모양을 감싸는 상자 크기(구조물 물리)와 다각형(캐릭터 충돌)으로 바뀐다.
        /// 맵의 강체 구조물과 합쳐 구조물 용량을 넘지 않게 줄인다.
        /// </summary>
        public ArenaDef WithDestructiblePieces(int slots, int fragments)
        {
            if (PieceCount > 0)
                return this;
            int propStart = PropBoxStart;
            var sources = new System.Collections.Generic.List<int>();
            for (int i = 0; i < propStart; i++)
                if (Destructible(boxes[i])) sources.Add(i);
            if (sources.Count == 0 || sources.Count > slots)
                return this;
            int spare = slots - sources.Count;
            // 빈 자리는 경기장 가운데의 아주 작은 자리표시(처음부터 없어진 자리, 그림·충돌 없음). 잘려 나뉜 조각이 들어오면 그 모양이 된다.
            var extra = new ArenaBox[spare];
            for (int k = 0; k < spare; k++)
                extra[k] = new ArenaBox(TerrainKind.Solid, -0.05f, -0.05f, 0.05f, 0.05f);
            return WithPieceBoxes(sources, extra, fragments);
        }

        /// <summary>
        /// 보로노이 칸 맵(2026-11-26): sources(맵의 단단한 상자 전부, 번호·순서 그대로)를 맞닿은 묶음(영역)마다 한 번에 보로노이로 나눈 칸으로 덮는다.
        /// 칸 하나는 여러 상자에 걸칠 수 있어 상자마다 조각(part, 볼록 다각형)으로 나뉜다. parts는 칸 순서로, 칸은 영역 순서로 이어져 있어야 한다.
        /// 조각 자리 0..원래 지형 수−1은 원래 상자, 그 뒤는 조각이다. 원래 상자는 그 안의 칸이 떨어지기 전까지 충돌·그림을 맡는다.
        /// 맵 상자 번호·ID·데이터는 바꾸지 않는다(조각은 지형 뒤·구조물 앞에 붙는 추가 상자).
        /// </summary>
        public ArenaDef WithDestructibleCells(System.Collections.Generic.List<int> sources, ConvexPolygon[] parts, int[] partCell, int[] partSource,
            int[] cellRegion, int[] sourceRegion, int fragments)
        {
            if (PieceCount > 0 || sources == null || sources.Count == 0 || parts == null || parts.Length == 0)
                return this;
            var extra = new ArenaBox[parts.Length];
            for (int k = 0; k < parts.Length; k++) extra[k] = new ArenaBox(TerrainKind.Solid, parts[k]);
            var arena = WithPieceBoxes(sources, extra, fragments);
            int cells = cellRegion.Length;
            arena.partCell = partCell;
            arena.partSource = partSource;
            arena.cellRegion = cellRegion;
            arena.sourceRegion = sourceRegion;
            arena.cellPartFirst = new int[cells];
            arena.cellPartCount = new int[cells];
            for (int k = 0; k < partCell.Length; k++)
            {
                int c = partCell[k];
                if (arena.cellPartCount[c] == 0) arena.cellPartFirst[c] = k;
                arena.cellPartCount[c]++;
            }
            int regions = 0;
            foreach (int r in cellRegion) regions = SimMath.Max(regions, r + 1);
            arena.regionCellFirst = new int[regions];
            arena.regionCellCount = new int[regions];
            for (int c = 0; c < cells; c++)
            {
                int r = cellRegion[c];
                if (arena.regionCellCount[r] == 0) arena.regionCellFirst[r] = c;
                arena.regionCellCount[r]++;
            }
            // 상자마다 그 안의 조각 목록.
            arena.sourcePartFirst = new int[sources.Count];
            arena.sourcePartCount = new int[sources.Count];
            foreach (int src in partSource) arena.sourcePartCount[src]++;
            int at = 0;
            for (int src = 0; src < sources.Count; src++) { arena.sourcePartFirst[src] = at; at += arena.sourcePartCount[src]; }
            arena.sourcePartIndex = new int[partSource.Length];
            var fill = new int[sources.Count];
            for (int k = 0; k < partSource.Length; k++)
            {
                int src = partSource[k];
                arena.sourcePartIndex[arena.sourcePartFirst[src] + fill[src]++] = k;
            }
            return arena;
        }

        // 보로노이 칸(2026-11-26) ---------------------------------------------------------------
        /// <summary>마지막으로 맞춘 칸 손상(같으면 TerrainDestruction.Sync가 다시 계산하지 않는다). 상태가 아니라 계산 생략용 기록이다.</summary>
        internal readonly uint[] AppliedCellWords = new uint[TerrainState.CellCapacity / 16];
        internal bool AppliedCellsValid, AppliedCellsEnabled;
        int[] partCell = System.Array.Empty<int>();
        int[] partSource = System.Array.Empty<int>();
        int[] cellRegion = System.Array.Empty<int>();
        int[] sourceRegion = System.Array.Empty<int>();
        int[] cellPartFirst = System.Array.Empty<int>();
        int[] cellPartCount = System.Array.Empty<int>();
        int[] regionCellFirst = System.Array.Empty<int>();
        int[] regionCellCount = System.Array.Empty<int>();
        int[] sourcePartFirst = System.Array.Empty<int>();
        int[] sourcePartCount = System.Array.Empty<int>();
        int[] sourcePartIndex = System.Array.Empty<int>();

        /// <summary>보로노이 칸 맵인가(칸 조각이 있다).</summary>
        public bool HasCells => partCell.Length > 0;
        /// <summary>칸 수(상태의 칸 손상 하나씩).</summary>
        public int CellCount => cellPartFirst.Length;
        /// <summary>칸 조각 수(상자 하나 안의 볼록 다각형 하나씩).</summary>
        public int PartCount => partCell.Length;
        public int PartSlot(int part) => pieceSources.Length + part;
        public int PartBox(int part) => pieceBoxes[pieceSources.Length + part];
        public int PartCell(int part) => partCell[part];
        /// <summary>조각이 들어 있는 원래 상자의 조각 자리(= 원래 지형 번호).</summary>
        public int PartSource(int part) => partSource[part];
        public int CellPartFirst(int cell) => cellPartFirst[cell];
        public int CellPartCount(int cell) => cellPartCount[cell];
        public int CellRegion(int cell) => cellRegion[cell];
        public int RegionCount => regionCellFirst.Length;
        public int RegionCellFirst(int region) => regionCellFirst[region];
        public int RegionCellCount(int region) => regionCellCount[region];
        public int SourceRegion(int source) => sourceRegion[source];
        public int SourcePartCount(int source) => sourcePartCount[source];
        public int SourcePart(int source, int k) => sourcePartIndex[sourcePartFirst[source] + k];

        /// <summary>그림이 따라 움직일 원래 상자 번호. 칸 조각이면 그 조각이 들어 있는 원래 상자, 아니면 자기 자신.</summary>
        public int VisualOwnerBox(int box)
        {
            int slot = PieceSlot(box);
            int sources = pieceSources.Length;
            return HasCells && slot >= sources ? pieceBoxes[partSource[slot - sources]] : box;
        }

        /// <summary>원래 지형 상자 뒤에 extra 상자들을 조각 자리로 붙인다(빈 조각 자리 또는 보로노이 칸). extra 자리는 처음에 없어진 자리다.</summary>
        ArenaDef WithPieceBoxes(System.Collections.Generic.List<int> sources, ArenaBox[] extra, int fragments)
        {
            int propStart = PropBoxStart;
            int spare = extra.Length;
            int slots = sources.Count + spare;
            var all = new ArenaBox[boxes.Length + spare];
            System.Array.Copy(boxes, all, propStart);
            System.Array.Copy(extra, 0, all, propStart, spare);
            System.Array.Copy(boxes, propStart, all, propStart + spare, boxes.Length - propStart);
            int bodies = SimMath.Max(0, SimMath.Min(fragments, PropState.Capacity - dynamicProps.Length));
            var newProps = props;
            var newDynamic = dynamicProps;
            var newJoints = joints;
            if (bodies > 0)
            {
                newProps = new PropDef[props.Length + bodies];
                System.Array.Copy(props, newProps, props.Length);
                newDynamic = new int[dynamicProps.Length + bodies];
                System.Array.Copy(dynamicProps, newDynamic, dynamicProps.Length);
                newJoints = new PropJoint[joints.Length + bodies];
                System.Array.Copy(joints, newJoints, joints.Length);
                for (int k = 0; k < bodies; k++)
                {
                    newProps[props.Length + k] = FragmentDefault(k);
                    newDynamic[dynamicProps.Length + k] = props.Length + k;
                    newJoints[joints.Length + k] = new PropJoint { Kind = PropJointKind.None, OtherBody = -1 };
                }
            }
            var arena = new ArenaDef(Name, Columns, Rows, true, all, SpawnFoot0, SpawnFoot1, newProps, staticProps, newDynamic, newJoints, graphRopes);
            // 원래 경계가 있던 맵은 그 경계(테두리 칸 안쪽 면) 그대로, 없던 맵은 경기장 끝.
            arena.BoundaryInset = HasBoundary ? BoundaryInset : 0f;
            arena.PreparationSource = this;
            arena.FragmentBodyStart = dynamicProps.Length;
            arena.FragmentBodyCount = bodies;
            arena.fragmentKeys = new uint[bodies];
            arena.PieceCount = slots;
            arena.pieceBoxes = new int[slots];
            arena.pieceSlotOfBox = new int[all.Length];
            for (int i = 0; i < all.Length; i++) arena.pieceSlotOfBox[i] = -1;
            var sourceBoxes = new ArenaBox[sources.Count];
            for (int slot = 0; slot < slots; slot++)
            {
                int box = slot < sources.Count ? sources[slot] : propStart + (slot - sources.Count);
                arena.pieceBoxes[slot] = box;
                arena.pieceSlotOfBox[box] = slot;
                if (slot < sources.Count) sourceBoxes[slot] = boxes[box];
            }
            arena.pieceSources = sourceBoxes;
            arena.pieceKeys = new uint[slots];
            var hidden = default(TerrainMask);
            for (int slot = sources.Count; slot < slots; slot++)
                hidden.Set(slot);
            arena.Removed = hidden;
            // 잘린 조각은 볼록 다각형이 되므로 처음부터 볼록 지형 맵으로 다룬다(경사 따라 걷기 등).
            arena.hasConvexTerrain = true;
            return arena;
        }

        // 떨어진 조각의 구조물 예비 몸 ---------------------------------------------------------

        uint[] fragmentKeys = System.Array.Empty<uint>();
        /// <summary>조각 예비 몸의 첫 몸 번호(SimState.Props 순서)와 수. 파괴 조각이 없는 맵은 0.</summary>
        public int FragmentBodyStart { get; private set; }
        public int FragmentBodyCount { get; private set; }
        public bool IsFragmentBody(int body) => FragmentBodyCount > 0 && (uint)(body - FragmentBodyStart) < (uint)FragmentBodyCount;
        public int FragmentBody(int slot) => FragmentBodyStart + slot;

        /// <summary>쓰지 않는 예비 몸이 잠들어 있는 자리(경기장 아래 멀리, 서로 닿지 않게 띄운다).</summary>
        public Vec2 FragmentPark(int slot) => new Vec2(-HalfWidth + 1f + slot * 2f, -HalfHeight - 60f);

        PropDef FragmentDefault(int slot) => new PropDef
        {
            Kind = PropKind.LooseBox,
            Group = -1 - slot,
            AnchorProp = -1,
            Center = FragmentPark(slot),
            HalfSize = new Vec2(0.2f, 0.2f),
            Mass = 0.2f,
            // 처음부터 모양을 두어 HasShape(맵 해시·캐릭터 충돌 경로)가 경기 중에 바뀌지 않게 한다.
            Shape = new[] { new ConvexPolygon(new[] { new Vec2(-0.2f, -0.2f), new Vec2(0.2f, -0.2f), new Vec2(0.2f, 0.2f), new Vec2(-0.2f, 0.2f) }) },
        };

        /// <summary>
        /// 조각 예비 몸의 모양을 바꾼다(TerrainDestruction.Sync 전용). half는 구조물 물리의 상자 반 크기, shape는 몸 기준 볼록 다각형(캐릭터 충돌·그림).
        /// key가 같으면 다시 만들지 않는다. 처음 모양으로 되돌릴 때는 shape를 null로 준다.
        /// </summary>
        public void SetFragmentShape(int slot, uint key, Vec2 half, float mass, ConvexPolygon shape)
        {
            if (fragmentKeys[slot] == key)
                return;
            fragmentKeys[slot] = key;
            int index = dynamicProps[FragmentBodyStart + slot];
            var p = FragmentDefault(slot);
            if (shape != null)
            {
                p.HalfSize = half;
                p.Mass = mass;
                p.Shape = new[] { shape };
            }
            props[index] = p;
        }

        public uint FragmentKey(int slot) => fragmentKeys[slot];

        /// <summary>선수가 닿는 단단한 지형은 모두 부서진다(2026-11-26: 바깥 테두리·바닥·천장 포함).</summary>
        static bool Destructible(in ArenaBox b) => b.Kind == TerrainKind.Solid;

        public Vec2 SpawnFoot(int fighter) => fighter == 0 ? SpawnFoot0 : SpawnFoot1;

        public int CountBoxes(TerrainKind kind)
        {
            int n = 0;
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i].Kind == kind)
                    n++;
            }
            return n;
        }

        /// <summary>기존 schema 2~6은 고정한다. 새 로프 종류가 있을 때만 schema 7로 연결부 설정까지 검증한다.</summary>
        public ArenaDef WithGraphRopes(GraphRope[] connections)
        {
            if(connections==null || connections.Length>GraphRope.Capacity)throw new System.ArgumentException("로프는 최대 96개입니다.");
            for(int i=0;i<connections.Length;i++)
            {
                var r=connections[i];
                if(string.IsNullOrEmpty(r.Id)||DuplicateRopeId(connections,i)||r.Body<0||r.Body>=DynamicPropCount
                    ||r.Joint.OtherBody < -1 || r.Joint.OtherBody>=DynamicPropCount || r.Body==r.Joint.OtherBody
                    ||r.Joint.Kind!=PropJointKind.Rope || r.Joint.Length<.05f)
                    throw new System.ArgumentException("로프 ID·연결점·길이를 확인해주세요.");
            }
            return new ArenaDef(Name,Columns,Rows,HasBoundary,boxes,SpawnFoot0,SpawnFoot1,props,staticProps,dynamicProps,joints,(GraphRope[])connections.Clone());
        }

        /// <summary>앞선 로프에 같은 ID가 있는지(대소문자 구분). 최대 96개라 HashSet 없이 비교한다.</summary>
        static bool DuplicateRopeId(GraphRope[] connections,int index)
        {
            for(int j=0;j<index;j++)
                if(string.Equals(connections[j].Id,connections[index].Id,System.StringComparison.Ordinal))return true;
            return false;
        }

        public uint ComputeGeometryChecksum()
        {
            if (fractureGeometryHash.HasValue) return fractureGeometryHash.Value;
            uint graph=ComputeGraphGeometryChecksum();
            if(!HasScoreBodies)return graph;
            // 결과 공간 숫자 발판(2026-11-20): 모양·점수 몸이 있는 맵만 더한다(그 밖의 맵 해시는 그대로).
            var h=Hasher.Create();h.AddInt(9);h.AddUInt(graph);
            foreach(var p in props)
            {
                h.AddByte(p.ScoreSlot);h.AddInt(p.ScoreDigit);h.AddFloat(p.ReleaseSpeed);
                int pieces=p.HasShape?p.Shape.Length:0;h.AddInt(pieces);
                for(int k=0;k<pieces;k++)
                {
                    var piece=p.Shape[k];h.AddInt(piece.Count);
                    for(int v=0;v<piece.Count;v++){var q=piece.Point(v);h.AddFloat(q.X);h.AddFloat(q.Y);}
                }
            }
            return h.Hash;
        }

        uint ComputeGraphGeometryChecksum()
        {
            uint legacy=ComputePreGraphGeometryChecksum();
            if(!HasPropGraph)return legacy;
            var h=Hasher.Create();h.AddInt(8);h.AddUInt(legacy);
            foreach(var p in props){h.AddBool(p.IsConnector);if(p.IsConnector)h.AddFloat(p.ConnectorSpeedLoss);}
            h.AddInt(GraphRopeCount);
            foreach(var r in graphRopes)
            {
                h.AddInt(r.Id.Length);foreach(char c in r.Id)h.AddInt(c);
                h.AddInt(r.Body);h.AddInt(r.Joint.OtherBody);
                h.AddFloat(r.Joint.WorldAnchor.X);h.AddFloat(r.Joint.WorldAnchor.Y);
                h.AddFloat(r.Joint.OtherLocal.X);h.AddFloat(r.Joint.OtherLocal.Y);
                h.AddFloat(r.Joint.LocalAnchor.X);h.AddFloat(r.Joint.LocalAnchor.Y);h.AddFloat(r.Joint.Length);
            }
            return h.Hash;
        }

        uint ComputePreGraphGeometryChecksum()
        {
            var h = Hasher.Create();
            bool extended = RequiresExtendedMapChecksum;
            bool passThrough = HasPlayerPassThroughProps;
            bool authoredRopes = HasAuthoredRopes;
            bool polygons=HasConvexTerrain;
            bool ropeModes=HasRopeModes;
            h.AddInt(ropeModes ? 7 : polygons ? 6 : authoredRopes ? 5 : passThrough ? 4 : extended ? 3 : 2);
            h.AddUInt(ComputeChecksum());
            if(ropeModes){h.AddBool(extended);h.AddBool(passThrough);h.AddBool(authoredRopes);h.AddBool(polygons);}
            if(polygons)
            {
                if(!ropeModes){h.AddBool(extended);h.AddBool(passThrough);h.AddBool(authoredRopes);}
                foreach(var box in boxes)
                {
                    h.AddInt(box.IsPolygon?box.Polygon.Count:0);
                    if(box.IsPolygon)for(int v=0;v<box.Polygon.Count;v++){var p=box.Polygon.Point(v);h.AddFloat(p.X);h.AddFloat(p.Y);}
                }
            }
            for (int i = 0; i < props.Length; i++)
            {
                h.AddFloat(props[i].Center.X); h.AddFloat(props[i].Center.Y);
                h.AddFloat(props[i].HalfSize.X); h.AddFloat(props[i].HalfSize.Y);
                if (extended)
                {
                    string id = props[i].Id ?? "";
                    h.AddInt(id.Length); foreach (char c in id) h.AddInt(c);
                    h.AddFloat(props[i].Mass); h.AddBool(props[i].StartAwake);
                    if (passThrough || authoredRopes) h.AddBool(props[i].PlayerPassThrough);
                    if (authoredRopes)
                    {
                        var rope=props[i].Rope;h.AddBool(rope.Enabled);
                        if(rope.Enabled)
                        {
                            string ropeId=rope.Id??"";h.AddInt(ropeId.Length);foreach(char c in ropeId)h.AddInt(c);
                            h.AddFloat(rope.WorldAnchor.X);h.AddFloat(rope.WorldAnchor.Y);
                            h.AddFloat(rope.LocalAnchor.X);h.AddFloat(rope.LocalAnchor.Y);
                            h.AddFloat(rope.Length);h.AddBool(rope.Breakable);h.AddFloat(rope.BreakForce);
                            if(ropeModes)
                            {
                                h.AddByte((byte)rope.RopeMode);h.AddFloat(rope.ConnectorPosition);
                                h.AddFloat(rope.ConnectorSize);h.AddFloat(rope.ConnectorSpeedLoss);
                            }
                        }
                    }
                }
            }
            h.AddInt(dynamicProps.Length);
            for (int i = 0; i < dynamicProps.Length; i++) h.AddInt(dynamicProps[i]);
            return h.Hash;
        }

        /// <summary>Legacy schema 1: do not change historical recording or protocol-8 hashes.</summary>
        public uint ComputeChecksum()
        {
            var h = Hasher.Create();
            h.AddInt(Columns);
            h.AddInt(Rows);
            h.AddBool(HasBoundary);
            h.AddInt(boxes.Length);
            for (int i = 0; i < boxes.Length; i++)
            {
                h.AddByte((byte)boxes[i].Kind);
                h.AddFloat(boxes[i].MinX);
                h.AddFloat(boxes[i].MinY);
                h.AddFloat(boxes[i].MaxX);
                h.AddFloat(boxes[i].MaxY);
            }
            h.AddInt(props.Length);
            for (int i = 0; i < props.Length; i++)
            {
                h.AddByte((byte)props[i].Kind);
                h.AddInt(props[i].Group);
                h.AddBool(props[i].HasAnchor);
                h.AddFloat(props[i].Anchor.X);
                h.AddFloat(props[i].Anchor.Y);
                h.AddInt(props[i].AnchorProp);
                h.AddFloat(props[i].BreakImpulse);
            }
            h.AddFloat(SpawnFoot0.X);
            h.AddFloat(SpawnFoot0.Y);
            h.AddFloat(SpawnFoot1.X);
            h.AddFloat(SpawnFoot1.Y);
            if (BoundaryInset != 1f)
                h.AddFloat(BoundaryInset);
            return h.Hash;
        }
    }
}
