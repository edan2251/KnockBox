using System;
using Knockbox.Simulation;

namespace Knockbox.Game
{
    /// <summary>
    /// 연습 봇 길찾기 격자(2026-12-07 재작성). 맵을 1칸 격자로 나눠 몸이 들어가는 칸(빈 칸)과 바로 아래가 지형인 칸(설 칸)을 지형 판정으로 표시하고,
    /// 설 칸 사이를 걷기·떨어지기(바닥이 있는 곳만)·뛰어오르기(점프 높이 안, 머리 위가 빈 곳)·건너뛰기(구덩이 너머)로 잇는다.
    /// 아래 경계까지 바닥이 없는 칸으로는 떨어지지 않는다(구덩이). 경계 밖 칸은 막힌 칸으로 본다.
    /// 지형이 부서지면(봇이 본 지형 사건) 다시 표시하되 한 번에 몇 줄씩 나눠 해 프레임 튐을 막고, 그동안은 옛 격자를 쓴다.
    /// 길은 설 칸 위 최단 경로(다익스트라, 576칸)이고 다음 경유 칸만 내준다. 맵 정의·지형 판정만 읽는다.
    /// </summary>
    public sealed class BotNavGrid
    {
        const byte Free = 1, Stand = 2;
        const int MaxDrop = 40;

        ArenaDef arena;
        SimConfig config;
        int cols, rows;
        float halfW, halfH, body;
        byte[] cells = Array.Empty<byte>(), building = Array.Empty<byte>();
        int buildRow = -1;
        bool dirty;
        int jumpRows;
        // 길 찾기 작업 공간
        float[] dist = Array.Empty<float>();
        int[] prev = Array.Empty<int>(), heap = Array.Empty<int>();
        int heapCount;

        /// <summary>격자가 한 번이라도 다 만들어졌다.</summary>
        public bool Ready { get; private set; }

        /// <summary>격자를 다 만든 횟수(검사·보고용).</summary>
        public int Builds { get; private set; }

        /// <summary>점프로 오를 수 있는 줄 수(이단 점프 포함 여부는 Bind의 airJump).</summary>
        public int JumpRows => jumpRows;

        public int Columns => cols;
        public int Rows => rows;

        /// <summary>맵·설정이 바뀌면 처음부터 다시 만든다(Step에서 나눠 만들고, 다 만들 때까지 Ready가 거짓). airJump: 이단 점프로 더 높이 오른다고 본다.</summary>
        public void Bind(ArenaDef a, SimConfig c, bool airJump)
        {
            if (a == arena && c == config)
                return;
            arena = a;
            config = c;
            cols = a.Columns;
            rows = a.Rows;
            halfW = a.HalfWidth;
            halfH = a.HalfHeight;
            body = c.HalfBody;
            int n = cols * rows;
            cells = new byte[n];
            building = new byte[n];
            dist = new float[n];
            prev = new int[n];
            heap = new int[n * 32 + 8];
            var mv = c.Movement;
            float g = Math.Max(1f, mv.RiseGravity);
            float rise = mv.JumpSpeed * mv.JumpSpeed / (2f * g);
            if (airJump && mv.AirJumps > 0)
                rise += mv.AirJumpSpeed * mv.AirJumpSpeed / (2f * g);
            jumpRows = Math.Max(1, (int)(rise - .4f));
            Ready = false;
            buildRow = 0;
            dirty = false;
        }

        /// <summary>지형이 바뀌었다: 다음 Step부터 나눠서 다시 만든다.</summary>
        public void MarkDirty() => dirty = true;

        /// <summary>나눠 만들기: 한 번에 rowsPerStep 줄.</summary>
        public void Step(int rowsPerStep)
        {
            if (arena == null)
                return;
            if (buildRow < 0 && dirty)
            {
                dirty = false;
                buildRow = 0;
            }
            if (buildRow >= 0)
                BuildRows(rowsPerStep);
        }

        void BuildRows(int count)
        {
            for (int k = 0; k < count && buildRow < rows; k++, buildRow++)
            {
                int r = buildRow;
                for (int c = 0; c < cols; c++)
                {
                    var p = Center(c, r);
                    byte v = 0;
                    if (Inside(p) && !TerrainCollision.OverlapsSolid(p, body * .92f, arena))
                    {
                        v = Free;
                        // 설 칸: 바로 아래가 지형이거나, 아래 칸에 몸이 들어가지 못할 만큼 지형이 있다(비탈·깎인 모서리, 2026-12-07 언덕·아치 맵).
                        if (TerrainCollision.OverlapsSolid(new Vec2(p.X, p.Y - .5f - .2f), .25f, arena)
                            || r > 0 && TerrainCollision.OverlapsSolid(new Vec2(p.X, p.Y - 1f), body * .92f, arena))
                            v |= Stand;
                    }
                    building[r * cols + c] = v;
                }
            }
            if (buildRow >= rows)
            {
                (cells, building) = (building, cells);
                buildRow = -1;
                Ready = true;
                Builds++;
            }
        }

