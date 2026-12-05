using System;

namespace Knockbox.Simulation
{
    public enum MatchEndKind : byte { Normal, SurrenderP1, SurrenderP2, LeaveP1, LeaveP2 }
    /// <summary>
    /// 경기 흐름(06-match-and-tools.md 1절).
    /// Countdown → Fighting → KO → RoundEnd(1틱) → RoundTransition(1틱, 훅) → Countdown, 또는 RoundEnd → MatchEnd.
    /// 세트 흐름(카드 흐름, 레거시가 아닌 규칙): Countdown → … → RoundEnd → (세트 종료면) SetPick(세트 패자) → RoundTransition.
    /// 새 단계는 끝에 붙여 기존 번호를 바꾸지 않는다.
    /// </summary>
    public enum MatchPhase : byte
    {
        Countdown,
        Fighting,
        KO,
        RoundEnd,
        RoundTransition,
        MatchEnd,
        // 6은 폼 시대의 FormSelect 자리다. 기록·체크섬 호환을 위해 번호를 비워 둔다(2026-11-11 폼 전투 제거).
        /// <summary>세트가 끝난 뒤 세트 패자만 고르는 단계(D-050).</summary>
        SetPick = 7,
        /// <summary>
        /// 온라인 방의 대기 공간(2026-11-16 게임 흐름 CP3). 로비 맵에서 두 선수가 자유롭게 움직이고, 둘 다 준비하면 1라운드 Countdown으로 간다.
        /// MatchParams.LobbySpace를 켠 온라인 경기에서만 이 단계로 시작한다.
        /// </summary>
        Lobby = 8,
        /// <summary>
        /// 로비에서 첫 경기로 나가는 짧은 전환(2026-11-19). 둘 다 준비한 틱에 들어와 MatchParams.LobbyExitTicks 동안 두 선수·조작을 멈추고
        /// (화면은 로비 맵에서 두 선수가 튀어 올랐다 떨어져 나가는 연출을 보여 준다) 끝나면 1라운드 Countdown으로 간다.
        /// LobbyExitTicks가 0인 설정(그 전 기록)은 이 단계를 거치지 않는다.
        /// </summary>
        LobbyExit = 9,
        /// <summary>
        /// 로컬 연습의 자유 공간(2026-11-30 연습 모드 개편). 경기 맵에서 카운트다운·점수 없이 바로 움직이고, KO되면 그 선수만 자기 시작 위치 위에서 다시 떨어진다.
        /// 부서진 지형·파편은 이 단계 동안 남는다. P1 혼자 준비 비트를 보내면 같은 맵으로 새 경기(1라운드 Countdown)를 시작한다.
        /// 로컬 연습 월드에서만 만든다(SimState.CreatePractice). 온라인·기록은 이 단계로 시작하지 않는다.
        /// </summary>
        Practice = 10,
    }

    /// <summary>선택지 번호. 0 없음, 증강(카드)은 AugmentBase + 증강 번호(CP23). 1~3은 폼 시대의 폼 획득 번호였다.</summary>
    public static class PickOption
    {
        public const int None = 0;
        public const int AugmentBase = 16;
        public static bool IsAugment(int option) => option >= AugmentBase;
        public static int AugmentOf(int option) => option - AugmentBase;
    }

