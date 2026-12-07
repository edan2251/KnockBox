using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 시뮬레이션 전체 상태. 값 타입이라 `var snapshot = world.State;` 한 줄이 완전한 저장이다.
    /// 배열이나 참조 필드를 두지 않는다.
    /// </summary>
    [Serializable]
    public struct SimState
    {
        /// <summary>라운드 상태를 만든 뒤 진행한 Step 수.</summary>
        public int Tick;
        public SimRng Rng;
        public FighterState Fighter0;
        public FighterState Fighter1;
        public MatchState Match;
        /// <summary>구조물 강체(CP14). 라운드가 시작될 때 맵의 처음 모양으로 놓인다.</summary>
        public PropState Props;
        /// <summary>투사체 풀(CP19). 라운드가 시작될 때 비운다.</summary>
        public ProjectileState Projectiles;
        /// <summary>리워크 3단계 경기장 부분 파괴(없어진 칸·파편). 파괴 칸 맵의 라운드에서만 켜진다.</summary>
        public TerrainState Terrain;

        public readonly uint ComputeChecksum()
        {
            var h = Hasher.Create();
            Visit(ref h);
            return h.Hash;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Tick), Tick);
            v.Value("Rng.State", Rng.State);
            v.Begin(nameof(Fighter0));
            Fighter0.Visit(ref v);
            v.End();
            v.Begin(nameof(Fighter1));
            Fighter1.Visit(ref v);
            v.End();
            v.Begin(nameof(Match));
            Match.Visit(ref v);
            v.End();
            v.Begin(nameof(Props));
            Props.Visit(ref v);
            v.End();
            v.Begin(nameof(Projectiles));
            Projectiles.Visit(ref v);
            v.End();
            // 2026-12-03 무기 상태 삭제: 무기가 꺼진 경기는 원래 이 자리를 해시하지 않았으므로 체크섬이 그대로다.
            // 파괴 칸이 없는 경기(예전 기록 전부)는 지형 상태를 해시하지 않는다.
            if (Terrain.Enabled)
            {
                v.Begin(nameof(Terrain));
                Terrain.Visit(ref v);
                v.End();
            }
        }

        public readonly FighterState GetFighter(int index) => index == 0 ? Fighter0 : Fighter1;

        /// <summary>맵의 시작 칸 위에 선 파이터의 중심 위치.</summary>
        public static Vec2 SpawnCenter(SimConfig config, ArenaDef arena, int fighter) =>
            arena.SpawnFoot(fighter) + new Vec2(0f, config.HalfBody);

        /// <summary>
        /// 맵의 시작 위치로 새 라운드 상태를 만든다. 두 파이터는 서로를 바라본다.
        /// startPhase가 Fighting이면 카운트다운을 건너뛴다(시나리오와 테스트용).
        /// </summary>
        public static SimState CreateRound(SimConfig config, ArenaDef arena, uint seed, MatchPhase startPhase) =>
            CreateRound(config, arena, seed, SpawnCenter(config, arena, 0), SpawnCenter(config, arena, 1), startPhase);

        /// <summary>
        /// 맵 순환 경기(04-arena.md 6절): 시드로 맵 순서를 섞고 첫 맵의 시작 위치로 1라운드를 만든다.
        /// 맵 배열은 SimWorld에 같은 순서로 넘긴다.
        /// </summary>
        public static SimState CreateMatch(SimConfig config, ArenaDef[] arenas, uint seed, MatchPhase startPhase)
        {
            int count = RotationCount(config, arenas);
            var rotation = config.Rules.LegacyMatch && count <= ArenaRotation.PackedLimit
                ? ArenaRotation.CreatePacked(seed, count) : ArenaRotation.Create(seed, count);
            if (startPhase == MatchPhase.Lobby)
                return CreateLobby(config, arenas, seed, count > 1 ? rotation : default);
            if (startPhase == MatchPhase.Practice)
                return CreatePractice(config, arenas, seed, count > 1 ? rotation : default);
            var state = CreateRound(config, arenas[rotation.Current], seed, startPhase);
            // 맵 하나면 순환 상태를 비워 둔다(CreateRound와 같은 상태).
            if (count > 1)
                state.Match.Rotation = rotation;
            return state;
        }

        /// <summary>
        /// 로비에서 시작하는 경기(2026-11-16 게임 흐름 CP3): 경기 상태는 CreateMatch와 같고, 단계만 Lobby이며 두 선수는 로비 맵의
        /// 자기 시작 위치 위에서 떨어질 준비를 한다. 구조물은 로비 맵 기준(로비 맵에는 물리 상자가 없다). 기록 재생도 이 함수로 다시 만든다.
        /// </summary>
        internal static SimState CreateLobby(SimConfig config, ArenaDef[] arenas, uint seed, in ArenaRotation rotation)
        {
            if (!config.Match.LobbySpace) throw new InvalidOperationException("로비 단계는 로비 설정(MatchParams.LobbySpace)에서만 시작합니다.");
            var lobby = arenas[LobbyArenaIndex(config, arenas)];
            var state = CreateRound(config, arenas[rotation.Current], seed, MatchPhase.Lobby);
            state.Match.Rotation = rotation;
            PropPhysics.Init(ref state.Props, lobby, config);
            state.Terrain = TerrainDestruction.Init(lobby);
            PlaceForDrop(config, lobby, ref state.Fighter0, 0, 1, 0);
            PlaceForDrop(config, lobby, ref state.Fighter1, 1, 0, 1);
            return state;
        }

        /// <summary>
        /// 로컬 연습의 자유 공간(2026-11-30, MatchPhase.Practice): 순환 상태가 고른 경기 맵의 시작 위치에 두 선수를 세운다.
        /// 경기 상태는 CreateMatch와 같고 단계만 Practice다. 맵을 바꿀 때는 순환을 한 칸 넘긴 rotation으로 다시 만든다.
        /// </summary>
        public static SimState CreatePractice(SimConfig config, ArenaDef[] arenas, uint seed, in ArenaRotation rotation)
        {
            bool rotates = RotationCount(config, arenas) > 1;
            var state = CreateRound(config, arenas[rotates ? rotation.Current : 0], seed, MatchPhase.Practice);
            if (rotates)
                state.Match.Rotation = rotation;
            return state;
        }

        /// <summary>
        /// 결과 공간·로비의 낙하 시작: 맵의 spot번째 시작 위치 위(맵 경계 안)에 새 선수 상태를 세운다. 증강·직전 버튼은 이어 간다.
        /// 낙하가 끝나 착지하기 전까지 Arriving이다.
        /// </summary>
        /// <param name="drop">거짓이면 자리 위에 바로 선다(결과 공간의 승자: 시상대 위에서 화면만 솟아오른다).</param>
        public static void PlaceForDrop(SimConfig config, ArenaDef arena, ref FighterState f, int spot, int otherSpot, int index, bool drop = true)
        {
            var center = SpawnCenter(config, arena, spot);
            var other = SpawnCenter(config, arena, otherSpot);
            // 맵 경계 안에서 시작한다(자리 위쪽은 비워 두어야 한다).
            float top = arena.BoundaryHalfHeight - config.HalfBody - 0.5f;
            float y = drop ? SimMath.Max(center.Y, SimMath.Min(center.Y + config.Match.ResultsDropHeight, top)) : center.Y;
            var keep = f;
            f = CreateFighter(config, arena, new Vec2(center.X, y), center.X <= other.X ? 1 : -1, index);
            KeepMatchPart(ref f, keep);
            f.PrevButtons = keep.PrevButtons;
            f.Arriving = true;
        }

        /// <summary>순환하는 경기 맵 수. 결과 공간·로비 설정이면 맵 목록 끝의 그 맵들을 뺀다.</summary>
        public static int RotationCount(SimConfig config, ArenaDef[] arenas) =>
            arenas.Length - (config.Match.ResultsSpace ? 1 : 0) - (config.Match.LobbySpace ? 1 : 0);

        /// <summary>맵 목록 순서: 경기 맵(순환) → 결과 공간 맵(설정 시) → 로비 맵(설정 시).</summary>
        public static int ResultsArenaIndex(SimConfig config, ArenaDef[] arenas) =>
            config.Match.ResultsSpace ? RotationCount(config, arenas) : -1;

        public static int LobbyArenaIndex(SimConfig config, ArenaDef[] arenas) =>
            config.Match.LobbySpace ? arenas.Length - 1 : -1;

        /// <summary>시작 위치(파이터 중심)를 직접 정한다.</summary>
        public static SimState CreateRound(SimConfig config, ArenaDef arena, uint seed, Vec2 center0, Vec2 center1, MatchPhase startPhase)
        {
            // 리워크 3단계: 새 라운드는 모든 파괴 지형이 원래 모양인 상태에서 시작한다(시작 위치의 땅 찾기 전에 되돌림).
            TerrainDestruction.ResetArena(arena);
            var state = new SimState
            {
                Tick = 0,
                Rng = new SimRng(seed),
                Fighter0 = CreateFighter(config, arena, center0, center0.X <= center1.X ? 1 : -1, 0),
                Fighter1 = CreateFighter(config, arena, center1, center1.X < center0.X ? 1 : -1, 1),
            };
            state.Match.Round = 1;
            state.Match.RoundWinner = -1;
            state.Match.Set = 1;
            state.Match.Picker = -1;
            state.Match.PickedAt = -1;
            state.Match.SetPhase(startPhase);
            PropPhysics.Init(ref state.Props, arena, config);
            state.Terrain = TerrainDestruction.Init(arena);
            return state;
        }

        /// <summary>
        /// 다음 라운드: 파이터를 맵의 시작 위치로 되돌리고 체력과 상태를 초기화한다.
        /// 점수, 틱, 난수 상태는 그대로 둔다. Countdown에서 시작한다.
        /// </summary>
        public static void StartNextRound(ref SimState state, SimConfig config, ArenaDef arena)
        {
            TerrainDestruction.ResetArena(arena);
            var center0 = SpawnCenter(config, arena, 0);
            var center1 = SpawnCenter(config, arena, 1);
            // 증강(카드)은 라운드·세트를 넘어 유지한다(4.7 개정). 전투 상태는 새로 만든다.
            var keep0 = state.Fighter0;
            var keep1 = state.Fighter1;
            state.Fighter0 = CreateFighter(config, arena, center0, center0.X <= center1.X ? 1 : -1, 0);
            state.Fighter1 = CreateFighter(config, arena, center1, center1.X < center0.X ? 1 : -1, 1);
            KeepMatchPart(ref state.Fighter0, keep0);
            KeepMatchPart(ref state.Fighter1, keep1);
            ResetCardHealth(ref state, config);
            state.Match.Round++;
            state.Match.RoundWinner = -1;
            state.Match.SetPhase(MatchPhase.Countdown);
            state.Projectiles = default;
            PropPhysics.Init(ref state.Props, arena, config);
            state.Terrain = TerrainDestruction.Init(arena);
        }

        /// <summary>
        /// 파워업 카드 설정(2026-12-08): 두 선수의 체력을 보유 카드로 정한 최대 체력(거대화)으로 맞춘다. 라운드 시작, 새 경기의 카드 초기화,
        /// 경기 시작 선택이 끝날 때 부른다. 그 전 설정은 아무것도 바꾸지 않는다(기록 재현).
        /// </summary>
        public static void ResetCardHealth(ref SimState state, SimConfig config)
        {
            if (!config.Match.PowerCards)
                return;
            state.Fighter0.Health = Augments.MaxHealth(state.Fighter0.Augments, config);
            state.Fighter1.Health = Augments.MaxHealth(state.Fighter1.Augments, config);
        }

        /// <summary>파이터 상태 중 경기 끝까지 유지하는 부분(증강·카드). 라운드 시작 초기화에서 되살린다.</summary>
        public static void KeepMatchPart(ref FighterState fresh, in FighterState previous)
        {
            fresh.Augments = previous.Augments;
        }

        /// <summary>
        /// MatchEnd 뒤 새 경기: 점수를 지우고 1라운드 Countdown부터(레거시 흐름).
        /// 세트 흐름(D-052)은 증강(카드)·선택 횟수·세트스코어도 지우고 1라운드 Countdown부터.
        /// 경기 시작 선택(MatchParams.OpeningPick, 2026-12-05)을 켠 설정은 1라운드 Countdown 전에 두 선수가 차례로 1장씩 고른다(SetPick).
        /// </summary>
        public static void StartNewMatch(ref SimState state, SimConfig config, ArenaDef arena)
        {
            state.Match.EndKind = MatchEndKind.Normal;
            state.Match.WinnerSetsBeforeForfeit = 0;
            state.Match.Score0 = 0;
            state.Match.Score1 = 0;
            state.Match.Round = 0;
            if (config.Rules.LegacyMatch)
            {
                StartNextRound(ref state, config, arena);
                return;
            }
            state.Match.SetScore0 = 0;
            state.Match.SetScore1 = 0;
            state.Match.Set = 1;
            state.Match.Picks0 = 0;
            state.Match.Picks1 = 0;
            state.Match.Picker = -1;
            state.Match.PickedAt = -1;
            StartNextRound(ref state, config, arena);
            // 경기 부분을 시작 값으로(StartNextRound가 되살린 증강을 지운다).
            state.Fighter0.Augments = default;
            state.Fighter1.Augments = default;
            ResetCardHealth(ref state, config);
            state.Match.OpeningLeft = 0;
            if (config.Match.OpeningPick)
                MatchFlow.BeginOpening(ref state, config, state.Tick, null);
        }

        internal static FighterState CreateFighter(SimConfig config, ArenaDef arena, Vec2 center, int facing, int index)
        {
            ref readonly var m = ref config.Movement;
            var f = new FighterState
            {
                Position = center,
                Facing = (sbyte)facing,
                AirJumpsLeft = m.AirJumps,
                DashCharges = m.DashCharges,
                TicksSinceWall = FighterState.TimerCap,
                Health = config.Combat.MaxHealth,
                AttackId = FighterState.NoAttack,
                TicksSinceGuardPress = FighterState.TimerCap,
                Energy = config.Combat.Energy.Max,
            };
            f.GroundBox = TerrainCollision.ProbeGround(center, config.HalfBody, arena, m.GroundProbeDistance);
            f.Grounded = f.GroundBox != FighterState.NoBox;
            f.TicksSinceGrounded = f.Grounded ? 0 : FighterState.TimerCap;
            f.Action = f.Grounded ? ActionState.Idle : ActionState.Airborne;
            return f;
        }
    }
}
