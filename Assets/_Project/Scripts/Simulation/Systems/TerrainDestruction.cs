namespace Knockbox.Simulation
{
    /// <summary>
    /// 리워크 3단계 경기장 부분 파괴(2026-11-25 방사형 금·물리 조각으로 개편).
    /// - 맵 준비: 설정이 켜져 있으면 경기 맵의 단단한 지형(가장자리 테두리 제외)을 조각 자리로 옮기고, 떨어진 조각이 쓸 구조물 예비 몸을 붙인다.
    /// - 충격: 던져지거나 날아가는 몸·박치기가 이번 틱 이동으로 조각에 닿으면 이동 전에 판정한다(벽이 먼저 깨지면 그 틈으로 지나간다).
    ///   행동 역할(2026-11-26): 1단 박치기·느린 넉백은 충격 연출만, 2단·빠른 넉백은 금만, 3단은 길 열기(잔해는 부스러기), 던져진 몸은 큰 조각.
    ///   금 길이는 행동별 값 × 각도 배율. 맞은 점에서 금 여러 갈래가 부채꼴로 퍼지고(TerrainImpact), 같은 자리를 다시 맞으면 금이 길어진다.
    /// - 뚫기: 3단·던지기가 거의 정면으로 얇은 지형이나 금 간 자리를 맞으면 몸이 지날 띠를 떼어 낸다(Pierce). 아니면 아래 쐐기·패임.
    /// - 이웃한 두 갈래 사이 쐐기 전체가 두 금의 길이 안에 들어오면 그 쐐기가 떨어진다. 이미 보이던 금으로만 갈라지며,
    ///   남는 지형은 쐐기를 둘러싼 두 금을 경계로 하는 볼록 조각(최대 둘)이 된다. 큰 남은 부분은 절대 지우지 않는다(자리가 없으면 금만 남김).
    /// - 떨어진 쐐기는 구조물 물리의 자유 상자(예비 몸)가 되어 구르고 쌓이고 캐릭터와 부딪힌다. 작으면 부스러기 연출만.
    /// - 라운드가 시작되면 SimState가 처음 모양으로 되돌린다. 모든 결과는 SimState.Terrain·Props에 있고 같은 입력이면 두 PC가 같다.
    /// 기존 지형 판정 코드로 해결하지 않은 이유: 지형 상자는 라운드 동안 바뀌지 않는 공유 정의라서, 잘린 모양·금·조각을 상태로 따로 두고
    /// 공유 정의의 조각 자리·예비 몸 모양을 매 Step 그 상태로 맞춘다(Sync). 조각의 물리는 기존 구조물 물리를 그대로 쓴다.
    /// </summary>
    public static partial class TerrainDestruction
    {
        public const int Slots = TerrainState.PieceCapacity;
        public const int MaxRays = 8;
        const int Buffer = 48;
        /// <summary>자른 선의 먼 끝(꼭짓점에서 이만큼, 정수로 줄여 저장).</summary>
        const float Far = 8f;
        const int ImpactCooldownTicks = 10;
        /// <summary>
        /// 날아가는 한 번에 지형 파괴 한 번(2026-11-26): 던져진 몸·3단 박치기가 지형을 떼어 내면 Cooldown이 이 값이 되고,
        /// 그 비행(던져짐·경직·박치기)이 끝날 때까지 더 부수지 않는다. 튕겨 나온 몸이 바닥까지 부수던 문제를 막는다.
        /// </summary>
        const byte LaunchSpent = 255;

        /// <summary>계산 중에만 쓰는 버퍼(상태가 아니다). 충격이 있는 틱과 모양이 바뀔 때만 만든다(정적 가변 필드 금지 규칙).</summary>
        sealed class Scratch
        {
            public readonly Vec2[] A = new Vec2[Buffer], B = new Vec2[Buffer], C = new Vec2[Buffer], D = new Vec2[Buffer], E = new Vec2[Buffer];
            public readonly Vec2[] F = new Vec2[Buffer], G = new Vec2[Buffer], H = new Vec2[Buffer];
            public readonly Vec2[] RayDir = new Vec2[MaxRays], RayFar = new Vec2[MaxRays];
            public readonly float[] RayLength = new float[MaxRays];
            public readonly bool[] Detach = new bool[MaxRays];
            public readonly float[] ConeArea = new float[MaxRays];
            public readonly float[] FarArea = new float[MaxRays];
            public readonly int[] GroupEnd = new int[MaxRays];
        }

        // 맵 준비·상태 맞추기 ------------------------------------------------------------------

        /// <summary>라운드 시작 상태. 파괴 조각 맵이면 켜고(원래 지형이 자리 0부터), 아니면 꺼서 해시에서 뺀다.</summary>
        public static TerrainState Init(ArenaDef arena)
        {
            var t = new TerrainState { Enabled = arena != null && (arena.PieceCount > 0 || arena.HasBreakableBoxes) };
            for (int i = 0; i < Slots; i++)
                t.SetPiece(i, t.Enabled && !arena.HasCells && i < arena.PieceSourceCount ? new TerrainPiece { Source = (short)i } : TerrainPiece.Empty);
            for (int i = 0; i < TerrainState.ImpactCapacity; i++)
                t.SetImpact(i, TerrainImpact.Empty);
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
                t.SetFragment(i, new TerrainFragment { Mode = FragmentMode.None, Holder = -1 });
            return t;
        }

        /// <summary>경기 맵 준비. 설정이 꺼져 있으면 그대로 돌려준다.</summary>
        public static ArenaDef PrepareArena(ArenaDef arena, SimConfig config) => PrepareArena(arena, config, TerrainState.FragmentCapacity);

        static ArenaDef PrepareArena(ArenaDef arena, SimConfig config, int fragments)
        {
            if (arena == null) return null;
            if (arena.BoxAndBoundaryRules && !config.Combat.Destruct.BreakableBoxes) arena = arena.PreparationSource ?? arena;
            if (!config.Combat.Destruct.Enabled) return arena;
            if (!config.Combat.Destruct.Cells) return arena.WithDestructiblePieces(Slots, fragments);
            if (arena.BoxAndBoundaryRules) return arena;
            if (config.Combat.Destruct.BreakableBoxes) arena = arena.PreparationSource ?? arena;
            var prepared = arena.PieceCount > 0 ? arena : PrepareCells(arena, config, fragments);
            if (config.Combat.Destruct.BreakableBoxes)
                prepared = prepared.WithBoxFractures(config, fragments);
            return prepared;
        }

        internal static ArenaDef BoxCells(Vec2 half, SimConfig config)
        {
            var box = new ArenaBox(TerrainKind.Solid, -half.X, -half.Y, half.X, half.Y);
            var local = new ArenaDef("box", new[] { box }, Vec2.Zero, Vec2.Zero);
            return PrepareCells(local, config, 0, 64);
        }

        /// <summary>
        /// 한 경기가 쓰는 맵 목록 전체를 준비한다(2026-11-26: 선수가 닿는 모든 지형). 경기 맵과 결과 공간은 조각 예비 몸까지,
        /// 로비는 물리 상자를 두지 않는 맵이라 지형만 부서진다(떨어진 쐐기는 부스러기). 실제 경기·기록 재생·기록 검사가 같은 규칙을 쓴다.
        /// </summary>
        public static void PrepareArenas(ArenaDef[] arenas, SimConfig config)
        {
            if (arenas == null || !config.Combat.Destruct.Enabled)
                return;
            int lobby = config.Match.LobbySpace ? SimState.LobbyArenaIndex(config, arenas) : -1;
            for (int i = 0; i < arenas.Length; i++)
                arenas[i] = PrepareArena(arenas[i], config, i == lobby ? 0 : TerrainState.FragmentCapacity);
        }

        /// <summary>공유 맵 정의를 처음 모양(모든 원래 지형, 예비 몸 기본 모양)으로 되돌린다. 새 라운드의 시작 위치 땅 찾기 전에 부른다.</summary>
        public static void ResetArena(ArenaDef arena)
        {
            if (arena == null) return;
            arena.SyncBoxes(default);
            if (arena.PieceCount > 0 || arena.HasBreakableBoxes) Apply(Init(arena), arena);
        }

        static bool Active(in SimState s, ArenaDef arena) => s.Terrain.Enabled && (arena.PieceCount > 0 || arena.HasBreakableBoxes);

        /// <summary>공유 맵 정의의 조각 자리(모양·없어짐)와 조각 예비 몸 모양을 이 상태로 맞춘다(Step 시작·끝, 충격 직후, 연출 그리기 전).</summary>
        public static void Sync(in SimState s, ArenaDef arena)
        {
            if (arena == null || (arena.PieceCount == 0 && !arena.HasBreakableBoxes)) return;
            arena.SyncBoxes(s.Props);
            if (s.Terrain.Enabled)
                Apply(s.Terrain, arena);
            else
                Apply(Init(arena), arena);
        }

        static void Apply(in TerrainState t, ArenaDef arena)
        {
            if (arena.HasCells)
            {
                ApplyCells(t, arena);
                for (int slot = 0; slot < arena.FragmentBodyCount && slot < TerrainState.FragmentCapacity; slot++)
                    ApplyFragment(t.GetFragment(slot), slot, arena);
                return;
            }
            var mask = default(TerrainMask);
            uint total = 2166136261u;
            Scratch sc = null;
            for (int slot = 0; slot < Slots && slot < arena.PieceCount; slot++)
            {
                var p = t.GetPiece(slot);
                if (!p.Alive || p.Source >= arena.PieceSourceCount)
                {
                    mask.Set(slot);
                    total = (total ^ 0x9E3779B9u) * 16777619u;
                    continue;
                }
                uint key = ShapeKey(p);
                total = (total ^ key) * 16777619u;
                if (arena.PieceKey(slot) != key)
                    arena.SetPieceShape(slot, key, BuildBox(arena, p, sc ?? (sc = new Scratch())));
            }
            arena.Removed = mask;
            arena.SetPieceShapeKey(total);
            for (int slot = 0; slot < arena.FragmentBodyCount && slot < TerrainState.FragmentCapacity; slot++)
                ApplyFragment(t.GetFragment(slot), slot, arena);
        }

        static void ApplyFragment(in TerrainFragment f, int slot, ArenaDef arena)
        {
            if (f.Mode == FragmentMode.None || f.VertexCount < 3)
            {
                arena.SetFragmentShape(slot, 0u, Vec2.Zero, 0f, null);
                return;
            }
            uint key = f.ShapeKey();
            if (arena.FragmentKey(slot) == key)
                return;
            var pts = new Vec2[f.VertexCount];
            var half = new Vec2(0.04f, 0.04f);
            for (int i = 0; i < pts.Length; i++)
            {
                pts[i] = f.Vertex(i);
                half = new Vec2(SimMath.Max(half.X, SimMath.Abs(pts[i].X)), SimMath.Max(half.Y, SimMath.Abs(pts[i].Y)));
            }
            ConvexPolygon shape;
            try { shape = new ConvexPolygon(pts); }
            catch (System.ArgumentException) { shape = new ConvexPolygon(new[] { new Vec2(-half.X, -half.Y), new Vec2(half.X, -half.Y), new Vec2(half.X, half.Y), new Vec2(-half.X, half.Y) }); }
            // 무게 = 넓이(구조물 상자의 기본 밀도 1과 같음).
            arena.SetFragmentShape(slot, key, half, SimMath.Max(0.05f, Area(pts, pts.Length)), shape);
        }

        static uint ShapeKey(in TerrainPiece p)
        {
            uint h = (2166136261u ^ (uint)(p.Source + 1)) * 16777619u;
            h = (h ^ p.VertexCount) * 16777619u;
            for (int i = 0; i < p.VertexCount; i++)
            {
                var v = p.Vertex(i);
                h = (h ^ (uint)TerrainFixed.ToWorld(v.X)) * 16777619u;
                h = (h ^ (uint)TerrainFixed.ToWorld(v.Y)) * 16777619u;
            }
            return h | 1u;
        }

        static ArenaBox BuildBox(ArenaDef arena, in TerrainPiece p, Scratch sc)
        {
            var source = arena.PieceSource(p.Source);
            if (p.VertexCount == 0)
                return source;
            int n = PiecePoints(arena, p, sc.A, sc);
            if (n < 3)
                return source;
            var pts = new Vec2[n];
            for (int i = 0; i < n; i++) pts[i] = sc.A[i];
            try { return new ArenaBox(TerrainKind.Solid, new ConvexPolygon(pts)); }
            catch (System.ArgumentException) { return source; }
        }

        // 방사형 금(판정과 그림이 같이 쓴다) ------------------------------------------------------

        // 7.5° 간격 cos(k × 7.5°), k = 0..12(삼각 함수 대신 고정 값: 두 PC가 같은 비트).
        static float Cos75(int k)
        {
            switch (k)
            {
                case 0: return 1f;
                case 1: return 0.9914449f;
                case 2: return 0.9659258f;
                case 3: return 0.9238795f;
                case 4: return 0.8660254f;
                case 5: return 0.7933533f;
                case 6: return 0.7071068f;
                case 7: return 0.6087614f;
                case 8: return 0.5f;
                case 9: return 0.3826834f;
                case 10: return 0.2588190f;
                case 11: return 0.1305262f;
                default: return 0f;
            }
        }

        /// <summary>7.5° 단위 방향(0..47, 반시계).</summary>
        public static Vec2 Direction(int index)
        {
            int i = ((index % 48) + 48) % 48;
            int k = i % 12;
            float c = Cos75(k), s = Cos75(12 - k);
            switch (i / 12)
            {
                case 0: return new Vec2(c, s);
                case 1: return new Vec2(-s, c);
                case 2: return new Vec2(-c, -s);
                default: return new Vec2(s, -c);
            }
        }

        /// <summary>단위 벡터에 가장 가까운 7.5° 방향 번호.</summary>
        public static int DirectionIndex(Vec2 d)
        {
            int best = 0;
            float bestDot = float.MinValue;
            for (int i = 0; i < 48; i++)
            {
                float dot = Vec2.Dot(Direction(i), d);
                if (dot > bestDot) { bestDot = dot; best = i; }
            }
            return best;
        }

        /// <summary>
        /// 한 자리의 금 갈래(반시계 순서)와 길이. 판정과 연출이 같은 함수로 같은 금을 만든다. 갈래 수를 돌려준다.
        /// 가운데 갈래가 가장 길고 바깥 갈래는 짧다(모양 번호로 조금씩 흔들림). 길이는 갈래가 나오는 점(벽 바깥 back)부터 잰다.
        /// </summary>
        public static int Rays(in TerrainImpact impact, float back, Vec2[] dirs, float[] lengths)
        {
            // 2026-11-26: 갈래 자리는 부채꼴을 고르게 나눈 일곱 자리로 고정하고, 금이 길어질수록 가운데 → 양 끝 → 사이 순서로 하나씩 켠다.
            // 그래서 같은 자리를 다시 맞아 갈래가 늘어도 이미 보이던 금(그리고 그 금으로 이미 자른 선)은 그대로이고 사이에 새 금만 생긴다.
            int count = SimMath.Clamp(impact.Rays, 1, MasterRays);
            int spread = SimMath.Max(1, impact.Spread);
            float reach = impact.ReachLength;
            int n = 0;
            for (int m = 0; m < MasterRays; m++)
            {
                if (ActivationRank(m) >= count)
                    continue;
                int offset = SimMath.RoundToInt(-spread + 2f * spread * m / (MasterRays - 1));
                // 가운데·양 끝을 뺀 자리는 모양 번호로 ±7.5° 흔들린다(자리 간격이 15° 이상이라 순서는 바뀌지 않는다).
                // 끝·가운데와 길 너비를 정하는 자리(1·5)는 흔들지 않는다(3단 길 열기가 모양 번호에 따라 몸보다 좁아지지 않게).
                if (m == 2 || m == 4)
                {
                    int jitter = ((impact.Seed >> ((m * 2) & 7)) & 3) - 1;
                    if (jitter > 1) jitter = 0;
                    offset += jitter;
                }
                dirs[n] = Direction(impact.Dir + offset);
                float ratio = 1f - 0.32f * SimMath.Abs(offset) / (spread + 1f) + (((impact.Seed * (m + 3) * 37) >> 4) & 3) * 0.05f;
                lengths[n] = back + reach * ratio;
                n++;
            }
            return n;
        }

        const int MasterRays = 7;

        /// <summary>일곱 갈래 자리(반시계 0..6)가 켜지는 순서: 가운데, 양 끝, 가운데 옆 둘, 끝 옆 둘.</summary>
        static int ActivationRank(int m)
        {
            switch (m)
            {
                case 3: return 0;
                case 0: return 1;
                case 6: return 2;
                case 2: return 3;
                case 4: return 4;
                case 1: return 5;
                default: return 6;
            }
        }

        // 다각형 계산 ------------------------------------------------------------------------

        static int SourcePoints(in ArenaBox b, Vec2[] dst)
        {
            if (b.IsPolygon)
            {
                for (int i = 0; i < b.Polygon.Count; i++) dst[i] = b.Polygon.Point(i);
                return b.Polygon.Count;
            }
            dst[0] = new Vec2(b.MinX, b.MinY);
            dst[1] = new Vec2(b.MaxX, b.MinY);
            dst[2] = new Vec2(b.MaxX, b.MaxY);
            dst[3] = new Vec2(b.MinX, b.MaxY);
            return 4;
        }

        /// <summary>조각의 지금 모양(반시계 꼭짓점)을 dst에 쓴다.</summary>
        static int PiecePoints(ArenaDef arena, in TerrainPiece p, Vec2[] dst, Scratch sc)
        {
            if (p.VertexCount == 0)
                return SourcePoints(arena.PieceSource(p.Source), dst);
            for (int k = 0; k < p.VertexCount; k++) dst[k] = p.Vertex(k);
            return p.VertexCount;
        }

        /// <summary>자른 선 A→B의 왼쪽만 남긴다(반시계 순서 유지, 정리까지).</summary>
        static int ClipCut(Vec2[] src, int n, in TerrainCut cut, Vec2[] dst)
        {
            var a = cut.A;
            var d = cut.B - a;
            var normal = new Vec2(d.Y, -d.X);
            return Cleanup(dst, Clip(src, n, normal, Vec2.Dot(normal, a), dst));
        }

        /// <summary>n·x ≤ c 쪽만 남긴다(반시계 순서 유지).</summary>
        static int Clip(Vec2[] src, int n, Vec2 normal, float c, Vec2[] dst)
        {
            int m = 0;
            for (int i = 0; i < n && m < Buffer - 1; i++)
            {
                var a = src[i];
                var b = src[(i + 1) % n];
                float da = Vec2.Dot(normal, a) - c, db = Vec2.Dot(normal, b) - c;
                if (da <= 0f)
                    dst[m++] = a;
                if ((da < 0f && db > 0f) || (da > 0f && db < 0f))
                    dst[m++] = a + (b - a) * (da / (da - db));
            }
            return m;
        }

        /// <summary>겹친 꼭짓점·일직선 꼭짓점을 빼 엄격한 볼록 다각형으로 만든다. 남는 게 셋 미만이면 0.</summary>
        static int Cleanup(Vec2[] p, int n)
        {
            bool changed = true;
            while (changed && n >= 3)
            {
                changed = false;
                for (int i = 0; i < n; i++)
                {
                    var a = p[(i + n - 1) % n];
                    var b = p[i];
                    var c = p[(i + 1) % n];
                    bool duplicate = (b - a).LengthSquared < 1e-6f;
                    bool straight = ConvexPolygon.Cross(b - a, c - b) <= 1e-5f;
                    if (duplicate || straight)
                    {
                        for (int k = i; k < n - 1; k++) p[k] = p[k + 1];
                        n--;
                        changed = true;
                        break;
                    }
                }
            }
            return n >= 3 ? n : 0;
        }

        static void Copy(Vec2[] src, int n, Vec2[] dst)
        {
            for (int i = 0; i < n; i++) dst[i] = src[i];
        }

        static float Area(Vec2[] p, int n)
        {
            float a = 0f;
            for (int i = 0; i < n; i++)
                a += ConvexPolygon.Cross(p[i], p[(i + 1) % n]);
            return a * 0.5f;
        }

        static Vec2 Centroid(Vec2[] p, int n)
        {
            float area = 0f;
            var sum = Vec2.Zero;
            for (int i = 0; i < n; i++)
            {
                float cross = ConvexPolygon.Cross(p[i], p[(i + 1) % n]);
                area += cross;
                sum += (p[i] + p[(i + 1) % n]) * cross;
            }
            if (SimMath.Abs(area) < 1e-6f)
            {
                var avg = Vec2.Zero;
                for (int i = 0; i < n; i++) avg += p[i];
                return avg * (1f / n);
            }
            return sum * (1f / (3f * area));
        }

        static Vec2 ClosestOnBoundary(Vec2[] p, int n, Vec2 q)
        {
            var nearest = p[0];
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var a = p[i];
                var edge = p[(i + 1) % n] - a;
                float t = SimMath.Clamp(Vec2.Dot(q - a, edge) / SimMath.Max(edge.LengthSquared, 1e-8f), 0f, 1f);
                var c = a + edge * t;
                float dsq = (q - c).LengthSquared;
                if (dsq < best) { best = dsq; nearest = c; }
            }
            return nearest;
        }

        static float MaxDistanceSq(Vec2[] p, int n, Vec2 from)
        {
            float best = 0f;
            for (int i = 0; i < n; i++) best = SimMath.Max(best, (p[i] - from).LengthSquared);
            return best;
        }

        // 입력: 파편 집기·던지기 ---------------------------------------------------------------

        /// <summary>
        /// BeginTick 전. 든 조각은 조준을 따라가고 새 잡기 눌림에 던질 방향을 고정한다. 그 밖의 잡기 눌림은 가까운 조각을 집는다.
        /// 쓴 눌림은 이 틱의 전투 입력에서만 지운다(PrevButtons는 원래 입력이라 계속 누르고 있어도 다음 틱에 새 눌림이 아니다).
        /// </summary>
        public static void ProcessInputs(ref SimState s, ref InputFrame p0, ref InputFrame p1, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!Active(s, arena) || arena.FragmentBodyCount == 0)
                return;
            ref readonly var d = ref config.Combat.Destruct;
            int held0 = HeldBy(s.Terrain, 0), held1 = HeldBy(s.Terrain, 1);
            if (held0 >= 0) ThrowOrKeepAll(ref s, 0, ref p0, held0, config, arena, events);
            if (held1 >= 0) ThrowOrKeepAll(ref s, 1, ref p1, held1, config, arena, events);

            // 같은 기준 잡기(Grip.SharedReach)는 누르는 순간 줍지 않는다: 잡기 판정 구간에 상대와 같은 기준으로 고른다(FindReach).
            // 헛잡기 후 손을 거두는 동안(GrabLockTicks)도 줍지 않는다.
            bool pressPickup = !config.Combat.Grip.SharedReach;
            int c0 = pressPickup && held0 < 0 && s.Fighter0.GrabLockTicks == 0 && RequestsGrab(s.Fighter0, p0) ? Nearest(s, arena, s.Fighter0.Position, d) : -1;
            int c1 = pressPickup && held1 < 0 && s.Fighter1.GrabLockTicks == 0 && RequestsGrab(s.Fighter1, p1) ? Nearest(s, arena, s.Fighter1.Position, d) : -1;
            if (c0 < 0 && c1 < 0)
                return;
            if (c0 >= 0 && c0 == c1)
            {
                // 같은 조각을 같은 틱에 집으면 주인은 한 명: 가까운 쪽, 같으면 틱 홀짝(두 PC가 같은 결과).
                var at = PropState.At(s.Props, arena.FragmentBody(c0)).Position;
                float d0 = (s.Fighter0.Position - at).LengthSquared, d1 = (s.Fighter1.Position - at).LengthSquared;
                bool first = d0 < d1 || (d0 == d1 && (s.Tick & 1) == 0);
                if (first) c1 = -1; else c0 = -1;
            }
            if (c0 >= 0)
            {
                PickUp(ref s, ref s.Fighter0, 0, c0, FighterCombat.AimOrMove(s.Fighter0, p0), config, arena, events);
                Consume(ref s.Fighter0, ref p0);
            }
            if (c1 >= 0)
            {
                PickUp(ref s, ref s.Fighter1, 1, c1, FighterCombat.AimOrMove(s.Fighter1, p1), config, arena, events);
                Consume(ref s.Fighter1, ref p1);
            }
        }

        /// <summary>
        /// 같은 기준 잡기(2026-12-06, Grip.SharedReach): 잡기 판정 구간인 선수마다 먼저 잡힐 파편 후보를 찾는다(FighterCombat.ClassifyReach, 상대와 같은 기준).
        /// 이동·밀어내기가 끝난 뒤, 상호작용 판정 직전에 부른다. 이미 파편을 든 선수와 히트스탑 중인 선수는 찾지 않는다.
        /// </summary>
        public static void FindReach(in SimState s, bool frozen0, bool frozen1, SimConfig config, ArenaDef arena, ref FragmentReach reach)
        {
            if (!config.Combat.Grip.SharedReach || !Active(s, arena) || arena.FragmentBodyCount == 0)
                return;
            // 누를 때 잡기(Grip.PressGrab, 2026-12-09)의 판정 틱도 떼서 잡기와 같은 파편 고르기를 한다.
            if (!frozen0 && FighterCombat.IsGrabJudging(s.Fighter0, config) && HeldBy(s.Terrain, 0) < 0)
                reach.Fragment0 = BestReach(s, s.Fighter0, config, arena);
            if (!frozen1 && FighterCombat.IsGrabJudging(s.Fighter1, config) && HeldBy(s.Terrain, 1) < 0)
                reach.Fragment1 = BestReach(s, s.Fighter1, config, arena);
            // 싹쓸이 잡기(2026-12-08 카드 4단계): 잡기 판정 첫 틱이면 반경 안의 줍기 조건 조각(놓임, 거의 멈춤)을 모두 후보로 둔다.
            // 싹쓸이 판정 구간(Grip.SweepWindow, 2026-12-09)이면 판정 구간 내내 지금 몸 위치·줄어드는 반경으로 본다(GrabSweepNow).
            if (!frozen0)
                reach.Sweep0 = SweepMask(s, s.Fighter0, FighterCombat.GrabSweepNow(s.Fighter0, config), config, arena);
            if (!frozen1)
                reach.Sweep1 = SweepMask(s, s.Fighter1, FighterCombat.GrabSweepNow(s.Fighter1, config), config, arena);
        }

        /// <summary>
        /// 돌진 잡기 안 A(Grip.LungeGrabFirst, 2026-12-09 0.3.0 QA 반영): 이동이 끝난 뒤 상호작용 판정 전에, 포획 돌진이 이번 틱 지나간 길
        /// (이동 전 → 이동 후 몸 중심, 몸 반 크기 + PowerCards.LungeGrabReach)에서 처음 닿는 놓인·날아가는 조각(경로 위 위치가 가장 앞, 같으면 앞 자리)과,
        /// 첫 접촉 틱에 펼칠 싹쓸이 반경(가득) 안의 줍기 조건 조각을 찾는다. 방금 생긴 조각(맞기 쉼 중)은 들지 않는다(규칙 7). 판정은 FighterCombat이 한다.
        /// </summary>
        public static void FindLungeContacts(in SimState s, in FighterState before0, in FighterState before1, bool frozen0, bool frozen1,
            SimConfig config, ArenaDef arena, ref FragmentReach reach)
        {
            if (!config.Combat.Grip.LungeGrabFirst || !Active(s, arena) || arena.FragmentBodyCount == 0)
                return;
            reach.LungeFrom0 = before0.Position;
            reach.LungeFrom1 = before1.Position;
            if (!frozen0)
                FirstLungeShard(s, before0, s.Fighter0, 0, config, arena, out reach.LungeSlot0, out reach.LungeAt0, out reach.LungeSweep0);
            if (!frozen1)
                FirstLungeShard(s, before1, s.Fighter1, 1, config, arena, out reach.LungeSlot1, out reach.LungeAt1, out reach.LungeSweep1);
        }

        static void FirstLungeShard(in SimState s, in FighterState before, in FighterState now, int index, SimConfig config, ArenaDef arena,
            out int slot, out float at, out int sweepMask)
        {
            slot = -1;
            at = float.MaxValue;
            sweepMask = 0;
            if (!(FighterCombat.CaptureLunge(before, config) || FighterCombat.CaptureLunge(now, config)) || !CanHold(now, config))
                return;
            float reach = config.HalfBody + config.Combat.PowerCards.LungeGrabReach;
            var from = before.Position;
            var path = now.Position - from;
            float pathSq = path.LengthSquared;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var frag = s.Terrain.GetFragment(i);
                if (frag.Mode != FragmentMode.Loose && frag.Mode != FragmentMode.Flying)
                    continue;
                ref readonly var body = ref PropState.At(s.Props, arena.FragmentBody(i));
                if (body.GetHitCooldown(index) > 0)
                    continue;
                float t = pathSq > 0f ? SimMath.Clamp(Vec2.Dot(body.Position - from, path) / pathSq, 0f, 1f) : 0f;
                float limit = reach + FragmentRadius(frag);
                if ((body.Position - (from + path * t)).LengthSquared > limit * limit || t >= at)
                    continue;
                slot = i;
                at = t;
            }
            if (slot >= 0)
                sweepMask = SweepMask(s, now, Augments.SweepRadius(now.Augments, config), config, arena);
        }

        /// <summary>몸 가장자리에서 sweep 안에 있는 줍기 조건 조각(놓임, 거의 멈춤)의 자리 비트. sweep이 0이면 0.</summary>
        static int SweepMask(in SimState s, in FighterState f, float sweep, SimConfig config, ArenaDef arena)
        {
            if (sweep <= 0f)
                return 0;
            ref readonly var d = ref config.Combat.Destruct;
            int mask = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var frag = s.Terrain.GetFragment(i);
                if (frag.Mode != FragmentMode.Loose)
                    continue;
                ref readonly var body = ref PropState.At(s.Props, arena.FragmentBody(i));
                if (SimMath.Length(body.Velocity) >= d.SettleSpeed * 1.5f)
                    continue;
                if (FighterCombat.InSweep(f.Position, body.Position, FragmentRadius(frag), sweep, config, arena))
                    mask |= 1 << i;
            }
            return mask;
        }

        /// <summary>
        /// 상호작용 판정이 고른 파편을 줍는다(같은 기준 잡기). 손에 드는 방법은 누르는 순간 줍던 때와 같다.
        /// 싹쓸이 잡기로 잡은 조각(Swept)은 자리 순서로 모두 든다. 둘이 싹쓸이로 같은 조각을 잡으면 가까운 쪽(같으면 틱 홀짝).
        /// </summary>
        public static void PickUpReached(ref SimState s, in FragmentReach reach, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!Active(s, arena))
                return;
            if (reach.Picked0 >= 0)
                PickUp(ref s, ref s.Fighter0, 0, reach.Picked0, reach.Aim0, config, arena, events);
            if (reach.Picked1 >= 0)
                PickUp(ref s, ref s.Fighter1, 1, reach.Picked1, reach.Aim1, config, arena, events);
            int swept0 = reach.Swept0, swept1 = reach.Swept1;
            if ((swept0 | swept1) == 0)
            {
                PickUpLungeContacts(ref s, reach, config, arena, events);
                return;
            }
            int both = swept0 & swept1;
            for (int i = 0; both != 0 && i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                if ((both & (1 << i)) == 0)
                    continue;
                var center = PropState.At(s.Props, arena.FragmentBody(i)).Position;
                if (FighterCombat.FirstIsCloser(s.Fighter0.Position, s.Fighter1.Position, center, s.Tick)) swept1 &= ~(1 << i);
                else swept0 &= ~(1 << i);
            }
            PickUpMask(ref s, ref s.Fighter0, 0, swept0, reach.Aim0, config, arena, events);
            PickUpMask(ref s, ref s.Fighter1, 1, swept1, reach.Aim1, config, arena, events);
            PickUpLungeContacts(ref s, reach, config, arena, events);
        }

        /// <summary>
        /// 돌진 잡기 안 A(2026-12-09): 상호작용 판정이 잡게 한 조각(LungeTaken)을 든다. 상호작용 판정이 처리하지 않은 포획 돌진(두 선수 판정이 없는 틱,
        /// 또는 이번 틱 이동으로 돌진이 끝남)이 조각에 처음 닿았으면 여기서 그 조각(과 싹쓸이 반경 안 조각)을 잡고 돌진을 끝낸다. 둘이 같은 조각이면 가까운 쪽.
        /// </summary>
        static void PickUpLungeContacts(ref SimState s, in FragmentReach reach, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!config.Combat.Grip.LungeGrabFirst || arena.FragmentBodyCount == 0)
                return;
            int take0 = reach.LungeDone0 ? reach.LungeTaken0 : LateLungeTake(ref s.Fighter0, 0, reach.LungeSlot0, reach.LungeSweep0, config, s.Tick, events);
            int take1 = reach.LungeDone1 ? reach.LungeTaken1 : LateLungeTake(ref s.Fighter1, 1, reach.LungeSlot1, reach.LungeSweep1, config, s.Tick, events);
            if ((take0 | take1) == 0)
                return;
            int both = take0 & take1;
            for (int i = 0; both != 0 && i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                if ((both & (1 << i)) == 0)
                    continue;
                var center = PropState.At(s.Props, arena.FragmentBody(i)).Position;
                if (FighterCombat.FirstIsCloser(s.Fighter0.Position, s.Fighter1.Position, center, s.Tick)) take1 &= ~(1 << i);
                else take0 &= ~(1 << i);
            }
            CaptureMaskPickUp(ref s, ref s.Fighter0, 0, FreeShards(s, take0, arena), config, arena, events);
            CaptureMaskPickUp(ref s, ref s.Fighter1, 1, FreeShards(s, take1, arena), config, arena, events);
        }

        /// <summary>상호작용 판정 밖에서 처리하는 안 A의 조각 첫 접촉: 조각(과 싹쓸이 반경 안 조각)을 잡을 비트. 아직 포획 돌진 중이면 그 자리에서 끝낸다.</summary>
        static int LateLungeTake(ref FighterState f, int index, int slot, int sweepMask, SimConfig config, int tick, SimEventBuffer events)
        {
            // 이번 틱 받아내기·피격 등으로 들 수 없는 상태가 됐으면 잡지 않는다.
            if (slot < 0 || !CanHold(f, config))
                return 0;
            float sweep = Augments.SweepRadius(f.Augments, config);
            if (sweep > 0f)
                events?.Add(new SimEvent(tick, SimEventType.SweepGrab, index, f.Position, Vec2.Zero, config.HalfBody + sweep));
            if (FighterCombat.CaptureLunge(f, config))
            {
                f.Velocity = Vec2.Zero;
                f.ThrowPending = false;
                f.RestartAction(ActionState.Airborne);
            }
            return (1 << slot) | (sweep > 0f ? sweepMask : 0);
        }

        /// <summary>아직 아무도 들지 않은(놓임·날아감) 조각만 남긴다(같은 틱 다른 판정이 먼저 든 조각 제외).</summary>
        static int FreeShards(in SimState s, int mask, ArenaDef arena)
        {
            for (int i = 0; mask != 0 && i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var mode = s.Terrain.GetFragment(i).Mode;
                if ((mask & (1 << i)) != 0 && mode != FragmentMode.Loose && mode != FragmentMode.Flying)
                    mask &= ~(1 << i);
            }
            return mask;
        }

        static void PickUpMask(ref SimState s, ref FighterState f, int index, int mask, Vec2 aim, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            for (int i = 0; mask != 0 && i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                if ((mask & (1 << i)) != 0 && s.Terrain.GetFragment(i).Mode == FragmentMode.Loose)
                    PickUp(ref s, ref f, index, i, aim, config, arena, events);
            }
        }

        /// <summary>줍기 조건(Nearest와 같음: 놓인 조각, 거의 멈춤) 안에서 먼저 잡히는 조각. 같으면 앞 자리.</summary>
        static ReachCandidate BestReach(in SimState s, in FighterState f, SimConfig config, ArenaDef arena)
        {
            ref readonly var d = ref config.Combat.Destruct;
            var best = ReachCandidate.None;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var frag = s.Terrain.GetFragment(i);
                if (frag.Mode != FragmentMode.Loose)
                    continue;
                ref readonly var body = ref PropState.At(s.Props, arena.FragmentBody(i));
                if (SimMath.Length(body.Velocity) >= d.SettleSpeed * 1.5f)
                    continue;
                var reachClass = FighterCombat.ClassifyReach(f, body.Position, FragmentRadius(frag), config, out float distance);
                var candidate = new ReachCandidate { Class = reachClass, Distance = distance, Slot = i, Center = body.Position };
                if (ReachCandidate.Beats(candidate, best))
                    best = candidate;
            }
            return best;
        }

        /// <summary>손에 든 파편의 실제 위치. 예전 기록은 몸 앞의 고정 위치를 사용한다.</summary>
        public static Vec2 HandPosition(in FighterState holder, in TerrainFragment frag, SimConfig config)
        {
            if (frag.CarryAim != 0) return frag.CarryPosition;
            float half = 0f;
            for (int i = 0; i < frag.VertexCount; i++) half = SimMath.Max(half, SimMath.Abs(frag.Vertex(i).X));
            return holder.Position + new Vec2(holder.Facing * (config.HalfBody + half * 0.9f), 0.28f);
        }

        /// <summary>
        /// 든 조각 처리. 다중 들기(2026-12-08 카드 4단계, Augments.HoldsMany)면 든 것을 모두 한 번에 다룬다: 조준을 가운데로 번갈아 벌려 들고
        /// (PowerCards.HoldSpreadSteps칸씩, 상대를 들고 있으면 상대가 가운데), 새 잡기 눌림 한 번에 모두 던진다(PowerCards.HoldThrowFanSteps칸 안의 부채꼴).
        /// 들고 있던 상대도 같은 눌림으로 던져지고(들기 상태의 던지기 그대로), 함께 던진 조각은 그 상대를 맞히지 않는다(FighterState.BundleThrown).
        /// 다중 들기가 아니면 첫 조각만 예전 그대로 다룬다.
        /// </summary>
        static void ThrowOrKeepAll(ref SimState s, int index, ref InputFrame input, int first, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            ref var f = ref index == 0 ? ref s.Fighter0 : ref s.Fighter1;
            if (!Augments.HoldsMany(f.Augments, config))
            {
                ThrowOrKeep(ref s, ref f, ref input, first, config, arena, events);
                return;
            }
            ref var other = ref index == 0 ? ref s.Fighter1 : ref s.Fighter0;
            ref readonly var p = ref config.Combat.PowerCards;
            bool holding = f.Action == ActionState.Holding && other.Action == ActionState.Held;
            // 들기 상태의 던지기 눌림은 BeginTick(들기)과 같은 조건이다. 그 눌림은 지우지 않고 BeginTick이 상대를 던지는 데 쓴다.
            bool press = holding
                ? f.HitstopTicks == 0 && !f.ThrowPending && ((InputFrame.Pressed(input.Buttons, f.PrevButtons) | f.PendingPresses) & InputButtons.Grab) != 0
                : RequestsGrab(f, input);
            int aim = input.HasAim ? AimDirections.Index(input.Aim) : FighterCombat.ClosestCarryAim(FighterCombat.AimOrMove(f, input));
            int rank = holding ? 1 : 0;
            bool thrown = false;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var frag = s.Terrain.GetFragment(i);
                if (frag.Mode != FragmentMode.Held || frag.Holder != index || frag.CarryAim == 0 || !CanHold(f, config))
                    continue;
                frag.TargetAim = AimDirections.Encode(aim + Spread(rank, p.HoldSpreadSteps, AimDirections.Count / 2));
                if (press)
                {
                    frag.TargetAim = AimDirections.Encode(aim + Spread(rank, 1, p.HoldThrowFanSteps));
                    frag.Mode = FragmentMode.Windup;
                    frag.Ticks = 0;
                    thrown = true;
                }
                rank++;
                s.Terrain.SetFragment(i, frag);
            }
            // 투척 점멸(카드 5단계): 이 던지기로 손을 떠나는 것을 한 묶음으로 기록한다(들고 있던 상대는 Throw가 더한다).
            if (thrown)
                BeginBlinkBundle(ref s, index, arena, config);
            if (holding)
            {
                if (thrown)
                    other.BundleThrown = 1;
                return;
            }
            if (thrown)
                Consume(ref f, ref input);
            StripGrab(ref f, ref input);
        }

        /// <summary>순번 rank(0, 1, 2, …)가 조준에서 벌어지는 칸 수: 0, +step, −step, +2step, −2step, … (절댓값은 max까지).</summary>
        internal static int Spread(int rank, int step, int max)
        {
            int k = (rank + 1) / 2;
            return ((rank & 1) == 1 ? 1 : -1) * SimMath.Min(k * step, max);
        }

        static void ThrowOrKeep(ref SimState s, ref FighterState f, ref InputFrame input, int slot, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            ref readonly var d = ref config.Combat.Destruct;
            var frag = s.Terrain.GetFragment(slot);
            if (frag.CarryAim != 0)
            {
                if (frag.Mode == FragmentMode.Held && CanHold(f))
                {
                    frag.TargetAim = input.HasAim ? input.Aim : AimDirections.Encode(FighterCombat.ClosestCarryAim(FighterCombat.AimOrMove(f, input)));
                    bool pressed = RequestsGrab(f, input);
                    if (pressed)
                    {
                        frag.Mode = FragmentMode.Windup;
                        frag.Ticks = 0;
                        Consume(ref f, ref input);
                    }
                    s.Terrain.SetFragment(slot, frag);
                    if (pressed)
                        BeginBlinkBundle(ref s, frag.Holder, arena, config);
                }
                StripGrab(ref f, ref input);
                return;
            }
            if (frag.Mode == FragmentMode.Windup)
            {
                // 당기는 동안 잡기 눌림은 쓰지 않는다. 다 당기면(맞거나 박치기하면 StepFragments가 떨어뜨림) 그 틱의 조준 방향으로 던진다.
                StripGrab(ref f, ref input);
                if (frag.Ticks >= d.ShotWindupTicks && CanHold(f))
                    LaunchFromFront(ref s, ref f, input, slot, frag, config, arena, events);
                return;
            }
            if (!RequestsGrab(f, input))
            {
                // 드는 동안 잡기 눌림은 던지기 전용이다(히트스탑 중 눌림은 Freeze가 저장하고 재개 틱에 다시 본다).
                StripGrab(ref f, ref input);
                return;
            }
            frag.Mode = FragmentMode.Windup;
            frag.Ticks = 0;
            s.Terrain.SetFragment(slot, frag);
            Consume(ref f, ref input);
            BeginBlinkBundle(ref s, frag.Holder, arena, config);
            if (d.ShotWindupTicks <= 0)
                LaunchFromFront(ref s, ref f, input, slot, frag, config, arena, events);
        }

        static void StripGrab(ref FighterState f, ref InputFrame input)
        {
            if (f.HitstopTicks != 0)
                return;
            input.Buttons &= ~InputButtons.Grab;
            f.PendingPresses &= ~InputButtons.Grab;
        }

        static void LaunchFromFront(ref SimState s, ref FighterState f, in InputFrame input, int slot, TerrainFragment frag, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            var at = HandPosition(f, frag, config);
            if (TerrainCollision.OverlapsSolid(at, 0.1f, arena))
                at = f.Position + new Vec2(0f, 0.28f);
            var aim = FighterCombat.AimOrMove(f, input);
            Launch(ref s, slot, ref frag, at, aim, config, arena, events);
            if (aim.X > SimMath.Epsilon) f.Facing = 1;
            else if (aim.X < -SimMath.Epsilon) f.Facing = -1;
            s.Terrain.SetFragment(slot, frag);
        }

        // 손을 떠난 뒤에는 구조물 물리가 잠든 몸의 속도를 지우므로, 발사 방향을 Rotation에 보존한다.
        static void Launch(ref SimState s, int slot, ref TerrainFragment frag, Vec2 at, Vec2 aim, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            int index = frag.Holder;
            frag.Mode = FragmentMode.Shot;
            frag.Ticks = 0;
            frag.CarryAim = frag.TargetAim = 0;
            frag.CarryPosition = default;
            ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(slot));
            Wake(ref body, at, aim, aim * ShotSpeed(s, frag, config), 0f, index);
            KeepShotOutOfPhysics(ref body, config);
            events.Add(new SimEvent(s.Tick, SimEventType.FragmentThrow, index, at, body.Velocity, slot));
        }

        static float ShotSpeed(SimConfig config) => config.Combat.Destruct.CursorCarry ? config.Combat.Grab.ThrowSpeed : config.Combat.Destruct.ShotSpeed;

        /// <summary>던진 조각의 속도: 기본 속도 × 팽창 파편 배율(던진 사람이 카드를 가졌을 때, 2026-12-08).</summary>
        static float ShotSpeed(in SimState s, in TerrainFragment f, SimConfig config)
        {
            float speed = ShotSpeed(config);
            if (f.Holder == 0 || f.Holder == 1)
                speed *= Augments.ShotSpeedScale(s.GetFighter(f.Holder).Augments, config);
            return speed;
        }

        /// <summary>
        /// 던진 조각의 판정·표시 크기 배율(팽창 파편, 2026-12-08): 던진 사람의 카드와 날아간 틱의 단계로 정한다. 던진 조각이 아니거나 카드가 없으면 1.
        /// 표시(TerrainBreakView)도 이 값을 읽는다.
        /// </summary>
        public static float ShotScale(in SimState s, int slot, SimConfig config) => ShotScale(s, s.Terrain.GetFragment(slot), config);

        static float ShotScale(in SimState s, in TerrainFragment f, SimConfig config)
        {
            if (f.Mode != FragmentMode.Shot || (f.Holder != 0 && f.Holder != 1))
                return 1f;
            return Augments.ShotScale(s.GetFighter(f.Holder).Augments, f.Ticks, config);
        }

        /// <summary>팽창 파편 단계만큼 더하는 체력 피해(2026-12-08 피드백). 던진 조각이 아니거나 카드가 없으면 0.</summary>
        static int ShotDamageBonus(in SimState s, in TerrainFragment f, SimConfig config)
        {
            if (f.Mode != FragmentMode.Shot || (f.Holder != 0 && f.Holder != 1))
                return 0;
            return Augments.ShotDamageBonus(s.GetFighter(f.Holder).Augments, f.Ticks, config);
        }

        /// <summary>던진 조각 몸을 구조물 물리 밖에 둔다: 잠든 몸(물리가 움직이지 않음), 선수 접촉도 건너뜀(맞기 쉼).</summary>
        static void KeepShotOutOfPhysics(ref PropBody body, SimConfig config)
        {
            body.SleepTicks = config.Combat.Props.SleepTicks;
            body.HitCooldown0 = 2;
            body.HitCooldown1 = 2;
        }

        /// <param name="aim">손에 들 방향(누르는 순간 줍기는 그 틱의 조준, 같은 기준 잡기는 잡기 방향).</param>
        static void PickUp(ref SimState s, ref FighterState f, int index, int slot, Vec2 aim, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            var frag = s.Terrain.GetFragment(slot);
            var at = PropState.At(s.Props, arena.FragmentBody(slot)).Position;
            frag.Mode = FragmentMode.Held;
            frag.Holder = (sbyte)index;
            frag.Ticks = 0;
            if (config.Combat.Destruct.CursorCarry)
            {
                frag.CarryPosition = at;
                int bearing = FighterCombat.SeatCarry(f, ref frag.CarryPosition, aim, ShotRadius(frag), config, arena);
                frag.CarryAim = frag.TargetAim = AimDirections.Encode(bearing);
            }
            s.Terrain.SetFragment(slot, frag);
            Park(ref s, slot, config, arena);
            events.Add(new SimEvent(s.Tick, SimEventType.FragmentPickup, index, at, Vec2.Zero, slot));
        }

        static void Consume(ref FighterState f, ref InputFrame input)
        {
            input.Buttons &= ~InputButtons.Grab;
            f.PendingPresses &= ~InputButtons.Grab;
            f.AttackBuffer = 0;
        }

        /// <summary>집기·던지기를 받을 수 있는 틱의 새 잡기 눌림(이동 상태·차징 중, 히트스탑 아님).</summary>
        static bool RequestsGrab(in FighterState f, in InputFrame input) =>
            f.HitstopTicks == 0 && (f.InMovementState || f.Action == ActionState.Charge)
            && ((InputFrame.Pressed(input.Buttons, f.PrevButtons) | f.PendingPresses) & InputButtons.Grab) != 0;

        static int HeldBy(in TerrainState t, int fighter)
        {
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                var f = t.GetFragment(i);
                if (FragmentMode.InHand(f.Mode) && f.Holder == fighter)
                    return i;
            }
            return -1;
        }

        static int Nearest(in SimState s, ArenaDef arena, Vec2 from, in DestructParams d)
        {
            int best = -1;
            float bestSq = float.MaxValue;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var f = s.Terrain.GetFragment(i);
                if (f.Mode != FragmentMode.Loose)
                    continue;
                ref readonly var body = ref PropState.At(s.Props, arena.FragmentBody(i));
                if (SimMath.Length(body.Velocity) >= d.SettleSpeed * 1.5f)
                    continue;
                float reach = d.PickupRadius + FragmentRadius(f);
                float dsq = (body.Position - from).LengthSquared;
                if (dsq <= reach * reach && dsq < bestSq)
                {
                    bestSq = dsq;
                    best = i;
                }
            }
            return best;
        }

        static float FragmentRadius(in TerrainFragment f)
        {
            float r = 0f;
            for (int i = 0; i < f.VertexCount; i++) r = SimMath.Max(r, f.Vertex(i).LengthSquared);
            return SimMath.Sqrt(r);
        }

        public static float FragmentArea(in TerrainFragment f)
        {
            float a = 0f;
            for (int i = 0; i < f.VertexCount; i++)
                a += ConvexPolygon.Cross(f.Vertex(i), f.Vertex((i + 1) % f.VertexCount));
            return a * 0.5f;
        }

        // 몸 다루기 --------------------------------------------------------------------------------

        static void Park(ref SimState s, int slot, SimConfig config, ArenaDef arena)
        {
            ref var b = ref PropState.Get(ref s.Props, arena.FragmentBody(slot));
            b = new PropBody
            {
                Position = arena.FragmentPark(slot),
                Rotation = new Vec2(1f, 0f),
                LastToucher = -1,
                SleepTicks = config.Combat.Props.SleepTicks,
            };
        }

        static void Wake(ref PropBody b, Vec2 position, Vec2 rotation, Vec2 velocity, float spin, int toucher)
        {
            b = new PropBody
            {
                Position = position,
                Rotation = rotation,
                Velocity = velocity,
                AngularVelocity = SimMath.Clamp(spin, -16f, 16f),
                LastToucher = toucher,
            };
        }

        // 충격(이동 전): 던져지거나 날아가는 몸과 박치기 -----------------------------------------------

        /// <summary>
        /// 선수 이동 전. 날아가는 몸(던져짐·경직)과 박치기가 이번 틱 이동으로 조각에 닿으면 먼저 판정한다.
        /// 벽이 뚫리면 몸은 그 틈으로 지나가고, 안 뚫리면 이어지는 이동에서 평소처럼 벽에 부딪힌다(같은 투척이면 늘 같은 결과).
        /// </summary>
        public static void BeforeFighters(ref SimState s, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!Active(s, arena))
                return;
            s.Terrain.Cooldown0 = NextCooldown(s.Terrain.Cooldown0, s.Fighter0, config);
            s.Terrain.Cooldown1 = NextCooldown(s.Terrain.Cooldown1, s.Fighter1, config);
            Sweep(ref s, ref s.Fighter0, 0, config, arena, events);
            Sweep(ref s, ref s.Fighter1, 1, config, arena, events);
        }

        /// <summary>떼어 내는 역할(3단 박치기·던져진 몸)이면서 충분히 센가. 잔해·점수 숫자 부수기에 쓴다.</summary>
        static bool Destroys(in FighterState before, SimConfig config)
        {
            int kind = ThrownFlight(before, config) ? KindThrown : before.Action == ActionState.Lunge ? KindLunge : KindKnock;
            float speed = SimMath.Length(before.Velocity);
            int role = RoleOf(kind, speed, before, config);
            return (role == RoleOpen || role == RoleThrow) && BaseReach(kind, speed, config) >= config.Combat.Destruct.ScoreBreakReach;
        }

        static byte NextCooldown(byte cooldown, in FighterState f, SimConfig config)
        {
            if (cooldown == LaunchSpent)
                return InLaunch(f, config) ? LaunchSpent : (byte)0;
            return cooldown > 0 ? (byte)(cooldown - 1) : (byte)0;
        }

        /// <summary>한 번의 비행(던져짐·맞아 날아감·박치기) 중인가. 끝나면(착지·회복) 파괴 기회가 돌아온다.</summary>
        static bool InLaunch(in FighterState f, SimConfig config) =>
            ThrownFlight(f, config) || f.Action == ActionState.Hitstun || f.Action == ActionState.Lunge;

        /// <summary>
        /// 던져진 비행인가. 2026-12-09 0.3.0 QA 반영(Grip.ThrowFlightArmed): 던져짐 상태가 끝나도(경직 18틱) 던진 힘이 살아 있으면(ThrowSlamArmed)
        /// 던져진 몸으로 본다. 그래야 조작이 돌아온 뒤의 벽꽝에서도 벽이 부서지고 파편·관통·점멸 첫 충돌이 난다. 박치기 중이면 박치기로 본다.
        /// 꺼진 설정은 예전처럼 던져짐 상태만.
        /// </summary>
        public static bool ThrownFlight(in FighterState f, SimConfig config) =>
            f.Action == ActionState.Thrown
            || (config.Combat.Grip.ThrowFlightArmed && f.Action != ActionState.Lunge && FighterCombat.ThrowSlamArmed(f, config));

        /// <summary>떼어 내는 역할로 지형을 바꿨으면 이 비행의 파괴 기회를 쓴다.</summary>
        static void SpendLaunch(ref SimState s, int index, int role)
        {
            if (role != RoleOpen && role != RoleThrow)
                return;
            if (index == 0) s.Terrain.Cooldown0 = LaunchSpent; else s.Terrain.Cooldown1 = LaunchSpent;
        }

        static bool Breaks(in FighterState f, SimConfig config) =>
            f.HitstopTicks == 0 && (ThrownFlight(f, config) || f.Action == ActionState.Hitstun || f.Action == ActionState.Lunge);

        static void Sweep(ref SimState s, ref FighterState f, int index, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!Breaks(f, config))
                return;
            // 잔해 부수기를 이동 전에도(2026-11-26): 패인 자리에 쌓인 조각이 몸을 먼저 막아 다음 충격이 지형에 닿지 못했다.
            var step = f.Velocity * SimConfig.Dt;
            SmashFragments(ref s, f, f.Position + step * 0.5f, index, config, arena, events);
            SmashFragments(ref s, f, f.Position + step, index, config, arena, events);
            if ((index == 0 ? s.Terrain.Cooldown0 : s.Terrain.Cooldown1) > 0)
                return;
            int kind = ThrownFlight(f, config) ? KindThrown : f.Action == ActionState.Lunge ? KindLunge : KindKnock;
            int role = RoleOf(kind, SimMath.Length(f.Velocity), f, config);
            var velocity = f.Velocity;
            // 관통 투척(2026-12-08 카드 3단계): 던진 사람이 카드를 가졌으면 정면 충격은 늘 뚫고(통로 폭 × 배율), 이 비행의 파괴 기회를 쓰지 않는다.
            // 뚫었으면 바로 다음 벽도 부술 수 있고, 패이기만 했으면 기존 재충격 대기(ImpactCooldownTicks)만 둔다.
            float pierce = kind == KindThrown ? ThrownPierce(s, f, index, config, arena) : 0f;
            if (!Impact(ref s, index, kind, role, f.Position, velocity, config, arena, events, out bool opened, out int piece, out var hitPoint, pierce))
                return;
            // 투척 점멸(카드 5단계): 점멸 대기 묶음의 던져진 몸이 지형에 닿음(뚫고 지나가도 첫 벽에서 한 번) → 첫 충돌 후보.
            if (kind == KindThrown && config.Match.PowerCards && BlinkTracksBody(s, index))
                NoteBlinkContact(s.Tick, 1 - index, hitPoint, velocity, BodyContactTime(f.Position, velocity, hitPoint, config.HalfBody), BlinkOrderBody, events);
            if (pierce > 0f)
            {
                if (opened)
                    SetCooldown(ref s, index, 0);
            }
            else
                SpendLaunch(ref s, index, role);
            if (!opened || f.Action == ActionState.Lunge)
                return;
            // 뚫고 지나감: 속도는 PassThroughKeep만. 던져진 몸은 벽꽝과 같은 충돌 피해를 받는다(뚫었다고 덜 아프지 않게,
            // 한 비행의 벽꽝 피해 상한을 함께 쓴다). 몸 폼이 꺼진 설정은 그대로.
            ref readonly var c = ref config.Combat;
            if (config.Rules.ThrowSlamOnly)
            {
                // 박힘 피해 규칙(2026-12-03): 던진 힘으로 뚫었으면 박힌 것과 같은 피해를 한 번(그 비행의 첫 박힘만).
                // 관통 투척으로 여러 벽을 뚫어도 박힘은 첫 벽 한 번이다(이후는 던진 힘이 지워져 있다).
                // 관통 + 유성화(2026-12-08 피드백 "마지막 벽에서 폭발"): 뚫고 나서도 다음 벽을 뚫을 힘(박힘 기준 속도)이 남으면 박힘·폭발을 미루고
                // 뚫은 벽 수만 센다(같은 지형 덩어리는 한 벽). 마지막 벽이나 더 뚫지 못한 면에서 박히고, 비행이 끝나는 곳에서 센 만큼 커진 폭발이 한 번 난다(ResolveBlasts).
                float hit = SimMath.Length(velocity);
                if (hit > 0f && pierce > 0f && DefersMeteor(s, f, index, config)
                    && hit * config.Combat.Destruct.PassThroughKeep >= config.Combat.Grab.ThrownSplatSpeed)
                    f.PierceWalls = CountPierce(f.PierceWalls, TerrainChunk(arena, piece));
                else if (hit > 0f)
                    FighterCombat.TryThrowSlam(ref f, velocity * (-1f / hit), hit, config, index, s.Tick, events);
            }
            else if (f.Action == ActionState.Thrown && c.Body.Enabled)
            {
                float hit = SimMath.Length(velocity);
                int damage = SimMath.Max(0, SimMath.Min(c.Body.SplatDamageMax - f.SplatDamageTaken, (int)(hit * c.Body.SplatDamagePerSpeed + 0.5f)));
                f.SplatDamageTaken += damage;
                f.Health = SimMath.Max(0, f.Health - damage);
            }
            f.Velocity = velocity * config.Combat.Destruct.PassThroughKeep;
        }

        /// <summary>
        /// 패인 충격의 반동(2026-11-26): 이번 틱 지형을 떼어 냈지만 뚫지 못하고 튕긴 몸은 반동이 DentBounceKeep만 남는다
        /// (부수는 데 힘을 썼다). 튕겨 나온 몸이 멀리 날아가 다른 곳에 또 부딪히지 않게 한다.
        /// </summary>
        static void SoftenDentBounce(ref SimState s, in FighterState before, int index, SimConfig config, SimEventBuffer events)
        {
            ref var f = ref index == 0 ? ref s.Fighter0 : ref s.Fighter1;
            if (Vec2.Dot(f.Velocity, before.Velocity) >= 0f)
                return;
            for (int e = 0; e < events.Count; e++)
            {
                ref readonly var ev = ref events[e];
                if (ev.Type == SimEventType.TerrainBreak && ev.Tick == s.Tick && ev.Fighter == index)
                {
                    f.Velocity = f.Velocity * config.Combat.Destruct.DentBounceKeep;
                    return;
                }
            }
        }

        /// <summary>
        /// from에서 velocity로 한 틱 움직이는 몸(반 크기 HalfBody)이 처음 닿는 조각에 충격을 준다. 닿지 않거나 약하면 false.
        /// opened: 맞은 점 바로 안쪽이 비었다(몸이 지나갈 틈이 열림).
        /// </summary>
        const int KindThrown = 0, KindKnock = 1, KindLunge = 2;
        /// <summary>행동 역할(2026-11-26): 충격 연출만 / 금만 / 길 열기(3단) / 던지기(큰 조각).</summary>
        const int RoleBump = 0, RoleCrack = 1, RoleOpen = 2, RoleThrow = 3;

        /// <summary>
        /// 행동 역할. 던져진 몸은 던지기, 맞아 날아가는 몸은 속도에 따라 충격 연출·금, 박치기는 출발 단계(1 연출, 2 금, 3 길 열기).
        /// 출발 단계가 없는 박치기(시험에서 직접 만든 상태 등)는 속도로 단계를 고른다.
        /// </summary>
        static int RoleOf(int kind, float speed, in FighterState f, SimConfig config)
        {
            if (kind == KindThrown)
                return RoleThrow;
            if (kind == KindKnock)
                return speed >= config.Combat.Destruct.KnockCrackSpeed ? RoleCrack : RoleBump;
            ref readonly var g = ref config.Combat.Grip;
            int stage = f.LungeStage;
            if (stage == 0)
                stage = speed >= g.Stage3Speed - 0.5f ? 3 : speed >= g.Stage2Speed - 0.5f ? 2 : 1;
            return stage >= 3 ? RoleOpen : stage == 2 ? RoleCrack : RoleBump;
        }

        /// <summary>행동별 정면 금 길이(각도 배율 전). 물리 속도 제곱 대신 행동마다 정한 값이라 던지기·박치기 손맛을 따로 맞춘다.</summary>
        static float BaseReach(int kind, float speed, SimConfig config)
        {
            ref readonly var d = ref config.Combat.Destruct;
            float reference = SimMath.Max(1f, config.Combat.Grab.ThrowSpeed);
            if (kind == KindThrown)
                return d.ThrowReach * SimMath.Min(1.2f, speed / reference);
            if (kind == KindKnock)
                return d.KnockReach * SimMath.Min(1.2f, speed / reference);
            ref readonly var g = ref config.Combat.Grip;
            if (!g.Enabled || g.Stage3Speed <= g.Stage1Speed)
                return d.LungeReach3 * SimMath.Min(1.2f, speed / SimMath.Max(1f, g.Enabled ? g.Stage3Speed : 41f));
            if (speed <= g.Stage1Speed)
                return d.LungeReach1 * speed / SimMath.Max(1f, g.Stage1Speed);
            if (speed <= g.Stage2Speed)
                return d.LungeReach1 + (d.LungeReach2 - d.LungeReach1) * (speed - g.Stage1Speed) / SimMath.Max(1e-3f, g.Stage2Speed - g.Stage1Speed);
            if (speed <= g.Stage3Speed)
                return d.LungeReach2 + (d.LungeReach3 - d.LungeReach2) * (speed - g.Stage2Speed) / SimMath.Max(1e-3f, g.Stage3Speed - g.Stage2Speed);
            return d.LungeReach3;
        }

        /// <param name="hitPoint">충격을 준 면의 점(true일 때만 뜻이 있다). 투척 점멸의 첫 충돌 후보에 쓴다.</param>
        static bool Impact(ref SimState s, int index, int kind, int role, Vec2 from, Vec2 velocity, SimConfig config, ArenaDef arena, SimEventBuffer events, out bool opened,
            out int pieceSlot, out Vec2 hitPoint, float pierceWidth = 0f)
        {
            opened = false;
            pieceSlot = -1;
            hitPoint = from;
            ref readonly var d = ref config.Combat.Destruct;
            float half = config.HalfBody;
            var delta = velocity * SimConfig.Dt;
            float travel = SimMath.Length(delta);
            if (travel < 1e-5f)
                return false;
            int steps = SimMath.Clamp((int)(travel / 0.08f) + 1, 1, 16);
            var dir = delta * (1f / travel);
            int slot = -1;
            var at = from;
            // 이미 닿아 있는 조각은 미는 방향으로 0.02 더 들어가 봐서 찾는다.
            for (int k = 0; k <= steps && slot < 0; k++)
            {
                at = k == 0 ? from + dir * 0.02f : from + delta * ((float)k / steps) + dir * 0.02f;
                slot = TouchedPiece(arena, at, half);
                if (slot >= 0 || !arena.HasBreakableBoxes) continue;
                for (int body = 0; body < s.Props.Count; body++)
                {
                    if (!BoxFace(s, arena, body, at, half, out var point, out var normal)) continue;
                    if (Vec2.Dot(velocity, normal) >= 0f) continue;
                    if (role != RoleThrow && role != RoleOpen) return false;
                    var target = new BoxCut(s.Props, arena, body);
                    pieceSlot = -2 - target.Source;
                    hitPoint = point;
                    var frame = target.Frame;
                    return CellImpact(ref s, index, kind, role, 0, frame.ToLocal(point),
                        PropBody.InverseRotate(frame.Rotation, -normal), PropBody.InverseRotate(frame.Rotation, dir),
                        frame.ToLocal(at - dir * .02f), PropBody.InverseRotate(frame.Rotation, velocity),
                        config, target.Layout.Cells, events, new Scratch(), out opened, pierceWidth, target);
                }
            }
            if (slot < 0)
                return false;
            pieceSlot = slot;
            var sc = new Scratch();
            var piece = s.Terrain.GetPiece(slot);
            int n = arena.HasCells ? SourcePoints(arena.GetBox(arena.PieceBox(slot)), sc.A) : PiecePoints(arena, piece, sc.A, sc);
            if (n < 3)
                return false;
            var center = at - dir * 0.02f;
            var p = ClosestOnBoundary(sc.A, n, center);
            hitPoint = p;
            var outward = center - p;
            float olen = SimMath.Sqrt(outward.LengthSquared);
            var into = olen > 1e-4f ? outward * (-1f / olen) : dir;
            float vn = Vec2.Dot(velocity, into);
            if (vn <= 0f)
                return false;
            float speedNow = SimMath.Length(velocity);
            // 보로노이 칸(2026-11-26): 지형을 바꾸는 건 3단 박치기와 던지기뿐. 2단·빠른 넉백도 부딪힌 연출만.
            if (arena.HasCells && role == RoleCrack)
                role = RoleBump;
            if (role == RoleBump)
            {
                // 충격 연출만: 지형·금·내구도·재충격 대기 모두 그대로(같은 입력이면 몇 번이든 같은 지형).
                events.Add(new SimEvent(s.Tick, SimEventType.TerrainBump, index, p, into, vn));
                return false;
            }
            if (arena.HasCells)
                return CellImpact(ref s, index, kind, role, slot, p, into, dir, center, velocity, config, arena, events, sc, out opened, pierceWidth);
            // 각도 배율: 정면 1, 45° 약 0.85, 스치듯 0.5(속도 제곱의 법선 성분은 45°에서 반으로 떨어져 어색했다).
            float cos = vn / SimMath.Max(speedNow, 1e-4f);
            float reachHit = BaseReach(kind, speedNow, config) * (d.AngleFloor + (1f - d.AngleFloor) * cos);
            if (reachHit < d.MinReach)
                return false;
            if (index == 0) s.Terrain.Cooldown0 = ImpactCooldownTicks; else s.Terrain.Cooldown1 = ImpactCooldownTicks;

            // 부채꼴 방향: 벽 안쪽 + 진행 방향의 벽면 성분(위에서 맞으면 아래로 기운다).
            float speed = SimMath.Length(velocity);
            var tangent = velocity - into * vn;
            var fanDir = SimMath.Normalize(into + tangent * (d.TravelBias / SimMath.Max(speed, 1e-4f)));
            var apex = TerrainFixed.Snap(p - into * d.ApexBack);
            // 피로: 이 조각에 쌓인 충격만큼 새 금이 길게 시작하고, 이번 충격도 쌓인다(나뉜 조각은 물려받는다).
            float carry = piece.Fatigue * 0.05f * d.FatigueCarry;
            piece.Fatigue = (byte)SimMath.Min(255, piece.Fatigue + SimMath.RoundToInt(reachHit * d.FatigueGain / 0.05f));
            s.Terrain.SetPiece(slot, piece);
            int record = JoinOrCreate(ref s, piece.Source, apex, fanDir, reachHit, carry, d, out float before);
            var impact = s.Terrain.GetImpact(record);
            events.Add(new SimEvent(s.Tick, SimEventType.TerrainCrack, index, p, fanDir, impact.ReachLength) { PropIndex = record });

            // 금만 남기는 역할(2단·빠른 넉백)은 여기까지. 지형 분리는 3단(길 열기, 잔해는 부스러기)과 던지기(큰 조각)만.
            if (role == RoleCrack)
                return true;
            bool chunks = role == RoleThrow;
            // 거의 정면으로 얇은 지형·이미 금 간 자리를 맞으면 몸이 지나갈 띠를 뚫는다. 아니면(두꺼운 새 벽·비스듬함) 쐐기·패임.
            bool broke = cos >= d.PierceCos && Pierce(ref s, slot, center, dir, p, before >= d.PierceCrackReach, chunks, index, velocity, config, arena, events, sc);
            if (!broke)
                broke = TryBreak(ref s, record, index, velocity, p, into, chunks, chunks ? d.CraterDepthRatio : d.OpenDentRatio, config, arena, events, sc);
            if (broke)
            {
                Apply(s.Terrain, arena);
                opened = !TerrainCollision.OverlapsSolid(p + into * 0.3f, 0.12f, arena) && !TerrainCollision.OverlapsSolid(p + into * 0.7f, 0.12f, arena);
            }
            return true;
        }

        /// <summary>before: 합친 금의 이전 길이(새 금이면 0). 금 간 자리를 다시 맞았는지 본다.</summary>
        static int JoinOrCreate(ref SimState s, short source, Vec2 apex, Vec2 fanDir, float added, float carry, in DestructParams d, out float before)
        {
            before = 0f;
            int free = -1, oldest = -1, oldestTick = int.MaxValue;
            for (int i = 0; i < TerrainState.ImpactCapacity; i++)
            {
                var r = s.Terrain.GetImpact(i);
                if (!r.Alive) { if (free < 0) free = i; continue; }
                if (r.Source == source && (r.Apex - apex).LengthSquared <= d.JoinRadius * d.JoinRadius)
                {
                    // 같은 자리: 금이 길어지고, 세게 맞으면 갈래도 는다.
                    before = r.ReachLength;
                    float reach =SimMath.Min(d.MaxReach, r.ReachLength + added);
                    r.Reach = (ushort)SimMath.Clamp(SimMath.RoundToInt(reach * TerrainFixed.World), 0, ushort.MaxValue);
                    // 쌓인 금 길이만큼 갈래가 늘어난다(이미 있던 갈래는 그대로, 사이에 새 갈래).
                    r.Rays = (byte)SimMath.Max(r.Rays, RayCount(reach, d));
                    r.Tick = s.Tick;
                    s.Terrain.SetImpact(i, r);
                    return i;
                }
                if (r.Tick < oldestTick) { oldestTick = r.Tick; oldest = i; }
            }
            int slot = free >= 0 ? free : oldest;
            added += carry;
            int extra = (int)(added / SimMath.Max(0.05f, d.SpreadReachStep));
            uint seed = ((uint)s.Tick * 2654435761u) ^ ((uint)(ushort)TerrainFixed.ToWorld(apex.X) * 40503u) ^ ((uint)(ushort)TerrainFixed.ToWorld(apex.Y) * 9973u) ^ (uint)source;
            var created = new TerrainImpact
            {
                Source = source,
                X = TerrainFixed.ToWorld(apex.X),
                Y = TerrainFixed.ToWorld(apex.Y),
                Dir = (byte)DirectionIndex(fanDir),
                Rays = (byte)RayCount(added, d),
                Spread = (byte)SimMath.Clamp(d.SpreadMin + extra, d.SpreadMin, d.SpreadMax),
                Seed = (byte)(seed >> 24),
                Reach = (ushort)SimMath.Clamp(SimMath.RoundToInt(SimMath.Min(d.MaxReach, added) * TerrainFixed.World), 0, ushort.MaxValue),
                Tick = s.Tick,
            };
            s.Terrain.SetImpact(slot, created);
            return slot;
        }

        /// <summary>갈래 수: RaysMin(3)에서 금 길이 RayReachStep마다 한 쌍씩(양쪽 고르게) 늘어 최대 일곱.</summary>
        static int RayCount(float reach, in DestructParams d) =>
            SimMath.Clamp(d.RaysMin + 2 * (int)(reach / SimMath.Max(0.05f, d.RayReachStep)), d.RaysMin, SimMath.Min(d.RaysMax, MasterRays));

        static int TouchedPiece(ArenaDef arena, Vec2 probe, float half)
        {
            const float e = TerrainCollision.Epsilon;
            for (int slot = 0; slot < arena.PieceCount; slot++)
            {
                int i = arena.PieceBox(slot);
                if (arena.IsRemoved(i))
                    continue;
                ref readonly var b = ref arena.GetBox(i);
                bool overlap = b.IsPolygon ? b.Polygon.OverlapsBox(probe, new Vec2(half, half), e)
                    : probe.X + half > b.MinX + e && probe.X - half < b.MaxX - e && probe.Y + half > b.MinY + e && probe.Y - half < b.MaxY - e;
                if (overlap)
                    return slot;
            }
            return -1;
        }

        // 뚫기 --------------------------------------------------------------------------------------

        /// <summary>
        /// 뚫기(2026-11-26): 몸 중심을 지나는 진행 방향 띠(반폭 PierceHalfWidth)를 맞은 면에서 PierceDepth까지 떼어 내 몸이 실제로 지나갈 길을 연다.
        /// 얇은 지형(맞은 조각의 띠 두께 ThinPierce 이하)이거나 cracked(이미 금 간 자리)일 때만. 같은 원래 지형의 모든 조각에서 띠 양옆과 띠 너머는 남는다(모두 볼록).
        /// 쐐기 계산(TryBreak)으로 해결하지 않은 이유: 넓이 한계·갈래 방향 때문에 두꺼운 기둥은 금 간 자리를 다시 맞아도 띠 한쪽만 열리거나 뒷면이 남아 몸이 걸렸다.
        /// 남길 부분을 둘 자리가 모자라면 아무것도 바꾸지 않고 false(쐐기 계산으로 넘어간다). 던지기 잔해는 넓이 PierceChunkArea쯤씩 집을 수 있는 조각, 3단은 부스러기.
        /// </summary>
        static bool Pierce(ref SimState s, int hitSlot, Vec2 center, Vec2 dir, Vec2 hit, bool cracked, bool chunks, int index, Vec2 velocity,
            SimConfig config, ArenaDef arena, SimEventBuffer events, Scratch sc)
        {
            ref readonly var d = ref config.Combat.Destruct;
            var side = new Vec2(-dir.Y, dir.X);
            float mid = Vec2.Dot(side, center), w = d.PierceHalfWidth;
            var hitPiece = s.Terrain.GetPiece(hitSlot);
            PierceParts(arena, hitPiece, side, mid, w, dir, 1e6f, sc, out _, out _, out _, out int band);
            if (band < 3)
                return false;
            float near = float.MaxValue, far = float.MinValue;
            for (int i = 0; i < band; i++)
            {
                float a = Vec2.Dot(dir, sc.G[i]);
                near = SimMath.Min(near, a);
                far = SimMath.Max(far, a);
            }
            if (!cracked && far - near > d.ThinPierce)
                return false;
            float end = near + d.PierceDepth;
            short source = hitPiece.Source;
            // 자리 세기: 남길 부분이 모두 들어갈 때만 바꾼다.
            int free = 0, extra = 0;
            ulong targets = 0;
            float removed = 0f;
            for (int slot = 0; slot < Slots; slot++)
            {
                var piece = s.Terrain.GetPiece(slot);
                if (!piece.Alive) { free++; continue; }
                if (piece.Source != source)
                    continue;
                PierceParts(arena, piece, side, mid, w, dir, end, sc, out int nl, out int nr, out int nf, out int ng);
                float area = ng >= 3 ? Area(sc.G, ng) : 0f;
                if (area < 1e-3f)
                    continue;
                targets |= 1UL << slot;
                removed += area;
                int kept = (nl >= 3 && Area(sc.C, nl) >= d.MinKeepArea ? 1 : 0) + (nr >= 3 && Area(sc.D, nr) >= d.MinKeepArea ? 1 : 0)
                    + (nf >= 3 && Area(sc.F, nf) >= d.MinKeepArea ? 1 : 0);
                extra += SimMath.Max(0, kept - 1);
            }
            if (targets == 0 || extra > free)
                return false;
            events.Add(new SimEvent(s.Tick, SimEventType.TerrainBreak, index, hit, dir, removed));
            var apex = hit - dir * d.ApexBack;
            int spawned = 0;
            for (int slot = 0; slot < Slots; slot++)
            {
                if ((targets & (1UL << slot)) == 0)
                    continue;
                var piece = s.Terrain.GetPiece(slot);
                PierceParts(arena, piece, side, mid, w, dir, end, sc, out int nl, out int nr, out int nf, out int ng);
                bool used = false;
                KeepPart(ref s, slot, piece, sc.C, nl, ref used, d, velocity, events);
                KeepPart(ref s, slot, piece, sc.D, nr, ref used, d, velocity, events);
                KeepPart(ref s, slot, piece, sc.F, nf, ref used, d, velocity, events);
                if (!used)
                    s.Terrain.SetPiece(slot, TerrainPiece.Empty);
                if (!chunks)
                {
                    Debris(ref s, sc.G, ng, velocity, events);
                    continue;
                }
                // 던지기 잔해: 긴 쪽으로 넓이 PierceChunkArea쯤씩 나눠 조각으로(한 번에 MaxChunks개까지, 나머지는 부스러기).
                float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
                for (int i = 0; i < ng; i++)
                {
                    float a = Vec2.Dot(dir, sc.G[i]), b = Vec2.Dot(side, sc.G[i]);
                    a0 = SimMath.Min(a0, a); a1 = SimMath.Max(a1, a);
                    b0 = SimMath.Min(b0, b); b1 = SimMath.Max(b1, b);
                }
                bool alongDir = a1 - a0 >= b1 - b0;
                var axis = alongDir ? dir : side;
                float lo = alongDir ? a0 : b0, hi = alongDir ? a1 : b1;
                int count = SimMath.Clamp(SimMath.RoundToInt(Area(sc.G, ng) / SimMath.Max(0.05f, d.PierceChunkArea)), 1, SimMath.Max(1, d.MaxChunks));
                for (int j = 0; j < count; j++)
                {
                    float from = lo + (hi - lo) * j / count, to = lo + (hi - lo) * (j + 1) / count;
                    int m = Cleanup(sc.B, Clip(sc.G, ng, -axis, -from, sc.B));
                    m = m >= 3 ? Cleanup(sc.H, Clip(sc.B, m, axis, to, sc.H)) : 0;
                    if (m < 3)
                        continue;
                    // 띠 높이 그대로면 뚫린 길에 꽉 끼어 길을 막았다. 가운데 쪽으로 조금 줄여(가장자리는 부스러짐) 빠져나가게 한다.
                    var mid0 = Centroid(sc.H, m);
                    for (int i = 0; i < m; i++) sc.H[i] = mid0 + (sc.H[i] - mid0) * 0.8f;
                    if (spawned < d.MaxChunks && Area(sc.H, m) >= d.FragmentMinArea)
                    {
                        SpawnFragment(ref s, sc.H, m, apex, velocity, index, 0, config, arena, events, sc);
                        spawned++;
                    }
                    else
                        Debris(ref s, sc.H, m, velocity, events);
                }
            }
            return true;
        }

        /// <summary>
        /// 조각을 띠로 나눈다. C = 띠 왼쪽, D = 띠 오른쪽, F = 띠 안 end 너머(남김), G = 띠 안 end 앞(떼어 냄). A·B·E는 계산용.
        /// </summary>
        static void PierceParts(ArenaDef arena, in TerrainPiece piece, Vec2 side, float mid, float w, Vec2 dir, float end, Scratch sc,
            out int nl, out int nr, out int nf, out int ng)
        {
            nl = nr = nf = ng = 0;
            int n = PiecePoints(arena, piece, sc.A, sc);
            if (n < 3)
                return;
            nl = Cleanup(sc.C, Clip(sc.A, n, -side, -(mid + w), sc.C));
            nr = Cleanup(sc.D, Clip(sc.A, n, side, mid - w, sc.D));
            int nb = Cleanup(sc.B, Clip(sc.A, n, side, mid + w, sc.B));
            int ne = nb >= 3 ? Cleanup(sc.E, Clip(sc.B, nb, -side, -(mid - w), sc.E)) : 0;
            if (ne < 3)
                return;
            nf = Cleanup(sc.F, Clip(sc.E, ne, -dir, -end, sc.F));
            ng = Cleanup(sc.G, Clip(sc.E, ne, dir, end, sc.G));
        }

        /// <summary>남길 부분을 이 자리(처음) 또는 빈 자리에 둔다. 너무 작거나 저장할 수 없으면 부스러기.</summary>
        static void KeepPart(ref SimState s, int slot, in TerrainPiece piece, Vec2[] pts, int n, ref bool used, in DestructParams d, Vec2 velocity, SimEventBuffer events)
        {
            if (n < 3)
                return;
            var stored = piece;
            int target = used ? FreeSlot(s.Terrain, slot) : slot;
            if (target >= 0 && Area(pts, n) >= d.MinKeepArea && StorePolygon(ref stored, pts, n))
            {
                s.Terrain.SetPiece(target, stored);
                used = true;
            }
            else
                Debris(ref s, pts, n, velocity, events);
        }

        // 쐐기 떨어뜨리기 ---------------------------------------------------------------------------

        /// <summary>
        /// 금 기록 하나로 같은 원래 지형의 조각들에서 떨어질 쐐기를 찾는다. 이웃한 두 갈래 사이 쐐기 전체가 두 금 길이 안이면 떨어질 수 있고,
        /// 이어진 쐐기들은 한 덩어리로 잘린다(조각 자리·자른 선이 모자라 큰 부분을 남길 수 없으면 금만 남긴다). 떨어뜨렸으면 true.
        /// </summary>
        static bool TryBreak(ref SimState s, int record, int index, Vec2 velocity, Vec2 hit, Vec2 into, bool chunks, float craterRatio, SimConfig config, ArenaDef arena, SimEventBuffer events, Scratch sc)
        {
            ref readonly var d = ref config.Combat.Destruct;
            var impact = s.Terrain.GetImpact(record);
            int rays = Rays(impact, d.ApexBack, sc.RayDir, sc.RayLength);
            var apex = impact.Apex;
            for (int i = 0; i < rays; i++)
                sc.RayFar[i] = TerrainFixed.Snap(apex + sc.RayDir[i] * Far);
            bool any = false;
            // 한 충격으로 많아야 조각 둘에서 떨어진다(맞은 조각과 이전에 나뉜 이웃 조각).
            for (int pass = 0; pass < 2; pass++)
            {
                bool done = false;
                for (int slot = 0; slot < Slots && !done; slot++)
                {
                    var piece = s.Terrain.GetPiece(slot);
                    if (!piece.Alive || piece.Source != impact.Source)
                        continue;
                    if (BreakPiece(ref s, slot, piece, rays, apex, Direction(impact.Dir), index, velocity, hit, into, chunks, craterRatio, config, arena, events, sc))
                    {
                        any = true;
                        done = true;
                    }
                }
                if (!done)
                    break;
            }
            return any;
        }

        static bool BreakPiece(ref SimState s, int slot, in TerrainPiece piece, int rays, Vec2 apex, Vec2 fanDir, int index, Vec2 velocity, Vec2 hit, Vec2 into,
            bool chunks, float craterRatio, SimConfig config, ArenaDef arena, SimEventBuffer events, Scratch sc)
        {
            ref readonly var d = ref config.Combat.Destruct;
            int n = PiecePoints(arena, piece, sc.A, sc);
            if (n < 3)
                return false;
            // 쐐기마다: 조각 ∩ (갈래 k 왼쪽) ∩ (갈래 k+1 오른쪽). 쐐기 전체가 두 금 길이 안이면 떨어질 수 있다.
            int best = -1, bestFirst = -1, bestLast = -1;
            float bestScore = -1f;
            for (int k = 0; k + 1 < rays; k++)
            {
                int m = Cone(sc.A, n, apex, sc.RayFar[k], sc.RayFar[k + 1], sc.B, sc);
                sc.ConeArea[k] = m >= 3 ? Area(sc.B, m) : 0f;
                float reach = SimMath.Min(sc.RayLength[k], sc.RayLength[k + 1]);
                sc.Detach[k] = sc.ConeArea[k] > 1e-4f && MaxDistanceSq(sc.B, m, apex) <= reach * reach;
            }
            // 이어진 쐐기 묶음 중 가운데에 가깝고 넓은 것을 고른다.
            for (int k = 0; k + 1 < rays; k++)
            {
                if (!sc.Detach[k] || (k > 0 && sc.Detach[k - 1]))
                    continue;
                int last = k;
                float area = sc.ConeArea[k];
                while (last + 2 < rays && sc.Detach[last + 1]) { last++; area += sc.ConeArea[last]; }
                float middle = (rays - 2) * 0.5f;
                float score = area - 0.05f * SimMath.Abs((k + last) * 0.5f - middle);
                if (score > bestScore) { bestScore = score; best = k; bestFirst = k; bestLast = last; }
            }
            if (best < 0)
                return Crater(ref s, slot, piece, n, rays, apex, fanDir, index, velocity, hit, into, chunks, craterRatio, config, arena, events, sc);
            // 너무 크면 바깥 쐐기부터 덜어 낸다.
            float total = 0f;
            for (int k = bestFirst; k <= bestLast; k++) total += sc.ConeArea[k];
            // 통째로 떨어질 쐐기가 이미 판 자리 가장자리의 부스러기뿐이면(넓이 작음) 패임을 먼저 해 본다.
            // 그러지 않으면 작은 부스러기만 계속 떨어지고 더 파고 들지 못했다(2026-11-26 QA).
            if (total < d.FragmentMinArea * 2f)
            {
                int savedFirst = bestFirst, savedLast = bestLast;
                if (Crater(ref s, slot, piece, n, rays, apex, fanDir, index, velocity, hit, into, chunks, craterRatio, config, arena, events, sc))
                    return true;
                // 패임이 안 되면 쐐기 계산을 되살린다(패임 계산이 같은 칸을 썼다).
                n = PiecePoints(arena, piece, sc.A, sc);
                bestFirst = savedFirst; bestLast = savedLast;
            }
            while (total > d.MaxChunkArea && bestFirst < bestLast)
            {
                if (sc.ConeArea[bestFirst] >= sc.ConeArea[bestLast]) { total -= sc.ConeArea[bestFirst]; bestFirst++; }
                else { total -= sc.ConeArea[bestLast]; bestLast--; }
            }
            if (total > d.MaxChunkArea)
                return false;

            // 남는 부분: A = 갈래 first의 오른쪽, B = 갈래 first의 왼쪽 ∩ 갈래 last+1의 왼쪽.
            var farFirst = sc.RayFar[bestFirst];
            var farLast = sc.RayFar[bestLast + 1];
            var cutA = TerrainCut.KeepLeft(farFirst, apex);
            var cutB1 = TerrainCut.KeepLeft(apex, farFirst);
            var cutB2 = TerrainCut.KeepLeft(apex, farLast);
            int na = ClipCut(sc.A, n, cutA, sc.C);
            float areaA = na >= 3 ? Area(sc.C, na) : 0f;
            int nb = ClipCut(sc.A, n, cutB1, sc.D);
            nb = nb >= 3 ? ClipCut(sc.D, nb, cutB2, sc.E) : 0;
            float areaB = nb >= 3 ? Area(sc.E, nb) : 0f;
            bool keepA = areaA >= d.MinKeepArea, keepB = areaB >= d.MinKeepArea;
            int freeB = keepA && keepB ? FreeSlot(s.Terrain, slot) : slot;
            if (keepB && freeB < 0)
                return false;
            var pa = piece; var pb = piece;
            if (keepA && !StorePolygon(ref pa, sc.C, na)) { keepA = false; }
            if (keepB && !StorePolygon(ref pb, sc.E, nb)) { keepB = false; }
            s.Terrain.SetPiece(slot, keepA ? pa : keepB ? pb : TerrainPiece.Empty);
            if (keepA && keepB)
                s.Terrain.SetPiece(freeB, pb);
            float removed = total + (keepA ? 0f : areaA) + (keepB ? 0f : areaB);
            events.Add(new SimEvent(s.Tick, SimEventType.TerrainBreak, index, hit, into, removed));
            if (!keepA && na >= 3) Debris(ref s, sc.C, na, velocity, events);
            if (!keepB && nb >= 3) Debris(ref s, sc.E, nb, velocity, events);

            SpawnChunks(ref s, sc.A, n, apex, fanDir, bestFirst, bestLast, float.MaxValue, chunks, index, velocity, config, arena, events, sc);
            return true;
        }

        /// <summary>
        /// 패임(2026-11-26): 쐐기가 통째로 떨어지지 못하는(두꺼운·긴) 조각에서, 금 길이가 CraterMinReach 이상이면 가운데 쐐기들을
        /// 가로 금(부채꼴 방향 거리 ApexBack + 금 길이 × CraterDepthRatio)까지 떼어 낸다. 가로 금에 닿는 갈래 사이 쐐기만(보이던 금으로만 갈라짐).
        /// 남는 부분은 A(첫 갈래 오른쪽), B(첫 갈래 왼쪽 ∩ 끝 갈래 왼쪽), C(두 갈래 사이 ∩ 가로 금 너머) 셋이고 모두 볼록하다.
        /// </summary>
        static bool Crater(ref SimState s, int slot, in TerrainPiece piece, int n, int rays, Vec2 apex, Vec2 fanDir, int index, Vec2 velocity, Vec2 hit, Vec2 into,
            bool chunks, float craterRatio, SimConfig config, ArenaDef arena, SimEventBuffer events, Scratch sc)
        {
            ref readonly var d = ref config.Combat.Destruct;
            // 이 금 기록의 쌓인 길이: 가운데 갈래 길이 − 물림.
            int center = rays / 2;
            float reach = sc.RayLength[center] - d.ApexBack;
            if (rays < 3 || reach < d.CraterMinReach)
                return false;
            float depth = d.ApexBack + reach * craterRatio;
            float chordAt = Vec2.Dot(apex, fanDir) + depth;
            // 가로 금까지 닿는 갈래: 갈래 길이 ≥ 그 갈래 방향으로 가로 금까지 거리.
            for (int k = 0; k < rays; k++)
            {
                float along = Vec2.Dot(sc.RayDir[k], fanDir);
                sc.Detach[k] = along > 0.2f && sc.RayLength[k] >= depth / along;
            }
            if (!sc.Detach[center])
                return false;
            int first = center, last = center;
            while (first > 0 && sc.Detach[first - 1]) first--;
            while (last < rays - 1 && sc.Detach[last + 1]) last++;
            // 쐐기는 갈래 first..last 사이(last − first개). 가운데 갈래 하나뿐이면 양옆 하나씩 넓힌다(가운데 둘레를 판다).
            if (first == last)
            {
                if (first > 0) first--;
                if (last < rays - 1) last++;
                if (first == last)
                    return false;
            }
            int coneFirst = first, coneLast = last - 1;
            // 떨어지는 부분: 쐐기 ∩ 가로 금 앞쪽. 너무 크면 바깥 쐐기부터 덜어 낸다.
            float total = CraterArea(sc.A, n, apex, fanDir, chordAt, coneFirst, coneLast, sc);
            while (total > d.MaxChunkArea && coneFirst < coneLast)
            {
                float left = CraterArea(sc.A, n, apex, fanDir, chordAt, coneFirst, coneFirst, sc);
                float right = CraterArea(sc.A, n, apex, fanDir, chordAt, coneLast, coneLast, sc);
                if (left >= right) coneFirst++; else coneLast--;
                total = CraterArea(sc.A, n, apex, fanDir, chordAt, coneFirst, coneLast, sc);
            }
            if (total < d.FragmentMinArea * 0.5f || total > d.MaxChunkArea)
                return false;
            var farFirst = sc.RayFar[coneFirst];
            var farLast = sc.RayFar[coneLast + 1];
            // A = 첫 갈래 오른쪽, B = 첫 갈래 왼쪽 ∩ 끝 갈래 왼쪽, C = 두 갈래 사이 ∩ 가로 금 너머.
            int na = ClipCut(sc.A, n, TerrainCut.KeepLeft(farFirst, apex), sc.C);
            float areaA = na >= 3 ? Area(sc.C, na) : 0f;
            var pa = piece;
            bool keepA = areaA >= d.MinKeepArea && StorePolygon(ref pa, sc.C, na);
            int nb = ClipCut(sc.A, n, TerrainCut.KeepLeft(apex, farFirst), sc.D);
            nb = nb >= 3 ? ClipCut(sc.D, nb, TerrainCut.KeepLeft(apex, farLast), sc.E) : 0;
            float areaB = nb >= 3 ? Area(sc.E, nb) : 0f;
            var pb = piece;
            bool keepB = areaB >= d.MinKeepArea && StorePolygon(ref pb, sc.E, nb);
            // 아래 쐐기 계산이 sc.E를 임시로 쓰므로 버릴 B의 모양(부스러기 연출)은 따로 둔다.
            Vec2[] droppedB = null;
            if (!keepB && nb >= 3) { droppedB = new Vec2[nb]; Copy(sc.E, nb, droppedB); }
            int nc = Cone(sc.A, n, apex, farFirst, farLast, sc.B, sc);
            nc = nc >= 3 ? Cleanup(sc.D, Clip(sc.B, nc, -fanDir, -chordAt, sc.D)) : 0;
            float areaC = nc >= 3 ? Area(sc.D, nc) : 0f;
            var pc = piece;
            bool keepC = areaC >= d.MinKeepArea && StorePolygon(ref pc, sc.D, nc);
            // 자리: A는 이 자리, B·C는 빈 자리. 모자라면 패지 않는다(큰 부분을 버리지 않는다).
            int needed = (keepA ? 1 : 0) + (keepB ? 1 : 0) + (keepC ? 1 : 0);
            int s1 = -1, s2 = -1;
            if (needed >= 2) { s1 = FreeSlot(s.Terrain, slot); if (s1 < 0) return false; }
            if (needed >= 3) { s2 = FreeSlot(s.Terrain, slot, s1); if (s2 < 0) return false; }
            int next = 0;
            int[] order = { slot, s1, s2 };
            if (keepA) s.Terrain.SetPiece(order[next++], pa);
            if (keepB) s.Terrain.SetPiece(order[next++], pb);
            if (keepC) s.Terrain.SetPiece(order[next++], pc);
            if (next == 0) s.Terrain.SetPiece(slot, TerrainPiece.Empty);
            float removed = total + (keepA ? 0f : areaA) + (keepB ? 0f : areaB) + (keepC ? 0f : areaC);
            events.Add(new SimEvent(s.Tick, SimEventType.TerrainBreak, index, hit, into, removed));
            if (!keepA && na >= 3) Debris(ref s, sc.C, na, velocity, events);
            if (!keepC && nc >= 3) Debris(ref s, sc.D, nc, velocity, events);
            if (droppedB != null) Debris(ref s, droppedB, nb, velocity, events);
            SpawnChunks(ref s, sc.A, n, apex, fanDir, coneFirst, coneLast, chordAt, chunks, index, velocity, config, arena, events, sc);
            return true;
        }

        /// <summary>쐐기 first..last ∩ 가로 금 앞쪽의 넓이.</summary>
        static float CraterArea(Vec2[] pts, int n, Vec2 apex, Vec2 fanDir, float chordAt, int first, int last, Scratch sc)
        {
            int m = Cone(pts, n, apex, sc.RayFar[first], sc.RayFar[last + 1], sc.B, sc);
            m = m >= 3 ? Cleanup(sc.C, Clip(sc.B, m, fanDir, chordAt, sc.C)) : 0;
            return m >= 3 ? Area(sc.C, m) : 0f;
        }

        /// <summary>
        /// 다각형을 조각 모양으로 저장한다(1/128칸 정수, 꼭짓점 여덟까지). 넘치면 모양에 가장 덜 중요한(이웃과 만드는 삼각형이 가장 작은) 꼭짓점부터 빼
        /// 안쪽으로만 줄인다(이웃 조각과 겹치지 않음). 정수로 줄인 뒤 볼록하지 않거나 셋 미만이면 false.
        /// </summary>
        static bool StorePolygon(ref TerrainPiece piece, Vec2[] pts, int n)
        {
            if (n < 3)
                return false;
            var buffer = new Vec2[n];
            for (int i = 0; i < n; i++) buffer[i] = TerrainFixed.Snap(pts[i]);
            int m = Cleanup(buffer, n);
            while (m > TerrainPiece.MaxVertices)
            {
                int worst = 0;
                float smallest = float.MaxValue;
                for (int i = 0; i < m; i++)
                {
                    float tri = SimMath.Abs(ConvexPolygon.Cross(buffer[i] - buffer[(i + m - 1) % m], buffer[(i + 1) % m] - buffer[i]));
                    if (tri < smallest) { smallest = tri; worst = i; }
                }
                for (int k = worst; k < m - 1; k++) buffer[k] = buffer[k + 1];
                m--;
                m = Cleanup(buffer, m);
            }
            if (m < 3)
                return false;
            piece.VertexCount = (byte)m;
            for (int i = 0; i < m; i++) piece.SetVertex(i, buffer[i]);
            return true;
        }

        /// <summary>
        /// 떨어지는 덩어리(쐐기 first..last)를 큼직한 조각으로 만든다(2026-11-26). 맞은 점 가까운 뾰족한 끝은 으스러져 부스러기,
        /// 나머지는 이어진 쐐기를 넓이 ChunkTargetArea쯤씩(최대 MaxChunks개) 묶는다. 너무 작은 마지막 묶음은 앞 묶음에 붙인다.
        /// 묶음의 옆 경계는 보이던 금 갈래, 안쪽 경계는 으스러진 끝(자른 지형에는 남지 않는 선)이다.
        /// </summary>
        static void SpawnChunks(ref SimState s, Vec2[] pts, int n, Vec2 apex, Vec2 fanDir, int first, int last, float chordAt, bool chunks, int index, Vec2 velocity,
            SimConfig config, ArenaDef arena, SimEventBuffer events, Scratch sc)
        {
            bool crater = chordAt < float.MaxValue;
            ref readonly var d = ref config.Combat.Destruct;
            float tipAt = Vec2.Dot(apex, fanDir) + d.ApexBack + d.TipDepth;
            // 으스러지는 끝: 덩어리 전체 ∩ 가까운 쪽.
            int run = Cone(pts, n, apex, sc.RayFar[first], sc.RayFar[last + 1], sc.B, sc);
            if (run >= 3)
            {
                int tip = Cleanup(sc.C, Clip(sc.B, run, fanDir, SimMath.Min(tipAt, chordAt), sc.C));
                if (tip >= 3)
                    Debris(ref s, sc.C, tip, velocity, events);
            }
            float total = 0f;
            for (int k = first; k <= last; k++)
            {
                int m = Cone(pts, n, apex, sc.RayFar[k], sc.RayFar[k + 1], sc.B, sc);
                m = m >= 3 ? Cleanup(sc.C, Clip(sc.B, m, -fanDir, -tipAt, sc.C)) : 0;
                if (crater && m >= 3) { Copy(sc.C, m, sc.B); m = Cleanup(sc.C, Clip(sc.B, m, fanDir, chordAt, sc.C)); }
                sc.FarArea[k] = m >= 3 ? Area(sc.C, m) : 0f;
                total += sc.FarArea[k];
            }
            float target = SimMath.Max(d.ChunkTargetArea, total / SimMath.Max(1, d.MaxChunks));
            int groups = 0;
            float acc = 0f;
            for (int k = first; k <= last; k++)
            {
                acc += sc.FarArea[k];
                if (acc >= target || k == last)
                {
                    sc.GroupEnd[groups++] = k;
                    acc = 0f;
                }
            }
            // 작은 마지막 묶음은 앞 묶음에 붙인다.
            if (groups >= 2)
            {
                float lastArea = 0f;
                for (int k = sc.GroupEnd[groups - 2] + 1; k <= sc.GroupEnd[groups - 1]; k++) lastArea += sc.FarArea[k];
                if (lastArea < d.FragmentMinArea * 2f)
                {
                    sc.GroupEnd[groups - 2] = sc.GroupEnd[groups - 1];
                    groups--;
                }
            }
            int start = first;
            for (int g = 0; g < groups; g++)
            {
                int end = sc.GroupEnd[g];
                int m = Cone(pts, n, apex, sc.RayFar[start], sc.RayFar[end + 1], sc.B, sc);
                m = m >= 3 ? Cleanup(sc.D, Clip(sc.B, m, -fanDir, -tipAt, sc.D)) : 0;
                if (crater && m >= 3) { Copy(sc.D, m, sc.B); m = Cleanup(sc.D, Clip(sc.B, m, fanDir, chordAt, sc.D)); }
                start = end + 1;
                if (m < 3)
                    continue;
                // 3단 길 열기는 잔해를 부스러기로만(열린 길을 막지 않는다). 집을 수 있는 큰 조각은 던지기만 만든다.
                if (!chunks || Area(sc.D, m) < d.FragmentMinArea)
                    Debris(ref s, sc.D, m, velocity, events);
                else if (crater)
                {
                    // 패임 조각은 구멍 밖(친 쪽)으로 튀어나온다(2026-11-26). 안쪽으로 밀리면 구멍에 끼어 길을 막고 떠 있었다.
                    DentEjection(apex, fanDir, velocity, out var from, out var outward);
                    SpawnFragment(ref s, sc.D, m, from, outward, index, 0, config, arena, events, sc);
                }
                else
                    SpawnFragment(ref s, sc.D, m, apex, velocity, index, 0, config, arena, events, sc);
            }
        }

        /// <summary>조각 ∩ (a→farK 왼쪽) ∩ (a→farK1 오른쪽) 쐐기를 dst에 쓴다(정수로 줄인 선으로 잘라 남는 부분과 꼭 맞는다).</summary>
        static int Cone(Vec2[] pts, int n, Vec2 apex, Vec2 farK, Vec2 farK1, Vec2[] dst, Scratch sc)
        {
            int m = ClipCut(pts, n, TerrainCut.KeepLeft(apex, farK), dst);
            if (m < 3)
                return 0;
            Copy(dst, m, sc.E);
            return ClipCut(sc.E, m, TerrainCut.KeepLeft(farK1, apex), dst);
        }

        static int FreeSlot(in TerrainState t, int except, int except2 = -1)
        {
            for (int i = 0; i < Slots; i++)
                if (i != except && i != except2 && !t.GetPiece(i).Alive)
                    return i;
            return -1;
        }

        static void Debris(ref SimState s, Vec2[] pts, int n, Vec2 velocity, SimEventBuffer events) =>
            events.Add(new SimEvent(s.Tick, SimEventType.FragmentDebris, SimEvent.NoFighter, Centroid(pts, n), velocity * 0.3f, Area(pts, n)));

        // 조각 ---------------------------------------------------------------------------------

        /// <summary>
        /// 떨어진 쐐기를 구조물 예비 몸으로 만든다. 몸 축은 가장 긴 변 방향(감싸는 상자가 작게), 모양은 꼭짓점 여섯까지.
        /// 처음 속도는 친 몸 속도 일부 + 맞은 점에서 바깥으로 + 위로, 회전은 맞은 점 기준 돌림. 자리가 다 찼으면 가장 오래 쉰 조각이 부서진다.
        /// </summary>
        /// <summary>
        /// 뚫지 못한 패임에서 떨어진 조각의 출발(2026-11-26): 친 속도를 벽면에서 반사하고, 밀어내는 기준점을 벽 안쪽 깊이 두어
        /// SpawnFragment의 Pop이 구멍 밖을 향하게 한다.
        /// </summary>
        static void DentEjection(Vec2 hit, Vec2 into, Vec2 velocity, out Vec2 apex, out Vec2 outward)
        {
            float vn = Vec2.Dot(velocity, into);
            outward = vn > 0f ? velocity - into * (2f * vn) : velocity;
            apex = hit + into * 2f;
        }

        static int SpawnFragment(ref SimState s, Vec2[] pts, int n, Vec2 apex, Vec2 velocity, int index, byte tint, SimConfig config, ArenaDef arena, SimEventBuffer events, Scratch sc)
        {
            ref readonly var d = ref config.Combat.Destruct;
            int slot = -1, oldest = -1, oldestTicks = -1;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var f = s.Terrain.GetFragment(i);
                if (f.Mode == FragmentMode.None) { slot = i; break; }
                if (f.Mode == FragmentMode.Loose && f.Ticks > oldestTicks) { oldest = i; oldestTicks = f.Ticks; }
            }
            if (slot < 0 && oldest >= 0)
            {
                // 가장 오래 쉰 조각은 부스러지며 자리를 내준다.
                var old = PropState.At(s.Props, arena.FragmentBody(oldest)).Position;
                events.Add(new SimEvent(s.Tick, SimEventType.FragmentDebris, SimEvent.NoFighter, old, Vec2.Zero, FragmentArea(s.Terrain.GetFragment(oldest))));
                slot = oldest;
            }
            if (slot < 0)
            {
                Debris(ref s, pts, n, velocity, events);
                return -1;
            }
            // 꼭짓점이 여섯보다 많으면 모양에 가장 덜 중요한 꼭짓점(이웃과 만드는 삼각형이 가장 작은 것)부터 뺀다.
            for (int k = 0; k < n; k++) sc.D[k] = pts[k];
            int m = n;
            while (m > TerrainFragment.MaxVertices)
            {
                int worst = 0;
                float smallest = float.MaxValue;
                for (int i = 0; i < m; i++)
                {
                    float tri = SimMath.Abs(ConvexPolygon.Cross(sc.D[i] - sc.D[(i + m - 1) % m], sc.D[(i + 1) % m] - sc.D[i]));
                    if (tri < smallest) { smallest = tri; worst = i; }
                }
                for (int k = worst; k < m - 1; k++) sc.D[k] = sc.D[k + 1];
                m--;
            }
            // 몸 축 = 가장 긴 변. 그 축에서 감싸는 상자의 가운데가 몸 위치다.
            var axis = new Vec2(1f, 0f);
            float longest = 0f;
            for (int i = 0; i < m; i++)
            {
                var e = sc.D[(i + 1) % m] - sc.D[i];
                float len = e.LengthSquared;
                if (len > longest) { longest = len; axis = e; }
            }
            axis = SimMath.Normalize(axis);
            var normal = new Vec2(-axis.Y, axis.X);
            var lo = new Vec2(float.MaxValue, float.MaxValue);
            var hi = new Vec2(float.MinValue, float.MinValue);
            for (int i = 0; i < m; i++)
            {
                var q = new Vec2(Vec2.Dot(sc.D[i], axis), Vec2.Dot(sc.D[i], normal));
                lo = new Vec2(SimMath.Min(lo.X, q.X), SimMath.Min(lo.Y, q.Y));
                hi = new Vec2(SimMath.Max(hi.X, q.X), SimMath.Max(hi.Y, q.Y));
            }
            var mid = (lo + hi) * 0.5f;
            var center = axis * mid.X + normal * mid.Y;
            var centroid = Centroid(sc.D, m);
            var arm = centroid - apex;
            float armSq = arm.LengthSquared;
            var away = armSq > 1e-6f ? arm * (1f / SimMath.Sqrt(armSq)) : new Vec2(0f, 1f);
            var v = velocity * d.Inherit + away * d.Pop + new Vec2(0f, d.Lift);
            float spin = ConvexPolygon.Cross(arm, velocity) * d.Spin / (armSq + 0.6f);
            // 2026-11-26: 구조물 물리는 조각을 감싸는 상자로 지형과 부딪힌다. 칸 모양 조각의 상자는 모양보다 커서 제자리(구멍)에서
            // 이웃 칸과 겹친 채 끼어 버렸다. 겹치면 나가는 방향으로 0.1씩(최대 2) 옮겨 빈자리에서 시작하고, 못 빠지면 부스러기.
            var half = (hi - lo) * 0.5f;
            // 방금 바뀐 지형(떼어 낸 자리)을 맵에 반영한 뒤 겹침을 본다.
            if (arena.PieceCount > 0)
                Apply(s.Terrain, arena);
            if (BoxBlocked(s, center, axis, normal, half, arena))
            {
                var push = SimMath.Normalize(v);
                bool freed = false;
                for (int k = 1; k <= 20 && !freed; k++)
                {
                    if (!BoxBlocked(s, center + push * (0.1f * k), axis, normal, half, arena))
                    {
                        var shift = push * (0.1f * k);
                        center += shift;
                        for (int i = 0; i < m; i++) sc.D[i] += shift;
                        freed = true;
                    }
                }
                if (!freed)
                {
                    if (s.Terrain.GetFragment(slot).Mode != FragmentMode.None)
                    {
                        // 자리를 내준 가장 오래된 조각은 이미 부스러졌다.
                        s.Terrain.SetFragment(slot, new TerrainFragment { Mode = FragmentMode.None, Holder = -1 });
                        Park(ref s, slot, config, arena);
                    }
                    Debris(ref s, sc.D, m, velocity, events);
                    return -1;
                }
            }
            var frag = new TerrainFragment { Mode = FragmentMode.Loose, Holder = -1, VertexCount = (byte)m, Tint = tint };
            for (int i = 0; i < m; i++)
            {
                var q = sc.D[i] - center;
                frag.SetVertex(i, new Vec2(Vec2.Dot(q, axis), Vec2.Dot(q, normal)));
            }
            s.Terrain.SetFragment(slot, frag);
            ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(slot));
            Wake(ref body, center, axis, v, spin, index);
            // 친 몸이 바로 자기 조각에 맞지 않게 잠깐 쉰다.
            body.SetHitCooldown(index, 18);
            ApplyFragment(frag, slot, arena);
            events.Add(new SimEvent(s.Tick, SimEventType.FragmentSpawn, index, center, v, slot));
            return slot;
        }

        // 이동·전투 뒤 ------------------------------------------------------------------------------

        /// <summary>
        /// 선수 이동·전투 판정이 끝난 뒤. 이번 틱에 출발한 박치기가 바로 벽에 닿았으면(출발 틱은 이동 전에 속도를 모른다) 출발 속도로 판정하고,
        /// 조각 수명(든 조각 떨어뜨리기, 던진 조각 멈춤, 경기장 밖으로 나간 조각 거두기)을 돌린다.
        /// </summary>
        public static void AfterFighters(ref SimState s, in FighterState before0, in FighterState before1, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!Active(s, arena))
                return;
            for (int e = 0; e < events.Count; e++)
            {
                ref readonly var ev = ref events[e];
                if (ev.Type != SimEventType.LungeStart || ev.Tick != s.Tick || ev.Fighter < 0 || ev.Fighter > 1)
                    continue;
                int index = ev.Fighter;
                if ((index == 0 ? s.Terrain.Cooldown0 : s.Terrain.Cooldown1) > 0)
                    continue;
                var before = index == 0 ? before0 : before1;
                int role = RoleOf(KindLunge, ev.Strength, s.GetFighter(index), config);
                if (Impact(ref s, index, KindLunge, role, before.Position, ev.Direction * ev.Strength, config, arena, events, out _, out _, out _))
                    SpendLaunch(ref s, index, role);
            }
            SoftenDentBounce(ref s, before0, 0, config, events);
            SoftenDentBounce(ref s, before1, 1, config, events);
            ShatterScoreBodies(ref s, before0, 0, config, arena, events);
            ShatterScoreBodies(ref s, before1, 1, config, arena, events);
            SmashFragments(ref s, before0, s.Fighter0.Position, 0, config, arena, events);
            SmashFragments(ref s, before1, s.Fighter1.Position, 1, config, arena, events);
            CaptureFragments(ref s, before0, before1, config, arena, events);
            StepFragments(ref s, config, arena, events);
        }

        /// <summary>
        /// 돌진 잡기(2026-12-08 카드 4단계): 포획 돌진이 이번 틱 지나간 길(이동 전 → 이동 후 몸 중심, 몸 반 크기 + PowerCards.LungeGrabReach)에 닿은
        /// 놓인·날아가는 조각을 모두 든다. 출발 틱에 싹쓸이 잡기가 있으면 반경 안의 줍기 조건 조각도 든다(사건 "잡기 판정").
        /// 방금 생긴 조각(맞기 쉼 중, 예: 이번 박치기가 판 조각)은 들지 않는다(연쇄 한 단계, 카드 연결 규칙 7).
        /// 둘이 같은 조각에 닿으면 가까운 쪽(같으면 틱 홀짝, 규칙 14). 이미 이번 틱에 다른 판정이 든 조각은 놓인 조각이 아니라 건너뛴다.
        /// </summary>
        static void CaptureFragments(ref SimState s, in FighterState before0, in FighterState before1, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            // 안 A(Grip.LungeGrabFirst, 2026-12-09)는 첫 접촉만 잡는다: FindLungeContacts → 상호작용 판정 → PickUpReached.
            if (arena.FragmentBodyCount == 0 || config.Combat.Grip.LungeGrabFirst)
                return;
            int mask0 = CaptureMask(s, before0, s.Fighter0, 0, config, arena);
            int mask1 = CaptureMask(s, before1, s.Fighter1, 1, config, arena);
            if ((mask0 | mask1) == 0)
                return;
            int both = mask0 & mask1;
            for (int i = 0; both != 0 && i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                if ((both & (1 << i)) == 0)
                    continue;
                var center = PropState.At(s.Props, arena.FragmentBody(i)).Position;
                if (FighterCombat.FirstIsCloser(s.Fighter0.Position, s.Fighter1.Position, center, s.Tick)) mask1 &= ~(1 << i);
                else mask0 &= ~(1 << i);
            }
            CaptureMaskPickUp(ref s, ref s.Fighter0, 0, mask0, config, arena, events);
            CaptureMaskPickUp(ref s, ref s.Fighter1, 1, mask1, config, arena, events);
        }

        static int CaptureMask(in SimState s, in FighterState before, in FighterState now, int index, SimConfig config, ArenaDef arena)
        {
            if (!(FighterCombat.CaptureLunge(before, config) || FighterCombat.CaptureLunge(now, config)) || !CanHold(now, config))
                return 0;
            ref readonly var d = ref config.Combat.Destruct;
            float sweep = FighterCombat.CaptureLunge(now, config) ? FighterCombat.SweepNow(now, config) : 0f;
            float reach = config.HalfBody + config.Combat.PowerCards.LungeGrabReach;
            var from = before.Position;
            var path = now.Position - from;
            float pathSq = path.LengthSquared;
            int mask = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var frag = s.Terrain.GetFragment(i);
                if (frag.Mode != FragmentMode.Loose && frag.Mode != FragmentMode.Flying)
                    continue;
                ref readonly var body = ref PropState.At(s.Props, arena.FragmentBody(i));
                if (body.GetHitCooldown(index) > 0)
                    continue;
                float radius = FragmentRadius(frag);
                if (sweep > 0f && frag.Mode == FragmentMode.Loose && SimMath.Length(body.Velocity) < d.SettleSpeed * 1.5f
                    && FighterCombat.InSweep(now.Position, body.Position, radius, sweep, config, arena))
                {
                    mask |= 1 << i;
                    continue;
                }
                float t = pathSq > 0f ? SimMath.Clamp(Vec2.Dot(body.Position - from, path) / pathSq, 0f, 1f) : 0f;
                float limit = reach + radius;
                if ((body.Position - (from + path * t)).LengthSquared <= limit * limit)
                    mask |= 1 << i;
            }
            return mask;
        }

        static void CaptureMaskPickUp(ref SimState s, ref FighterState f, int index, int mask, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            for (int i = 0; mask != 0 && i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                if ((mask & (1 << i)) == 0)
                    continue;
                var center = PropState.At(s.Props, arena.FragmentBody(i)).Position;
                var aim = SimMath.Normalize(center - f.Position);
                if (aim.LengthSquared == 0f)
                    aim = new Vec2(f.Facing, 0f);
                PickUp(ref s, ref f, index, i, aim, config, arena, events);
            }
        }

        /// <summary>
        /// 쓰러진 선수가 든 것을 모두 놓는다(다중 들기, 카드 4단계, 카드 연결 규칙 13). 다중 들기가 아니면 예전처럼 아무것도 하지 않는다
        /// (KO 단계는 선수 틱을 돌리지 않아 라운드가 끝날 때까지 든 채로 남았다).
        /// </summary>
        public static void ReleaseAllHeld(ref SimState s, int index, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            var holder = s.GetFighter(index);
            if (!Augments.HoldsMany(holder.Augments, config))
                return;
            ref var other = ref index == 0 ? ref s.Fighter1 : ref s.Fighter0;
            if (other.Action == ActionState.Held && FighterCombat.HoldsOpponent(holder, config))
            {
                other.Velocity = Vec2.Zero;
                other.RestartAction(ActionState.Airborne);
                events.Add(new SimEvent(s.Tick, SimEventType.GrabRelease, 1 - index, other.Position, Vec2.Zero, 0f));
            }
            if (!Active(s, arena))
                return;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var f = s.Terrain.GetFragment(i);
                if (!FragmentMode.InHand(f.Mode) || f.Holder != index)
                    continue;
                Drop(ref s, i, ref f, holder, config, arena);
                s.Terrain.SetFragment(i, f);
            }
        }

        /// <summary>든 조각을 손 위치에서 떨어뜨린다(맞거나 잡히거나 박치기, 다중 들기의 KO).</summary>
        static void Drop(ref SimState s, int slot, ref TerrainFragment f, in FighterState holder, SimConfig config, ArenaDef arena)
        {
            var at = HandPosition(holder, f, config);
            var rotation = f.CarryAim != 0 ? AimDirections.Direction(AimDirections.Index(f.CarryAim)) : new Vec2(1f, 0f);
            if (f.CarryAim == 0 && TerrainCollision.OverlapsSolid(at, 0.1f, arena))
                at = holder.Position + new Vec2(0f, 0.28f);
            f.Mode = FragmentMode.Loose;
            f.Holder = -1;
            f.Ticks = 0;
            f.CarryAim = f.TargetAim = 0;
            f.CarryPosition = default;
            ref var b = ref PropState.Get(ref s.Props, arena.FragmentBody(slot));
            Wake(ref b, at, rotation, holder.Velocity * 0.5f + new Vec2(0f, 3f), 0f, holder.Facing > 0 ? 0 : 1);
            b.LastToucher = -1;
        }

        /// <summary>
        /// 잔해 부수기(2026-11-26): 날아가는 몸·박치기가 금 길이 ScoreBreakReach 이상의 세기로 떨어진 조각에 닿으면 그 조각은 부스러져 사라진다.
        /// 판 구멍·틈에 쌓인 잔해가 다음 충격을 영영 막지 않게 한다. 방금 자기가 만든(또는 던진) 조각은 잠깐(맞기 쉼 동안) 부수지 않는다.
        /// 피해는 없고, 부순 몸은 SmashHitstop만큼 짧게 멈춘다(타격감, 2026-11-26). 한 번에 여러 조각을 부숴도 멈춤은 한 번.
        /// </summary>
        /// <summary>
        /// 파편 채굴(2026-12-08 피드백): 채굴 카드를 가진 선수의 박치기는 조각을 부수지 않고 통과한다(PropInteraction도 닿지 않음).
        /// 같은 벽을 다시 파면 방금 캔 조각이 부서지거나, 구덩이에 쌓인 자기 조각에 막혀 다음 박치기가 지형에 닿지 못했다.
        /// 던져지거나 맞아 날아가는 몸은 그대로 부순다. 파워업 설정이 아니면 0장이라 예전 그대로다.
        /// </summary>
        public static bool MinerLunge(in FighterState f, SimConfig config) =>
            f.Action == ActionState.Lunge && Augments.MiningStacks(f.Augments, config) > 0;

        /// <summary>
        /// 박치기가 조각을 부수지 않고 지나가는가: 파편 채굴(MinerLunge), 또는 돌진 잡기의 포획 돌진(2026-12-08 카드 4단계, 닿은 조각은 부수지 않고 든다).
        /// PropInteraction도 이 박치기는 조각 몸과 닿지 않게 한다.
        /// </summary>
        public static bool PassesFragments(in FighterState f, SimConfig config) =>
            MinerLunge(f, config) || FighterCombat.CaptureLunge(f, config);

        static void SmashFragments(ref SimState s, in FighterState before, Vec2 now, int index, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!Breaks(before, config) || arena.FragmentBodyCount == 0 || !Destroys(before, config))
                return;
            if (PassesFragments(before, config))
                return;
            float half = config.HalfBody + 0.05f;
            bool smashed = false;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var f = s.Terrain.GetFragment(i);
                if (f.Mode != FragmentMode.Loose && f.Mode != FragmentMode.Flying)
                    continue;
                int b = arena.FragmentBody(i);
                var body = PropState.At(s.Props, b);
                if (body.GetHitCooldown(index) > 0)
                    continue;
                ref readonly var def = ref arena.GetProp(arena.DynamicProp(b));
                if (!def.HasShape || !PropInteraction.OverlapPiece(now, before.Position, half, body, def.Shape[0], out _, out _))
                    continue;
                events.Add(new SimEvent(s.Tick, SimEventType.FragmentDebris, index, body.Position, before.Velocity * 0.3f, FragmentArea(f)));
                if (!smashed)
                {
                    smashed = true;
                    ref var smasher = ref index == 0 ? ref s.Fighter0 : ref s.Fighter1;
                    smasher.HitstopTicks = SimMath.Max(smasher.HitstopTicks, config.Combat.Destruct.SmashHitstop);
                    events.Add(new SimEvent(s.Tick, SimEventType.FragmentSmash, index, body.Position, SimMath.Normalize(before.Velocity), FragmentArea(f)));
                }
                f.Mode = FragmentMode.None;
                f.Holder = -1;
                f.VertexCount = 0;
                s.Terrain.SetFragment(i, f);
                Park(ref s, i, config, arena);
            }
        }

        /// <summary>
        /// 결과 화면 점수 숫자·콜론 점(모양 있는 구조물, 2026-11-26): 던져지거나 날아가는 몸·박치기가 금 길이 ScoreBreakReach 이상의 세기로 닿으면
        /// 그 글자가 산산조각 난다(로프 그래프에서 없애고, 글자 조각마다 그 색의 물리 조각). 판정은 이동 뒤 몸과 글자 조각의 겹침이다.
        /// </summary>
        static void ShatterScoreBodies(ref SimState s, in FighterState before, int index, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!s.Props.Graph.Enabled || !Breaks(before, config) || !Destroys(before, config))
                return;
            var now = s.GetFighter(index);
            float half = config.HalfBody + 0.05f;
            Scratch sc = null;
            for (int b = 0; b < s.Props.Count && b < arena.DynamicPropCount; b++)
            {
                if (arena.IsFragmentBody(b) || arena.IsBoxBody(b) || s.Props.IsDestroyed(b))
                    continue;
                ref readonly var def = ref arena.GetProp(arena.DynamicProp(b));
                if (!def.HasShape)
                    continue;
                var body = PropState.At(s.Props, b);
                bool touched = false;
                for (int k = 0; k < def.Shape.Length && !touched; k++)
                    touched = PropInteraction.OverlapPiece(now.Position, before.Position, half, body, def.Shape[k], out _, out _);
                if (!touched)
                    continue;
                sc = sc ?? new Scratch();
                ConnectorBodies.Destroy(ref s.Props, arena, b);
                byte tint = (byte)(def.ScoreSlot == 1 ? 1 : def.ScoreSlot == 2 ? 2 : 3);
                var u = body.Rotation;
                var v = new Vec2(-u.Y, u.X);
                float area = 0f;
                for (int k = 0; k < def.Shape.Length; k++)
                {
                    var piece = def.Shape[k];
                    int m = SimMath.Min(piece.Count, Buffer);
                    for (int q = 0; q < m; q++)
                    {
                        var local = piece.Point(q);
                        sc.B[q] = body.Position + u * local.X + v * local.Y;
                    }
                    area += Area(sc.B, m);
                    SpawnFragment(ref s, sc.B, m, now.Position, before.Velocity + body.Velocity, index, tint, config, arena, events, sc);
                }
                events.Add(new SimEvent(s.Tick, SimEventType.TerrainBreak, index, body.Position, SimMath.Normalize(before.Velocity), area));
            }
        }

        static void StepFragments(ref SimState s, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            ref readonly var d = ref config.Combat.Destruct;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var f = s.Terrain.GetFragment(i);
                if (f.Mode == FragmentMode.None)
                    continue;
                f.Ticks = (short)SimMath.Min(f.Ticks + 1, short.MaxValue);
                if (f.Mode == FragmentMode.Shot)
                {
                    StepShot(ref s, i, ref f, config, arena, events);
                    s.Terrain.SetFragment(i, f);
                    continue;
                }
                if (FragmentMode.InHand(f.Mode))
                {
                    var holder = s.GetFighter(f.Holder);
                    if (!CanHold(holder, config))
                    {
                        // 맞거나 잡히거나 박치기하면 떨어뜨린다(당기던 조각도).
                        Drop(ref s, i, ref f, holder, config, arena);
                    }
                    else if (f.CarryAim != 0)
                    {
                        int bearing = AimDirections.Index(f.CarryAim), target = AimDirections.Index(f.TargetAim);
                        bool throwing = f.Mode == FragmentMode.Windup;
                        bool ready = FighterCombat.TurnCarry(holder, ref f.CarryPosition, ref bearing, target, ShotRadius(f), throwing, config, arena);
                        f.CarryAim = AimDirections.Encode(bearing);
                        if (throwing && ready)
                        {
                            var aim = FighterCombat.ReleaseDirection(AimDirections.Direction(target), AimDirections.Direction(bearing));
                            Launch(ref s, i, ref f, f.CarryPosition, aim, config, arena, events);
                        }
                    }
                    s.Terrain.SetFragment(i, f);
                    continue;
                }
                ref readonly var body = ref PropState.At(s.Props, arena.FragmentBody(i));
                if (body.Position.Y < -arena.HalfHeight - 3f || SimMath.Abs(body.Position.X) > arena.HalfWidth + 3f)
                {
                    // 경기장 밖으로 나간 조각은 거둔다.
                    f.Mode = FragmentMode.None;
                    f.Holder = -1;
                    f.VertexCount = 0;
                    s.Terrain.SetFragment(i, f);
                    Park(ref s, i, config, arena);
                    continue;
                }
                // 2026-11-28: 구조물이 밖으로 날아가는 경기(Rescue.ObjectsLeave)는 경계에서 부스러지지 않고 그대로 날아가 위에서 거둔다.
                if (arena.HasBoundary && !config.Combat.Rescue.ObjectsLeave && TouchesBoundary(body.Position, FragmentRadius(f) + 0.1f, arena))
                {
                    // 2026-11-26: 경계(경기장 끝)에 닿은 조각은 부스러져 사라진다. 바깥 테두리를 뚫은 틈에 조각이 쌓여
                    // 몸이 경계까지 못 가고 막히지 않게 한다(뚫고 나간 몸은 경계에 부딪혀 피해를 입고 튕겨 들어온다).
                    events.Add(new SimEvent(s.Tick, SimEventType.FragmentDebris, SimEvent.NoFighter, body.Position, body.Velocity * 0.3f, FragmentArea(f)));
                    f.Mode = FragmentMode.None;
                    f.Holder = -1;
                    f.VertexCount = 0;
                    s.Terrain.SetFragment(i, f);
                    Park(ref s, i, config, arena);
                    continue;
                }
                // 파워업 카드 경기(2026-12-08 사용자 피드백): 느리게 지나가는 조각(구멍으로 떨어지는 중, 튀어 오른 꼭대기)이 공중에서 부서지지 않게
                // 구조물 물리가 잠든(정말 멈춘) 조각만 부순다. 그 전 설정은 예전 기준(느리면) 그대로다(기록 재현).
                // 같은 날 두 번째 피드백(곧 부서짐): 잠든 뒤에도 생긴 지 RestCrumbleTicks(5초)가 지나야 부순다. 그동안 주울 수 있다.
                if (f.Ticks > 8 && SimMath.Length(body.Velocity) < d.SettleSpeed && InsideOriginalTerrain(arena, body.Position)
                    && (!config.Match.PowerCards || (PropPhysics.Asleep(body, config.Combat.Props) && f.Ticks > config.Combat.PowerCards.RestCrumbleTicks)))
                {
                    // 2026-11-26: 구멍(원래 지형 자리) 안에서 멈춘 조각은 부스러진다. 조각끼리·구멍 벽에 끼어 길을 막고 떠 있지 않게.
                    events.Add(new SimEvent(s.Tick, SimEventType.FragmentDebris, SimEvent.NoFighter, body.Position, Vec2.Zero, FragmentArea(f)));
                    f.Mode = FragmentMode.None;
                    f.Holder = -1;
                    f.VertexCount = 0;
                    s.Terrain.SetFragment(i, f);
                    Park(ref s, i, config, arena);
                    continue;
                }
                // 0.3.0 QA 반영(2026-12-09): 선수 경계 밖(가운데가 경계 너머)에서 멈춘 조각은 OffMapCrumbleTicks(약 0.5초) 멈춰 있으면 부스러진다.
                // 선수가 닿을 수 없는 맵 가장자리 지형 위에 파편이 쌓여 공용 8칸을 차지하지 않게. 날아서 나가는 조각은 그대로다.
                // 파워업 카드 경기에서만 동작하고, 꺼진 설정(0)은 예전 기록 그대로다.
                if (d.OffMapCrumbleTicks > 0 && config.Match.PowerCards && arena.HasBoundary && f.Mode == FragmentMode.Loose
                    && TouchesBoundary(body.Position, 0f, arena) && SimMath.Length(body.Velocity) < d.SettleSpeed
                    && body.SleepTicks >= SimMath.Min(d.OffMapCrumbleTicks, config.Combat.Props.SleepTicks))
                {
                    events.Add(new SimEvent(s.Tick, SimEventType.FragmentDebris, SimEvent.NoFighter, body.Position, Vec2.Zero, FragmentArea(f)));
                    f.Mode = FragmentMode.None;
                    f.Holder = -1;
                    f.VertexCount = 0;
                    s.Terrain.SetFragment(i, f);
                    Park(ref s, i, config, arena);
                    continue;
                }
                if (f.Mode == FragmentMode.Flying && f.Ticks > 8 && SimMath.Length(body.Velocity) < d.SettleSpeed)
                {
                    f.Mode = FragmentMode.Loose;
                    f.Holder = -1;
                    f.Ticks = 0;
                    events.Add(new SimEvent(s.Tick, SimEventType.FragmentLand, SimEvent.NoFighter, body.Position, Vec2.Zero, i));
                }
                s.Terrain.SetFragment(i, f);
            }
        }

        /// <summary>
        /// 던진 조각의 발사 방향과 경과 시간에서 속도를 구한다. 이동 구간을 나눠 보며 상대 몸·지형·경계·다른 구조물 중
        /// 처음 닿는 것에서 가루가 된다(상대면 넓이에 따른 피해와 넉백). 다른 구조물이 몸을 깨웠거나(닿음) ShotMaxTicks가 지나도 가루.
        /// </summary>
        static void StepShot(ref SimState s, int slot, ref TerrainFragment f, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            ref readonly var d = ref config.Combat.Destruct;
            int self = arena.FragmentBody(slot);
            var body = PropState.At(s.Props, self);
            var velocity = body.Rotation * ShotSpeed(s, f, config);
            if (d.CursorCarry)
                velocity.Y = FighterMovement.ThrownVerticalSpeed(velocity.Y, SimConfig.Dt * f.Ticks, config);
            else
                velocity -= new Vec2(0f, d.ShotGravity * SimConfig.Dt * f.Ticks);
            // 팽창 파편(2026-12-08): 날아가는 동안 판정이 상한 없이 커진다(이 카드만 반지름 상한 0.6을 넘는다). 카드가 없으면 1배.
            float swell = ShotScale(s, f, config);
            float r = ShotRadius(f) * swell;
            var from = body.Position;
            var step = velocity * SimConfig.Dt;
            int samples = 1 + (int)(SimMath.Length(step) / SimMath.Max(0.1f, r * 0.5f));
            int target = 1 - f.Holder;
            bool end = !PropPhysics.Asleep(body, config.Combat.Props) || f.Ticks > d.ShotMaxTicks;
            int struck = -1;
            var at = from;
            var point = from;
            var normal = Vec2.Zero;
            bool closedBoundary = arena.HasBoundary && !config.Combat.Rescue.ObjectsLeave;
            var direction = SimMath.Normalize(velocity);
            // 유성화·관통 투척(2026-12-08 카드 3단계): 던진 사람의 카드로 정한다(남이 캔 파편을 주워 던져도 던진 사람 기준).
            int holder = f.Holder;
            bool own = holder == 0 || holder == 1;
            float meteor = own ? Augments.MeteorRadius(s.GetFighter(holder).Augments, config) : 0f;
            float pierce = own && Active(s, arena) && (arena.HasCells || arena.HasBreakableBoxes) ? Augments.PierceWidth(s.GetFighter(holder).Augments, config) : 0f;
            // 관통 + 유성화(2026-12-08 피드백 "마지막 벽에서 폭발"): 지형마다 터지지 않고 뚫은 지형 덩어리 수를 세어(TargetAim) 비행이 끝나는 곳에서 한 번 터진다.
            bool hold = meteor > 0f && pierce > 0f;
            int walls = hold ? PierceWallsOf(f.TargetAim) : 0;
            int lastPiece = hold ? PierceLastOf(f.TargetAim) : -1;
            int endBox = -1;
            // 다중 들기(카드 4단계): 한 번에 던진 조각들은 손에서 겹친 채 출발하므로 같은 사람이 던진 조각끼리는 닿지 않는다(예전 설정은 그대로 닿음).
            int sibling = own && Augments.HoldsMany(s.GetFighter(holder).Augments, config) ? holder : -1;
            // 투척 점멸(카드 5단계): 점멸 대기 묶음의 파편이면 처음 닿은 곳(상대·지형·경계·구조물, 관통이면 첫 벽)을 첫 충돌 후보로 남긴다.
            // 최대 비행 시간·맵 밖으로 나감은 충돌이 아니다.
            bool blink = config.Match.PowerCards && BlinkTracksShot(s, slot, holder);
            // 깨어난 몸은 이미 이동이 끝났다. 겹친 면이 있을 때만 충돌 연출을 붙인다.
            if (end && f.Ticks <= d.ShotMaxTicks)
            {
                ShotSurface(s, arena, self, sibling, from, r, closedBoundary, out point, out normal, out endBox);
                // 다른 구조물이 몸을 깨웠다(닿음).
                if (blink)
                    NoteBlinkContact(s.Tick, holder, point, direction, 0f, slot + 1, events);
            }
            for (int k = 1; k <= samples && !end; k++)
            {
                at = from + step * ((float)k / samples);
                // 유성화: 맵 밖으로 나가는 순간 비행이 끝나 맵 끝에서 터진다(보이지 않는 곳에서 비행 시간 끝에 터지지 않게).
                // 던진 상대가 경계에 박혀 터지는 것과 같은 규칙이다(카드 연결 규칙 1·6). 유성화가 없는 파편은 예전처럼 계속 난다.
                if (meteor > 0f && !InMap(at, arena))
                {
                    end = true;
                    point = new Vec2(SimMath.Clamp(at.X, -arena.HalfWidth, arena.HalfWidth), SimMath.Clamp(at.Y, -arena.HalfHeight, arena.HalfHeight));
                    normal = Vec2.Zero;
                    endBox = -1;
                    break;
                }
                // 다중 들기(카드 4단계): 함께 던진 상대(묶음 투척 중)는 같은 던지기의 조각에 맞지 않는다.
                if (target >= 0 && target < 2 && !BundledWith(s.GetFighter(target)))
                {
                    var p = s.GetFighter(target).Position;
                    float reach = config.HalfBody + r * 0.8f;
                    if (SimMath.Abs(at.X - p.X) <= reach && SimMath.Abs(at.Y - p.Y) <= reach)
                    {
                        struck = target;
                        end = true;
                        if (blink)
                            NoteBlinkContact(s.Tick, holder, at, direction, (float)k / samples, slot + 1, events);
                        break;
                    }
                }
                end = ShotSurface(s, arena, self, sibling, at, r, closedBoundary, out point, out normal, out endBox);
                if (end && blink)
                {
                    NoteBlinkContact(s.Tick, holder, point, direction, (float)k / samples, slot + 1, events);
                    blink = false;
                }
                // 지형에 닿음: 부술 수 있는 칸이면 관통은 판정 상자(반 크기 r)를 덮는 원 × 배율에 걸친 칸을 떼어 내고 계속 난다.
                // 경계·구조물에 닿거나 더 뚫지 못하면 예전처럼 가루가 된다(유성은 그 자리에서 폭발).
                if (!end || pierce <= 0f || (endBox > -2 && !arena.IsPiece(endBox)))
                    continue;
                int piece = TerrainChunk(arena, endBox <= -2 ? endBox : arena.PieceSlot(endBox));
                if (CarveCells(ref s, at, r * 1.42f * pierce, false, direction, arena, events))
                {
                    // 같은 지형 덩어리(그린 벽 하나)를 여러 번 파도 한 벽으로 센다(얇게 여러 번 떼어 내므로).
                    if (hold && piece != lastPiece)
                    {
                        walls = SimMath.Min(walls + 1, MaxPierceWalls);
                        lastPiece = piece;
                    }
                    end = ShotSurface(s, arena, self, sibling, at, r, closedBoundary, out point, out normal, out endBox);
                }
            }
            if (!end)
            {
                if (hold)
                    f.TargetAim = PackPierce(walls, lastPiece);
                ref var moving = ref PropState.Get(ref s.Props, self);
                moving.Position = at;
                moving.Velocity = velocity;
                KeepShotOutOfPhysics(ref moving, config);
                return;
            }
            f.TargetAim = 0;
            // 유성화: 비행이 끝난 곳에서 한 번(카드 연결 규칙 6 "투척물 비행 끝"): 지형·경계·구조물에 닿음, 맵 밖으로 나감, 최대 비행 시간, 상대 직격.
            // 반경은 팽창 단계·뚫은 벽 수만큼 커진다(2026-12-08 시너지).
            float blast = meteor > 0f
                ? Augments.MeteorBlastRadius(meteor, Augments.ShotStage(s.GetFighter(holder).Augments, f.Ticks, config), walls, config) : 0f;
            int blastDamage = Augments.MeteorBlastDamage(walls, config);
            if (blast > 0f && struck < 0)
                AddBlast(s.Tick, holder, point, direction, normal, blast, blastDamage, SimEvent.NoFighter, events);
            // 커진 파편은 넓이도 커진다: 타격 세기(히트스탑·연출, 상한 ShotDamageMax)와 부서지는 연출 크기에 쓴다.
            // 체력 피해는 고정값 + 팽창 단계마다 SwellStepDamage(2026-12-08 피드백).
            float area = FragmentArea(f) * swell * swell;
            if (struck >= 0)
            {
                ref var victim = ref struck == 0 ? ref s.Fighter0 : ref s.Fighter1;
                int damage = SimMath.Clamp(SimMath.RoundToInt(area * d.ShotDamagePerArea), d.ShotDamageMin, d.ShotDamageMax);
                // 박힘 규칙 경기(2026-12-03): 체력은 크기와 상관없이 고정값만 깎고, 크기로 계산한 값은 타격 세기(히트스탑·연출)로 쓴다.
                int healthDamage = config.Rules.ThrowSlamOnly ? config.Combat.FixedDamage.Fragment + ShotDamageBonus(s, f, config) : -1;
                bool hit = FighterCombat.CanBeHit(victim, config);
                if (hit)
                    FighterCombat.ProjectileHit(ref victim, struck, damage, direction, d.ShotKnockback, at, config, s.Tick, events, healthDamage);
                events.Add(new SimEvent(s.Tick, SimEventType.FragmentHit, struck, at, direction, area));
                // 유성화 직격: 직격 피해에 폭발 피해를 더한다(밀림은 직격 한 번). 맞을 수 없는 상태였으면 반경 판정만 한다.
                if (blast > 0f)
                    AddBlast(s.Tick, holder, at, direction, Vec2.Zero, blast, blastDamage, hit ? struck : SimEvent.NoFighter, events);
            }
            else
                events.Add(new SimEvent(s.Tick, SimEventType.FragmentShatter, f.Holder, point, direction, area) { SurfaceNormal = normal });
            f.Mode = FragmentMode.None;
            f.Holder = -1;
            f.VertexCount = 0;
            Park(ref s, slot, config, arena);
        }

        /// <summary>던진 조각의 판정 반지름: 꼭짓점 거리의 0.6배(납작한 조각이 모서리로 먼저 걸리지 않게), 0.15~0.6.</summary>
        static float ShotRadius(in TerrainFragment f) => SimMath.Clamp(FragmentRadius(f) * 0.6f, 0.15f, 0.6f);

        // 첫 겹침의 순서와 판정 크기는 그대로 쓰고, 맞은 도형에서 돌가루가 시작할 면만 구한다.
        // box: 지형은 상자 번호, 일반 물리 상자는 −2−원래 몸 번호, 경계·다른 구조물·없음은 −1.
        // sibling: 이 선수가 던진 다른 조각은 지나간다(다중 들기 묶음, −1이면 없음).
        static bool ShotSurface(in SimState s, ArenaDef arena, int self, int sibling, Vec2 at, float r, bool closedBoundary, out Vec2 point, out Vec2 normal, out int box)
        {
            box = TerrainCollision.FirstSolidOverlap(at, r, arena);
            if (box >= 0)
            {
                ref readonly var b = ref arena.GetBox(box);
                if (b.IsPolygon)
                    point = b.Polygon.ClosestBoundary(at, out normal);
                else
                {
                    var half = new Vec2(b.MaxX - b.MinX, b.MaxY - b.MinY) * .5f;
                    var center = new Vec2(b.MinX, b.MinY) + half;
                    point = center + ClosestBoxFace(at - center, half, out normal);
                }
                return true;
            }
            if (closedBoundary && TouchesBoundary(at, r, arena))
            {
                point = ClosestBoxFace(at, new Vec2(arena.BoundaryHalfWidth, arena.BoundaryHalfHeight), out var outward);
                normal = -outward;
                return true;
            }
            for (int i = 0; i < s.Props.Count && i < arena.DynamicPropCount; i++)
            {
                if (i == self || s.Props.IsDestroyed(i)) continue;
                if (arena.IsBoxBody(i))
                {
                    if (!BoxFace(s, arena, i, at, r, out point, out normal)) continue;
                    int source = PropState.At(s.Props, i).BoxSource;
                    box = -2 - (source == 0 ? i : source - 1);
                    return true;
                }
                if (arena.IsFragmentBody(i))
                {
                    var other = s.Terrain.GetFragment(i - arena.FragmentBody(0));
                    int mode = other.Mode;
                    if (mode == FragmentMode.None || FragmentMode.InHand(mode))
                        continue;
                    if (sibling >= 0 && mode == FragmentMode.Shot && other.Holder == sibling)
                        continue;
                }
                ref readonly var def = ref arena.GetProp(arena.DynamicProp(i));
                if (def.PlayerPassThrough)
                    continue;
                ref readonly var body = ref PropState.At(s.Props, i);
                var local = body.ToLocal(at);
                if (SimMath.Abs(local.X) <= def.HalfSize.X + r && SimMath.Abs(local.Y) <= def.HalfSize.Y + r)
                {
                    point = body.ToWorld(ClosestBoxFace(local, def.HalfSize, out var localNormal));
                    normal = PropBody.Rotate(body.Rotation, localNormal);
                    return true;
                }
            }
            point = at;
            normal = Vec2.Zero;
            return false;
        }

        static Vec2 ClosestBoxFace(Vec2 local, Vec2 half, out Vec2 normal)
        {
            if (half.X - SimMath.Abs(local.X) < half.Y - SimMath.Abs(local.Y))
            {
                normal = new Vec2(local.X < 0f ? -1f : 1f, 0f);
                return new Vec2(normal.X * half.X, SimMath.Clamp(local.Y, -half.Y, half.Y));
            }
            normal = new Vec2(0f, local.Y < 0f ? -1f : 1f);
            return new Vec2(SimMath.Clamp(local.X, -half.X, half.X), normal.Y * half.Y);
        }

        /// <summary>조각 몸 상자(가운데 center, 축 axis·normal, 반 크기 half)의 꼭짓점·변 가운데·중심 중 하나라도 막는 지형 안인지.</summary>
        static bool BoxBlocked(in SimState state, Vec2 center, Vec2 axis, Vec2 normal, Vec2 half, ArenaDef arena)
        {
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    var probe = center + axis * (half.X * .95f * i) + normal * (half.Y * .95f * j);
                    if (TerrainCollision.OverlapsSolid(probe, .02f, arena) || BoxAt(state, arena, probe, .02f)) return true;
                }
            return false;
        }

        /// <summary>점이 맵의 원래 파괴 지형 상자(부서지기 전 모양) 안인지. 원래 지형 안에 있는 조각은 구멍에 들어앉은 것이다.</summary>
        static bool InsideOriginalTerrain(ArenaDef arena, Vec2 p)
        {
            for (int i = 0; i < arena.PieceSourceCount; i++)
            {
                var b = arena.PieceSource(i);
                if (p.X > b.MinX && p.X < b.MaxX && p.Y > b.MinY && p.Y < b.MaxY)
                    return true;
            }
            return false;
        }

        /// <summary>중심에서 reach 안에 경계 사각형의 변이 있는지(경계에 닿았거나 거의 닿음).</summary>
        static bool TouchesBoundary(Vec2 position, float reach, ArenaDef arena) =>
            position.X < -arena.BoundaryHalfWidth + reach || position.X > arena.BoundaryHalfWidth - reach
            || position.Y < -arena.BoundaryHalfHeight + reach || position.Y > arena.BoundaryHalfHeight - reach;

        static bool CanHold(in FighterState f) =>
            f.HitstopTicks == 0 && (f.InMovementState || f.Action == ActionState.Charge);

        /// <summary>
        /// 든 조각을 계속 들 수 있는가. 다중 들기(2026-12-08 카드 4단계)는 상대를 든 동안·포획 돌진 중에도 들고, 히트스탑으로는 놓지 않는다
        /// (맞거나 잡히면 상태가 바뀌어 놓는다). 다중 들기가 아니면 예전 그대로다.
        /// </summary>
        static bool CanHold(in FighterState f, SimConfig config) =>
            Augments.HoldsMany(f.Augments, config)
                ? f.InMovementState || f.Action == ActionState.Charge || f.Action == ActionState.Holding || FighterCombat.CaptureLunge(f, config)
                : CanHold(f);

        /// <summary>같은 던지기로 함께 날아가는 상대인가(들려 있거나 던져진 채 묶음 표시가 남음).</summary>
        static bool BundledWith(in FighterState target) =>
            target.BundleThrown != 0 && (target.Action == ActionState.Held || target.Action == ActionState.Thrown);
    }
}