    [Serializable]
    public struct MatchState
    {
        public MatchPhase Phase;
        /// <summary>현재 단계에 들어온 뒤 지난 틱 수.</summary>
        public int PhaseTick;
        /// <summary>1부터 센다(경기 전체에서 이어 센다).</summary>
        public int Round;
        /// <summary>라운드 점수(세트 흐름에서는 지금 세트 안, 세트가 끝나면 0).</summary>
        public int Score0;
        public int Score1;
        /// <summary>세트스코어(세트 흐름).</summary>
        public int SetScore0;
        public int SetScore1;
        /// <summary>지금 세트 번호(1부터).</summary>
        public int Set;
        /// <summary>경기에서 한 선택 수(최대 MaxPicks).</summary>
        public int Picks0;
        public int Picks1;
        /// <summary>SetPick의 고르는 쪽(0, 1), 아니면 -1.</summary>
        public int Picker;
        /// <summary>선택지(PickOption). 쓰지 않는 칸은 None.</summary>
        public int Option0;
        public int Option1;
        public int Option2;
        public int Option3;
        /// <summary>선택을 마친 틱(PhaseTick 기준, 아직이면 -1). PickHoldTicks 뒤 다음 단계로.</summary>
        public int PickedAt;
        /// <summary>마지막 KO의 승자. 0, 1, 또는 무승부·미정이면 -1.</summary>
        public int RoundWinner;
        public MatchEndKind EndKind;
        /// <summary>최종 점수는 즉시 확정하고, 이 값부터 원을 채우는 것은 화면에서만 한다.</summary>
        public int WinnerSetsBeforeForfeit;
        /// <summary>
        /// 경기 시작 선택(2026-12-05, MatchParams.OpeningPick)에서 남은 차례(지금 차례 포함, 2 → 1 → 0). 0이면 세트 패자 선택이거나 선택 단계가 아니다.
        /// </summary>
        public int OpeningLeft;
        /// <summary>다음 경기 시작 선택의 첫 선택자(0 = P1, 1 = P2). 경기 시작 선택을 열 때마다 번갈아 바꾼다(재대결마다 선공 교대).</summary>
        public int OpeningNext;
        /// <summary>경기 시작 선택 중인지(SetPick 단계이면서 남은 차례가 있음).</summary>
        public readonly bool InOpening => Phase == MatchPhase.SetPick && OpeningLeft > 0;
        public readonly bool Forfeited => EndKind != MatchEndKind.Normal;
        public readonly bool Departed => EndKind == MatchEndKind.LeaveP1 || EndKind == MatchEndKind.LeaveP2;
        public readonly int ForfeitLoser => EndKind == MatchEndKind.SurrenderP1 || EndKind == MatchEndKind.LeaveP1 ? 0 : 1;
        /// <summary>라운드마다 맵 교체(CP12). 롤백 대상이라 상태에 둔다.</summary>
        public ArenaRotation Rotation;

        public readonly int GetScore(int fighter) => fighter == 0 ? Score0 : Score1;
        public readonly int GetSetScore(int fighter) => fighter == 0 ? SetScore0 : SetScore1;
        public readonly int GetPicks(int fighter) => fighter == 0 ? Picks0 : Picks1;

        public readonly int GetOption(int index) => index == 0 ? Option0 : index == 1 ? Option1 : index == 2 ? Option2 : index == 3 ? Option3 : PickOption.None;

        public void SetOption(int index, int option)
        {
            switch (index)
            {
                case 0: Option0 = option; break;
                case 1: Option1 = option; break;
                case 2: Option2 = option; break;
                case 3: Option3 = option; break;
            }
        }

        public readonly int OptionCount => (Option0 != 0 ? 1 : 0) + (Option1 != 0 ? 1 : 0) + (Option2 != 0 ? 1 : 0) + (Option3 != 0 ? 1 : 0);

        public const int MaxOptions = 4;

        public void SetPhase(MatchPhase phase)
        {
            Phase = phase;
            PhaseTick = 0;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Phase), (int)Phase);
            v.Value(nameof(PhaseTick), PhaseTick);
            v.Value(nameof(Round), Round);
            v.Value(nameof(Score0), Score0);
            v.Value(nameof(Score1), Score1);
            v.Value(nameof(RoundWinner), RoundWinner);
            // 예전 기록은 두 값이 0이다. 기존 체크섬 필드 순서와 값을 그대로 보존한다.
            if (EndKind != MatchEndKind.Normal)
            {
                v.Value(nameof(EndKind), (int)EndKind);
                v.Value(nameof(WinnerSetsBeforeForfeit), WinnerSetsBeforeForfeit);
            }
            v.Value(nameof(SetScore0), SetScore0);
            v.Value(nameof(SetScore1), SetScore1);
            v.Value(nameof(Set), Set);
            v.Value(nameof(Picks0), Picks0);
            v.Value(nameof(Picks1), Picks1);
            v.Value(nameof(Picker), Picker);
            v.Value(nameof(Option0), Option0);
            v.Value(nameof(Option1), Option1);
            v.Value(nameof(Option2), Option2);
            v.Value(nameof(Option3), Option3);
            // 폼 시대의 FormChoice0·1 자리(항상 -1). 기록·체크섬 호환용이며 2단계에서 제거한다.
            v.Value("FormChoice0", -1);
            v.Value("FormChoice1", -1);
            v.Value(nameof(PickedAt), PickedAt);
            // 경기 시작 선택(2026-12-05): 그 전 기록은 둘 다 늘 0이라 0이 아닐 때만 넣는다(기존 체크섬 그대로).
            if (OpeningLeft != 0)
                v.Value(nameof(OpeningLeft), OpeningLeft);
            if (OpeningNext != 0)
                v.Value(nameof(OpeningNext), OpeningNext);
            v.Begin(nameof(Rotation));
            Rotation.Visit(ref v);
            v.End();
        }
    }
}
