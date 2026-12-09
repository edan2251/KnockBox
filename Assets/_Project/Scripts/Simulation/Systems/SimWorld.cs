using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 롤백·SyncTest 도구가 다루는 최소 단위. SimWorld와 테스트용 가짜 구현이 따른다.
    /// 상태는 참조로만 주고받는다: Mono는 10,000바이트 이상인 값 형식을 함수 인자로 값 그대로 넘기지 못한다(반환·ref·in은 된다).
    /// </summary>
    public interface ISimStepper
    {
        ref SimState State { get; }
        void Step(in InputFrame p1, in InputFrame p2);
        uint ComputeChecksum();
    }

    /// <summary>
    /// 고정 60틱 시뮬레이션. `입력 두 개 → 다음 상태`인 순수 함수처럼 동작한다.
    /// 상태는 State 한 필드에 모두 있고, Events는 상태가 아니다(매 Step 시작 시 비워짐).
    /// </summary>
    public sealed partial class SimWorld : ISimStepper
    {
        public SimState State;
        readonly ArenaDef[] arenas;
        readonly ArenaRotation.DeckCache arenaDeck = new ArenaRotation.DeckCache();
        /// <summary>결과 공간 맵(경기 끝 뒤 자유 조작). 설정이 켜져 있을 때 맵 목록의 마지막이며 순환에 들어가지 않는다.</summary>
        readonly ArenaDef resultsArena;
        /// <summary>로비 맵(온라인 방의 대기 공간). 설정이 켜져 있을 때 맵 목록의 마지막이며 순환에 들어가지 않는다.</summary>
        readonly ArenaDef lobbyArena;

        public SimWorld(SimConfig config, ArenaDef arena, in SimState initial, int eventCapacity = SimEventBuffer.DefaultCapacity)
            : this(config, new[] { arena }, initial, eventCapacity)
        {
        }

        /// <param name="arenas">
        /// 맵 순환 목록(CP12). 지금 맵은 State.Match.Rotation이 고른다.
        /// 결과 공간·로비 설정(MatchParams.ResultsSpace/LobbySpace)이면 경기 맵 뒤에 결과 공간 맵, 그 뒤에 로비 맵이 있다.
        /// 기록·온라인 맵 목록이 같은 배열을 그대로 쓴다.
        /// </param>
        public SimWorld(SimConfig config, ArenaDef[] arenas, in SimState initial, int eventCapacity = SimEventBuffer.DefaultCapacity)
        {
            if (arenas == null || arenas.Length == 0 || Array.IndexOf(arenas, null) >= 0)
                throw new ArgumentException("맵이 하나 이상 있어야 함", nameof(arenas));
            int rotationCount = SimState.RotationCount(config, arenas);
            if (rotationCount < 1)
                throw new ArgumentException("결과 공간·로비 설정에는 경기 맵 뒤에 그 맵들이 있어야 함", nameof(arenas));
            int count = initial.Match.Rotation.Count;
            if (count > 1 && count != rotationCount)
                throw new ArgumentException($"맵 순환 상태({count}개)와 맵 목록({rotationCount}개)이 다름", nameof(arenas));
            Config = config;
            this.arenas = arenas;
            if (config.Match.ResultsSpace)
            {
                resultsArena = arenas[SimState.ResultsArenaIndex(config, arenas)];
                // 결과 공간 물리(2026-11-20 숫자 발판)를 끈 설정(그 전 설정·검사용 조합)은 결과 공간 맵의 물리 상자를 움직이지 않는다
                // (Step의 resultsProps 조건). 숫자 몸은 화면 위 밖의 시작 자리에 그대로 있다. Main은 맵에 물리 상자가 있으면 늘 켠다.
                // 점수에 맞지 않는 숫자 몸은 로프 그래프의 '없앰' 표시로 끈다.
                if (resultsArena.HasScoreBodies && !resultsArena.HasPropGraph)
                    throw new ArgumentException("결과 공간 숫자 발판은 독립 로프로 매달아야 합니다.", nameof(arenas));
            }
            if (config.Match.LobbySpace)
            {
                lobbyArena = arenas[SimState.LobbyArenaIndex(config, arenas)];
                if (lobbyArena.PropCount != 0)
                    throw new ArgumentException("로비 맵에는 물리 상자를 두지 않습니다.", nameof(arenas));
            }
            for (int i = 0; i < arenas.Length; i++)
                arenas[i].PrepareSurfaceData();
            State = initial;
            Events = new SimEventBuffer(eventCapacity);
            PropScratch = new PropScratch();
        }

        /// <summary>
        /// 지금 라운드의 맵. 라운드가 바뀌면(RoundTransition → Countdown) 다른 맵일 수 있다.
        /// 결과 공간이 켜진 경기의 MatchEnd에서는 결과 공간 맵, Lobby 단계에서는 로비 맵이다.
        /// </summary>
        public ArenaDef Arena => InResultsSpace ? resultsArena : InLobby || InLobbyExit ? lobbyArena : arenas[State.Match.Rotation.Current];

        /// <summary>결과 공간 맵(설정이 꺼져 있으면 null).</summary>
        public ArenaDef ResultsArena => resultsArena;

        /// <summary>로비 맵(설정이 꺼져 있으면 null).</summary>
        public ArenaDef LobbyArena => lobbyArena;

        /// <summary>경기가 끝나 결과 공간에서 자유 조작하는 중(MatchEnd + 결과 공간 설정).</summary>
        public bool InResultsSpace => resultsArena != null && State.Match.Phase == MatchPhase.MatchEnd;

        /// <summary>온라인 방의 로비에서 자유 조작하는 중.</summary>
        public bool InLobby => lobbyArena != null && State.Match.Phase == MatchPhase.Lobby;

        /// <summary>로비에서 첫 경기로 나가는 전환 중(둘 다 준비한 뒤, 조작 잠김). 화면은 아직 로비 맵이다.</summary>
        public bool InLobbyExit => lobbyArena != null && State.Match.Phase == MatchPhase.LobbyExit;

        /// <summary>
        /// 자유 공간의 조작이 풀리는(준비를 받기 시작하는) 단계 틱. 결과 발표가 켜진 결과 공간은 ResultsCeremonyTicks,
        /// 로비·그 전 결과 공간은 ResultsUnlockTick.
        /// </summary>
        public int FreeSpaceUnlockTick => UnlockTick(Config.Match, !InResultsSpace);

        public static int UnlockTick(in MatchParams match, bool lobby) =>
            !lobby && match.ResultsCeremonyTicks > 0 ? match.ResultsCeremonyTicks : match.ResultsUnlockTick;

        /// <summary>점수 없이 자유롭게 움직이는 공간(결과 공간 또는 로비).</summary>
        public bool InFreeSpace => InResultsSpace || InLobby;

        /// <summary>
        /// 로컬 연습의 자유 공간(2026-11-30). 지금 경기 맵(Arena)에서 점수 없이 움직인다. 결과 공간·로비 화면과는 따로 다룬다(InFreeSpace가 아니다).
        /// </summary>
        public bool InPractice => State.Match.Phase == MatchPhase.Practice;

        /// <summary>기록·온라인 맵 목록 전체(결과 공간·로비 맵 포함).</summary>
        public int ArenaCount => arenas.Length;

        public ArenaDef GetArena(int index) => arenas[index];

        /// <summary>라운드 동안 바뀌지 않는다. RoundTransition 단계에서만 ReplaceConfig로 바꿀 수 있다.</summary>
        public SimConfig Config { get; private set; }

        public SimEventBuffer Events { get; }

        /// <summary>구조물 물리의 작업 공간(상태 아님).</summary>
        public PropScratch PropScratch { get; }

        ref SimState ISimStepper.State => ref State;

        /// <summary>
        /// RoundTransition 훅(06-match-and-tools.md 1절): 다음 라운드의 설정을 바꾼다.
        /// RoundTransition 이벤트를 받은 직후(다음 Step 전)에만 부를 수 있다.
        /// </summary>
        public void ReplaceConfig(SimConfig config)
        {
            if (State.Match.Phase != MatchPhase.RoundTransition)
                throw new InvalidOperationException($"설정은 RoundTransition 단계에서만 바꿀 수 있음(지금 {State.Match.Phase})");
            if(config==null)throw new ArgumentNullException(nameof(config));
            if(config.Match.ResultsSpace!=Config.Match.ResultsSpace||config.Match.LobbySpace!=Config.Match.LobbySpace)
                throw new InvalidOperationException("결과 공간·로비 설정은 경기 중에 바꿀 수 없음(맵 목록 구성이 달라짐)");
            Config=config;
        }

        /// <summary>혼자 로비를 공유 로비로 이어 갈 때 합의한 설정을 적용한다. 월드·장면·선수 위치는 유지한다.</summary>
        public void ConfigureSharedLobby(SimConfig config)
        {
            if (!InLobby || config == null || !config.Match.LobbySpace || config.Match.ResultsSpace != Config.Match.ResultsSpace)
                throw new InvalidOperationException("공유 로비 시작 설정은 같은 공간의 로비에서만 적용할 수 있습니다.");
            Config = config;
        }

        public void Step(in InputFrame p1, in InputFrame p2)
        {
            Events.Clear();
            ref var s = ref State;
            // 리워크 3단계: 공유 맵 정의의 없어진 칸을 이 월드의 상태로 맞춘다(예측·확정 월드가 같은 맵을 함께 쓴다).
            TerrainDestruction.Sync(s, Arena);
            s.Tick++;
            var phase = s.Match.Phase;
            s.Match.PhaseTick++;
            if (CanForfeit(s.Match, Config.Match) && (p1.Command != MatchCommand.None || p2.Command != MatchCommand.None))
            {
                int loser = p1.Command != MatchCommand.None ? 0 : 1;
                Forfeit(ref s, loser, loser == 0 ? p1.Command : p2.Command);
                return;
            }

            // 구조물은 카운트다운·싸움·KO 동안 움직인다(히트스탑과 상관없이, 09 4절).
            // 결과 공간 물리(2026-11-20 실험)가 켜진 설정은 결과 공간에서도 시작 틱부터 움직인다.
            bool resultsProps = phase == MatchPhase.MatchEnd && resultsArena != null && Config.Match.ResultsPropReleaseTick > 0
                && s.Match.PhaseTick >= Config.Match.ResultsPropReleaseTick;
            // 연습 자유 공간(2026-11-30)은 싸움 단계처럼 구조물·파편이 움직인다(이 단계는 연습 월드에만 있어 기존 기록과 무관).
            if (phase == MatchPhase.Countdown || phase == MatchPhase.Fighting || phase == MatchPhase.KO || resultsProps || phase == MatchPhase.Practice)
            {
                PropInteraction.PrepareConnectorLoads(s, Arena, Config, PropScratch, phase == MatchPhase.Fighting || phase == MatchPhase.Practice);
                PropScratch.PiercingShotBodies = TerrainDestruction.PiercingShotBodies(s, Config, Arena);
                PropPhysics.Step(ref s.Props, Arena, Config, PropScratch, s.Tick, Events);
            }

            switch (phase)
            {
                case MatchPhase.Countdown:
                    StepCountdown(ref s);
                    break;
                case MatchPhase.Fighting:
                    StepFighting(ref s, p1, p2);
                    break;
                case MatchPhase.KO:
                    // 두 파이터 모두 정지. 연출이 KO 순간을 보여준다.
                    if (s.Match.PhaseTick >= (s.Match.Forfeited ? ForfeitKoTicks : Config.Match.KoTicks))
                        EndRound(ref s);
                    break;
                case MatchPhase.RoundEnd:
                    AfterRoundEnd(ref s);
                    break;
                case MatchPhase.RoundTransition:
                    s.Match.Rotation.Advance(arenaDeck);
                    SimState.StartNextRound(ref s, Config, Arena);
                    break;
                case MatchPhase.Lobby:
                    if (lobbyArena == null)
                        throw new InvalidOperationException("로비 설정 없이 Lobby 단계에 들어옴");
                    StepFreeSpace(ref s, p1, p2, lobbyArena, true);
                    break;
                case MatchPhase.LobbyExit:
                    // 두 선수·소품은 준비가 확정된 자리에 멈춰 있다(화면 전용 퇴장 연출). 시간이 다 되면 1라운드.
                    if (lobbyArena == null)
                        throw new InvalidOperationException("로비 설정 없이 LobbyExit 단계에 들어옴");
                    if (s.Match.PhaseTick >= Config.Match.LobbyExitTicks)
                        SimState.StartNewMatch(ref s, Config, arenas[s.Match.Rotation.Current]);
                    break;
                case MatchPhase.MatchEnd:
                    if (resultsArena != null)
                    {
                        StepFreeSpace(ref s, p1, p2, resultsArena, false);
                        break;
                    }
                    bool rematch = Config.Match.RematchBothHold
                        ? (p1.Buttons & p2.Buttons & InputButtons.Attack) != 0
                        : (InputFrame.Pressed(p1.Buttons, s.Fighter0.PrevButtons) | InputFrame.Pressed(p2.Buttons, s.Fighter1.PrevButtons)) != InputButtons.None;
                    if (s.Match.PhaseTick >= Config.Match.MatchEndMinTicks && rematch)
                    {
                        s.Match.Rotation.AdvanceForRematch(ref s.Rng, Config.Rules.LegacyMatch, arenaDeck);
                        SimState.StartNewMatch(ref s, Config, Arena);
                    }
                    break;
                case MatchPhase.Practice:
                    StepPractice(ref s, p1, p2);
                    break;
                case MatchPhase.SetPick:
                    MatchFlow.StepSetPick(ref s, Config, InputFrame.Pressed(p1.Buttons, s.Fighter0.PrevButtons),
                        InputFrame.Pressed(p2.Buttons, s.Fighter1.PrevButtons), s.Tick, Events, out bool picked);
                    if (picked)
                        GoToNextRound(ref s);
                    break;
            }

            s.Fighter0.PrevButtons = p1.Buttons;
            s.Fighter1.PrevButtons = p2.Buttons;
            // 라운드가 바뀌었을 수 있으니 지금 맵에 다시 맞춘다(연출이 이 월드를 그린다).
            TerrainDestruction.Sync(s, Arena);
        }

        /// <summary>
        /// 한 틱(03-combat.md 3절 판정 순서): 히트스탑 중인 파이터는 멈춘다 → 행동 전환 → 이동과 지형 충돌(각자) →
        /// 몸 겹침 → 접촉 판정 → 상호작용 판정(동시) → KO 확인.
        /// 어느 단계에서도 번호로 우선순위를 정하지 않는다(01-architecture.md 4절 7항).
        /// </summary>
        void StepFighting(ref SimState s, in InputFrame p1, in InputFrame p2)
        {
            StepFighters(ref s, p1, p2, true);
            CheckKnockout(ref s);
        }

        /// <summary>
        /// 싸움 한 틱에서 KO 확인을 뺀 부분. 결과 공간도 같은 이동·전투 규칙을 쓴다.
        /// interact가 거짓이면 두 파이터 사이의 밀어내기·몸 충돌·공격 판정을 건너뛴다(재등장 낙하 중 피격 무시).
        /// 싸움 단계는 늘 참이며 판정 순서는 이전과 같다.
        /// </summary>
        void StepFighters(ref SimState s, in InputFrame p1, in InputFrame p2, bool interact)
        {
            var input0 = p1;
            var input1 = p2;
            // 투척 점멸(카드 5단계): 도착 뒤 행동 불가 중인 선수는 이번 틱 입력이 없다(지속 효과).
            TerrainDestruction.BlinkLockInputs(s, ref input0, ref input1, Config);
            TerrainDestruction.ProcessInputs(ref s, ref input0, ref input1, Config, Arena, Events);
            // 리워크 3단계(2026-11-25): 날아가는 몸·박치기가 이번 틱 이동으로 닿을 파괴 지형은 이동 전에 깬다(깨지면 그 틈으로 지나감).
            TerrainDestruction.BeforeFighters(ref s, Config, Arena, Events);
            bool frozen0 = s.Fighter0.HitstopTicks > 0;
            bool frozen1 = s.Fighter1.HitstopTicks > 0;
            var prev0 = s.Fighter0;
            var prev1 = s.Fighter1;
            MovementScratch scratch0 = default, scratch1 = default;
            if (frozen0)
                FighterCombat.Freeze(ref s.Fighter0, input0, Config);
            else
                StepFighter(ref s.Fighter0, input0, 0, s.Tick, out scratch0);
            if (frozen1)
                FighterCombat.Freeze(ref s.Fighter1, input1, Config);
            else
                StepFighter(ref s.Fighter1, input1, 1, s.Tick, out scratch1);

            // 구조물과의 상호작용(09 4절): 이동 직후, 캐릭터끼리 밀어내기 전.
            if(Arena.HasConnectorBodies) ConnectorBodies.Resolve(ref s,Arena,Config,prev0,prev1,frozen0,frozen1,PropScratch,Events);
            PropInteraction.Resolve(ref s, Arena, Config, prev0, prev1, frozen0, frozen1, Events, PropScratch);
            if(Arena.HasRopeConnectors)
                RopeConnectors.Resolve(ref s,Arena,Config,prev0,prev1,frozen0,frozen1,PropScratch,Events);

            // 몸 충돌 판정은 이동 직후(밀어내기 전) 스냅숏의 접촉과 법선으로 한다.
            var contact = interact ? BodyContact.Measure(s.Fighter0, s.Fighter1, Config) : default;
            // 붙잡기 동안은 둘이 붙어 있으므로 밀어내지 않는다.
            bool attached = s.Fighter0.Action == ActionState.Holding || s.Fighter0.Action == ActionState.Held
                            || s.Fighter1.Action == ActionState.Holding || s.Fighter1.Action == ActionState.Held;
            if (interact && !attached)
                FighterPush.Resolve(ref s.Fighter0, ref s.Fighter1, prev0, prev1, frozen0, frozen1, Config, Arena);
            // 두 접촉을 잡기가 풀리기 전에 확정해, 동시에 닿으면 각자 기존 경계 판정을 받는다.
            bool releasedAtBoundary = interact && attached && Config.Rules.ReleaseGrabAtBoundary && Arena.HasBoundary
                && ReleaseGrabAtBoundary(ref s, prev0.Position, prev1.Position, ref scratch0.Contacts, ref scratch1.Contacts);
            if (!frozen0 || (releasedAtBoundary && scratch0.Contacts.HitBoundary))
                FighterMovement.ResolveContacts(ref s.Fighter0, s.Fighter1, scratch0, Config, Arena, 0, s.Tick, Events);
            if (!frozen1 || (releasedAtBoundary && scratch1.Contacts.HitBoundary))
                FighterMovement.ResolveContacts(ref s.Fighter1, s.Fighter0, scratch1, Config, Arena, 1, s.Tick, Events);
            // 투척 점멸(카드 5단계): 점멸 대기 묶음의 던져진 몸이 이번 이동으로 지형·경계에 닿았으면 첫 충돌 후보.
            if (!frozen0) TerrainDestruction.NoteBlinkMove(s, 0, prev0, scratch0.Contacts, Config, Events);
            if (!frozen1) TerrainDestruction.NoteBlinkMove(s, 1, prev1, scratch1.Contacts, Config, Events);

            // 같은 기준 잡기(2026-12-06, Grip.SharedReach): 잡기 판정 구간의 파편 후보를 찾아 상대 후보와 함께 상호작용 판정에서 고르고, 고른 파편을 줍는다.
            var reach = FragmentReach.None;
            TerrainDestruction.FindReach(s, frozen0, frozen1, Config, Arena, ref reach);
            // 돌진 잡기 안 A(2026-12-09 0.3.0 QA 반영, Grip.LungeGrabFirst): 포획 돌진이 이번 틱 길에서 처음 닿은 조각을 찾아 상대와 함께 고른다.
            TerrainDestruction.FindLungeContacts(s, prev0, prev1, frozen0, frozen1, Config, Arena, ref reach);
            if (interact && !releasedAtBoundary)
                FighterCombat.ResolveInteractions(ref s.Fighter0, ref s.Fighter1, frozen0, frozen1, contact, Config, Arena, s.Tick, Events, ref reach);
            else
                FighterCombat.ResolveFragmentReach(ref s.Fighter0, ref s.Fighter1, frozen0, frozen1, Config, s.Tick, ref reach);
            TerrainDestruction.PickUpReached(ref s, reach, Config, Arena, Events);
            TerrainDestruction.AfterFighters(ref s, prev0, prev1, Config, Arena, Events);
            // 유성화(2026-12-08 카드 3단계): 이번 틱의 박힘·파편 폭발을 모아 지형을 부수고 선수마다 한 번 피해를 준다(파워업 설정만).
            TerrainDestruction.ResolveBlasts(ref s, Config, Arena, Events);
            // 투척 점멸(카드 5단계): 폭발까지 끝난 뒤 이번 틱 첫 충돌 후보 중 하나로 던진 사람을 옮긴다(묶음당 한 번, 파워업 설정만).
            TerrainDestruction.ResolveBlinks(ref s, Config, Arena, Events);
            FighterCombat.ReleaseOrphanHold(ref s.Fighter0, s.Fighter1, 0, Config, s.Tick, Events);
            FighterCombat.ReleaseOrphanHold(ref s.Fighter1, s.Fighter0, 1, Config, s.Tick, Events);
            FighterCombat.SettleThrowDamage(ref s.Fighter0, 0, Config, s.Tick, Events);
            FighterCombat.SettleThrowDamage(ref s.Fighter1, 1, Config, s.Tick, Events);
        }

        bool ReleaseGrabAtBoundary(ref SimState s, Vec2 previous0, Vec2 previous1, ref MoveContacts contacts0, ref MoveContacts contacts1)
        {
            // 돌진 잡기(카드 4단계): 상대를 잡은 채 포획 돌진 중인 쪽도 잡고 있는 쪽이다(FighterCombat.HoldsOpponent).
            if (FighterCombat.HoldsOpponent(s.Fighter0, Config) && s.Fighter1.Action == ActionState.Held)
                return ReleaseGrabAtBoundary(ref s.Fighter0, ref s.Fighter1, s.Fighter0.Position - previous0, contacts0, ref contacts1, 1, s.Tick);
            if (FighterCombat.HoldsOpponent(s.Fighter1, Config) && s.Fighter0.Action == ActionState.Held)
                return ReleaseGrabAtBoundary(ref s.Fighter1, ref s.Fighter0, s.Fighter1.Position - previous1, contacts1, ref contacts0, 0, s.Tick);
            return false;
        }

        bool ReleaseGrabAtBoundary(ref FighterState holder, ref FighterState held, Vec2 displacement,
            in MoveContacts holderContacts, ref MoveContacts heldContacts, int heldIndex, int tick)
        {
            if (Config.Combat.Body.Enabled)
                FighterMovement.MoveCarriedFighterToBoundary(ref held, displacement, Config, Arena, ref heldContacts);
            if (!holderContacts.HitBoundary && !heldContacts.HitBoundary)
                return false;

            var heldVelocity = held.Velocity;
            holder.ThrowPending = false;
            holder.RestartAction(ActionState.Airborne);
            FighterCombat.ReleaseOrphanHold(ref held, holder, heldIndex, Config, tick, Events);
            if (heldContacts.HitBoundary)
                held.Velocity = heldVelocity;
            return true;
        }

        void StepFighter(ref FighterState f, in InputFrame input, int index, int tick, out MovementScratch scratch)
        {
            // 행동이 바뀌면 시스템이 0으로 되돌린다. 그래서 바뀐 틱에는 0, 다음 틱에 1이 된다.
            f.ActionTick++;
            var pressed = FighterCombat.BeginTick(ref f, input, Config, index, tick, Events);
            FighterMovement.Integrate(ref f, input, pressed, Config, Arena, index, tick, Events, out scratch);
        }

        /// <summary>체력이 0 이하면 KO. 같은 틱에 둘 다면 무승부 라운드(점수 없음).</summary>
        void CheckKnockout(ref SimState s)
        {
            bool down0 = s.Fighter0.Health <= 0;
            bool down1 = s.Fighter1.Health <= 0;
            if (!down0 && !down1)
                return;
            int koHitstop = Config.Combat.KoHitstop;
            // 다중 들기(카드 4단계, 카드 연결 규칙 13): 쓰러진 선수가 든 상대·조각을 모두 놓는다. 다중 들기가 아니면 예전 그대로다.
            if (down0) TerrainDestruction.ReleaseAllHeld(ref s, 0, Config, Arena, Events);
            if (down1) TerrainDestruction.ReleaseAllHeld(ref s, 1, Config, Arena, Events);
            // 투척 점멸(카드 5단계, 규칙 11): KO면 두 선수의 점멸 대기·행동 불가를 지운다.
            TerrainDestruction.ClearBlink(ref s.Fighter0);
            TerrainDestruction.ClearBlink(ref s.Fighter1);
            s.Fighter0.HitstopTicks = koHitstop;
            s.Fighter1.HitstopTicks = koHitstop;
            if (down0)
            {
                s.Fighter0.RestartAction(ActionState.KO);
                Events.Add(new SimEvent(s.Tick, SimEventType.KO, 0, s.Fighter0.Position, s.Fighter0.Velocity, koHitstop));
            }
            if (down1)
            {
                s.Fighter1.RestartAction(ActionState.KO);
                Events.Add(new SimEvent(s.Tick, SimEventType.KO, 1, s.Fighter1.Position, s.Fighter1.Velocity, koHitstop));
            }
            s.Match.RoundWinner = down0 && down1 ? -1 : down0 ? 1 : 0;
            s.Match.SetPhase(MatchPhase.KO);
        }

        void EndRound(ref SimState s)
        {
            if (s.Match.Forfeited)
            {
                s.Match.SetPhase(MatchPhase.MatchEnd);
                Events.Add(new SimEvent(s.Tick, SimEventType.MatchEnd, s.Match.RoundWinner, Vec2.Zero, Vec2.Zero, s.Match.Round));
                if (resultsArena != null) EnterResultsSpace(ref s);
                return;
            }
            if (s.Match.RoundWinner == 0)
                s.Match.Score0++;
            else if (s.Match.RoundWinner == 1)
                s.Match.Score1++;
            s.Match.SetPhase(MatchPhase.RoundEnd);
            Events.Add(new SimEvent(s.Tick, SimEventType.RoundEnd, s.Match.RoundWinner, Vec2.Zero, Vec2.Zero, s.Match.Round));
        }

        void AfterRoundEnd(ref SimState s)
        {
            if (!Config.Rules.LegacyMatch)
            {
                AfterRoundEndSets(ref s);
                return;
            }
            int target = Config.Match.RoundsToWin;
            if (s.Match.Score0 >= target || s.Match.Score1 >= target)
            {
                int winner = s.Match.Score0 >= target ? 0 : 1;
                s.Match.SetPhase(MatchPhase.MatchEnd);
                Events.Add(new SimEvent(s.Tick, SimEventType.MatchEnd, winner, Vec2.Zero, Vec2.Zero, s.Match.Round));
                if (resultsArena != null)
                    EnterResultsSpace(ref s);
                return;
            }
            s.Match.SetPhase(MatchPhase.RoundTransition);
            Events.Add(new SimEvent(s.Tick, SimEventType.RoundTransition, SimEvent.NoFighter, Vec2.Zero, Vec2.Zero, s.Match.Round));
        }

        /// <summary>
        /// 세트 흐름(D-049~D-054): 무승부면 같은 라운드를 다시, 세트가 끝나지 않았으면 다음 라운드(선택 없음).
        /// 세트가 끝나면 세트스코어 +1, 라운드 점수 0. 경기가 끝나지 않았으면 세트 패자가 선택(선택 상한·후보가 있으면).
        /// </summary>
        void AfterRoundEndSets(ref SimState s)
        {
            ref var m = ref s.Match;
            int winner = m.RoundWinner;
            if (winner < 0 || m.GetScore(winner) < Config.Match.RoundsToWinSet)
            {
                GoToNextRound(ref s);
                return;
            }
            if (winner == 0)
                m.SetScore0++;
            else
                m.SetScore1++;
            Events.Add(new SimEvent(s.Tick, SimEventType.SetEnd, winner, Vec2.Zero, Vec2.Zero, m.Set));
            m.Score0 = 0;
            m.Score1 = 0;
            if (m.GetSetScore(winner) >= Config.Match.SetsToWinMatch)
            {
                m.SetPhase(MatchPhase.MatchEnd);
                Events.Add(new SimEvent(s.Tick, SimEventType.MatchEnd, winner, Vec2.Zero, Vec2.Zero, m.Round));
                if (resultsArena != null)
                    EnterResultsSpace(ref s);
                return;
            }
            m.Set++;
            int loser = 1 - winner;
            int options = m.GetPicks(loser) < Config.Match.MaxPicks
                ? MatchFlow.BuildOptions(ref m, ref s.Rng, s.GetFighter(loser), Config)
                : 0;
            if (options == 0)
            {
                GoToNextRound(ref s);
                return;
            }
            m.Picker = loser;
            m.PickedAt = -1;
            m.SetPhase(MatchPhase.SetPick);
            Events.Add(new SimEvent(s.Tick, SimEventType.PickStart, loser, Vec2.Zero, Vec2.Zero, options));
        }

        void GoToNextRound(ref SimState s)
        {
            s.Match.SetPhase(MatchPhase.RoundTransition);
            Events.Add(new SimEvent(s.Tick, SimEventType.RoundTransition, SimEvent.NoFighter, Vec2.Zero, Vec2.Zero, s.Match.Round));
        }

        void StepCountdown(ref SimState s)
        {
            // 카운트다운 동안 파이터는 시작 위치에 고정된다. 버튼 기록은 계속 갱신해서
            // GO 순간에 누르고 있던 버튼이 "새로 눌림"으로 잡히지 않게 한다.
            s.Fighter0.ActionTick++;
            s.Fighter1.ActionTick++;
            if (s.Match.PhaseTick >= Config.Match.CountdownForRound(s.Match.Round))
            {
                s.Match.SetPhase(MatchPhase.Fighting);
                Events.Add(new SimEvent(s.Tick, SimEventType.RoundStart, SimEvent.NoFighter, Vec2.Zero, Vec2.Zero, s.Match.Round));
            }
        }

        public uint ComputeChecksum() => State.ComputeChecksum();

        public const int ForfeitFillStart = 24, ForfeitFillInterval = 9, ForfeitKoTicks = 108;

        public static bool CanForfeit(in MatchState match) => !match.Forfeited && match.Phase != MatchPhase.MatchEnd
            && match.Phase != MatchPhase.Lobby && match.Phase != MatchPhase.LobbyExit && match.Phase != MatchPhase.Practice;

        public static bool CanForfeit(in MatchState match, in MatchParams config)
        {
            if (!CanForfeit(match)) return false;
            // 마지막 승리 KO가 이미 확정됐으면 뒤늦은 메뉴 입력으로 결과를 뒤집지 않는다.
            if ((match.Phase == MatchPhase.KO || match.Phase == MatchPhase.RoundEnd) && match.RoundWinner >= 0
                && match.GetSetScore(match.RoundWinner) + 1 >= config.SetsToWinMatch
                && match.GetScore(match.RoundWinner) + (match.Phase == MatchPhase.KO ? 1 : 0) >= config.RoundsToWinSet) return false;
            return true;
        }

        void Forfeit(ref SimState s, int loser, MatchCommand command)
        {
            ref var m = ref s.Match;
            int winner = 1 - loser;
            m.EndKind = command == MatchCommand.Leave
                ? (loser == 0 ? MatchEndKind.LeaveP1 : MatchEndKind.LeaveP2)
                : (loser == 0 ? MatchEndKind.SurrenderP1 : MatchEndKind.SurrenderP2);
            m.WinnerSetsBeforeForfeit = m.GetSetScore(winner);
            if (winner == 0) m.SetScore0 = Config.Match.SetsToWinMatch;
            else m.SetScore1 = Config.Match.SetsToWinMatch;
            m.RoundWinner = winner;
            m.Score0 = m.Score1 = 0;
            m.Picker = m.PickedAt = -1;
            for (int i = 0; i < MatchState.MaxOptions; i++) m.SetOption(i, PickOption.None);
            ref var fighter = ref loser == 0 ? ref s.Fighter0 : ref s.Fighter1;
            bool alreadyKo = fighter.Action == ActionState.KO;
            fighter.Health = 0;
            fighter.RestartAction(ActionState.KO);
            fighter.HitstopTicks = Config.Combat.KoHitstop;
            if (!alreadyKo) Events.Add(new SimEvent(s.Tick, SimEventType.KO, loser, fighter.Position, fighter.Velocity, Config.Combat.KoHitstop));
            m.SetPhase(MatchPhase.KO);
        }
    }
}
