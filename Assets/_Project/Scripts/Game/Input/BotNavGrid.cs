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
    /// 조합 동작 간선(2026-12-08): 설 칸 몇 곳(발판 끝, 안쪽은 3칸마다)에서 <see cref="BotMoveSkills"/>의 동작을 경기와 같은 이동 코드로 끝까지 돌려 보고
    /// 다른 설 칸에 내려서면 그 동작을 간선으로 더한다(기둥 위에서 대각선 이단 점프, 벽 오르기 → 벽 점프 → 이단 점프, 공중 박치기 → 이단 점프 등).
    /// 틱 예산(StepSkills)으로 나눠 돌리고, 길을 못 찾은 목표가 있으면 지금 갈 수 있는 칸 중 목표에 가까운 출발 칸부터 돌린다.
    /// 지형이 바뀌면 바뀐 범위를 지나간 출발 칸만 다시 돌린다.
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
        byte[] prevProg = Array.Empty<byte>();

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
            prevProg = new byte[n];
            BindSkills(n);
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
                RefreshSkillSources();
                (cells, building) = (building, cells);
                buildRow = -1;
                Ready = true;
                Builds++;
            }
        }

        /// <summary>선수 경계(경계가 없으면 맵) 안에 몸이 들어가는 자리인지. Bind 뒤에만 쓴다.</summary>
        public bool Inside(Vec2 p)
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
        /// a와 b 사이 모든 열에 두 높이 근처(아래 2줄 ~ 위 1줄)의 설 칸이 있다: 곧장 걸어가도 구덩이에 빠지지 않는다(2026-12-08 섬 맵).
        /// 격자가 아직 없으면 참(예전처럼 곧장 간다).
        /// </summary>
        public bool FloorBetween(Vec2 a, Vec2 b)
        {
            if (!Ready) return true;
            CellOf(a, out int ca, out int ra);
            CellOf(b, out int cb, out int rb);
            int lo = Math.Max(0, Math.Min(ra, rb) - 2), hi = Math.Min(rows - 1, Math.Max(ra, rb) + 1);
            for (int c = Math.Min(ca, cb); c <= Math.Max(ca, cb); c++)
            {
                bool floor = false;
                for (int r = lo; r <= hi && !floor; r++)
                    floor = (cells[r * cols + c] & Stand) != 0;
                if (!floor) return false;
            }
            return true;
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
            LastSkill = prevProg[n];
            return true;
        }

        /// <summary>마지막 NextWaypoint가 고른 첫 간선(시작 칸 → 다음 칸).</summary>
        public int LastStart = -1, LastNext = -1;

        /// <summary>마지막 NextWaypoint의 첫 간선이 조합 동작이면 그 프로그램 번호, 아니면 BotMoveSkills.None.</summary>
        public byte LastSkill = BotMoveSkills.None;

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
            // 길 묻기만 하는 탐색이 다음 NextWaypoint의 조합 동작 탐색 방향(focus)을 바꾸지 않게 되돌린다.
            bool hadFocus = focusActive;
            float cost = Search(start, goal) ? dist[goal] : float.MaxValue;
            focusActive = hadFocus;
            return cost;
        }

        /// <summary>start에서 갈 수 있는 칸을 다 퍼뜨렸는데 goal이 없었다: 조합 동작을 찾을 출발 칸을 goal 쪽으로 몬다.</summary>
        void NoteUnreached(int goal)
        {
            for (int i = 0; i < reached.Length; i++)
                reached[i] = dist[i] < float.MaxValue;
            focus = Center(goal % cols, goal / cols);
            focusActive = true;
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
            prevProg[start] = BotMoveSkills.None;
            Push(start);
            while (heapCount > 0)
            {
                int n = Pop();
                if (n == goal)
                {
                    focusActive = false;
                    return true;
                }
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
                // 조합 동작: 돌려 봐서 내려선 칸.
                for (int i = 0, b = n * SkillSlots; i < skillCount[n]; i++)
                {
                    int to = skillTo[b + i];
                    if ((cells[to] & Stand) != 0)
                        Relax(n, to, d + skillCost[b + i], skillProg[b + i]);
                }
            }
            NoteUnreached(goal);
            return false;
        }

        void Relax(int from, int to, float d, byte prog = BotMoveSkills.None)
        {
            if (d >= dist[to] || Banned(from, to))
                return;
            dist[to] = d;
            prev[to] = from;
            prevProg[to] = prog;
            Push(to);
        }

        // 조합 동작 간선 --------------------------------------------------------

        const int SkillSlots = 8;
        const byte Unknown = 0, Queued = 1, Done = 2;
        int[] skillTo = Array.Empty<int>();
        float[] skillCost = Array.Empty<float>();
        byte[] skillProg = Array.Empty<byte>(), skillCount = Array.Empty<byte>(), source = Array.Empty<byte>();
        // 출발 칸마다 돌려 본 동작들이 지나간 범위(지형이 바뀐 곳을 지났으면 다시 돌린다).
        float[] traceMinX = Array.Empty<float>(), traceMinY = Array.Empty<float>(), traceMaxX = Array.Empty<float>(), traceMaxY = Array.Empty<float>();
        bool[] reached = Array.Empty<bool>();
        Vec2 focus;
        bool focusActive;
        FighterState template, far;
        bool hasTemplate, sourcesKnown;
        readonly SimEventBuffer skillEvents = new SimEventBuffer(64);
        int current = -1, currentProg;
        FighterState currentStart;
        // 돌리고 있는 동작(프레임을 넘어 이어 돌린다).
        bool simActive;
        int simProg;
        BotMoveSkills.Run simRun;
        FighterState simBody;
        Vec2 simMin, simMax;
        int skillMask = BotMoveSkills.AllMasks;

        /// <summary>찾은 조합 동작 간선 수, 돌려 본 동작 수와 그 틱 합(검사·보고용).</summary>
        public int SkillEdges { get; private set; }
        public int SkillSims { get; private set; }
        public int SkillSimTicks { get; private set; }

        /// <summary>최근 길찾기에서 목표에 닿는 길이 없었다(조합 동작을 더 빨리 찾을 때).</summary>
        public bool SkillDemand => focusActive;

        /// <summary>아직 돌려 보지 않은 출발 칸 수.</summary>
        public int SkillQueued
        {
            get
            {
                int q = 0;
                for (int i = 0; i < source.Length; i++) if (source[i] == Queued) q++;
                return q;
            }
        }

        /// <summary>쓸 동작 묶음(BotMoveSkills.HopMask 등). 바뀌면 처음부터 다시 찾는다.</summary>
        public int SkillMask
        {
            get => skillMask;
            set
            {
                if (value == skillMask) return;
                skillMask = value;
                if (source.Length > 0)
                    ResetSkills();
            }
        }

        void BindSkills(int n)
        {
            skillTo = new int[n * SkillSlots];
            skillCost = new float[n * SkillSlots];
            skillProg = new byte[n * SkillSlots];
            skillCount = new byte[n];
            source = new byte[n];
            traceMinX = new float[n];
            traceMinY = new float[n];
            traceMaxX = new float[n];
            traceMaxY = new float[n];
            reached = new bool[n];
            sourcesKnown = false;
            hasTemplate = false;
            focusActive = false;
            current = -1;
            simActive = false;
            SkillEdges = SkillSims = SkillSimTicks = 0;
        }

        void ResetSkills()
        {
            Array.Clear(skillCount, 0, skillCount.Length);
            for (int i = 0; i < source.Length; i++)
                if (source[i] != Unknown) source[i] = Queued;
            current = -1;
            simActive = false;
            SkillEdges = 0;
        }

        /// <summary>동작 시뮬레이션의 몸(봇 자신의 몸을 처음 땅에 서 있을 때 한 번 복사한다: 크기·증강 등이 같다).</summary>
        public void SetTemplate(in FighterState me)
        {
            if (hasTemplate || !me.Grounded || !me.InMovementState)
                return;
            template = me;
            far = me;
            far.Position = new Vec2(1e4f, 1e4f);
            hasTemplate = true;
        }

        bool IsSource(byte[] grid, int c, int r)
        {
            bool Stands(int x) => x >= 0 && x < cols && (grid[r * cols + x] & Stand) != 0;
            return Stands(c) && (!Stands(c - 1) || !Stands(c + 1) || c % 3 == 0);
        }

        /// <summary>새 격자(building)를 쓰기 직전: 출발 칸 목록을 맞추고, 지형이 바뀐 범위를 지난 출발 칸은 다시 돌린다.</summary>
        void RefreshSkillSources()
        {
            bool first = !sourcesKnown;
            sourcesKnown = true;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            if (!first)
                for (int i = 0; i < cells.Length; i++)
                    if (cells[i] != building[i])
                    {
                        var p = Center(i % cols, i / cols);
                        minX = Math.Min(minX, p.X - 1.5f);
                        minY = Math.Min(minY, p.Y - 1.5f);
                        maxX = Math.Max(maxX, p.X + 1.5f);
                        maxY = Math.Max(maxY, p.Y + 1.5f);
                    }
            bool changed = minX <= maxX;
            if (!first && !changed)
                return;
            for (int i = 0; i < source.Length; i++)
            {
                if (!IsSource(building, i % cols, i / cols))
                {
                    source[i] = Unknown;
                    ClearEdges(i);
                    continue;
                }
                if (source[i] == Unknown)
                    source[i] = Queued;
                else if (changed && (i == current || source[i] == Done
                         && traceMinX[i] <= maxX && traceMaxX[i] >= minX && traceMinY[i] <= maxY && traceMaxY[i] >= minY))
                {
                    source[i] = Queued;
                    ClearEdges(i);
                }
            }
            current = -1;
            simActive = false;
        }

        void ClearEdges(int i)
        {
            SkillEdges -= skillCount[i];
            skillCount[i] = 0;
        }

        /// <summary>
        /// 한 틱(몸 시뮬레이션 한 틱)에 드는 시간 추정(µs, 결정론적: 지형 상자 수로만 정한다).
        /// 2026-12-08 맵 17개 실측(편집기): 상자 52개 1.0, 97개 1.4, 145개 3.4, 173개 4.2, 210개 4.8, 236개 6.7µs.
        /// </summary>
        public float SkillTickCost => arena == null ? 1f : Math.Max(1f, arena.BoxCount * .028f - .5f);

        /// <summary>
        /// 조합 동작 찾기를 약 budgetMicros µs어치 한다(SkillTickCost로 틱 수를 정하므로 벽시계를 쓰지 않는다). 동작은 틱 단위로 이어 돌린다.
        /// 격자가 다 만들어지고 봇의 몸(SetTemplate)을 받은 뒤에만 한다.
        /// </summary>
        public void StepSkills(float budgetMicros)
        {
            if (!Ready || !hasTemplate || buildRow >= 0)
                return;
            int budget = Math.Max(8, (int)(budgetMicros / SkillTickCost));
            while (budget > 0)
            {
                if (!simActive && !NextProgram())
                    return;
                int result;
                do
                {
                    result = BotMoveSkills.Advance(simProg, ref simRun, ref simBody, currentStart.Health, far, config, arena, skillEvents, ref simMin, ref simMax);
                    budget--;
                    SkillSimTicks++;
                } while (result == 0 && budget > 0);
                if (result == 0)
                    return;
                simActive = false;
                SkillSims++;
                traceMinX[current] = simMin.X;
                traceMinY[current] = simMin.Y;
                traceMaxX[current] = simMax.X;
                traceMaxY[current] = simMax.Y;
                if (result < 0)
                    continue;
                int to = StandBelow(simBody.Position);
                if (to >= 0 && to != current)
                    AddEdge(current, to, simRun.Tick / 5.5f + BotMoveSkills.Penalty(simProg), (byte)simProg);
            }
        }

        /// <summary>지금 출발 칸의 다음 동작을 시작한다(출발 칸을 다 돌렸으면 다음 출발 칸). 남은 출발 칸이 없으면 거짓.</summary>
        bool NextProgram()
        {
            while (true)
            {
                if (current < 0 && !BeginSource())
                    return false;
                int prog = currentProg++;
                if (prog >= BotMoveSkills.Count)
                {
                    source[current] = Done;
                    current = -1;
                    continue;
                }
                int kind = BotMoveSkills.Kind(prog);
                if ((kind & skillMask) == 0 || kind == BotMoveSkills.WallMask && !WallNear(current, BotMoveSkills.Direction(prog)))
                    continue;
                simActive = true;
                simProg = prog;
                simRun = default;
                simBody = currentStart;
                simMin = new Vec2(traceMinX[current], traceMinY[current]);
                simMax = new Vec2(traceMaxX[current], traceMaxY[current]);
                return true;
            }
        }

        /// <summary>from → to 조합 동작 간선의 동작 시간(틱, 없으면 −1): 실행 전 확인을 이만큼 + 여유로 끊는다.</summary>
        public int SkillTicks(int from, int to)
        {
            for (int i = 0, b = from * SkillSlots; i < skillCount[from]; i++)
                if (skillTo[b + i] == to)
                    return (int)Math.Round((skillCost[b + i] - BotMoveSkills.Penalty(skillProg[b + i])) * 5.5f);
            return -1;
        }

        /// <summary>
        /// 다음 출발 칸: 길을 못 찾은 목표가 있으면 지금 갈 수 있는 칸 중 목표에 가장 가까운 칸, 아니면 번호 순.
        /// 몸을 그 칸에 세워(몇 틱 떨어뜨려) 출발 상태를 만든다. 설 수 없으면 건너뛴다.
        /// </summary>
        bool BeginSource()
        {
            while (true)
            {
                int best = -1;
                float bestScore = float.MaxValue;
                for (int i = 0; i < source.Length; i++)
                {
                    if (source[i] != Queued) continue;
                    if (!focusActive)
                    {
                        best = i;
                        break;
                    }
                    var p = Center(i % cols, i / cols);
                    float dx = p.X - focus.X, dy = p.Y - focus.Y;
                    float score = dx * dx + dy * dy + (reached[i] ? 0f : 1e5f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = i;
                    }
                }
                if (best < 0)
                    return false;
                var start = BotMoveSkills.Rest(template, Center(best % cols, best / cols), config, arena);
                bool stood = false;
                for (int t = 0; t < 12 && !stood; t++)
                {
                    if (!BotMoveSkills.Step(ref start, default, far, config, arena, skillEvents))
                        break;
                    stood = start.Grounded && start.InMovementState && StandBelow(start.Position) == best;
                }
                traceMinX[best] = traceMaxX[best] = start.Position.X;
                traceMinY[best] = traceMaxY[best] = start.Position.Y;
                if (!stood)
                {
                    source[best] = Done;
                    continue;
                }
                start.Velocity = Vec2.Zero;
                start.PrevButtons = InputButtons.None;
                current = best;
                currentProg = 0;
                currentStart = start;
                return true;
            }
        }

        /// <summary>벽 오르기 동작을 돌릴 만한지: d 쪽 5칸 안, 점프 높이 안에 막힌 칸이 있다.</summary>
        bool WallNear(int cell, int d)
        {
            int c = cell % cols, r = cell / cols;
            for (int k = 1; k <= 5; k++)
                for (int j = 1; j <= jumpRows + 2; j++)
                {
                    int x = c + d * k, y = r + j;
                    if (x < 0 || x >= cols || y >= rows) continue;
                    if ((cells[y * cols + x] & Free) == 0) return true;
                }
            return false;
        }

        /// <summary>같은 도착 칸이면 싼 동작만 남기고, 칸이 차면 가장 비싼 간선보다 쌀 때만 바꾼다.</summary>
        void AddEdge(int from, int to, float cost, byte prog)
        {
            int b = from * SkillSlots, n = skillCount[from], worst = -1;
            for (int i = 0; i < n; i++)
            {
                if (skillTo[b + i] == to)
                {
                    if (cost < skillCost[b + i])
                    {
                        skillCost[b + i] = cost;
                        skillProg[b + i] = prog;
                    }
                    return;
                }
                if (worst < 0 || skillCost[b + i] > skillCost[b + worst]) worst = i;
            }
            if (n < SkillSlots)
            {
                skillTo[b + n] = to;
                skillCost[b + n] = cost;
                skillProg[b + n] = prog;
                skillCount[from]++;
                SkillEdges++;
            }
            else if (cost < skillCost[b + worst])
            {
                skillTo[b + worst] = to;
                skillCost[b + worst] = cost;
                skillProg[b + worst] = prog;
            }
        }

        /// <summary>from 칸에서 나가는 조합 동작 간선(검사용): 도착 칸 목록.</summary>
        public int SkillTargets(int from, int[] into)
        {
            int n = Math.Min(skillCount[from], into.Length);
            for (int i = 0; i < n; i++) into[i] = skillTo[from * SkillSlots + i];
            return n;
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
