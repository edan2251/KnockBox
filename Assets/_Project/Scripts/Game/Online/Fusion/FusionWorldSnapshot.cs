using System;
using Fusion;
using Knockbox.Simulation;

namespace Knockbox.Game.Online
{
    /// <summary>
    /// Same-build Windows snapshot, not a file/replay format. Includes every SimState byte,
    /// including RNG, card inventory, prop contacts and inactive compatibility state.
    /// A size change requires an explicit schema/version update and round-trip tests.
    /// </summary>
    public unsafe struct FusionWorldSnapshot : INetworkStruct
    {
        // 2026-11-16 8692 → 8700: 결과 공간의 FighterState.Arriving(선수당 4바이트 정렬).
        // 2026-11-21: 확정된 종료 종류와 점수 채움 시작값. 예전 기록의 상태 체크섬은 기본값일 때 그대로다.
        // 2026-11-24 8708 → 9780: 리워크 3단계 경기장 부분 파괴 상태(SimState.Terrain: 잘린 지형 조각 12·조각 3, 두 점 절단).
        //   (당시) Mono는 10,000바이트 이상의 값 형식을 값으로 넘기지 못하므로 SimState 전체를 그 아래로 두었다.
        //   파괴가 꺼진 경기의 상태 체크섬은 그대로이고, 크기가 접속 버전 문자열에 들어가 예전 빌드와 섞이지 않는다.
        // 2026-11-25 9780 → 9240: 상태는 참조로만 넘겨 Mono 값 인자 제한(10,000바이트)과 상관없어졌다(SimulationRulesTests가 지킨다).
        //   구조물 몸의 작은 정수를 1·2바이트로(값·체크섬 그대로), 파괴 상태를 정수 좌표·방사형 금·물리 조각으로 바꿨다.
        // 2026-11-26 9240 → 9816: 모든 지형 파괴로 조각 자리 24 → 40(테두리·바닥·결과 공간까지), 조각 색, 미룬 던지기 피해.
        // 2026-11-26 9816 → 9880: 보로노이 칸 손상(칸 256 × 2비트, 외곽 지형 포함). 칸을 쓰지 않는 경기의 상태 체크섬은 그대로.
        // 2026-11-28 9880 → 9856: 가시·단방향 발판·튕김판 삭제로 선수 상태에서 세 칸(하강 틱·하강 발판·가시 면역)을 뺐다. 상태 체크섬은 고정값으로 그대로.
        // 2026-11-30 9856 → 9936: 여덟 파편의 손 위치와 현재·목표 방향을 예측 복원에 포함한다.
        // 2026-12-03 9936 → 9884: 박힘 피해 방향(선수당 Vec2, 두 선수 +16) 추가, 무기 상태(SimState.Weapon) 삭제. 무기가 꺼진 경기의 상태 체크섬은 그대로.
        // 2026-12-05 9884 → 9900: 모놀리스 개편의 카드 다섯째 칸(선수당 AugmentState.Slot4)과 경기 시작 선택(MatchState.OpeningLeft·OpeningNext).
        //   세 값이 0인 그 전 기록의 상태 체크섬은 그대로.
        // 2026-12-08: surviving box cells and their source for each physics body.
        public const int ByteCount = 10284;
        public const int WordCount = ByteCount / sizeof(int);
        public fixed int Words[WordCount];

        public static int ActualByteCount => sizeof(SimState);

        /// <summary>상태는 in으로 받는다(Mono는 10,000바이트 이상인 값 형식을 값 인자로 넘기지 못한다. 반환은 된다).</summary>
        public static FusionWorldSnapshot Capture(in SimState state)
        {
            ValidateLayout();
            FusionWorldSnapshot snapshot = default;
            fixed (SimState* source = &state) Buffer.MemoryCopy(source, snapshot.Words, ByteCount, ByteCount);
            return snapshot;
        }

        public SimState Restore()
        {
            ValidateLayout();
            SimState state = default;
            fixed (int* source = Words) Buffer.MemoryCopy(source, &state, ByteCount, ByteCount);
            return state;
        }

        public static void ValidateLayout()
        {
            if (sizeof(SimState) != ByteCount || !BitConverter.IsLittleEndian)
                throw new InvalidOperationException("Fusion 전투 스냅샷 형식이 현재 빌드와 다릅니다.");
        }
    }
}
