using System.Collections.Generic;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 보로노이 칸 파괴(2026-11-26, DestructParams.Cells).
    /// - 맵 준비: 선수가 닿는 단단한 지형 전부(바깥 테두리·바닥·천장 포함)를 맞닿은 묶음(영역)으로 모은다. 같은 너비·높이로 이어진 타일 줄·덩어리는
    ///   한 영역이 되어 한 번에 보로노이로 나뉜다(칸이 타일 경계를 넘는다). 크기가 다른 상자가 직각으로 맞닿은 곳(바닥 위 벽, 모서리)은 이음매로 남긴다.
    ///   씨앗은 상자마다 칸 크기 격자에 ±30% 흔들어 두고(상자 번호·위치로 정해 두 PC가 같다), 칸 = 영역 둘레 ∩ 가까운 쪽 반평면들.
    ///   칸이 여러 상자에 걸치면 상자마다 조각(볼록 다각형)으로 나뉜다. 모양은 맵 정의, 상태에는 칸마다 손상 2비트만 둔다.
    /// - 원래 상자는 그 안의 칸이 떨어지기 전까지 충돌·그림을 맡는다(금이 가도 실루엣·충돌 그대로). 칸이 하나라도 떨어진 상자만 조각들로 바뀐다.
    /// - 행동: 1·2단 박치기와 넉백은 연출만, 3단 박치기와 던지기만 지형을 바꾼다. 금은 한 단계이고, 금 간 칸은 그 둘레를 다시 세게 치면 각도와 상관없이 떨어진다.
    /// 금 갈래 방식으로 해결하지 않은 이유(2026-11-26 리뷰): 쐐기·띠로 잘라 낸 모양은 의미 없는 삼각형·직사각형이 되고, 금 선이 게임 그림체와 맞지 않았다.
    /// </summary>
    public static partial class TerrainDestruction
    {
        /// <summary>맵 하나의 칸 수 목표 상한(상태 용량 안). 넘으면 칸을 키운다.</summary>
        const int CellBudget = 240;
        /// <summary>뚫기 통로는 몸 반 크기보다 이만큼 좁다(몸이 서 있는 바닥 칸까지 딸려 나가지 않게, 통로에 걸친 칸은 통째로 빠지므로 몸은 지나간다).</summary>
        const float CorridorInset = 0.015f;

        // 맵 준비 ---------------------------------------------------------------------------------

        sealed class CellLayout
        {
            public readonly List<ConvexPolygon> Parts = new List<ConvexPolygon>();
            public readonly List<int> PartCell = new List<int>();
            public readonly List<int> PartSource = new List<int>();
            public readonly List<int> CellRegion = new List<int>();
        }

        static ArenaDef PrepareCells(ArenaDef arena, SimConfig config, int fragments, int maxCells = TerrainState.CellCapacity)
        {
            ref readonly var d = ref config.Combat.Destruct;
            var members = new List<int>();
            float total = 0f;
            for (int i = 0; i < arena.PropBoxStart; i++)
            {
                ref readonly var b = ref arena.GetBox(i);
                if (b.Kind != TerrainKind.Solid)
                    continue;
                members.Add(i);
                total += (b.MaxX - b.MinX) * (b.MaxY - b.MinY);
            }
            if (members.Count == 0 || members.Count >= TerrainMask.Capacity / 2)
                return arena;
            var region = Regions(arena, members);
            float cellArea = SimMath.Max(d.CellArea, total / SimMath.Min(maxCells, CellBudget));
            for (int attempt = 0; attempt < 8; attempt++, cellArea *= 1.3f)
            {
                var layout = BuildCells(arena, members, region, cellArea);
                if (layout == null || layout.CellRegion.Count > maxCells || members.Count + layout.Parts.Count > TerrainMask.Capacity)
                    continue;
                return arena.WithDestructibleCells(members, layout.Parts.ToArray(), layout.PartCell.ToArray(), layout.PartSource.ToArray(),
                    layout.CellRegion.ToArray(), region, fragments);
            }
            return arena;
        }

        /// <summary>맞닿은 상자 묶음 번호(원래 지형 순서). 같은 길이의 변을 맞댄 상자끼리 묶는다(타일 줄·타일 덩어리).</summary>
        static int[] Regions(ArenaDef arena, List<int> members)
        {
            int n = members.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (!Continues(arena.GetBox(members[i]), arena.GetBox(members[j])))
                        continue;
                    int a = Find(i), b = Find(j);
                    if (a != b) parent[SimMath.Max(a, b)] = SimMath.Min(a, b);
                }
            }
            var label = new int[n];
            var map = new int[n];
            for (int i = 0; i < n; i++) map[i] = -1;
            int next = 0;
            for (int i = 0; i < n; i++)
            {
                int root = Find(i);
                if (map[root] < 0) map[root] = next++;
                label[i] = map[root];
            }
            return label;
        }

        /// <summary>
        /// 두 상자가 이어진 한 지형인가: 겹치거나, 맞댄 변이 두 상자의 그 방향 길이 중 긴 쪽의 90% 이상(같은 너비·높이로 이어진 타일).
        /// 짧은 상자가 긴 상자 위에 직각으로 선 곳(바닥 위 벽, 테두리 모서리)은 이음매로 남긴다.
        /// </summary>
        static bool Continues(in ArenaBox a, in ArenaBox b)
        {
            float ox = SimMath.Min(a.MaxX, b.MaxX) - SimMath.Max(a.MinX, b.MinX);
            float oy = SimMath.Min(a.MaxY, b.MaxY) - SimMath.Max(a.MinY, b.MinY);
            if (ox < -0.01f || oy < -0.01f)
                return false;
            if (ox > 0.01f && oy > 0.01f)
                return true;
            if (SimMath.Abs(ox) <= 0.01f && oy > 0.05f)
                return oy >= 0.9f * SimMath.Max(a.MaxY - a.MinY, b.MaxY - b.MinY);
            if (SimMath.Abs(oy) <= 0.01f && ox > 0.05f)
                return ox >= 0.9f * SimMath.Max(a.MaxX - a.MinX, b.MaxX - b.MinX);
            return false;
        }

        static CellLayout BuildCells(ArenaDef arena, List<int> members, int[] region, float cellArea)
        {
            var layout = new CellLayout();
            float cs = SimMath.Sqrt(cellArea);
            int regions = 0;
            foreach (int r in region) regions = SimMath.Max(regions, r + 1);
            var a = new Vec2[Buffer];
            var b = new Vec2[Buffer];
            var c = new Vec2[Buffer];
            var e = new Vec2[Buffer];
            var seeds = new List<Vec2>();
            var inRegion = new List<int>();
            for (int r = 0; r < regions; r++)
            {
                inRegion.Clear();
                seeds.Clear();
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                for (int m = 0; m < members.Count; m++)
                {
                    if (region[m] != r)
                        continue;
                    inRegion.Add(m);
                    ref readonly var mb = ref arena.GetBox(members[m]);
                    minX = SimMath.Min(minX, mb.MinX); minY = SimMath.Min(minY, mb.MinY);
                    maxX = SimMath.Max(maxX, mb.MaxX); maxY = SimMath.Max(maxY, mb.MaxY);
                }
                for (int k = 0; k < inRegion.Count; k++)
                    AddSeeds(arena, members, inRegion, k, cs, seeds);
                if (seeds.Count == 0)
                    return null;
                // 씨앗마다 가까운 씨앗부터 이등분선으로 자른다(멀리 있는 씨앗은 자를 수 없으면 건너뜀).
                var keys = new float[seeds.Count];
                var order = new int[seeds.Count];
                for (int i = 0; i < seeds.Count; i++)
                {
                    for (int j = 0; j < seeds.Count; j++) { keys[j] = (seeds[j] - seeds[i]).LengthSquared; order[j] = j; }
                    System.Array.Sort(keys, order);
                    a[0] = new Vec2(minX - 0.5f, minY - 0.5f);
                    a[1] = new Vec2(maxX + 0.5f, minY - 0.5f);
                    a[2] = new Vec2(maxX + 0.5f, maxY + 0.5f);
                    a[3] = new Vec2(minX - 0.5f, maxY + 0.5f);
                    int n = 4;
                    float reach2 = MaxDistanceSq(a, n, seeds[i]);
                    for (int q = 0; q < order.Length && n >= 3; q++)
                    {
                        int j = order[q];
                        if (j == i)
                            continue;
                        var dv = seeds[j] - seeds[i];
                        if (dv.LengthSquared > 4f * reach2)
                            break;
                        n = Cleanup(b, Clip(a, n, dv, (seeds[j].LengthSquared - seeds[i].LengthSquared) * 0.5f, b));
                        var swap = a; a = b; b = swap;
                        reach2 = MaxDistanceSq(a, n, seeds[i]);
                    }
                    if (n < 3)
                        continue;
                    float cMinX = float.MaxValue, cMinY = float.MaxValue, cMaxX = float.MinValue, cMaxY = float.MinValue;
                    for (int k = 0; k < n; k++)
                    {
                        cMinX = SimMath.Min(cMinX, a[k].X); cMinY = SimMath.Min(cMinY, a[k].Y);
                        cMaxX = SimMath.Max(cMaxX, a[k].X); cMaxY = SimMath.Max(cMaxY, a[k].Y);
                    }
                    int cell = layout.CellRegion.Count;
                    bool any = false;
                    foreach (int m in inRegion)
                    {
                        ref readonly var mb = ref arena.GetBox(members[m]);
                        if (mb.MaxX <= cMinX || mb.MinX >= cMaxX || mb.MaxY <= cMinY || mb.MinY >= cMaxY)
                            continue;
                        // 상자 ∩ 칸(볼록 ∩ 볼록): 칸의 변마다 안쪽만 남긴다.
                        int k = SourcePoints(mb, c);
                        for (int v = 0; v < n && k >= 3; v++)
                        {
                            var p0 = a[v];
                            var edge = a[(v + 1) % n] - p0;
                            var outward = new Vec2(edge.Y, -edge.X);
                            k = Cleanup(e, Clip(c, k, outward, Vec2.Dot(outward, p0), e));
                            var t = c; c = e; e = t;
                        }
                        if (k < 3)
                            continue;
                        for (int v = 0; v < k; v++) c[v] = TerrainFixed.Snap(c[v]);
                        k = Cleanup(c, k);
                        if (k < 3 || Area(c, k) < 1e-3f)
                            continue;
                        var pts = new Vec2[k];
                        Copy(c, k, pts);
                        ConvexPolygon polygon;
                        try { polygon = new ConvexPolygon(pts); }
                        catch (System.ArgumentException) { continue; }
                        layout.Parts.Add(polygon);
                        layout.PartCell.Add(cell);
                        layout.PartSource.Add(m);
                        any = true;
                    }
                    if (any)
                        layout.CellRegion.Add(r);
                }
            }
            return layout;
        }

        /// <summary>
        /// 상자 하나의 씨앗: 칸 크기 격자(가로 round(너비 ÷ 칸), 세로 round(높이 ÷ 칸))에 ±30% 흔든다. 앞선 상자와 겹친 자리는 건너뛴다(겹친 상자에 씨앗이 몰리지 않게).
        /// 씨앗이 하나도 없으면 상자 가운데.
        /// </summary>
        static void AddSeeds(ArenaDef arena, List<int> members, List<int> inRegion, int k, float cs, List<Vec2> seeds)
        {
            int boxIndex = members[inRegion[k]];
            ref readonly var b = ref arena.GetBox(boxIndex);
            float w = b.MaxX - b.MinX, h = b.MaxY - b.MinY;
            int cols = SimMath.Max(1, SimMath.RoundToInt(w / cs));
            int rows = SimMath.Max(1, SimMath.RoundToInt(h / cs));
            float cw = w / cols, ch = h / rows;
            uint seed = (2166136261u ^ (uint)(boxIndex * 7919 + 17)) * 16777619u;
            seed = (seed ^ (uint)TerrainFixed.ToWorld(b.MinX)) * 16777619u;
            seed = (seed ^ (uint)TerrainFixed.ToWorld(b.MinY)) * 16777619u;
            bool added = false;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    float jx = (Next01(ref seed) - 0.5f) * 0.6f * cw;
                    float jy = (Next01(ref seed) - 0.5f) * 0.6f * ch;
                    var at = new Vec2(b.MinX + (c + 0.5f) * cw + jx, b.MinY + (r + 0.5f) * ch + jy);
                    if (b.IsPolygon && !b.Polygon.Contains(at))
                        continue;
                    if (InsideEarlier(arena, members, inRegion, k, at))
                        continue;
                    seeds.Add(at);
                    added = true;
                }
            }
            var center = new Vec2((b.MinX + b.MaxX) * 0.5f, (b.MinY + b.MaxY) * 0.5f);
            if (!added && !InsideEarlier(arena, members, inRegion, k, center))
                seeds.Add(center);
        }

        static bool InsideEarlier(ArenaDef arena, List<int> members, List<int> inRegion, int k, Vec2 at)
        {
            for (int q = 0; q < k; q++)
            {
                ref readonly var o = ref arena.GetBox(members[inRegion[q]]);
                if (at.X > o.MinX && at.X < o.MaxX && at.Y > o.MinY && at.Y < o.MaxY && (!o.IsPolygon || o.Polygon.Contains(at)))
                    return true;
            }
            return false;
        }

        static float Next01(ref uint s)
        {
            s = s * 1664525u + 1013904223u;
            return (s >> 8) * (1f / 16777216f);
        }

        // 상태 맞추기 -----------------------------------------------------------------------------

        /// <summary>
        /// 칸 손상으로 원래 상자·조각 자리의 있음/없음을 맞춘다(모양은 바뀌지 않는다). 상자 안의 칸이 하나라도 떨어졌으면 그 상자 대신
        /// 살아 있는 조각들이, 아니면 원래 상자가 충돌·그림을 맡는다. 금만 간 칸은 실루엣·충돌을 바꾸지 않는다.
        /// </summary>
        static void ApplyCells(in TerrainState t, ArenaDef arena)
        {
            // 같은 손상이면 다시 계산하지 않는다(매 Step 시작·끝에 불린다).
            bool same = arena.AppliedCellsValid && arena.AppliedCellsEnabled == t.Enabled;
            for (int i = 0; i < arena.AppliedCellWords.Length && same; i++)
                same = arena.AppliedCellWords[i] == t.CellWord(i);
            if (same)
                return;
            arena.AppliedCellsValid = true;
            arena.AppliedCellsEnabled = t.Enabled;
            for (int i = 0; i < arena.AppliedCellWords.Length; i++)
                arena.AppliedCellWords[i] = t.CellWord(i);
            var mask = default(TerrainMask);
            uint total = 2166136261u;
            for (int s = 0; s < arena.PieceSourceCount; s++)
            {
                int count = arena.SourcePartCount(s);
                bool switched = false;
                for (int k = 0; k < count && t.Enabled && !switched; k++)
                    switched = t.GetCell(arena.PartCell(arena.SourcePart(s, k))) == TerrainState.CellRemoved;
                if (switched)
                    mask.Set(s);
                total = (total ^ (switched ? 2u : 1u)) * 16777619u;
                for (int k = 0; k < count; k++)
                {
                    int part = arena.SourcePart(s, k);
                    bool removed = t.Enabled && t.GetCell(arena.PartCell(part)) == TerrainState.CellRemoved;
                    if (!switched || removed)
                        mask.Set(arena.PartSlot(part));
                    if (switched)
                        total = (total ^ (removed ? 4u : 3u)) * 16777619u;
                }
            }
            arena.Removed = mask;
            arena.SetPieceShapeKey(total);
        }

        static ConvexPolygon PartPolygon(ArenaDef arena, int part) => arena.GetBox(arena.PartBox(part)).Polygon;

        static float DistanceTo(ConvexPolygon poly, Vec2 p)
        {
            if (poly.Contains(p))
                return 0f;
            return SimMath.Length(poly.ClosestBoundary(p) - p);
        }

        /// <summary>칸(조각들)까지의 거리.</summary>
        static float CellDistance(ArenaDef arena, int cell, Vec2 p)
        {
            float best = float.MaxValue;
            int first = arena.CellPartFirst(cell), end = first + arena.CellPartCount(cell);
            for (int k = first; k < end; k++)
            {
                var poly = PartPolygon(arena, k);
                // 둘레 상자로 먼저 거른다.
                float dx = SimMath.Max(0f, SimMath.Max(poly.Min.X - p.X, p.X - poly.Max.X));
                float dy = SimMath.Max(0f, SimMath.Max(poly.Min.Y - p.Y, p.Y - poly.Max.Y));
                if (dx * dx + dy * dy >= best * best)
                    continue;
                best = SimMath.Min(best, DistanceTo(poly, p));
            }
            return best;
        }

        static float CellAreaOf(ArenaDef arena, int cell, Scratch sc)
        {
            float area = 0f;
            int first = arena.CellPartFirst(cell), end = first + arena.CellPartCount(cell);
            for (int k = first; k < end; k++)
            {
                int n = SourcePoints(arena.GetBox(arena.PartBox(k)), sc.H);
                area += Area(sc.H, n);
            }
            return area;
        }

        /// <summary>칸 조각들의 볼록 껍질(떨어진 조각 모양). dst에 반시계로 쓴다.</summary>
        static int CellHull(ArenaDef arena, int cell, Vec2[] dst)
        {
            var pts = new List<Vec2>();
            int first = arena.CellPartFirst(cell), end = first + arena.CellPartCount(cell);
            for (int k = first; k < end; k++)
            {
                var poly = PartPolygon(arena, k);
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

        // 충격 ------------------------------------------------------------------------------------

        /// <summary>
        /// 칸 맵의 충격. 3단 박치기·던져진 몸만 여기 온다(1·2단·넉백은 Impact가 연출만 내고 끝낸다). slot은 처음 닿은 자리(원래 상자 또는 조각),
        /// p는 맞은 점, into는 지형 안쪽, dir은 진행 방향, center는 몸 가운데.
        /// 2026-11-26 개편: 금(숨은 상태)이 없다. 센 충격은 매번 눈에 보이게 칸을 떼어 내고, 보이는 모양이 곧 상태다.
        /// - 거의 정면이고, 얇거나(통로 안 이어진 두께 ThinPierce 이하) 맞은 점 CellWeakRadius 안에 이미 떨어진 칸이 있으면(패인 자리)
        ///   몸 통로(몸보다 조금 좁은 띠)에 걸친 칸을 PierceDepth까지 떼어 내 길을 연다.
        /// - 아니면 패임: 맞은 칸과, 띠(3단은 몸 통로, 던지기는 PierceHalfWidth) 안 깊이 CellDentDepth에 칸 넓이의 40% 이상이 든 칸.
        ///   그래서 두꺼운 기둥은 첫 충격에 패이고, 같은 자리 두 번째 정면 충격에 뚫린다.
        /// - 던지기 칸은 큰 조각(칸 모양), 나머지와 3단은 부스러기.
        /// </summary>
        static bool CellImpact(ref SimState s, int index, int kind, int role, int slot, Vec2 p, Vec2 into, Vec2 dir, Vec2 center, Vec2 velocity,
            SimConfig config, ArenaDef arena, SimEventBuffer events, Scratch sc, out bool opened, float pierceWidth = 0f, BoxCut box = default)
        {
            opened = false;
            if (role != RoleOpen && role != RoleThrow)
                return false;
            ref readonly var d = ref config.Combat.Destruct;
            var world = box.World ?? arena;
            byte tint = box.World == null ? (byte)0 : TerrainFragment.BoxTint;
            int sources = arena.PieceSourceCount;
            int source = slot < sources ? slot : arena.PartSource(slot - sources);
            int region = arena.SourceRegion(source);
            int first = arena.RegionCellFirst(region), end = first + arena.RegionCellCount(region);
            float speed = SimMath.Length(velocity);
            float cos = Vec2.Dot(velocity, into) / SimMath.Max(speed, 1e-4f);
            if (index == 0) s.Terrain.Cooldown0 = ImpactCooldownTicks; else s.Terrain.Cooldown1 = ImpactCooldownTicks;

            // 맞은 칸(맞은 점 바로 안쪽에 가장 가까운 살아 있는 칸)과, 둘레에 이미 떨어진 칸이 있는지(패인 자리).
            var probe = p + into * 0.05f;
            int hit = -1;
            float best = float.MaxValue;
            bool weakened = false;
            var take = new List<int>();
            for (int c = first; c < end; c++)
            {
                if (box.Missing(s.Terrain, c))
                {
                    if (!weakened && CellDistance(arena, c, p) <= d.CellWeakRadius)
                        weakened = true;
                    continue;
                }
                float dist = CellDistance(arena, c, probe);
                if (dist < best) { best = dist; hit = c; }
            }
            if (hit < 0 || best > 0.5f)
                return false;
            take.Add(hit);
            float reach = BaseReach(kind, speed, config);
            events.Add(new SimEvent(s.Tick, SimEventType.TerrainCrack, index, box.Point(p), box.Direction(into), reach));

            var side = new Vec2(-dir.Y, dir.X);
            float mid = Vec2.Dot(side, center);
            float corridor = SimMath.Max(0.1f, config.HalfBody - CorridorInset);
            // 관통 투척(2026-12-08 카드 3단계): 통로는 몸 반 크기 × 배율(2장은 넓다), 정면에 가까우면 얇거나 패인 자리가 아니어도 뚫는다.
            if (pierceWidth > 0f)
                corridor = config.HalfBody * pierceWidth;
            float near = Vec2.Dot(dir, p) - 0.05f;
            bool thin = ConnectedThickness(arena, region, side, mid, corridor, dir, near, sc) <= d.ThinPierce;
            bool pierce = cos >= d.PierceCos && (weakened || thin || pierceWidth > 0f);
            {
                float depth = pierce ? d.PierceDepth : d.CellDentDepth;
                float w = pierce || role != RoleThrow ? corridor : d.PierceHalfWidth;
                for (int c = first; c < end; c++)
                {
                    if (box.Missing(s.Terrain, c) || take.Contains(c))
                        continue;
                    float overlap = 0f;
                    int pf = arena.CellPartFirst(c), pe = pf + arena.CellPartCount(c);
                    for (int k = pf; k < pe; k++)
                        overlap += BandOverlap(PartPolygon(arena, k), side, mid, w, dir, near, near + depth, sc);
                    // 뚫기: 통로에 조금이라도 걸친 칸 모두(통째로 빠지므로 몸이 지나감). 패임: 칸의 40% 이상이 깊이 안(뒷줄 칸까지 딸려 나가지 않게).
                    float need = pierce ? 1e-4f : 0.4f * CellAreaOf(arena, c, sc);
                    if (overlap > need)
                        take.Add(c);
                }
            }
            // 큰 칸부터: 던지기는 MaxChunks개까지 칸 모양 조각, 나머지는 부스러기.
            float removed = 0f;
            foreach (int c in take) removed += CellAreaOf(arena, c, sc);
            events.Add(new SimEvent(s.Tick, SimEventType.TerrainBreak, index, box.Point(p), box.Direction(dir), removed));
            bool chunks = role == RoleThrow;
            int spawned = 0;
            // 파편 채굴(2026-12-08 카드 2단계, 같은 날 피드백 "파괴된 만큼"): 3단이 떼어 낸 칸마다(큰 것부터, 최대 MinedShards) 부스러기 대신 그 칸 모양 조각으로 남긴다.
            // 한 비행의 파괴 기회는 한 번(SpendLaunch)이라 한 돌진에 한 번만이다.
            int mine = role == RoleOpen && (index == 0 || index == 1) ? Augments.MinedShards(s.GetFighter(index).Augments, config) : 0;
            int mineStacks = mine > 0 ? Augments.MiningStacks(s.GetFighter(index).Augments, config) : 0;
            int minedOut = 0;
            p = box.Point(p);
            dir = box.Direction(dir);
            into = box.Direction(into);
            side = box.Direction(side);
            velocity = box.Direction(velocity);
            var apex = p - dir * d.ApexBack;
            // 떼어 낼 칸을 먼저 모두 없애고 맵에 반영한 뒤 조각을 만든다(조각이 막 떨어진 이웃 칸과 겹친다고 보지 않게).
            // 작은 상자 조각(2026-12-09 0.3.0 QA 반영, 켜졌을 때만): 갈라져 남은 작은 덩어리는 파편이 된다.
            if (box.World != null)
                RemoveBoxCells(ref s, box, take, d.SmallChunkShards ? config : null, index, events, sc);
            else
            {
                foreach (int c in take) s.Terrain.SetCell(c, TerrainState.CellRemoved);
                Apply(s.Terrain, arena);
            }
            while (take.Count > 0)
            {
                int pick = 0;
                float pickArea = -1f;
                for (int q = 0; q < take.Count; q++)
                {
                    float a = CellAreaOf(arena, take[q], sc);
                    if (a > pickArea) { pickArea = a; pick = q; }
                }
                int cell = take[pick];
                take.RemoveAt(pick);
                int n = CellHull(arena, cell, sc.H);
                box.ToWorld(sc.H, n);
                if (n < 3)
                    continue;
                if (chunks && spawned < d.MaxChunks && pickArea >= d.FragmentMinArea)
                {
                    // 칸 모양 그대로(조금 줄여 이웃·구멍에 끼지 않게).
                    var c0 = Centroid(sc.H, n);
                    for (int i = 0; i < n; i++) sc.H[i] = c0 + (sc.H[i] - c0) * 0.92f;
                    // 뚫으면 진행 방향으로 날아가고, 패임이면 구멍 밖(친 쪽)으로 튀어나온다(2026-11-26: 안으로 밀려 구멍에 끼던 문제).
                    if (pierce)
                        SpawnFragment(ref s, sc.H, n, apex, velocity, index, tint, config, world, events, sc);
                    else
                    {
                        DentEjection(p, into, velocity, out var from, out var outward);
                        SpawnFragment(ref s, sc.H, n, from, outward, index, tint, config, world, events, sc);
                    }
                    spawned++;
                }
                else if (mine > 0 && pickArea >= d.FragmentMinArea)
                {
                    // 채굴 조각: 칸 모양 그대로(조금 줄임). 밀어내는 기준점을 지형 안쪽 깊이 두어 박치기한 쪽(구멍 밖) 위로 튀어나온다.
                    // 칸 자리(뚫린 구멍 안)에 두면 구멍에 끼어 멈춘 뒤 "구멍 안에서 멈춘 조각" 규칙으로 곧 부서졌다(2026-12-08 피드백).
                    // 그래서 맞은 면 바로 바깥(박치기한 쪽)으로 옮겨서 만든다.
                    var c0 = Centroid(sc.H, n);
                    for (int i = 0; i < n; i++) sc.H[i] = c0 + (sc.H[i] - c0) * 0.92f;
                    // 떼어 낸 칸이 카드 장수보다 적으면(얇은 벽을 한 칸만 패는 경우) 이 칸을 맞은 면을 따라 반으로 갈라 두 조각으로 남긴다.
                    int left = 0;
                    foreach (int q in take)
                        if ((box.World == null ? CellAreaOf(arena, q, sc) : box.Layout.Area[q]) >= d.FragmentMinArea) left++;
                    int na = 0, nb = 0;
                    if (mine >= 2 && minedOut + 1 + left < mineStacks && pickArea >= 2f * d.FragmentMinArea)
                    {
                        float cut = Vec2.Dot(side, c0);
                        na = Cleanup(sc.E, Clip(sc.H, n, side, cut, sc.E));
                        nb = Cleanup(sc.F, Clip(sc.H, n, side * -1f, -cut, sc.F));
                    }
                    if (na >= 3 && nb >= 3)
                    {
                        MoveOutside(sc.E, na, p, into, minedOut++);
                        SpawnFragment(ref s, sc.E, na, p + into * 2f, Vec2.Zero, index, tint, config, world, events, sc);
                        MoveOutside(sc.F, nb, p, into, minedOut++);
                        SpawnFragment(ref s, sc.F, nb, p + into * 2f, Vec2.Zero, index, tint, config, world, events, sc);
                        mine -= 2;
                    }
                    else
                    {
                        MoveOutside(sc.H, n, p, into, minedOut++);
                        SpawnFragment(ref s, sc.H, n, p + into * 2f, Vec2.Zero, index, tint, config, world, events, sc);
                        mine--;
                    }
                }
                else
                    Debris(ref s, sc.H, n, velocity, events);
            }
            Apply(s.Terrain, world);
            var nearProbe = p + into * .3f;
            var farProbe = p + into * .7f;
            opened = !TerrainCollision.OverlapsSolid(nearProbe, .12f, world) && !TerrainCollision.OverlapsSolid(farProbe, .12f, world)
                && !BoxAt(s, world, nearProbe, .12f) && !BoxAt(s, world, farProbe, .12f);
            return true;
        }

        /// <summary>
        /// 채굴 조각을 맞은 면 바로 바깥으로 옮긴다: 조각에서 지형 쪽(into)으로 가장 깊은 점이 맞은 점 hit보다 0.1 바깥에 오게.
        /// 옆 위치(맞은 면을 따라)는 칸 그대로이고, 두 번째 조각부터는 조금씩 더 바깥이다.
        /// </summary>
        static void MoveOutside(Vec2[] pts, int n, Vec2 hit, Vec2 into, int order)
        {
            float deepest = float.MinValue;
            for (int i = 0; i < n; i++)
                deepest = SimMath.Max(deepest, Vec2.Dot(into, pts[i] - hit));
            var shift = into * -(deepest + 0.1f + 0.15f * order);
            for (int i = 0; i < n; i++)
                pts[i] += shift;
        }

        /// <summary>
        /// 맞은 점(진행 방향 위치 near)부터 몸 통로(옆 mid ± w) 안에서 이어진 지형 두께. 같은 영역 상자들의 통로 안 구간을 이어 붙여 잰다
        /// (타일 여러 개로 된 두꺼운 덩어리도 하나로 잰다).
        /// </summary>
        static float ConnectedThickness(ArenaDef arena, int region, Vec2 side, float mid, float w, Vec2 dir, float near, Scratch sc)
        {
            var lo = new List<float>();
            var hi = new List<float>();
            for (int s = 0; s < arena.PieceSourceCount; s++)
            {
                if (arena.SourceRegion(s) != region)
                    continue;
                int n = SourcePoints(arena.PieceSource(s), sc.A);
                int m = Cleanup(sc.B, Clip(sc.A, n, side, mid + w, sc.B));
                m = m >= 3 ? Cleanup(sc.C, Clip(sc.B, m, -side, -(mid - w), sc.C)) : 0;
                if (m < 3)
                    continue;
                float a = float.MaxValue, b = float.MinValue;
                for (int i = 0; i < m; i++)
                {
                    float t = Vec2.Dot(dir, sc.C[i]);
                    a = SimMath.Min(a, t);
                    b = SimMath.Max(b, t);
                }
                lo.Add(a);
                hi.Add(b);
            }
            float reachEnd = near + 0.06f;
            bool grew = true;
            while (grew)
            {
                grew = false;
                for (int i = 0; i < lo.Count; i++)
                {
                    if (lo[i] <= reachEnd + 0.02f && hi[i] > reachEnd)
                    {
                        reachEnd = hi[i];
                        grew = true;
                    }
                }
            }
            return reachEnd - near;
        }

        /// <summary>볼록 다각형과 몸 띠(옆 mid ± w) ∩ 진행 방향 [from, to]가 겹친 넓이.</summary>
        static float BandOverlap(ConvexPolygon poly, Vec2 side, float mid, float w, Vec2 dir, float from, float to, Scratch sc)
        {
            if (poly == null)
                return 0f;
            int n = poly.Count;
            for (int i = 0; i < n; i++) sc.A[i] = poly.Point(i);
            int m = Cleanup(sc.B, Clip(sc.A, n, side, mid + w, sc.B));
            m = m >= 3 ? Cleanup(sc.C, Clip(sc.B, m, -side, -(mid - w), sc.C)) : 0;
            m = m >= 3 ? Cleanup(sc.B, Clip(sc.C, m, dir, to, sc.B)) : 0;
            m = m >= 3 ? Cleanup(sc.C, Clip(sc.B, m, -dir, -from, sc.C)) : 0;
            return m >= 3 ? Area(sc.C, m) : 0f;
        }
    }
}
