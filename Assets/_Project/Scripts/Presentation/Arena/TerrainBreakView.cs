using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 리워크 3단계 경기장 부분 파괴 표시(2026-11-25 방사형 금·물리 조각). 상태(SimState.Terrain·Props)를 읽기만 한다.
    /// - 잘린 지형 조각은 지금 모양(볼록 다각형)으로 다시 그리고, 없어진 조각 자리는 숨긴다(ArenaView).
    /// - 금: 맞은 자리마다 판정과 같은 갈래(TerrainDestruction.Rays)를 지형 안쪽에만 그린다. 지형 색을 어둡게 한 색으로,
    ///   맞은 쪽은 굵고 끝은 가늘게, 곧은 선 둘레를 조금만 들쭉날쭉하게(갈라질 선과 어긋나지 않게) 긋고, 새 금·길어진 금은 빠르게 뻗어 나간다.
    ///   금이 넉넉히 길면 맞은 점 둘레에 짧은 고리 금이 생긴다. 이미 갈라져 지형 가장자리가 된 갈래는 그리지 않는다.
    /// - 떨어진 조각은 실제 위치·회전에 잘려 나온 모양대로 그린다. 든 파편은 두 틱의 손 위치를 보간한다.
    /// 지형 그림·구조물 그림은 라운드 동안 바뀌지 않는 정의를 그리므로, 바뀌는 모양·금·조각은 이 표시가 맡는다.
    /// </summary>
    public sealed class TerrainBreakView : MonoBehaviour
    {
        // 조각 자리: 금 갈래 방식은 40, 보로노이 칸 시안은 원래 지형 + 칸(최대 TerrainMask 용량).
        const int Pieces = TerrainMask.Capacity;
        const int Impacts = TerrainState.ImpactCapacity;
        const int Fragments = TerrainState.FragmentCapacity;
        const int MaxRays = TerrainDestruction.MaxRays;
        const int Jag = 4;
        const int SegmentPool = 900;
        const float GrowSpeed = 16f;
        // 대전 배율(화면 높이 20칸)에서도 "어디를 다시 노릴지" 보이게 맞은 쪽은 굵게(2026-11-26).
        const float WidthNear = 0.11f;
        const float WidthFar = 0.035f;

        readonly SpriteRenderer[] fragmentFill = new SpriteRenderer[Fragments];
        readonly ConvexTerrainSprite[] fillShape = new ConvexTerrainSprite[Fragments];
        readonly uint[] fragmentKey = new uint[Fragments];
        readonly SpriteRenderer[] segments = new SpriteRenderer[SegmentPool];
        // 전환 연출을 따라가기 위한 이번 프레임의 기준 위치(금 마디가 붙은 지형 상자, 조각).
        readonly int[] segmentBox = new int[SegmentPool];
        readonly Vector3[] segmentBase = new Vector3[SegmentPool];
        readonly Vector3[] fragmentBase = new Vector3[Fragments];
        readonly (Vector2 Offset, Vector2 Pull)[] heldPoses = new (Vector2, Vector2)[2];
        // 빨려 들어오기(2026-12-08 카드 4단계 연출 피드백): 다중 들기 선수가 바닥·공중 조각을 주우면 그림만 원래 자리에서 손으로
        // 가속하며 날아오고(지나간 자리 줄 자국), 도착하면 잠깐 밝아진다. 상태는 줍는 틱에 이미 손에 있으므로 판정과 무관하다.
        const float FlyInBase = .07f, FlyInPerUnit = .035f, FlyInMax = .2f, FlyInMinDistance = .35f, ArriveFlash = .1f, SweepTrailLag = .04f;
        readonly Vector2[] flyFrom = new Vector2[Fragments];
        readonly float[] flyFromAngle = new float[Fragments];
        readonly float[] flyAge = new float[Fragments];
        readonly float[] flyLife = new float[Fragments];
        readonly int[] flyTick = new int[Fragments];
        // 싹쓸이로 주운 조각(그 선수의 SweepGrab 사건 틱부터 싹쓸이 판정 구간 안): 그물이 팡 뜨고 멈춘 동안 제자리에 있다가, 잡힌 자리에서
        // 그물과 같은 박자(ImpactFx.SweepRide)로 손에 끌려와 그물이 다 오므라드는 순간 닿는다.
        readonly int[] sweepTick = { -1, -1 };
        readonly float[] sweepReach = new float[2];
        readonly int[] sweptCount = new int[2];
        readonly bool[] flySwept = new bool[Fragments];
        readonly float[] flyArrived = new float[Fragments];
        // 그물이 뜬 지 몇 초에 잡혔는가(2026-12-09 싹쓸이 판정 구간: 구간 중 어느 틱에 잡혀도 같은 그물을 타고 함께 손에 닿는다).
        readonly float[] flyCaught = new float[Fragments];
        float frameDt;

        int drawingBox;
        readonly float[] shownReach = new float[Impacts];
        readonly int[] impactKey = new int[Impacts];
        readonly uint[] appliedKeys = new uint[Pieces];
        readonly Vector2[] rayDir = new Vector2[MaxRays];
        readonly Vec2[] simDir = new Vec2[MaxRays];
        readonly float[] rayLength = new float[MaxRays];
        readonly Vector2[] polygon = new Vector2[ConvexPolygon.MaxVertices + 4];
        readonly Vector2[] jag = new Vector2[Jag + 1];
        ArenaDef appliedArena;
        ArenaView appliedView;
        TerrainMask appliedMask;
        int used;

        PaletteAsset palette;

        /// <summary>이번 프레임에 그린 파편 중심과 당김을 슬라임 몸에도 적용한다.</summary>
        public (Vector2 Offset, Vector2 Pull) HeldPose(int fighter) => heldPoses[fighter];

        /// <summary>선수 holder가 tick에 싹쓸이했음을 알린다(MatchPresenter의 SweepGrab 사건). 그 틱에 주운 조각은 범위 연출에 맞춰 늦게 날아온다.</summary>
        public void MarkSweep(int holder, int tick, float reach)
        {
            if (holder != 0 && holder != 1)
                return;
            sweepTick[holder] = tick;
            sweepReach[holder] = reach;
            sweptCount[holder] = 0;
        }

        /// <summary>선수 holder의 마지막 싹쓸이로 빨려 오는 조각 수(손에 도착하는 순간 연출을 낼지 정한다).</summary>
        public int SweptCount(int holder) => holder == 0 || holder == 1 ? sweptCount[holder] : 0;

        /// <summary>이번 프레임에 그린 조각 slot의 가운데(보간된 그림 위치). 그리지 않았으면 거짓(유성 꼬리, 2026-12-08).</summary>
        public bool TryFragmentCenter(int slot, out Vector2 center)
        {
            bool shown = slot >= 0 && slot < Fragments && fragmentFill[slot] != null && fragmentFill[slot].enabled;
            center = shown ? (Vector2)fragmentBase[slot] : default;
            return shown;
        }

        /// <summary>온라인 예측에서 손에 든 파편도 그 선수 그림과 같은 거리만큼 보정한다.</summary>
        public void OffsetCarried(in TerrainState terrain, Vector2 offset0, Vector2 offset1)
        {
            for (int i = 0; i < Fragments; i++)
            {
                var f = terrain.GetFragment(i);
                if (f.CarryAim != 0 && fragmentFill[i].enabled)
                    fragmentFill[i].transform.position = fragmentBase[i] + (Vector3)(f.Holder == 0 ? offset0 : offset1);
            }
        }

        public void Setup(PaletteAsset palette, ShapeLibrary shapes)
        {
            this.palette = palette;
            for (int i = 0; i < Fragments; i++)
            {
                if (fragmentFill[i] == null)
                {
                    fragmentFill[i] = ShapeLibrary.Create(transform, $"Fragment{i}_Fill", shapes.Square, SortingLayers.Terrain, 6, palette.ink);
                    fillShape[i] = fragmentFill[i].gameObject.AddComponent<ConvexTerrainSprite>();
                }
                fragmentFill[i].enabled = false;
                flyTick[i] = -1;
            }
            for (int k = 0; k < SegmentPool; k++)
            {
                if (segments[k] == null)
                    segments[k] = ShapeLibrary.Create(transform, $"Crack_{k}", shapes.Square, SortingLayers.Terrain, 4, palette.ink);
                segments[k].enabled = false;
            }
        }

        /// <summary>지형 그림을 새로 만든 뒤(새 라운드·맵) 적용 기록을 지운다.</summary>
        public void ResetCells()
        {
            appliedArena = null;
            appliedView = null;
            appliedMask = default;
            for (int p = 0; p < Pieces; p++) appliedKeys[p] = 0;
            seamArena = null;
            for (int i = 0; i < Impacts; i++) { shownReach[i] = 0f; impactKey[i] = 0; }
            for (int i = 0; i < Fragments; i++) { fragmentKey[i] = 0; flyLife[i] = 0f; flyTick[i] = -1; }
            sweepTick[0] = sweepTick[1] = -1;
            sweptCount[0] = sweptCount[1] = 0;
        }

        public void Render(ArenaView view, ArenaDef arena, in SimState previous, in SimState current, float alpha, Color terrain, SimConfig config, float dt,
            InputFrame input0 = default, InputFrame input1 = default, Color? propColor = null)
        {
            bool pieces = arena != null && arena.PieceCount > 0;
            if (pieces)
            {
                bool fresh = arena != appliedArena || view != appliedView;
                for (int slot = 0; slot < arena.PieceCount && slot < Pieces; slot++)
                {
                    int box = arena.PieceBox(slot);
                    uint key = arena.PieceKey(slot);
                    if (fresh || key != appliedKeys[slot])
                    {
                        view.SetBoxShape(box, arena.GetBox(box));
                        appliedKeys[slot] = key;
                    }
                    bool removed = arena.Removed.Get(slot);
                    if (fresh || removed != appliedMask.Get(slot))
                        view.SetBoxVisible(box, !removed);
                }
                if (arena.HasCells && fresh)
                    OverlapParts(view, arena);
                appliedMask = arena.Removed;
                appliedArena = arena;
                appliedView = view;
            }
            used = 0;
            var crack = PaletteAsset.Scaled(terrain, 0.3f);
            bool active = (pieces || arena != null && arena.HasBreakableBoxes) && current.Terrain.Enabled;
            for (int i = 0; i < Impacts; i++)
                RenderImpact(i, active ? current.Terrain.GetImpact(i) : TerrainImpact.Empty, view, arena, crack, config, dt);
            if (active && arena.HasCells)
                RenderCellCracks(arena, current, terrain);
            for (int k = used; k < SegmentPool; k++)
                if (segments[k].enabled) segments[k].enabled = false;
            heldPoses[0] = heldPoses[1] = default;
            frameDt = dt;
            drawingBox = -1;
            for (int i = 0; i < Fragments; i++)
                RenderFragment(i, arena, previous, current, alpha, terrain, config, active, input0, input1, propColor ?? terrain);
        }

        // 금 --------------------------------------------------------------------------------------

        void RenderImpact(int index, in TerrainImpact impact, ArenaView view, ArenaDef arena, Color color, SimConfig config, float dt)
        {
            if (!impact.Alive)
            {
                shownReach[index] = 0f;
                impactKey[index] = 0;
                return;
            }
            int key = impact.X * 73856093 ^ impact.Y * 19349663 ^ impact.Seed * 83492791 ^ (impact.Source + 1);
            if (key != impactKey[index])
            {
                impactKey[index] = key;
                shownReach[index] = 0f;
            }
            float target = impact.ReachLength;
            shownReach[index] = Mathf.MoveTowards(shownReach[index], target, GrowSpeed * dt * (0.35f + target));
            float grow = target > 1e-4f ? shownReach[index] / target : 0f;
            float back = config.Combat.Destruct.ApexBack;
            int rays = TerrainDestruction.Rays(impact, back, simDir, rayLength);
            var apex = new Vector2(impact.Apex.X, impact.Apex.Y);
            for (int r = 0; r < rays; r++)
            {
                rayDir[r] = new Vector2(simDir[r].X, simDir[r].Y);
                rayLength[r] = back + (rayLength[r] - back) * grow;
            }
            for (int slot = 0; slot < arena.PieceCount && slot < Pieces; slot++)
            {
                int box = arena.PieceBox(slot);
                if (arena.Removed.Get(slot) || !SameSource(arena, slot, impact.Source) || !view.HasBoxVisual(box))
                    continue;
                int n = Polygon(arena.GetBox(box));
                drawingBox = box;
                for (int r = 0; r < rays; r++)
                    DrawRay(apex, rayDir[r], rayLength[r], n, impact.Seed * 31 + r * 7, color);
                // 가로 금(2026-11-26): 금이 넉넉히 길면 부채꼴을 가로지르는 금이 생긴다. 판정의 패임(TerrainDestruction.Crater)이
                // 이 선까지 떼어 내므로 같은 자리에 그린다(가운데 갈래부터 가로 금에 닿는 갈래 사이만).
                ref readonly var dp = ref config.Combat.Destruct;
                float reachNow = shownReach[index];
                if (reachNow >= dp.CraterMinReach * 0.8f && rays >= 3)
                {
                    var fan = new Vector2(TerrainDestruction.Direction(impact.Dir).X, TerrainDestruction.Direction(impact.Dir).Y);
                    float depth = back + reachNow * dp.CraterDepthRatio;
                    for (int r = 0; r + 1 < rays; r++)
                    {
                        float a = Vector2.Dot(rayDir[r], fan), b = Vector2.Dot(rayDir[r + 1], fan);
                        if (a <= 0.2f || b <= 0.2f) continue;
                        float da = depth / a, db = depth / b;
                        if (rayLength[r] < da || rayLength[r + 1] < db) continue;
                        var pa = apex + rayDir[r] * da;
                        var pb = apex + rayDir[r + 1] * db;
                        if (Inside(pa, n, 0.02f) || Inside(pb, n, 0.02f))
                            Segment(pa, pb, WidthFar * 1.5f, color);
                    }
                }
            }
        }

        // 보로노이 칸(2026-11-26) ----------------------------------------------------------------

        /// <summary>칸 사이 이음매 한 토막(두 칸이 맞닿은 안쪽 변). 지형 바깥 테두리 변·같은 칸 조각끼리의 변은 없다.</summary>
        struct Seam
        {
            public Vector2 A, B;
            public int CellA, CellB, Box;
            /// <summary>끝이 지형 바깥 테두리에 닿는가(그 끝은 더 띄워 실루엣이 갈라져 보이지 않게).</summary>
            public bool EdgeA, EdgeB;
        }

        readonly System.Collections.Generic.List<Seam> seams = new System.Collections.Generic.List<Seam>();
        ArenaDef seamArena;
        const float SeamWidth = 0.07f;
        const float SeamEndGap = 0.05f;
        const float SeamEdgeGap = 0.2f;

        /// <summary>조각 그림을 1.5% 키워 같은 지형 조각 사이의 머리카락 틈을 덮는다(바깥 실루엣은 눈에 띄지 않게 그대로). 판정 모양은 그대로다.</summary>
        void OverlapParts(ArenaView view, ArenaDef arena)
        {
            for (int part = 0; part < arena.PartCount; part++)
            {
                var poly = arena.GetBox(arena.PartBox(part)).Polygon;
                if (poly == null)
                    continue;
                var pts = poly.CopyPoints();
                var mid = Vec2.Zero;
                for (int i = 0; i < pts.Length; i++) mid += pts[i];
                mid = mid * (1f / pts.Length);
                for (int i = 0; i < pts.Length; i++) pts[i] = mid + (pts[i] - mid) * 1.015f;
                view.SetBoxShape(arena.PartBox(part), new ArenaBox(TerrainKind.Solid, new ConvexPolygon(pts)));
            }
        }

        /// <summary>
        /// 금(2026-11-26): 금 간 칸이 이웃 칸과 맞닿은 안쪽 이음매만 지형보다 어두운 선으로 긋는다. 지형 바깥 테두리에는 긋지 않고 선 끝을 조금 띄워
        /// 실루엣이 갈라져 보이지 않게 한다(금만 간 지형은 한 덩어리로 보인다). 떨어진 칸과 맞닿은 변은 이제 테두리이므로 긋지 않는다.
        /// </summary>
        void RenderCellCracks(ArenaDef arena, in SimState current, Color terrain)
        {
            if (seamArena != arena)
                BuildSeams(arena);
            var color = PaletteAsset.Scaled(terrain, 0.55f);
            for (int i = 0; i < seams.Count; i++)
            {
                var seam = seams[i];
                int a = current.Terrain.GetCell(seam.CellA), b = current.Terrain.GetCell(seam.CellB);
                if (a == TerrainState.CellRemoved || b == TerrainState.CellRemoved || (a == 0 && b == 0))
                    continue;
                var d = seam.B - seam.A;
                float length = d.magnitude;
                float gapA = seam.EdgeA ? SeamEdgeGap : SeamEndGap, gapB = seam.EdgeB ? SeamEdgeGap : SeamEndGap;
                if (length <= gapA + gapB + 0.04f)
                    continue;
                var dir = d / length;
                var p0 = seam.A + dir * gapA;
                var p1 = seam.B - dir * gapB;
                // 가운데를 조금 꺾어 손으로 그은 금처럼(같은 이음매는 늘 같은 모양).
                var side = new Vector2(-dir.y, dir.x);
                var bend = (p0 + p1) * 0.5f + side * ((Hash(seam.CellA * 131 + seam.CellB * 17 + i) - 0.5f) * 0.06f);
                drawingBox = seam.Box;
                Segment(p0, bend, SeamWidth, color);
                Segment(bend, p1, SeamWidth, color);
            }
        }

        /// <summary>조각 변을 0.2칸 토막으로 나눠 바깥쪽 바로 옆 점이 어느 칸 조각 안인지로 이음매를 찾는다(맵마다 한 번).</summary>
        void BuildSeams(ArenaDef arena)
        {
            seams.Clear();
            seamArena = arena;
            for (int part = 0; part < arena.PartCount; part++)
            {
                var poly = arena.GetBox(arena.PartBox(part)).Polygon;
                if (poly == null)
                    continue;
                int cell = arena.PartCell(part);
                int region = arena.CellRegion(cell);
                for (int v = 0; v < poly.Count; v++)
                {
                    var a = new Vector2(poly.Point(v).X, poly.Point(v).Y);
                    var b = new Vector2(poly.Point((v + 1) % poly.Count).X, poly.Point((v + 1) % poly.Count).Y);
                    var e = b - a;
                    float len = e.magnitude;
                    if (len < 0.05f)
                        continue;
                    var outward = new Vector2(e.y, -e.x) / len;
                    int steps = Mathf.Max(1, Mathf.CeilToInt(len / 0.2f));
                    int runOther = -2;
                    float runStart = 0f;
                    for (int k = 0; k <= steps; k++)
                    {
                        int other = -2;
                        if (k < steps)
                        {
                            float t = (k + 0.5f) / steps;
                            var probe = a + e * t + outward * 0.03f;
                            int q = FindPart(arena, region, new Vec2(probe.x, probe.y));
                            other = q < 0 ? -1 : arena.PartCell(q);
                        }
                        if (other == runOther)
                            continue;
                        float tNow = (float)k / steps;
                        if (runOther >= 0 && runOther != cell && runOther > cell)
                        {
                            var sa = a + e * runStart;
                            var sb = a + e * tNow;
                            var along = (sb - sa).normalized;
                            // 이음매 끝 너머(진행 방향으로 조금)가 지형 밖이면 그 끝은 바깥 테두리에 닿는다.
                            bool edgeA = FindPart(arena, region, new Vec2(sa.x - along.x * 0.06f, sa.y - along.y * 0.06f)) < 0;
                            bool edgeB = FindPart(arena, region, new Vec2(sb.x + along.x * 0.06f, sb.y + along.y * 0.06f)) < 0;
                            seams.Add(new Seam { A = sa, B = sb, CellA = cell, CellB = runOther, Box = arena.PartBox(part), EdgeA = edgeA, EdgeB = edgeB });
                        }
                        runOther = other;
                        runStart = tNow;
                    }
                }
            }
        }

        static int FindPart(ArenaDef arena, int region, Vec2 p)
        {
            int first = arena.RegionCellFirst(region), end = first + arena.RegionCellCount(region);
            for (int c = first; c < end; c++)
            {
                int pf = arena.CellPartFirst(c), pe = pf + arena.CellPartCount(c);
                for (int k = pf; k < pe; k++)
                {
                    var poly = arena.GetBox(arena.PartBox(k)).Polygon;
                    if (poly == null || p.X < poly.Min.X || p.X > poly.Max.X || p.Y < poly.Min.Y || p.Y > poly.Max.Y)
                        continue;
                    if (poly.Contains(p))
                        return k;
                }
            }
            return -1;
        }

        /// <summary>조각 자리가 그 원래 지형에서 나온 것인지(같은 원래 지형의 금만 그 위에 그린다).</summary>
        static bool SameSource(ArenaDef arena, int slot, int source)
        {
            if (source < 0 || source >= arena.PieceSourceCount)
                return false;
            var box = arena.GetBox(arena.PieceBox(slot));
            var src = arena.PieceSource(source);
            // 잘린 조각은 원래 지형을 넘지 않으므로 원래 지형 안에 있으면 그 지형에서 나온 것이다.
            float minX, minY, maxX, maxY;
            if (box.IsPolygon) { minX = box.Polygon.Min.X; minY = box.Polygon.Min.Y; maxX = box.Polygon.Max.X; maxY = box.Polygon.Max.Y; }
            else { minX = box.MinX; minY = box.MinY; maxX = box.MaxX; maxY = box.MaxY; }
            return minX >= src.MinX - 0.01f && maxX <= src.MaxX + 0.01f && minY >= src.MinY - 0.01f && maxY <= src.MaxY + 0.01f;
        }

        int Polygon(in ArenaBox box)
        {
            if (box.IsPolygon)
            {
                int n = Mathf.Min(box.Polygon.Count, polygon.Length);
                for (int i = 0; i < n; i++) { var p = box.Polygon.Point(i); polygon[i] = new Vector2(p.X, p.Y); }
                return n;
            }
            polygon[0] = new Vector2(box.MinX, box.MinY);
            polygon[1] = new Vector2(box.MaxX, box.MinY);
            polygon[2] = new Vector2(box.MaxX, box.MaxY);
            polygon[3] = new Vector2(box.MinX, box.MaxY);
            return 4;
        }

        /// <summary>점이 볼록 다각형 안쪽(가장자리에서 margin 이상)인지.</summary>
        bool Inside(Vector2 q, int n, float margin)
        {
            for (int i = 0; i < n; i++)
            {
                var a = polygon[i];
                var e = polygon[(i + 1) % n] - a;
                float len = e.magnitude;
                if (len < 1e-5f) continue;
                if ((e.x * (q.y - a.y) - e.y * (q.x - a.x)) / len < margin)
                    return false;
            }
            return true;
        }

        /// <summary>갈래 하나를 다각형 안쪽으로 잘라(사이러스-벡) 들쭉날쭉한 선으로 그린다. 가장자리를 따라 놓인 갈래(이미 갈라진 면)는 그리지 않는다.</summary>
        void DrawRay(Vector2 apex, Vector2 dir, float length, int n, int seed, Color color)
        {
            if (length < 0.03f)
                return;
            float t0 = 0f, t1 = length;
            for (int i = 0; i < n; i++)
            {
                var a = polygon[i];
                var e = polygon[(i + 1) % n] - a;
                // 안쪽 법선(반시계 다각형의 왼쪽).
                var inward = new Vector2(-e.y, e.x);
                float num = Vector2.Dot(apex - a, inward);
                float den = Vector2.Dot(dir, inward);
                if (Mathf.Abs(den) < 1e-6f)
                {
                    if (num < 0f) return;
                    continue;
                }
                float t = -num / den;
                if (den > 0f) t0 = Mathf.Max(t0, t); else t1 = Mathf.Min(t1, t);
                if (t0 >= t1) return;
            }
            if (t1 - t0 < 0.03f)
                return;
            var mid = apex + dir * ((t0 + t1) * 0.5f);
            if (!Inside(mid, n, 0.025f))
                return;
            var side = new Vector2(-dir.y, dir.x);
            float span = t1 - t0;
            float amplitude = Mathf.Min(0.07f, 0.025f + span * 0.03f);
            for (int k = 0; k <= Jag; k++)
            {
                float u = (float)k / Jag;
                float wobble = k == 0 || k == Jag ? 0f : (Hash(seed * 17 + k) - 0.5f) * 2f * amplitude;
                jag[k] = apex + dir * (t0 + span * u) + side * wobble;
            }
            // 그림 전용 잔금(2026-11-26): 긴 금 가운데쯤에서 짧은 가지가 한쪽으로 갈라진다(지형은 이 선으로 갈라지지 않는다).
            if (span > 0.55f)
            {
                int twigAt = Jag / 2;
                float turn = (Hash(seed * 29 + 3) > 0.5f ? 1f : -1f) * (0.45f + Hash(seed * 7 + 11) * 0.3f);
                var twigDir = new Vector2(dir.x * Mathf.Cos(turn) - dir.y * Mathf.Sin(turn), dir.x * Mathf.Sin(turn) + dir.y * Mathf.Cos(turn));
                var twigEnd = jag[twigAt] + twigDir * Mathf.Min(0.32f, span * 0.22f);
                if (Inside(twigEnd, n, 0.02f))
                    Segment(jag[twigAt], twigEnd, WidthFar * 1.2f, color);
            }
            for (int k = 0; k < Jag; k++)
            {
                // 맞은 쪽(꼭짓점에 가까운 쪽)이 굵고 끝으로 갈수록 가늘다.
                float along = (t0 + span * (k + 0.5f) / Jag) / Mathf.Max(0.2f, length);
                Segment(jag[k], jag[k + 1], Mathf.Lerp(WidthNear, WidthFar, Mathf.Clamp01(along)), color);
            }
        }

        void Segment(Vector2 a, Vector2 b, float width, Color color)
        {
            if (used >= SegmentPool)
                return;
            var sr = segments[used++];
            var d = b - a;
            float length = d.magnitude;
            if (length < 1e-4f) { sr.enabled = false; return; }
            sr.enabled = true;
            sr.color = color;
            segmentBox[used - 1] = drawingBox;
            segmentBase[used - 1] = new Vector3((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f, 0f);
            sr.transform.SetPositionAndRotation(segmentBase[used - 1], Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg));
            // 이음매가 벌어지지 않게 폭의 반만큼 겹친다.
            ShapeLibrary.SetSize(sr, length + width * 0.5f, width);
        }

        static float Hash(int x)
        {
            unchecked
            {
                uint h = (uint)x * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (h & 0xFFFF) / 65535f;
            }
        }

        // 조각 ------------------------------------------------------------------------------------

        /// <summary>
        /// 화면 전용 전환 이동(라운드 퇴장·입장)을 이번 프레임 그림에 더한다. Render 뒤 같은 프레임에 부른다.
        /// 금 마디는 붙은 지형 상자의 이동을, 떨어진 조각은 구조물 그림의 이동을 따른다(다른 것들과 함께 빠지고 들어온다).
        /// </summary>
        public void FollowTransition(ArenaView view, Vector3 propOffset)
        {
            for (int k = 0; k < used; k++)
                if (segments[k].enabled)
                    segments[k].transform.position = view.MoveWithBox(segmentBox[k], segmentBase[k]);
            for (int i = 0; i < Fragments; i++)
                if (fragmentFill[i].enabled)
                    fragmentFill[i].transform.position = fragmentBase[i] + propOffset;
        }

        static float CarryAngle(byte aim) => AimDirections.Index(aim) * (360f / AimDirections.Count);
        static float Angle(Vec2 rotation) => Mathf.Atan2(rotation.Y, rotation.X) * Mathf.Rad2Deg;
        static Vector2 ToView(Vec2 point) => new Vector2(point.X, point.Y);

        public static Color FragmentMaterialColor(Color material)
        {
            Color.RGBToHSV(material, out float h, out float s, out float v);
            var color = Color.HSVToRGB(h, s, v >= .55f ? v * .72f : v + .30f);
            color.a = material.a;
            return color;
        }

        void RenderFragment(int i, ArenaDef arena, in SimState previous, in SimState current, float alpha, Color terrain, SimConfig config, bool active,
            in InputFrame input0, in InputFrame input1, Color propColor)
        {
            var f = active && i < arena.FragmentBodyCount ? current.Terrain.GetFragment(i) : default;
            bool shown = active && f.Mode != FragmentMode.None && f.VertexCount >= 3;
            fragmentFill[i].enabled = shown;
            if (!shown)
            {
                fragmentKey[i] = 0;
                flyLife[i] = 0f;
                return;
            }
            uint key = f.ShapeKey();
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = -min;
            for (int k = 0; k < f.VertexCount; k++)
            {
                var v = f.Vertex(k);
                min = Vector2.Min(min, new Vector2(v.X, v.Y));
                max = Vector2.Max(max, new Vector2(v.X, v.Y));
            }
            var size = Vector2.Max(max - min, new Vector2(0.01f, 0.01f));
            if (key != fragmentKey[i])
            {
                var normalized = new Vector2[f.VertexCount];
                for (int k = 0; k < f.VertexCount; k++)
                {
                    var v = f.Vertex(k);
                    normalized[k] = new Vector2((v.X - min.x) / size.x - 0.5f, (v.Y - min.y) / size.y - 0.5f);
                }
                fillShape[i].SetNormalized(normalized);
            }
            Vector2 at;
            float angle;
            // 팽창 파편(2026-12-08): 던진 조각은 판정과 같은 크기 배율로 그린다(카드가 없으면 1).
            float swell = 1f;
            float glow = 0f;
            int body = arena.FragmentBody(i);
            var pf = previous.Terrain.Enabled ? previous.Terrain.GetFragment(i) : default;
            if (FragmentMode.InHand(f.Mode))
            {
                var holderNow = current.GetFighter(f.Holder);
                var holderBefore = previous.GetFighter(f.Holder);
                var now = TerrainDestruction.HandPosition(holderNow, f, config);
                var before = TerrainDestruction.HandPosition(holderBefore, f, config);
                angle = 0f;
                var pull = Vector2.zero;
                if (f.CarryAim != 0)
                {
                    float startAngle = CarryAngle(f.CarryAim);
                    if (pf.CarryAim != 0 && pf.Holder == f.Holder)
                    {
                        before = pf.CarryPosition;
                        startAngle = CarryAngle(pf.CarryAim);
                    }
                    else if (pf.Mode == FragmentMode.Loose && body < previous.Props.Count)
                    {
                        var loose = PropState.At(previous.Props, body);
                        before = loose.Position;
                        startAngle = Angle(loose.Rotation);
                    }
                    angle = Mathf.LerpAngle(startAngle, CarryAngle(f.CarryAim), alpha);
                }
                at = Vector2.LerpUnclamped(ToView(before), ToView(now), alpha);
                if (f.CarryAim == 0 && f.Mode == FragmentMode.Windup)
                {
                    // 준비 앞부분에 힘을 싣고 마지막 두 틱에 실제 발사점까지 밀어 낸다.
                    var aim = FighterCombat.AimOrMove(holderNow, f.Holder == 0 ? input0 : input1);
                    float t = Mathf.Clamp01((f.Ticks - 1f + alpha) / Mathf.Max(1, config.Combat.Destruct.ShotWindupTicks));
                    float load = Mathf.SmoothStep(0f, 1f, Mathf.Min(t / .66f, (1f - t) / .34f));
                    pull = new Vector2(aim.X, aim.Y) * load;
                    at += config.HalfBody * (-.95f * pull + Vector2.up * (.32f * load));
                    angle = holderNow.Facing * 24f * load;
                }
                var center = Vector2.LerpUnclamped(new Vector2(holderBefore.Position.X, holderBefore.Position.Y),
                    new Vector2(holderNow.Position.X, holderNow.Position.Y), alpha);
                heldPoses[f.Holder] = (at - center, pull);
                glow = FlyIn(i, f, pf, body, previous, current, config, terrain, ref at, ref angle);
            }
            else
            {
                flyLife[i] = 0f;
                var b = PropState.At(current.Props, body);
                // 방금 생긴(또는 다시 놓인) 조각은 직전 위치가 경기장 밖 쉬는 자리라 보간하지 않는다.
                bool continuous = key == fragmentKey[i] && pf.Mode != FragmentMode.None && !FragmentMode.InHand(pf.Mode) && body < previous.Props.Count;
                var a = continuous ? PropState.At(previous.Props, body) : b;
                at = Vector2.LerpUnclamped(ToView(pf.CarryAim != 0 ? pf.CarryPosition : a.Position), ToView(b.Position), alpha);
                if (f.Mode == FragmentMode.Shot)
                {
                    // 첫 틱에도 발사점에서 지금 위치까지 보간한다. 큰 조각의 그림은 더 천천히 돈다.
                    if (!config.Combat.Destruct.CursorCarry && f.Ticks == 1 && FragmentMode.InHand(pf.Mode))
                        at -= new Vector2(b.Velocity.X, b.Velocity.Y) * (SimConfig.Dt * (1f - alpha));
                    float ticks = Mathf.Lerp(pf.Mode == FragmentMode.Shot ? pf.Ticks : 0f, f.Ticks, alpha);
                    swell = Mathf.Lerp(pf.Mode == FragmentMode.Shot ? TerrainDestruction.ShotScale(previous, i, config) : 1f,
                        TerrainDestruction.ShotScale(current, i, config), alpha);
                    float spin = Mathf.Lerp(17f, 7f, Mathf.InverseLerp(.12f, 1.3f, TerrainDestruction.FragmentArea(f)));
                    angle = -(b.Rotation.X < 0f ? -1f : 1f) * spin * ticks;
                    if (config.Combat.Destruct.CursorCarry)
                        angle += pf.CarryAim != 0 ? Mathf.LerpAngle(CarryAngle(pf.CarryAim), Angle(b.Rotation), alpha) : Angle(b.Rotation);
                }
                else
                {
                    angle = Mathf.LerpAngle(pf.CarryAim != 0 ? CarryAngle(pf.CarryAim) : Angle(a.Rotation), Angle(b.Rotation), alpha);
                }
            }
            fragmentKey[i] = key;
            var rot = Quaternion.Euler(0f, 0f, angle);
            var offset = rot * (Vector3)((min + max) * (0.5f * swell));
            var tr = fragmentFill[i].transform;
            fragmentBase[i] = new Vector3(at.x, at.y, 0f) + offset;
            tr.SetPositionAndRotation(fragmentBase[i], rot);
            tr.localScale = new Vector3(size.x * swell, size.y * swell, 1f);
            bool material = f.Tint == 0 || f.Tint == TerrainFragment.BoxTint;
            var baseColor = material ? FragmentMaterialColor(f.Tint == TerrainFragment.BoxTint ? propColor : terrain)
                : f.Tint == 1 ? palette.FighterBody(0) : f.Tint == 2 ? palette.FighterBody(1) : PaletteAsset.Scaled(PaletteAsset.Neutral, .86f);
            var fill = PaletteAsset.Scaled(baseColor, i % 3 == 0 ? 0.93f : i % 3 == 1 ? 1f : 0.88f);
            fragmentFill[i].color = glow > 0f ? Color.Lerp(fill, palette.flash, glow) : fill;
        }

        /// <summary>
        /// 빨려 들어오기: 다중 들기 선수가 방금 주운 조각이면 그림 위치를 원래 자리 → 손으로 옮기고 줄 자국을 긋는다(싹쓸이로 주웠으면 그물 박자).
        /// 반환값은 도착 직후 밝힘 정도(0~1). 같은 틱을 여러 프레임 그려도 시작은 한 번만, 되감기로 줍기가 취소되면 바로 끝난다.
        /// </summary>
        float FlyIn(int i, in TerrainFragment f, in TerrainFragment pf, int body, in SimState previous, in SimState current, SimConfig config,
            Color terrain, ref Vector2 at, ref float angle)
        {
            bool picked = !FragmentMode.InHand(pf.Mode) && (pf.Mode == FragmentMode.Loose || pf.Mode == FragmentMode.Flying)
                && body < previous.Props.Count && Augments.HoldsMany(current.GetFighter(f.Holder).Augments, config);
            if (picked && flyTick[i] != current.Tick)
            {
                var from = PropState.At(previous.Props, body);
                flyTick[i] = current.Tick;
                flyFrom[i] = ToView(from.Position);
                flyFromAngle[i] = Angle(from.Rotation);
                float distance = Vector2.Distance(flyFrom[i], at);
                // 싹쓸이 판정 구간(Grip.SweepWindow)이면 구간 안 어느 틱에 주워도 그물이 끌어온 것이다. 예전 설정은 사건 틱 하나.
                int since = sweepTick[f.Holder] < 0 ? -1 : current.Tick - sweepTick[f.Holder];
                int span = config.Combat.Grip.SweepWindow ? config.Combat.Grab.ActiveTicks : 1;
                bool swept = since >= 0 && since < span;
                flySwept[i] = swept;
                flyArrived[i] = -1f;
                flyCaught[i] = swept ? since * SimConfig.Dt : 0f;
                flyAge[i] = flyCaught[i];
                flyLife[i] = swept ? ImpactFx.SweepFieldLife : distance < FlyInMinDistance ? 0f : Mathf.Min(FlyInMax, FlyInBase + distance * FlyInPerUnit);
                if (swept)
                    sweptCount[f.Holder]++;
            }
            if (flyLife[i] <= 0f)
                return 0f;
            flyAge[i] += frameDt;
            if (flySwept[i])
                return SweepIn(i, f.Holder, terrain, ref at, ref angle);
            float t = flyAge[i] / flyLife[i];
            if (t >= 1f)
            {
                float after = (flyAge[i] - flyLife[i]) / ArriveFlash;
                if (after >= 1f)
                    flyLife[i] = 0f;
                return after >= 1f ? 0f : .55f * (1f - after);
            }
            var target = at;
            float ease = t * t;
            at = Vector2.LerpUnclamped(flyFrom[i], target, ease);
            angle = Mathf.LerpAngle(flyFromAngle[i], angle, ease);
            float tailT = Mathf.Max(0f, t - .3f);
            var tail = Vector2.LerpUnclamped(flyFrom[i], target, tailT * tailT);
            var streak = Color.Lerp(terrain, palette.flash, .35f);
            streak.a = .55f;
            Segment(tail, at, .07f + .05f * t, streak);
            return 0f;
        }

        /// <summary>
        /// 싹쓸이로 주운 조각: 그물이 팡 뜨고 멈춘 동안은 주운 자리에 그대로(무엇이 범위 안이었는지 보이게), 그다음 그물과 같은
        /// 박자(SweepRide)로 손에 끌려오며 짧은 줄 자국을 남긴다. 손에 닿는 순간부터 잠깐 밝아진다(반환값).
        /// </summary>
        float SweepIn(int i, int holder, Color terrain, ref Vector2 at, ref float angle)
        {
            if (flyArrived[i] >= 0f)
            {
                float after = (flyAge[i] - flyArrived[i]) / ArriveFlash;
                if (after >= 1f)
                    flyLife[i] = 0f;
                return after >= 1f ? 0f : .55f * (1f - after);
            }
            var target = at;
            float pull = ImpactFx.SweepRide(flyAge[i], flyCaught[i]);
            if (pull >= 1f)
            {
                flyArrived[i] = flyAge[i];
                return .55f;
            }
            // 걸린 자리에서 지금 손 위치로 당긴다(손이 움직였으면 그쪽으로 늘어나며 끌려온다).
            at = Vector2.LerpUnclamped(flyFrom[i], target, pull);
            angle = Mathf.LerpAngle(flyFromAngle[i], angle, pull);
            if (pull > 0f)
            {
                var tail = Vector2.LerpUnclamped(flyFrom[i], target,
                    ImpactFx.SweepRide(Mathf.Max(flyCaught[i], flyAge[i] - SweepTrailLag), flyCaught[i]));
                var streak = Color.Lerp(terrain, palette.flash, .35f);
                streak.a = .55f;
                Segment(tail, at, .07f + .05f * pull, streak);
            }
            return 0f;
        }
    }
}
