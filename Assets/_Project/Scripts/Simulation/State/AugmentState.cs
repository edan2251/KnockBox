using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 파이터의 증강 획득 목록(10-forms-and-growth.md 5.3, CP23). 경기 끝까지 유지된다(D-051).
    /// 선택이 경기당 최대 5번(경기 시작 1장 + 세트 패배 보상 최대 4장, 2026-12-05)이라 칸 5개다. 그 전 설정은 MaxPicks 4라 다섯째 칸을 쓰지 않는다.
    /// 같은 카드를 다시 얻으면 칸을 하나 더 쓴다(중복 가능 카드).
    /// 칸 값은 증강 번호 + 1(0은 빈 칸). 적용 결과는 목록과 설정에서 매번 결정적으로 계산하므로 상태에 두지 않는다.
    /// </summary>
    [Serializable]
    public struct AugmentState
    {
        public const int Capacity = 5;

        public int Count;
        public int Slot0;
        public int Slot1;
        public int Slot2;
        public int Slot3;
        public int Slot4;

        public readonly int Get(int index) =>
            (index == 0 ? Slot0 : index == 1 ? Slot1 : index == 2 ? Slot2 : index == 3 ? Slot3 : index == 4 ? Slot4 : 0) - 1;

        public void Add(int id)
        {
            if (Count >= Capacity)
                return;
            switch (Count)
            {
                case 0: Slot0 = id + 1; break;
                case 1: Slot1 = id + 1; break;
                case 2: Slot2 = id + 1; break;
                case 3: Slot3 = id + 1; break;
                default: Slot4 = id + 1; break;
            }
            Count++;
        }

        /// <summary>그 증강을 몇 번 가졌는지.</summary>
        public readonly int Stacks(int id)
        {
            int n = 0;
            for (int i = 0; i < Count; i++)
            {
                if (Get(i) == id)
                    n++;
            }
            return n;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Count), Count);
            v.Value(nameof(Slot0), Slot0);
            v.Value(nameof(Slot1), Slot1);
            v.Value(nameof(Slot2), Slot2);
            v.Value(nameof(Slot3), Slot3);
            // 다섯째 칸(2026-12-05)은 쓸 때만 넣는다(그 전 기록은 늘 비어 있어 체크섬 그대로).
            if (Slot4 != 0)
                v.Value(nameof(Slot4), Slot4);
        }
    }
}
