using System;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Game
{
    /// <summary>
    /// 틱 실행기(01-architecture.md 5절). Update에서 실제 경과 시간을 누적해 1/60초마다 SimWorld.Step을 부른다.
    /// 한 프레임에 최대 4틱까지만 따라잡는다. 연출은 PreviousState, World.State, InterpolationAlpha로 보간한다.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed partial class MatchRunner : MonoBehaviour
    {
        [SerializeField] MovementTuning movementTuning;
        [SerializeField] CombatTuning combatTuning;
        [Tooltip("F11로 순환하는 전투 튜닝 프리셋(기본, 더 빠르게)")]
        [SerializeField] CombatTuning[] combatPresets;
        [Tooltip("시작 폼과 기능 스위치(CR-003): F1 폼, F4 가드·잡기, Insert 에너지. 다음 StartNewMatch부터 적용")]
        [SerializeField] RuleSet rules = RuleSet.Brawl;
        [SerializeField] TextAsset[] arenaFiles;
        [Tooltip("새 맵 정의 목록. 과거 txt/json 자료는 리플레이용으로 함께 보존합니다.")]
        [SerializeField] Maps.MapCatalog mapCatalog;
        [Tooltip("등록 목록이 비어 있을 때 사용할 기본 정의. 맵 제작 시험은 지정한 맵 하나만 사용합니다.")]
        [SerializeField] Maps.MapDefinition selectedMap;
        [Tooltip("경기가 끝난 뒤 두 선수가 자유롭게 움직이는 결과 공간 맵. P1 시작 위치는 승자(시상대), P2 시작 위치는 패자 자리입니다. 비우면 기존 결과 화면을 씁니다. 경기 등록 목록에 넣지 않습니다.")]
        [SerializeField] Maps.MapDefinition resultsMap;
        [Tooltip("온라인 방에 들어가면 경기 전에 두 선수가 자유롭게 움직이는 로비 맵. P1·P2 시작 위치가 각자의 입장·재등장 자리입니다. 비우면 상대가 들어오자마자 경기를 시작합니다. 경기 등록 목록에 넣지 않습니다.")]
        [SerializeField] Maps.MapDefinition lobbyMap;
        public Maps.MapCatalog MapCatalog => mapCatalog;
        public Maps.MapDefinition ResultsMap => resultsMap;
        public Maps.MapDefinition LobbyMap => lobbyMap;

        /// <summary>
        /// 화면에 그리지 않는 선수 슬롯(-1 없음). 방장이 혼자 로비에서 기다리는 로컬 연습 월드의 P2다.
        /// 시뮬레이션에서는 맵 밖에 멈춰 있어 판정에 닿지 않는다(로컬 전용, 기록·전송하지 않음).
        /// </summary>
        public int AbsentSlot { get; private set; } = -1;
        [Tooltip("맵 짝 파일(<이름>.json): 테마, 광원, 순환 포함 여부")]
        [SerializeField] TextAsset[] arenaMetaFiles;
        [Tooltip("RegisteredMaps는 등록 맵 순환, Rotation은 옛 검증 맵 순환, 맵 이름은 한 맵 고정(F2)")]
        [SerializeField] string arenaName = RotationName;
        [SerializeField] uint seed = 1;
        [Tooltip("켜면 StartNewMatch마다 시드를 새로 뽑는다(맵 순서가 경기마다 달라짐)")]
        [SerializeField] bool randomizeSeed;
        [SerializeField, Range(0, InputDelayQueue.MaxDelay)] int inputDelayTicks;
        [SerializeField] bool startOnAwake = true;
        [SerializeField] bool skipCountdown;
        [Tooltip("켜면 경기 시작 때 P1 키보드 왼쪽, P2 첫 게임패드(없으면 키보드 오른쪽)를 붙인다")]
        [SerializeField] bool useLocalDevices;
        [Tooltip("Brawl 전투와 로컬 P1 마우스 조준·P2 연습 상대를 사용합니다. 시작 맵은 등록 목록에서 순환하며, 맵 제작 시험은 지정한 맵 하나만 사용합니다. 세트·카드 흐름은 화면 연결 설정을 따릅니다.")]
        [SerializeField] bool brawlExperiment;
        [Tooltip("CR-004 7절 표면 이동(보관, 기본 끔): 0 끔, 1 D(붙기만), 2 E(거미식 자유 표면 이동 + 지형 중력장). 실험 경기에서 F4로 순환")]
        [SerializeField, Range(0, 2)] int surfaceMode = 0;
        [Tooltip("리워크 2단계 조작(2026-11-23): 좌클릭 = 잡기 자세·잡기·던지기, 우클릭 = 차징 박치기, 주먹 없음. Brawl 경기에만 적용되며 설정 체크섬이 달라 예전 기록·접속과 섞이지 않는다")]
        [SerializeField] bool gripControls;
        [Tooltip("정사각 슬라임 캐릭터(2026-11-26): 리워크 조작이 켜진 경기에서 몸을 슬라임으로 그리고, 잡기 자세·잡기 중에도 달리기·점프를 유지하며 붙잡은 상대를 조준 쪽으로 돌려 던진다. S + A/D는 75% 속도로 걷는다. 설정 체크섬이 달라 예전 기록·접속과 섞이지 않는다")]
        [SerializeField] bool slimeCharacter = true;
        [Tooltip("리워크 3단계(2026-11-23): 경기 맵의 단단한 지형이 던져진 몸·박치기에 부분적으로 깨지고, 큰 파편을 집어 던질 수 있다. Brawl 경기에만 적용되며 설정 체크섬이 달라 예전 기록·접속과 섞이지 않는다")]
        [SerializeField] bool destructibleTerrain;
        [Tooltip("보로노이 칸 시안(2026-11-26): 경기장 부분 파괴가 켜져 있을 때, 금 갈래 대신 안쪽 지형을 미리 나눈 칸 단위로 금·떨어짐을 정한다. 가장자리 지형은 부서지지 않는다. 설정 체크섬이 달라 두 PC가 같아야 한다")]
        [SerializeField] bool voronoiCells;

        readonly FixedTickClock clock = new FixedTickClock();
        readonly InputDelayQueue delay1 = new InputDelayQueue();
        readonly InputDelayQueue delay2 = new InputDelayQueue();
        SyncTest<SimWorld> syncTest;
        double lastRealtime;
        /// <summary>StartNewMatch로 튜닝 에셋에서 만든 경기만 라운드 사이에 튜닝을 다시 읽는다(시나리오 덮어쓰기 보존).</summary>
        bool configFromTuning;

        public SimWorld World { get; private set; }
        /// <summary>Native prediction keeps UI decisions and one-shot effects on the confirmed timeline.</summary>
        public SimWorld FrontendWorld => confirmedWorld ?? World;
        public SimWorld EventWorld => confirmedWorld ?? World;
        SimWorld confirmedWorld;
        int predictionSlot;
        float predictionAlpha;
        public bool PredictionDriven { get; private set; }
        SimState previousState;
        /// <summary>보간용 직전 상태. 참조로 준다(상태가 10,000바이트를 넘어도 Mono의 값 인자 제한에 걸리지 않게).</summary>
        public ref readonly SimState PreviousState => ref previousState;
        public float InterpolationAlpha => clock.Alpha;
        public FixedTickClock Clock => clock;

        /// <summary>Begin 이후 실행한 틱 수.</summary>
        public long TicksRun { get; private set; }

        /// <summary>false면 시간이 흘러도 틱을 실행하지 않는다(일시정지).</summary>
        public bool Running { get; set; }

        /// <summary>0보다 크면 그 틱 수에 도달했을 때 자동으로 멈춘다. 시나리오 재생용.</summary>
        public int StopAtTick { get; set; }

        /// <summary>온라인 경기 규칙(두 선수가 함께 눌러야 재대결). 다음 StartNewMatch부터 적용된다.</summary>
        public bool OnlineRematch { get; set; }

        /// <summary>
        /// 온라인 락스텝(CR-004 온라인 2단계): 설정되면 입력원·지연 큐 대신 이것이 틱마다 확정된 두 입력을 준다.
        /// 아직 없으면 그 틱을 계산하지 않고 기다린다(예측하지 않음).
        /// </summary>
        public ILockstepInputs Lockstep { get; set; }

        /// <summary>온라인은 세션의 내 슬롯, 로컬 연습은 마우스를 쓰는 P1. 시뮬레이션 상태에는 저장하지 않는다.</summary>
        public int LocalPlayerSlot => PredictionDriven ? predictionSlot : Lockstep?.LocalSlot ?? 0;
        public bool FrontendEnabled { get; set; }
        public bool MenuInputBlocked { get; set; }
        /// <summary>연습 대결 시작 연출·봇 난이도 고르기 동안 두 선수의 전투 입력을 비운다(준비 비트는 보낸다, 2026-12-02·12-07). 시뮬레이션 상태에는 저장하지 않는다.</summary>
        public bool PracticeInputHeld { get; set; }
        int pacedPickRound = -1, pacedPickUntil;
        /// <summary>
        /// 연습 대결에서 봇의 자동 카드 선택을 이 라운드의 untilTick(선택 단계 PhaseTick)까지 미룬다.
        /// 모놀리스 무대가 고민 연출 뒤 RequestCardSelection으로 고르고, 화면이 멈춰도 그 틱이 지나면 기존 자동 선택이 같은 카드를 고른다(2026-12-02).
        /// 시뮬레이션 상태에는 저장하지 않는다.
        /// </summary>
        public void PacePracticePick(int round, int untilTick) { pacedPickRound = round; pacedPickUntil = untilTick; }
        public void ClearPracticePickPace() => pacedPickRound = -1;
        public bool PracticePickPaced(in MatchState m) => m.Round == pacedPickRound && m.PhaseTick < pacedPickUntil;
        public bool LiveTuningLocked => Lockstep != null || OnlineRematch || Recording != null || Playback != null;
        readonly FrontendInputSource[] frontendInputs = new FrontendInputSource[2];

        public IInputSource RouteFrontendInput(IInputSource input, int slot, bool automaticPick = false)
        {
            if (!FrontendEnabled) return input;
            var routed = new FrontendInputSource(() => FrontendWorld, () => MenuInputBlocked, input, slot, automaticPick,
                () => PointerOverFrontendButton?.Invoke() == true) { Held = () => PracticeInputHeld, PickPaced = m => PracticePickPaced(m) };
            frontendInputs[slot] = routed;
            return routed;
        }

        /// <summary>화면 버튼 위인지(결과 공간 O/X). 화면(FrontendController)이 연결한다. 판정 상태에는 저장하지 않는다.</summary>
        public Func<bool> PointerOverFrontendButton { get; set; }
        public bool RequestMatchCommand(MatchCommand command) => frontendInputs[LocalPlayerSlot]?.RequestMatchCommand(command) == true;

        /// <summary>결과 공간의 다시하기 준비를 켜고 끈다.</summary>
        public bool ToggleReady(int slot) =>
            slot >= 0 && slot < 2 && frontendInputs[slot] != null && frontendInputs[slot].ToggleReady();

        /// <summary>결과 공간에서 이 슬롯이 다시하기 준비를 켰는지(확정 전 의도).</summary>
        public bool IsReadyToggled(int slot) =>
            slot >= 0 && slot < 2 && frontendInputs[slot] != null && frontendInputs[slot].ReadyToggled;

        public bool RequestCardSelection(int slot, int option) =>
            slot >= 0 && slot < 2 && frontendInputs[slot] != null && frontendInputs[slot].Choose(option);

        public bool RequestRematch(int slot) =>
            slot >= 0 && slot < 2 && frontendInputs[slot] != null && frontendInputs[slot].ReadyForRematch();

        /// <summary>로컬 검수용 즉사. 입력 기록/재생·온라인·SyncTest에는 상태 주입을 허용하지 않는다.</summary>
        public bool TryDebugKnockout(int slot)
        {
            if ((!Application.isEditor && !Debug.isDebugBuild) || slot < 0 || slot > 1
                || MenuInputBlocked || World == null
                || (World.State.Match.Phase != MatchPhase.Fighting && !(World.InFreeSpace && !SimWorld.AwayInResults(World.State.GetFighter(slot))))
                || Lockstep != null || Recording != null || Playback != null || syncTest != null
                || GetComponent<Online.OnlineMatch>()?.Active == true) return false;
            if (slot == 0) World.State.Fighter0.Health = 0;
            else World.State.Fighter1.Health = 0;
            // 일반 틱을 거쳐 KO/무기 정리/득점 사건과 연출이 평소처럼 이어진다.
            StepOnce();
            return true;
        }

        /// <summary>
        /// 로컬 검수용 경기 승리(K: P1, L: P2). 승자가 마지막 세트의 마지막 라운드만 남긴 상태로 만들고 상대를 즉사시켜
        /// 평소의 KO → 결과 흐름으로 이어지게 한다. 싸움 중에만, 즉사와 같은 조건(로컬·기록/재생/온라인 아님)에서 동작한다.
        /// </summary>
        public bool TryDebugMatchWin(int winner)
        {
            if ((!Application.isEditor && !Debug.isDebugBuild) || winner < 0 || winner > 1
                || MenuInputBlocked || World == null || World.State.Match.Phase != MatchPhase.Fighting
                || Lockstep != null || Recording != null || Playback != null || syncTest != null
                || GetComponent<Online.OnlineMatch>()?.Active == true) return false;
            ref var m = ref World.State.Match;
            var match = World.Config.Match;
            if (World.Config.Rules.LegacyMatch)
            {
                if (winner == 0) m.Score0 = match.RoundsToWin - 1; else m.Score1 = match.RoundsToWin - 1;
            }
            else
            {
                if (winner == 0) { m.SetScore0 = match.SetsToWinMatch - 1; m.Score0 = match.RoundsToWinSet - 1; }
                else { m.SetScore1 = match.SetsToWinMatch - 1; m.Score1 = match.RoundsToWinSet - 1; }
            }
            return TryDebugKnockout(1 - winner);
        }

        /// <summary>
        /// 연습 모놀리스 치트(2026-12-05, DebugHotkeys 숫자키): 내가 고르는 중인 선택지 한 칸(optionIndex)을 cardId로 바꾼다.
        /// 기록·전송하지 않는 로컬 월드에만 쓴다(연습 여부는 부르는 쪽이 확인). 입력 기록·재생·온라인·SyncTest에는 상태 주입을 허용하지 않는다.
        /// </summary>
        public bool TryPracticeReplaceOption(int optionIndex, int cardId)
        {
            if ((!Application.isEditor && !Debug.isDebugBuild) || MenuInputBlocked || World == null
                || Lockstep != null || Recording != null || Playback != null || syncTest != null
                || GetComponent<Online.OnlineMatch>()?.Active == true) return false;
            ref var m = ref World.State.Match;
            if (m.Phase != MatchPhase.SetPick || m.PickedAt >= 0 || m.Picker != LocalPlayerSlot
                || optionIndex < 0 || optionIndex >= m.OptionCount || !CardCollectionRules.IsCard(cardId)) return false;
            m.SetOption(optionIndex, PickOption.AugmentBase + cardId);
            return true;
        }

        bool practicePickTimerHeld;
        /// <summary>
        /// 연습 모놀리스 치트 0번(2026-12-05): 켜져 있으면 내가 고르는 중인(아직 고르지 않은) 선택 단계의 경과 틱(PhaseTick)을 늘리지 않아
        /// 선택 시간 초과와 남은 시간 표시가 멈춘다. 시뮬레이션의 시간 초과 규칙은 그대로이고 로컬 월드의 값만 붙잡는다.
        /// DebugHotkeys가 연습의 선택 화면에서만 켠다. 입력 기록·재생·온라인·SyncTest에서는 적용하지 않는다.
        /// </summary>
        public bool PracticePickTimerHeld
        {
            get => practicePickTimerHeld;
            set => practicePickTimerHeld = value && (Application.isEditor || Debug.isDebugBuild);
        }

        void HoldPracticePickTimer()
        {
            if (!practicePickTimerHeld || Lockstep != null || Recording != null || Playback != null || syncTest != null) return;
            ref var m = ref World.State.Match;
            var before = previousState.Match;
            if (m.Phase == MatchPhase.SetPick && before.Phase == MatchPhase.SetPick && m.PickedAt < 0 && m.Picker == LocalPlayerSlot
                && m.Picker == before.Picker && m.PhaseTick == before.PhaseTick + 1)
                m.PhaseTick = before.PhaseTick;
        }

        public IInputSource Player1Input { get; set; } = new IdleInputSource();
        public IInputSource Player2Input { get; set; } = new IdleInputSource();
        /// <summary>연습 상대 전환은 카드 입력 라우터를 유지한다.</summary>
        public IInputSource PracticeOpponent
        {
            get => Player2Input is FrontendInputSource routed ? routed.Combat : Player2Input;
            set => Player2Input = RouteFrontendInput(value, 1, true);
        }

        /// <summary>null이 아니면 매 틱 실제로 쓰인(지연이 적용된) 입력을 덧붙인다.</summary>
        public InputRecording Recording { get; private set; }

        public SyncTest<SimWorld> SyncTest => syncTest;

        /// <summary>매 틱 Step 직후. 연출이 World.Events를 소비하는 지점이다.</summary>
        public event Action<MatchRunner> Ticked;

        /// <summary>Begin 직후. 연출이 맵을 다시 그리는 지점이다.</summary>
        public event Action<MatchRunner> MatchBegan;

        /// <summary>
        /// 멈춰 있으면 1(현재 상태를 그대로 그림), 진행 중이면 다음 틱까지의 비율.
        /// 히트스탑 중 보간 금지는 연출 쪽에서 처리한다(CP4).
        /// </summary>
        public float RenderAlpha => Running ? (PredictionDriven ? predictionAlpha : clock.Alpha) : 1f;

        /// <summary>arenaName이 이 값이면 순환 맵 전부를 라운드마다 바꿔 가며 쓴다(04-arena.md 6절).</summary>
        public const string RotationName = "Rotation";
        public const string RegisteredMapsName = "RegisteredMaps";

        public string ArenaName
        {
            get => arenaName;
            set => arenaName = value;
        }

        public uint Seed
        {
            get => seed;
            set => seed = value;
        }

        /// <summary>켜면 StartNewMatch마다 시드를 새로 뽑는다. 온라인은 끄고 방장의 시드를 쓴다.</summary>
        public bool RandomizeSeed
        {
            get => randomizeSeed;
            set => randomizeSeed = value;
        }

        public MovementTuning Tuning
        {
            get => movementTuning;
            set => movementTuning = value;
        }

        public CombatTuning CombatTuning
        {
            get => combatTuning;
            set => combatTuning = value;
        }

        public string PresetName => combatTuning != null && !string.IsNullOrEmpty(combatTuning.PresetName) ? combatTuning.PresetName : "default";

        /// <summary>F11: 다음 전투 튜닝 프리셋으로 바꾼다(다음 StartNewMatch부터).</summary>
        public void CyclePreset()
        {
            if (combatPresets == null || combatPresets.Length == 0)
                return;
            int index = System.Array.IndexOf(combatPresets, combatTuning);
            combatTuning = combatPresets[(index + 1) % combatPresets.Length];
        }

        /// <summary>재생 중인 입력 기록(F10). 끝나면 최종 체크섬을 기록 시점과 비교해 로그로 남긴다.</summary>
        public InputRecording Playback { get; private set; }

        /// <summary>
        /// 입력 기록을 처음부터 재생한다. 같은 튜닝·조작 규칙의 설정을 찾지 못하면 재생하지 않고, 맵 체크섬이 다르면 경고한다.
        /// </summary>
        public bool PlayRecording(InputRecording recording)
        {
            if (recording == null)
                return false;
            var config = FindRecordedConfig(recording);
            if (config == null)
            {
                Debug.LogWarning($"[Knockbox] 기록 재생 거절: 같은 튜닝·조작 규칙의 설정을 찾지 못함(설정 체크섬 {recording.ConfigChecksum:X8}, 규칙 {recording.Mode}). 기록을 만든 빌드나 설정이 필요함");
                return false;
            }
            string[] names = recording.ArenaNames;
            var arenas = new ArenaDef[names.Length];
            for (int i = 0; i < names.Length; i++)
                arenas[i] = ResolveRecordedArena(names[i]);
            // 리워크 3단계 경기장 부분 파괴 기록은 모든 맵을 기록 당시처럼 파괴 칸으로 나눈다(실제 경기와 같은 규칙).
            TerrainDestruction.PrepareArenas(arenas, config);
            if (!recording.CanVerifyPlayerCollision(arenas))
            {
                Debug.LogWarning("[Knockbox] 기록 재생 거절: 구 기록에는 새 기둥·로프 설정이 없습니다. 기록 당시 맵이 필요합니다.");
                return false;
            }
            if (recording.ExpectedArenaChecksum(arenas) != recording.ArenaChecksum)
            {
                if (recording.UsesGeometryChecksum)
                {
                    Debug.LogWarning("[Knockbox] 기록 재생 거절: 물리 맵의 지형·상자·질량이 기록과 다릅니다. 기록 당시의 맵 정의가 필요합니다.");
                    return false;
                }
                Debug.LogWarning("[Knockbox] 기록과 맵이 달라 재생 결과가 다를 수 있음");
            }
            var p1 = new InputFrame[recording.Count];
            var p2 = new InputFrame[recording.Count];
            for (int i = 0; i < recording.Count; i++)
            {
                p1[i] = recording.GetP1(i);
                p2[i] = recording.GetP2(i);
            }
            Begin(config, arenas, recording.BuildState(config, arenas));
            // 기록된 입력은 이미 지연을 거친 값이다.
            delay1.Reset(0);
            delay2.Reset(0);
            Player1Input = new FrameArrayInputSource(p1);
            Player2Input = new FrameArrayInputSource(p2);
            Playback = recording;
            return true;
        }

        /// <summary>지금 프리셋들과 기록의 규칙 후보 중에서 기록의 설정 체크섬과 같은 설정을 찾는다. 없으면 null.</summary>
        public SimConfig FindRecordedConfig(InputRecording recording)
        {
            var current = CreateConfig();
            if (current.Rules.Format() == recording.Mode && current.ComputeChecksum() == recording.ConfigChecksum)
                return current;
            var candidates = RecordedRuleCandidates(recording.Mode);
            for (int p = -1; p < (combatPresets != null ? combatPresets.Length : 0); p++)
            {
                var tuning = p < 0 ? combatTuning : combatPresets[p];
                if (p >= 0 && (tuning == null || tuning == combatTuning))
                    continue;
                foreach (var candidate in candidates)
                {
                    // 온라인 경기 기록(재대결 규칙 켬)도 찾는다.
                    for (int online = 0; online < 2; online++)
                    {
                        // 현재 좌클릭 통합 입력, CP4 Shift 차징, 구 탭/홀드 기록을 해시로 정확히 고른다.
                        for (int controls = 0; controls < 3; controls++)
                        {
                            // 2026-12-03 무기 코드 삭제: 무기·무기 투척이 켜진 설정의 기록은 더 이상 재생하지 않는다(무기가 꺼진 설정만 찾는다).
                            // 입력 형식이 같은 v8의 조정 전·후 수치도 정확한 설정 해시로 구분한다.
                            for (int balance = 0; balance < (controls == 0 ? 2 : 1); balance++)
                            {
                                // v8/v9 안에서도 설정 해시로 상자 반응 조정 전·후를 구분한다.
                                for (int connectorResponse = 0; connectorResponse < 2; connectorResponse++)
                                for (int boxResponse = 0; boxResponse < 2; boxResponse++)
                                // 2026-11-23부터 리워크 2단계 조작(Grip) 기록. 현재 좌클릭 통합·조정 후 균형 위에서만 켠다.
                                for (int grip = 0; grip < (controls == 0 && balance == 0 ? 2 : 1); grip++)
                                // 2026-11-23부터 리워크 3단계 경기장 부분 파괴 기록(리워크 조작과 함께만 켠다).
                                for (int destruct = 0; destruct < (grip == 1 ? 2 : 1); destruct++)
                                // 2026-11-26부터 보로노이 칸 시안 기록(경기장 부분 파괴와 함께만 켠다).
                                for (int cells = 0; cells < (destruct == 1 ? 2 : 1); cells++)
                                // 2026-11-26부터 정사각 슬라임 조작 기록(리워크 조작과 함께만 켠다).
                                for (int slime = 0; slime < (grip == 1 ? 2 : 1); slime++)
                                for (int cursorCarry = 0; cursorCarry < (slime == 1 && destruct == 1 ? 2 : 1); cursorCarry++)
                                // 2026-12-06부터 잡기 수정(헛잡기 후 이동·상대·파편 같은 기준) 기록(슬라임 조작과 함께만 켠다).
                                for (int grabRevision = 0; grabRevision < (slime == 1 ? 2 : 1); grabRevision++)
                                // 물리 상자·경계 수정은 보로노이 지형을 켠 경기에서만 사용한다.
                                for (int boxRevision = 0; boxRevision < (cells == 1 ? 2 : 1); boxRevision++)
                                // 2026-12-09부터 0.3.0 QA 반영 기록(잡기 수정과 함께만 켠다).
                                for (int qaRevision = 0; qaRevision < (grabRevision == 1 ? 2 : 1); qaRevision++)
                                {
                                    var config = CreateConfig(tuning, candidate, online == 1,
                                        controls != 2, controls == 0, controls == 0 && balance == 0, smoothBoxes: boxResponse == 0, stableConnectors: connectorResponse == 0,
                                        grip: grip == 1, destruct: destruct == 1, cells: cells == 1, slime: slime == 1, cursorCarry: cursorCarry == 1,
                                        grabRevision: grabRevision == 1, breakableBoxes: boxRevision == 1, qaRevision: qaRevision == 1);
                                    if (config.ComputeChecksum() == recording.ConfigChecksum)
                                        return config;
                                    if (!candidate.LegacyMatch)
                                    {
                                        var cards = CardCollectionRules.Apply(config);
                                        if (cards.ComputeChecksum() == recording.ConfigChecksum) return cards;
                                        // 2026-11-16부터 결과 공간·로비 맵이 연결된 실행의 기록, 2026-11-17부터 VS 소개 없는 기록.
                                        for (int vs = 0; vs < 2; vs++)
                                        for (int space = 0; space < 4; space++)
                                        {
                                            // 2026-12-05부터 모놀리스 개편(경기 시작 선택·카드 뽑기·5장) 기록. 결과 공간·로비 맵이 없는 실행도 찾는다.
                                            // 2026-12-08부터 파워업 카드 8종 기록(power 1).
                                            for (int power = 0; power < 2; power++)
                                            {
                                                var draftFlow = CardCollectionRules.Apply(config, resultsSpace: (space & 1) != 0, lobbySpace: (space & 2) != 0, vsIntro: vs == 0, cardDraft: true,
                                                    powerCards: power == 1);
                                                if (draftFlow.ComputeChecksum() == recording.ConfigChecksum) return draftFlow;
                                            }
                                            if (vs == 0 && space == 0) continue; // 위의 기본 카드 설정과 같다.
                                            var flow = CardCollectionRules.Apply(config, resultsSpace: (space & 1) != 0, lobbySpace: (space & 2) != 0, vsIntro: vs == 0);
                                            if (flow.ComputeChecksum() == recording.ConfigChecksum) return flow;
                                            // 2026-11-19부터 로비 → 첫 경기 전환(LobbyExit)이 있는 기록.
                                            if ((space & 2) != 0)
                                            {
                                                var exit = CardCollectionRules.Apply(config, resultsSpace: (space & 1) != 0, lobbySpace: true, vsIntro: vs == 0, lobbyExit: true);
                                                if (exit.ComputeChecksum() == recording.ConfigChecksum) return exit;
                                                for (int power = 0; power < 2; power++)
                                                {
                                                    var draftExit = CardCollectionRules.Apply(config, resultsSpace: (space & 1) != 0, lobbySpace: true, vsIntro: vs == 0, lobbyExit: true, cardDraft: true,
                                                        powerCards: power == 1);
                                                    if (draftExit.ComputeChecksum() == recording.ConfigChecksum) return draftExit;
                                                }
                                            }
                                            // 2026-11-20부터 결과 발표(결과 공간 전용 잠금)와 결과 공간 물리 실험이 있는 기록.
                                            if ((space & 1) == 0) continue;
                                            foreach (int ceremony in ResultsCeremonyCandidates())
                                            foreach (int release in ResultsPropReleaseCandidates())
                                            for (int lobbyExit = 0; lobbyExit < ((space & 2) != 0 ? 2 : 1); lobbyExit++)
                                            // 2026-12-05부터 모놀리스 개편(경기 시작 선택·카드 뽑기·5장) 기록.
                                            // 2026-12-08부터 파워업 카드 8종(draft 2: 카드 뽑기 + 파워업 카드).
                                            for (int draft = 0; draft < 3; draft++)
                                            {
                                                var stage = CardCollectionRules.Apply(config, resultsSpace: true, lobbySpace: (space & 2) != 0, vsIntro: vs == 0,
                                                    lobbyExit: lobbyExit == 1, resultsCeremonyTicks: ceremony, resultsPropReleaseTick: release, cardDraft: draft >= 1,
                                                    powerCards: draft == 2);
                                                if (stage.ComputeChecksum() == recording.ConfigChecksum) return stage;
                                            }
                                        }
                                        // 2026-11-14 전 기록: 확정 대기 84틱.
                                        var previousHold = CardCollectionRules.Apply(config, longPickHold: false);
                                        if (previousHold.ComputeChecksum() == recording.ConfigChecksum) return previousHold;
                                        var previousIntro = CardCollectionRules.Apply(config, extendedIntro: false, longPickHold: false);
                                        if (previousIntro.ComputeChecksum() == recording.ConfigChecksum) return previousIntro;
                                        var previousMotion = CardCollectionRules.Apply(config, cinematic: false);
                                        if (previousMotion.ComputeChecksum() == recording.ConfigChecksum) return previousMotion;
                                        var originalCards = CardCollectionRules.Apply(config, motion: false);
                                        if (originalCards.ComputeChecksum() == recording.ConfigChecksum) return originalCards;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>기록의 규칙 문자열(RuleSet.Format) → 후보 하나. 폼 시대 기록(다른 폼·전역 모드 이름)은 2026-11-11부터 읽지 않는다.</summary>
        static RuleSet[] RecordedRuleCandidates(string recorded) =>
            RuleSet.TryParse(recorded, out var parsed) ? new[] { parsed } : new RuleSet[0];

        /// <summary>경기 규칙(잡기 스위치, 경기 흐름). 다음 StartNewMatch부터 적용된다.</summary>
        public RuleSet Rules
        {
            get => rules;
            set => rules = value;
        }

        /// <summary>다음 StartNewMatch부터 적용된다.</summary>
        public bool GrabEnabled
        {
            get => rules.Switches.GrabEnabled;
            set => rules.Switches.GrabEnabled = value;
        }

        public int InputDelayTicks
        {
            get => inputDelayTicks;
            set
            {
                inputDelayTicks = value;
                delay1.Reset(value);
                delay2.Reset(value);
            }
        }

        /// <summary>CR-004 실험 경기(브랜치 exp/brawl-v1).</summary>
        public bool BrawlExperiment
        {
            get => brawlExperiment;
            set => brawlExperiment = value;
        }

        /// <summary>표면 이동 모드(0 끔, 1 D, 2 E). 다음 StartNewMatch부터 적용된다.</summary>
        public int SurfaceMode
        {
            get => surfaceMode;
            set => surfaceMode = value;
        }

        /// <summary>리워크 3단계 경기장 부분 파괴. 다음 StartNewMatch부터 적용된다.</summary>
        public bool DestructibleTerrain
        {
            get => destructibleTerrain;
            set => destructibleTerrain = value;
        }

        /// <summary>보로노이 칸 시안(경기장 부분 파괴가 켜졌을 때). 다음 StartNewMatch부터 적용된다.</summary>
        public bool VoronoiCells
        {
            get => voronoiCells;
            set => voronoiCells = value;
        }

        /// <summary>리워크 2단계 조작(좌클릭 잡기·던지기, 우클릭 박치기). 다음 StartNewMatch부터 적용된다.</summary>
        public bool GripControls
        {
            get => gripControls;
            set => gripControls = value;
        }

        /// <summary>정사각 슬라임 캐릭터(리워크 조작 위에서만). 다음 StartNewMatch부터 적용된다.</summary>
        public bool SlimeCharacter
        {
            get => slimeCharacter;
            set => slimeCharacter = value;
        }

        readonly InputFrame[] lastStepInput = new InputFrame[2];

        /// <summary>
        /// 마지막으로 월드에 넣은 선수의 입력(표시 전용: 슬라임이 벽·바닥을 누르는 의도). 판정·기록·체크섬에 쓰지 않는다.
        /// 온라인 예측 경기는 마지막 예측 틱의 입력이다.
        /// </summary>
        public InputFrame LastStepInput(int slot) => lastStepInput[slot == 0 ? 0 : 1];

        /// <summary>CR-004 실험 맵(6절).</summary>
        public const string BrawlArenaName = "Brawl";

        void Awake()
        {
            if (brawlExperiment)
            {
                arenaName = mapCatalog != null && mapCatalog.Maps.Count > 0 ? RegisteredMapsName
                    : selectedMap != null ? selectedMap.MatchName : BrawlArenaName;
                rules = RuleSet.Brawl;
            }
#if UNITY_EDITOR
            ReadAuthoringPreview();
#endif
            if (startOnAwake && World == null)
                StartNewMatch();
        }

        /// <summary>튜닝을 다시 읽어 새 경기를 시작한다.</summary>
        public void StartNewMatch()
        {
            var config = CreateConfig();
            var arenas = PrepareMatchArenas(config);
            if (randomizeSeed)
                seed = (uint)Environment.TickCount | 1u;
            StartPreparedMatch(config, arenas, seed);
            configFromTuning = true;
        }

        /// <summary>연결 대기 중 맵/튜닝 편집이 실제 경기 목록을 바꾸지 않도록 확정 스냅샷을 사용한다.</summary>
        public void StartPreparedOnlineMatch(SimConfig config, ArenaDef[] arenas, uint sharedSeed)
        {
            if (IsAuthoringPreview) throw new InvalidOperationException("제작기 시험은 로컬 전용입니다. 시험 종료 후 Main에서 연결해주세요.");
            seed = sharedSeed;
            // 로비 맵이 연결된 온라인 경기는 로비에서 시작한다(둘 다 준비하면 1라운드).
            StartPreparedMatch(config, arenas, sharedSeed, false, config.Match.LobbySpace ? MatchPhase.Lobby : MatchPhase.Countdown);
        }

        /// <summary>
        /// Fusion 공유 로비를 혼자 로비에서 이어 시작한다(2026-11-17 로비 입장 A안). 이 월드는 다시 만들지 않고(맵 재구성·암전 없음)
        /// 공유 월드의 첫 틱까지 혼자 로비로 계속 움직인다. 그 첫 틱에 FusionPredictionSession이 P1 위치를 이어 공유 시작 상태로 바꾼다.
        /// 확정 기록의 기준이 될 공유 로비 시작 상태(아직 이어 가지 않은 값)를 돌려준다.
        /// </summary>
        public SimState ContinueSoloLobbyOnline(SimConfig config, ArenaDef[] arenas, uint sharedSeed)
        {
            if (IsAuthoringPreview) throw new InvalidOperationException("제작기 시험은 로컬 전용입니다. 시험 종료 후 Main에서 연결해주세요.");
            if (!InSoloLobby) throw new InvalidOperationException("혼자 로비가 아닙니다.");
            seed = sharedSeed;
            return SimState.CreateMatch(config, arenas, sharedSeed, MatchPhase.Lobby);
        }

        /// <summary>
        /// 화면 전용(2026-11-17): 공유 로비가 방장 혼자 로비를 이어 시작했다. 공유 로비의 단계 틱은 0부터 다시 세므로
        /// 로비 입장 연출(지형 솟음·조명·선수 등장)을 다시 틀지 않게 한다. 판정·기록과 무관하며 새 경기·예측 종료 때 지운다.
        /// </summary>
        public bool LobbySceneContinued { get; private set; }
        /// <summary>화면 전용: 혼자 로비에서 이어 간 선수(이어 가지 못했으면 -1). 그 선수만 등장 연출 없이 바로 보인다.</summary>
        public int ContinuedLobbySlot { get; private set; } = -1;

        /// <summary>
        /// 화면 전용(2026-11-21): 다음 Begin이 로비 단계면 로비 장면을 이어 간 것으로 표시한다(한 번만, 다른 단계면 그냥 지운다).
        /// 메인 화면의 로비 공간에서 코드로 참가한 손님 화면이 공유 로비를 처음부터 다시 쌓지 않게 한다. 판정·기록과 무관하다.
        /// </summary>
        public bool KeepLobbySceneOnNextBegin { get; set; }

        public void MarkLobbyContinued(int continuedSlot)
        {
            LobbySceneContinued = true;
            ContinuedLobbySlot = continuedSlot;
        }

        /// <summary>
        /// 화면 전용 예측 보정 완화(2026-11-18). Client가 재실행으로 표시 중이던 선수 위치를 고치면 그 차이만큼 그림을 원래 자리에 두었다가
        /// 짧게(<see cref="CorrectionSeconds"/>) 줄인다. 상대가 점프·방향을 바꿀 때 한 프레임에 0.7~0.8씩 튀던 것을 줄인다.
        /// 맞아 날아감·KO·재등장·잡기·큰 차이는 줄이지 않고 바로 보인다(충격 반응을 늦추지 않는다). 판정·입력·기록과 무관하다.
        /// </summary>
        public const float CorrectionSeconds = 0.06f, MaxSmoothedCorrection = 3f;
        Vector2 displayCorrection0, displayCorrection1;

        public Vector2 DisplayCorrection(int fighter) => fighter == 0 ? displayCorrection0 : displayCorrection1;

        /// <summary>예측 경로가 표시 중이던 틱을 고쳤다: before(고치기 전 예측) → after(고친 값).</summary>
        public void ReportPredictionCorrection(int fighter, Vec2 before, Vec2 after, bool snap)
        {
            var delta = new Vector2(before.X - after.X, before.Y - after.Y);
            ref var offset = ref fighter == 0 ? ref displayCorrection0 : ref displayCorrection1;
            offset = snap ? Vector2.zero : offset + delta;
            if (offset.magnitude > MaxSmoothedCorrection) offset = Vector2.zero;
        }

        /// <summary>실제 시간으로 줄인다(히트스톱 중에도 같은 속도). 0.01 미만이면 0.</summary>
        public void DecayDisplayCorrection(float realDeltaSeconds)
        {
            float keep = Mathf.Exp(-Mathf.Max(0f, realDeltaSeconds) / CorrectionSeconds);
            displayCorrection0 *= keep; displayCorrection1 *= keep;
            if (displayCorrection0.sqrMagnitude < 1e-4f) displayCorrection0 = Vector2.zero; // 0.01 미만은 보이지 않는다
            if (displayCorrection1.sqrMagnitude < 1e-4f) displayCorrection1 = Vector2.zero;
        }

        public void ClearDisplayCorrection() { displayCorrection0 = displayCorrection1 = Vector2.zero; }

        /// <summary>맞아 날아감·던져짐·KO·낙하(재등장)·잡기 중인 선수는 보정을 늦추지 않고 바로 보인다.</summary>
        public static bool SnapsDisplayCorrection(in FighterState f) =>
            f.IsLaunched || f.Action == ActionState.KO || f.Arriving
            || f.Action == ActionState.Holding || f.Action == ActionState.Held || f.Action == ActionState.Thrown;

        /// <summary>
        /// 매 화면 프레임: 그리는 상태에서 선수가 피격·던져짐·KO·재등장·잡기로 바뀌었으면 남은 보정을 새 보정 보고가 없어도 바로 지운다
        /// (2026-11-18 보완: 남은 보정이 충격 반응·재등장 위치에 섞이지 않게). 잡기 중이면 두 선수 모두 지운다. 그다음 실제 시간으로 줄인다.
        /// </summary>
        public void UpdateDisplayCorrection(in SimState shown, float realDeltaSeconds)
        {
            bool attached = shown.Fighter0.Action == ActionState.Holding || shown.Fighter0.Action == ActionState.Held
                || shown.Fighter1.Action == ActionState.Holding || shown.Fighter1.Action == ActionState.Held;
            if (attached) { ClearDisplayCorrection(); return; }
            if (SnapsDisplayCorrection(shown.Fighter0)) displayCorrection0 = Vector2.zero;
            if (SnapsDisplayCorrection(shown.Fighter1)) displayCorrection1 = Vector2.zero;
            DecayDisplayCorrection(realDeltaSeconds);
        }

        /// <summary>방장이 상대를 기다리는 혼자 로비(P2 자리 비움)가 지금 돌고 있는지.</summary>
        public bool InSoloLobby => World != null && AbsentSlot == 1 && World.InLobby && !PredictionDriven;

        /// <summary>
        /// 화면 전용: 공유 월드의 첫 확정 상태가 오기 전까지 해당 선수를 맵 밖에 숨긴다(손님이 방장 P1의 이어 간 위치를 받기 전).
        /// 다음 예측 단계가 상태를 덮어쓰면 다시 보인다. 판정·확정 기록과 무관하다.
        /// </summary>
        public void HideUntilPredicted(int slot)
        {
            var state = World.State;
            if (slot == 0) MakeAbsent(ref state.Fighter0); else MakeAbsent(ref state.Fighter1);
            World.State = state;
            previousState = state;
            AbsentSlot = slot;
        }

        static void MakeAbsent(ref FighterState absent)
        {
            absent.RestartAction(ActionState.KO);
            absent.HitstopTicks = int.MaxValue / 2;
            absent.Arriving = false;
            absent.Position = new Vec2(0f, -10000f);
            absent.Velocity = Vec2.Zero;
        }

        /// <summary>
        /// 방장이 상대를 기다리는 동안의 로컬 로비(2026-11-16 게임 흐름 CP3). 같은 설정·맵으로 로비 상태를 만들고 P2는 맵 밖에 멈춰 둔다.
        /// 기록·전송하지 않는 로컬 월드다. Fusion 연결이면 ContinueSoloLobbyOnline으로 이 월드를 이어 공유 로비가 되고
        /// (P1 위치를 이어 가며 P2만 떨어진다), 메모리 전송 검사 경로는 StartPreparedOnlineMatch로 새로 시작한다.
        /// </summary>
        public void StartSoloLobby(SimConfig config, ArenaDef[] arenas, uint localSeed)
        {
            if (!config.Match.LobbySpace) throw new InvalidOperationException("로비 맵이 연결되지 않았습니다.");
            var state = SimState.CreateMatch(config, arenas, localSeed, MatchPhase.Lobby);
            MakeAbsent(ref state.Fighter1);
            Player1Input = RouteFrontendInput(new MouseAimInputSource(() => World, 0), 0);
            Player2Input = RouteFrontendInput(new IdleInputSource(), 1);
            Begin(config, arenas, state);
            AbsentSlot = 1;
        }

        /// <summary>
        /// 손님이 경기 확정 전에 로비를 나갔다(2026-11-19): 방장은 지금 로비의 P1(위치·속도·방향)을 이어 혼자 로비로 돌아간다.
        /// 맵을 다시 만들지 않고(이어 간 장면), P2 자리는 비우며 두 선수의 준비는 처음부터다. 기록·전송하지 않는 로컬 월드다.
        /// P1을 이어 갈 수 없으면(낙하·KO 중) P1만 자기 자리 위에서 다시 떨어진다.
        /// </summary>
        public void ResumeSoloLobby(SimConfig config, ArenaDef[] arenas, uint localSeed)
        {
            if (!config.Match.LobbySpace) throw new InvalidOperationException("로비 맵이 연결되지 않았습니다.");
            var carry = World != null && World.InLobby && World.LobbyArena != null
                ? LobbyCarry.Capture(config, World.LobbyArena, World.State.Fighter0) : default;
            var state = SimState.CreateMatch(config, arenas, localSeed, MatchPhase.Lobby);
            carry.Apply(config, arenas, ref state);
            MakeAbsent(ref state.Fighter1);
            Player1Input = RouteFrontendInput(new MouseAimInputSource(() => World, 0), 0);
            Player2Input = RouteFrontendInput(new IdleInputSource(), 1);
            Begin(config, arenas, state);
            AbsentSlot = 1;
            MarkLobbyContinued(carry.Has ? 0 : -1);
        }

        /// <summary>
        /// 연습 자유 공간(2026-11-30 연습 모드 개편): 경기 맵에서 카운트다운·점수 없이 바로 시작한다. 맵은 경기 순환과 같은 방식으로 고른다.
        /// P2는 opponent(없으면 가만히 있는 허수아비). 기록·전송하지 않는 로컬 월드다.
        /// </summary>
        public void StartPracticeSpace(IInputSource opponent = null)
        {
            var config = CreateConfig();
            var arenas = PrepareMatchArenas(config);
            // 연습마다 첫 맵이 달라지게 로컬 시드를 새로 뽑는다(경기 시드 설정 seed는 건드리지 않는다).
            var state = SimState.CreateMatch(config, arenas, (uint)Environment.TickCount | 1u, MatchPhase.Practice);
            Player1Input = RouteFrontendInput(new MouseAimInputSource(() => World, 0), 0);
            Player2Input = RouteFrontendInput(opponent ?? new DummyInputSource(), 1, true);
            Begin(config, arenas, state);
            configFromTuning = true;
        }

        /// <summary>
        /// 연습 자유 공간의 맵 바꾸기(T): 같은 설정·맵 목록에서 순환을 다음 맵으로 넘겨 자유 공간을 처음 상태로 다시 연다.
        /// 입력원(연습 상대 포함)은 그대로 둔다. 연습 자유 공간이 아니거나 맵이 하나뿐이면 같은 맵을 다시 연다.
        /// </summary>
        public bool ChangePracticeMap()
        {
            if (World == null || !World.InPractice) return false;
            var config = World.Config;
            var arenas = new ArenaDef[World.ArenaCount];
            for (int i = 0; i < arenas.Length; i++) arenas[i] = World.GetArena(i);
            var rotation = World.State.Match.Rotation;
            if (rotation.Count > 1)
            {
                // 덱이 한 바퀴 돌아 새로 섞일 때 같은 맵이 이어 나올 수 있어 다른 맵이 나올 때까지 넘긴다(맵 수만큼까지).
                int before = rotation.Current;
                for (int i = 0; i < rotation.Count && rotation.Current == before; i++)
                    rotation.Advance();
            }
            var state = SimState.CreatePractice(config, arenas, World.State.Rng.State | 1u, rotation);
            Begin(config, arenas, state);
            configFromTuning = true;
            return true;
        }

        /// <summary>
        /// 연습 대결·결과 공간에서 자유 연습으로 돌아간다(2026-12-09 QA 반영: 봇 대결 Esc 메뉴의 "나가기", 연습 결과 공간의 Esc).
        /// 같은 설정·맵 목록에서 지금 순환 자리의 맵으로 자유 공간을 처음 상태로 다시 연다(결과 처리 없음). 입력원(연습 상대 포함)은 그대로 둔다.
        /// 이미 자유 연습이면 하지 않는다. 연습에서 시작한 월드인지는 부르는 쪽(PracticeSession)이 확인한다.
        /// </summary>
        public bool ReturnToPracticeSpace()
        {
            if (World == null || World.InPractice) return false;
            var config = World.Config;
            var arenas = new ArenaDef[World.ArenaCount];
            for (int i = 0; i < arenas.Length; i++) arenas[i] = World.GetArena(i);
            var state = SimState.CreatePractice(config, arenas, World.State.Rng.State | 1u, World.State.Match.Rotation);
            Begin(config, arenas, state);
            configFromTuning = true;
            return true;
        }

        void StartPreparedMatch(SimConfig config, ArenaDef[] arenas, uint matchSeed, bool allowLocalFastStart=true, MatchPhase onlinePhase=MatchPhase.Countdown)
        {
            var phase = allowLocalFastStart && skipCountdown ? MatchPhase.Fighting : onlinePhase;
            if (useLocalDevices)
            {
                Player1Input = brawlExperiment ? new MouseAimInputSource(() => World, 0) : (IInputSource)new KeyboardInputSource(KeyboardLayout.Left);
                Player2Input = brawlExperiment ? new DummyInputSource()
                    : GamepadInputSource.Available(0) ? new GamepadInputSource(0) : new KeyboardInputSource(KeyboardLayout.Right);
            }
            if (FrontendEnabled && Lockstep == null)
            {
                Player1Input = RouteFrontendInput(new MouseAimInputSource(() => World, 0), 0);
                Player2Input = RouteFrontendInput(new DummyInputSource(), 1, true);
            }
            Begin(config, arenas, SimState.CreateMatch(config, arenas, matchSeed, phase));
        }

        public SimConfig CreateConfig()
        {
            return PreviewConfig(FrontendEnabled);
        }

        /// <summary>Reads the same resolution path without starting a match or consuming randomness.</summary>
        public SimConfig PreviewConfig(bool includeFrontend)
        {
            var matchRules = rules;
            bool grip = gripControls && brawlExperiment;
            bool destruct = destructibleTerrain && brawlExperiment;
            matchRules.ReleaseGrabAtBoundary = matchRules.Switches.GrabEnabled;
            matchRules.LandThrowsAtTopBoundary = matchRules.Switches.GrabEnabled && grip && destruct;
            // 2026-12-03 피해 규칙: 던진 힘으로 박힐 때만 한 번 피해(던지기·착지·파편·상자·구조물 피해 0).
            matchRules.ThrowSlamOnly = matchRules.LandThrowsAtTopBoundary;
            var config = CreateConfig(combatTuning, matchRules, OnlineRematch,
                smoothBoxes: combatTuning == null || combatTuning.SmoothBoxRelease,
                stableConnectors: combatTuning == null || combatTuning.StableConnectorContacts,
                grip: grip, destruct: destruct, cells: voronoiCells, slime: slimeCharacter && grip, cursorCarry: true,
                // 2026-12-06 잡기 수정(헛잡기 후 이동·상대·파편 같은 기준). 슬라임 조작 경기에만 적용된다.
                grabRevision: true, breakableBoxes: true,
                // 2026-12-09 0.3.0 QA 반영(누를 때 잡기·타이밍 받아내기·싹쓸이 구간·돌진 잡기 안 A·경직 18·맵 밖 파편·작은 상자 조각). 잡기 수정 경기에만 적용된다.
                qaRevision: true);
            return includeFrontend && brawlExperiment
                ? CardCollectionRules.Apply(config, resultsSpace: resultsMap != null, lobbySpace: lobbyMap != null, vsIntro: false, lobbyExit: true,
                    resultsCeremonyTicks: ResultsCeremonyTicksFor(resultsMap), resultsPropReleaseTick: ResultsPropReleaseTickFor(resultsMap), cardDraft: true,
                    // 2026-12-08 파워업 카드 8종(시험 카드 대신, 카드별 최대 장수).
                    powerCards: true) : config;
        }

        /// <summary>결과 발표 잠금 틱(2026-11-20): 결과 맵의 발표 값. 결과 맵이 없으면 0.</summary>
        static int ResultsCeremonyTicksFor(Maps.MapDefinition results) =>
            results == null ? 0 : Mathf.Max(1, results.ResultsStage.unlockTick);

        /// <summary>결과 공간 물리 시작 틱: 결과 맵에 물리 상자(점수 숫자 발판, 2026-11-20)가 있을 때만 글자 낙하 틱. 아니면 0(물리 없음).</summary>
        static int ResultsPropReleaseTickFor(Maps.MapDefinition results) =>
            results == null || results.PhysicalBoxCount == 0 ? 0 : Mathf.Max(1, results.ResultsStage.signDropTick);

        System.Collections.Generic.IEnumerable<int> ResultsCeremonyCandidates()
        {
            yield return CardCollectionRules.ResultsCeremonyTicks;
            int current = ResultsCeremonyTicksFor(resultsMap);
            if (current > 0 && current != CardCollectionRules.ResultsCeremonyTicks) yield return current;
        }

        System.Collections.Generic.IEnumerable<int> ResultsPropReleaseCandidates()
        {
            yield return 0;
            int current = ResultsPropReleaseTickFor(resultsMap);
            yield return current > 0 ? current : CardCollectionRules.ResultsSignTick;
        }

        SimConfig CreateConfig(CombatTuning combat, in RuleSet ruleSet, bool onlineRematch = false,
            bool separateChargeInput = true, bool combinedAttackInput = true,
            bool revisedBalance = true, bool smoothBoxes = false, bool stableConnectors = false, bool grip = false,
            bool destruct = false, bool cells = false, bool slime = false, bool cursorCarry = false, bool grabRevision = false, bool breakableBoxes = false,
            bool qaRevision = false)
        {
            var match = movementTuning != null ? movementTuning.Match : MatchParams.Default;
            var movement = movementTuning != null ? movementTuning.Movement : MovementParams.Default;
            var combatParams = combat != null ? combat.Combat : CombatParams.Default;
            var matchParams = brawlExperiment ? BrawlParams.Match(match) : match;
            matchParams.RematchBothHold = onlineRematch;
            const bool bothBody = true; // 2026-11-11 폼 전투 제거: 두 선수 모두 늘 몸 폼이다.
            combatParams.Props.SmoothBoxRelease = smoothBoxes && brawlExperiment && bothBody;
            combatParams.Props.StableConnectorContacts = stableConnectors && brawlExperiment && bothBody;
            combatParams.Props.ReleasedBoxFrictionScale = Mathf.Clamp(combat != null ? combat.ReleasedBoxFrictionScale : 0.15f, 0.02f, 1f);
            var brawlCombat = BrawlParams.Combat(combatParams, surfaceMode, separateChargeInput,
                combinedAttackInput && bothBody, revisedBalance && bothBody, grip && bothBody, slime && grip && bothBody,
                grabRevision && slime && grip && bothBody, qaRevision && grabRevision && slime && grip && bothBody);
            // 리워크 3단계 경기장 부분 파괴(꺼져 있으면 설정 체크섬에 들어가지 않는다).
            if (destruct && bothBody)
            {
                brawlCombat.Destruct = DestructParams.Default;
                brawlCombat.Destruct.Cells = cells;
                brawlCombat.Destruct.BreakableBoxes = cells && breakableBoxes;
                brawlCombat.Destruct.CursorCarry = cursorCarry && brawlCombat.Grip.SlimeHandling;
                // 2026-12-09 0.3.0 QA 반영: 맵 밖에서 멈춘 파편 부스러뜨리기(약 0.5초, 파워업 설정에서만 동작), 작은 상자 조각을 파편으로.
                if (brawlCombat.Grip.PressGrab)
                {
                    brawlCombat.Destruct.OffMapCrumbleTicks = 30;
                    brawlCombat.Destruct.SmallChunkShards = cells && breakableBoxes;
                    brawlCombat.Destruct.SmallChunkMaxArea = 0.7f;
                    brawlCombat.Destruct.SmallChunkMaxRadius = 0.6f;
                    brawlCombat.Destruct.SmallChunkHullSlack = 0.1f;
                }
                // 2026-11-26: 지형이 부서지는 경기는 경계 구조 튕김(밖으로 나가면 위로 띄워 다시 들어옴).
                brawlCombat.Rescue = BoundaryRescueParams.Default;
            }
            return new SimConfig(
                brawlExperiment ? BrawlParams.Movement(movement) : movement,
                matchParams,
                // 몸 폼 전투 값은 늘 적용한다(2026-11-11 폼 전투 제거 뒤 유일한 전투). 이동·경기 수치만 brawlExperiment를 따른다(Sandbox).
                brawlCombat,
                ruleSet);
        }

        public void Begin(SimConfig config, ArenaDef arena, in SimState initial) => Begin(config, new[] { arena }, initial);

        public void Begin(SimConfig config, ArenaDef[] arenas, in SimState initial)
        {
            EndPrediction();
            AbsentSlot = -1;
            // 화면 전용(2026-11-21): 메인 화면의 로비 공간에서 코드로 참가하면 같은 로비 맵 장면을 다시 쌓지 않고 이어 간다(방장 P1은 바로 보임).
            bool keepScene = KeepLobbySceneOnNextBegin && initial.Match.Phase == MatchPhase.Lobby;
            KeepLobbySceneOnNextBegin = false;
            LobbySceneContinued = keepScene; ContinuedLobbySlot = keepScene ? 0 : -1;
            ClearDisplayCorrection();
            World = new SimWorld(config, arenas, initial);
            previousState = initial;
            configFromTuning = false;
            Playback = null;
            delay1.Reset(inputDelayTicks);
            delay2.Reset(inputDelayTicks);
            clock.Reset();
            lastRealtime = Time.realtimeSinceStartupAsDouble;
            TicksRun = 0;
            StopAtTick = 0;
            Recording = null;
            if (syncTest != null)
                syncTest = new SyncTest<SimWorld>(World);
            Running = true;
            MatchBegan?.Invoke(this);
        }

        /// <summary>F8. 켜면 매 틱 7틱 되감기 검사를 하고 불일치를 오류 로그로 남긴다.</summary>
        public void SetSyncTest(bool enabled, int rollbackTicks = SyncTest<SimWorld>.DefaultRollbackTicks)
        {
            syncTest = enabled && World != null ? new SyncTest<SimWorld>(World, rollbackTicks) : null;
        }

        public void StartRecording(string mode)
        {
            if (World == null)
                return;
            var s = World.State;
            // 기록은 현재 상태를 시작점으로 삼을 수 없으므로(라운드 생성 값만 저장) 라운드 시작 직후에만 의미가 있다.
            var arenas = new ArenaDef[World.ArenaCount];
            for (int i = 0; i < arenas.Length; i++)
                arenas[i] = World.GetArena(i);
            Recording = InputRecording.Begin(World.Config, arenas, s.Match.Rotation, s.Rng.State, s.Fighter0.Position, s.Fighter1.Position, s.Match.Phase, mode);
            if (Recording.InitialChecksum != World.ComputeChecksum())
            {
                Debug.LogWarning("[Knockbox] 입력 기록은 라운드 시작 상태에서만 시작할 수 있음");
                Recording = null;
            }
        }

        public InputRecording StopRecording()
        {
            var rec = Recording;
            Recording = null;
            rec?.Finish(World.ComputeChecksum());
            return rec;
        }

        void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            double elapsed = now - lastRealtime;
            lastRealtime = now;
            if (!Running || World == null || PredictionDriven)
                return;

            int ticks = clock.Advance(elapsed);
            for (int i = 0; i < ticks && Running; i++)
            {
                if (!StepOnce())
                    break;
            }
        }

        /// <summary>한 틱 진행한다. 일시정지 중 한 틱 진행(Ctrl+O)에도 쓴다. 락스텝에서 상대 입력이 아직 없으면 진행하지 않고 false.</summary>
        public bool StepOnce()
        {
            if (World == null || PredictionDriven)
                return false;
            int tick = World.State.Tick;
            InputFrame p1, p2;
            if (Lockstep != null)
            {
                if (!Lockstep.TryGetInputs(tick, out p1, out p2))
                    return false;
            }
            else
            {
                p1 = delay1.Push(Player1Input != null ? Player1Input.Poll(tick) : default);
                p2 = delay2.Push(Player2Input != null ? Player2Input.Poll(tick) : default);
            }
            Recording?.Append(p1, p2);
            lastStepInput[0] = p1; lastStepInput[1] = p2;

            previousState = World.State;
            if (syncTest != null)
            {
                if (!syncTest.Advance(p1, p2))
                    Debug.LogError("[Knockbox] " + syncTest.LastMismatch);
            }
            else
            {
                World.Step(p1, p2);
                HoldPracticePickTimer();
            }
            TicksRun++;
            bool roundTransition = false;
            for (int i = 0; i < World.Events.Count; i++)
            {
                ref readonly var e = ref World.Events[i];
                // 로비 맵(2026-11-19)은 카드 선택 무대처럼 바닥만 있어 맵 끝에서 멈추는 것이 정상이다(경계 튕김 피해를 쓰지 않으려고 경계를 끔).
                if (e.Type == SimEventType.OutOfBounds && !World.InLobby)
                    Debug.LogWarning($"[Knockbox] 경기장 밖으로 나가 되돌림(버그 신호): {e}");
                else if (e.Type == SimEventType.RoundTransition)
                    roundTransition = true;
            }
            if (World.Events.Dropped > 0)
                Debug.LogWarning($"[Knockbox] 이벤트 버퍼가 넘쳐 {World.Events.Dropped}개를 버림(틱 {World.State.Tick})");
            Ticked?.Invoke(this);
            if (roundTransition)
                ApplyTuningAtRoundTransition();

            if (Playback != null && TicksRun == Playback.Count)
            {
                bool same = !Playback.HasFinalChecksum || World.ComputeChecksum() == Playback.FinalChecksum;
                if (same)
                    Debug.Log($"[Knockbox] 기록 재생 끝({Playback.Count}틱): 최종 체크섬이 기록과 같음");
                else
                    Debug.LogWarning($"[Knockbox] 기록 재생 끝({Playback.Count}틱): 최종 체크섬이 기록과 다름");
            }

            if (StopAtTick > 0 && World.State.Tick >= StopAtTick)
                Running = false;
            return true;
        }

        public void BeginPrediction(int localSlot, SimWorld confirmed)
        {
            if (confirmed == null) throw new ArgumentNullException(nameof(confirmed));
            // 혼자 기다리던 로비는 연습용 재대결 설정이었다. 첫 공유 틱부터 예측·확정 월드가 같은 합의 설정을 쓴다.
            if (World.InLobby && World.Config.ComputeChecksum() != confirmed.Config.ComputeChecksum())
                World.ConfigureSharedLobby(confirmed.Config);
            predictionSlot = localSlot; confirmedWorld = confirmed; predictionAlpha = 1;
            PredictionDriven = true;
            if (AbsentSlot == 1 && World != null && World.InLobby) AbsentSlot = -1; // 혼자 로비를 이어 공유 로비가 됨
        }

        public void StepPrediction(in SimState restored, InputFrame p1, InputFrame p2)
        {
            if (!PredictionDriven) throw new InvalidOperationException("Fusion 예측 경기가 시작되지 않았습니다.");
            World.State = restored;
            previousState = restored;
            AbsentSlot = -1;
            lastStepInput[0] = p1; lastStepInput[1] = p2;
            World.Step(p1, p2);
        }

        public void SetPredictionRenderState(in SimState state, float alpha)
        {
            if (!PredictionDriven) return;
            if (World.State.Tick != state.Tick) previousState = World.State;
            World.State = state;
            predictionAlpha = Mathf.Clamp01(alpha);
        }

        public void PublishConfirmedTick()
        {
            if (!PredictionDriven) return;
            TicksRun = confirmedWorld.State.Tick;
            Ticked?.Invoke(this);
        }

        public void EndPrediction()
        {
            PredictionDriven = false;
            LobbySceneContinued = false; ContinuedLobbySlot = -1;
            ClearDisplayCorrection();
            confirmedWorld = null;
            predictionSlot = 0;
        }

        /// <summary>
        /// RoundTransition 훅: 튜닝을 다시 읽어 다음 라운드부터 반영한다(06-match-and-tools.md 1절).
        /// 바뀐 것이 없으면 그대로 둔다. 바뀌면 입력 기록과 SyncTest는 이 지점 이전과 설정이 달라진다.
        /// </summary>
        void ApplyTuningAtRoundTransition()
        {
            if (!configFromTuning || LiveTuningLocked)
                return;
            var config = CreateConfig();
            if (config.ComputeChecksum() == World.Config.ComputeChecksum())
                return;
            World.ReplaceConfig(config);
            Debug.Log("[Knockbox] 다음 라운드부터 바뀐 튜닝을 적용함");
            if (Recording != null)
                Debug.LogWarning("[Knockbox] 기록 도중 설정이 바뀌어 이 입력 기록은 재생 결과가 달라질 수 있음");
            if (syncTest != null)
                syncTest = new SyncTest<SimWorld>(World, syncTest.RollbackTicks);
        }
    }
}