        bool Inside(Vec2 p)
        {
            float w = arena.HasBoundary ? arena.BoundaryHalfWidth : halfW;
            float h = arena.HasBoundary ? arena.BoundaryHalfHeight : halfH;
            return Math.Abs(p.X) <= w - body && p.Y >= -h + body && p.Y <= h - body;
        }

        public Vec2 Center(int c, int r) => new Vec2(-halfW + c + .5f, -halfH + r + .5f);

        public int CellOf(Vec2 p, out int c, out int r)
        {
            c = Math.Min(cols - 1, Math.Max(0, (int)Math.Floor(p.X + halfW)));
            r = Math.Min(rows - 1, Math.Max(0, (int)Math.Floor(p.Y + halfH)));
            return r * cols + c;
        }

        bool IsFree(int c, int r) => c >= 0 && c < cols && r >= 0 && r < rows && (cells[r * cols + c] & Free) != 0;
        bool IsStand(int c, int r) => c >= 0 && c < cols && r >= 0 && r < rows && (cells[r * cols + c] & Stand) != 0;

        /// <summary>p 칸이나 그 아래로 처음 만나는 설 칸(옆 한 칸까지 본다). 없으면 −1.</summary>
        public int StandBelow(Vec2 p)
        {
            CellOf(p, out int c0, out int r0);
            // 몸이 아직 걸친 같은 줄의 설 칸이 먼저다(발판 끝에 선 몸을 아래 바닥에 선 것으로 보면 끝에서 오락가락한다, 2026-12-07).
            if (!IsStand(c0, r0))
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    int c = c0 + sgn;
                    if (IsStand(c, r0) && Math.Abs(Center(c, r0).X - p.X) <= .5f + body)
                        return r0 * cols + c;
                }
            for (int dc = 0; dc <= 2; dc++)
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    if (dc == 0 && sgn > 0) continue;
                    int c = c0 + sgn * dc;
                    for (int r = Math.Min(rows - 1, r0 + (dc == 0 ? 1 : 0)); r >= 0 && r >= r0 - MaxDrop; r--)
                    {
                        if (!IsFree(c, r)) break;
                        if (IsStand(c, r)) return r * cols + c;
                    }
                }
            return -1;
        }

        /// <summary>
        /// from에서 to로 가는 설 칸 경로의 다음 경유 칸 중심. 이미 같은 칸이거나 길이 없으면 거짓. cost는 경로 비용(칸 단위 근사).
        /// </summary>
        public bool NextWaypoint(Vec2 from, Vec2 to, out Vec2 waypoint, out float cost)
        {
            waypoint = to;
            cost = float.MaxValue;
            if (!Ready)
                return false;
            int start = StandBelow(from), goal = StandBelow(to);
            if (start < 0 || goal < 0)
                return false;
            if (start == goal)
            {
                cost = 0f;
                return false;
            }
            if (!Search(start, goal))
                return false;
            cost = dist[goal];
            int n = goal;
            while (prev[n] != start && prev[n] >= 0)
                n = prev[n];
            if (prev[n] < 0)
                return false;
            waypoint = Center(n % cols, n / cols);
            LastStart = start;
            LastNext = n;
            return true;
        }

        /// <summary>마지막 NextWaypoint가 고른 첫 간선(시작 칸 → 다음 칸).</summary>
        public int LastStart = -1, LastNext = -1;

        // 실제로 해 봤는데 되지 않은 간선(격자의 점프 모형과 실제 몸이 다를 때, 부서진 지형의 남은 조각 등). Now 틱까지 쓰지 않는다.
        const int MaxBans = 8;
        readonly int[] banFrom = new int[MaxBans], banTo = new int[MaxBans], banUntil = new int[MaxBans];
        int banNext;

        /// <summary>지금 틱(금지 간선의 만료 판단). 봇이 길을 찾기 전에 넣는다.</summary>
        public int Now;

        /// <summary>from → to 간선을 until 틱까지 쓰지 않는다(가장 오래된 금지를 덮어씀).</summary>
        public void Ban(int from, int to, int until)
        {
            banFrom[banNext] = from;
            banTo[banNext] = to;
            banUntil[banNext] = until;
            banNext = (banNext + 1) % MaxBans;
        }

        public void ClearBans()
        {
            Array.Clear(banUntil, 0, MaxBans);
            for (int i = 0; i < MaxBans; i++) banUntil[i] = int.MinValue;
        }

        bool Banned(int from, int to)
        {
            for (int i = 0; i < MaxBans; i++)
                if (banFrom[i] == from && banTo[i] == to && banUntil[i] > Now)
                    return true;
            return false;
        }

        /// <summary>from에서 to까지 경로 비용(길이 없으면 무한).</summary>
        public float PathCost(Vec2 from, Vec2 to)
        {
            if (!Ready) return float.MaxValue;
            int start = StandBelow(from), goal = StandBelow(to);
            if (start < 0 || goal < 0) return float.MaxValue;
            if (start == goal) return 0f;
            return Search(start, goal) ? dist[goal] : float.MaxValue;
        }

        bool Search(int start, int goal)
        {
            for (int i = 0; i < dist.Length; i++)
            {
                dist[i] = float.MaxValue;
                prev[i] = -1;
            }
            heapCount = 0;
            dist[start] = 0f;
            Push(start);
            while (heapCount > 0)
            {
                int n = Pop();
                if (n == goal)
                    return true;
                float d = dist[n];
                int c = n % cols, r = n / cols;
                // 걷기·떨어지기: 옆 칸이 설 칸이면 걷고, 아니면 걸어 나가 떨어진다(바로 아래가 막혔으면 3칸까지 더 걸어 나가 본다).
                for (int dir = -1; dir <= 1; dir += 2)
                {
                    int x1 = c + dir;
                    if (!IsFree(x1, r)) continue;
                    if (IsStand(x1, r))
                    {
                        Relax(n, r * cols + x1, d + 1f);
                        continue;
                    }
                    for (int k = 1; k <= 3; k++)
                    {
                        int x = c + dir * k;
                        if (!IsFree(x, r) || k > 1 && IsStand(x, r))
                        {
                            if (k > 1 && IsStand(x, r))
                                Relax(n, r * cols + x, d + k);
                            break;
                        }
                        bool dropped = false;
                        for (int y = r - 1; y >= 0 && y >= r - MaxDrop; y--)
                        {
                            if (!IsFree(x, y)) break;
                            if (IsStand(x, y))
                            {
                                Relax(n, y * cols + x, d + k + (r - y) * .3f);
                                dropped = true;
                                break;
                            }
                        }
                        if (dropped)
                            break;
                    }
                }
                // 뛰어오르기: 머리 위 기둥이 빈 만큼, 오른 줄에서 옆으로 3칸까지.
                for (int dy = 1; dy <= jumpRows; dy++)
                {
                    if (!IsFree(c, r + dy)) break;
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int x = c + dx, y = r + dy;
                        if (!IsStand(x, y)) continue;
                        bool clear = true;
                        for (int k = Math.Min(c, x); k <= Math.Max(c, x) && clear; k++)
                            clear = IsFree(k, y) && IsFree(k, Math.Min(rows - 1, y));
                        if (clear)
                            Relax(n, y * cols + x, d + 1.5f + dy + Math.Abs(dx) * .5f);
                    }
                }
                // 건너뛰기: 2~4칸 너머 같은 높이~2줄 아래, 한 줄 위 공중이 비었을 때.
                for (int dir = -1; dir <= 1; dir += 2)
                    for (int k = 2; k <= 4; k++)
                    {
                        int x = c + dir * k;
                        bool air = true;
                        for (int j = 1; j <= k && air; j++)
                            air = IsFree(c + dir * j, r + 1) && IsFree(c + dir * j, r);
                        if (!air) break;
                        for (int dy = 0; dy >= -2; dy--)
                            if (IsStand(x, r + dy))
                            {
                                Relax(n, (r + dy) * cols + x, d + k + 1f);
                                break;
                            }
                    }
            }
            return false;
        }

        void Relax(int from, int to, float d)
        {
            if (d >= dist[to] || Banned(from, to))
                return;
            dist[to] = d;
            prev[to] = from;
            Push(to);
        }

        void Push(int n)
        {
            if (heapCount >= heap.Length)
                return;
            int i = heapCount++;
            heap[i] = n;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (dist[heap[p]] <= dist[heap[i]]) break;
                (heap[p], heap[i]) = (heap[i], heap[p]);
                i = p;
            }
        }

        int Pop()
        {
            int top = heap[0];
            heap[0] = heap[--heapCount];
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, m = i;
                if (l < heapCount && dist[heap[l]] < dist[heap[m]]) m = l;
                if (r < heapCount && dist[heap[r]] < dist[heap[m]]) m = r;
                if (m == i) break;
                (heap[m], heap[i]) = (heap[i], heap[m]);
                i = m;
            }
            return top;
        }
    }
}
