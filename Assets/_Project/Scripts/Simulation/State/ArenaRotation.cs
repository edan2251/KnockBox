using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 같은 방의 라운드와 재대결은 등록된 경기장을 한 번씩 사용한다. 롤백에는 현재 맵과 순서의 위치만 담는다.
    /// </summary>
    [Serializable]
    public struct ArenaRotation
    {
        const uint RoomDeckFlag = 1u << 31; // 구 기록의 8칸에는 0~7만 들어가므로 최상위 비트는 항상 0이다.
        internal const int PackedLimit = 8;

        public uint Seed;
        /// <summary>새 방은 현재 맵 번호와 RoomDeckFlag, 구 기록은 4비트씩 담은 순서.</summary>
        public uint Order;
        public int Count;
        /// <summary>이번 바퀴에서 몇 번째 맵인지(0부터).</summary>
        public int Slot;
        /// <summary>몇 번째 바퀴인지(0부터).</summary>
        public int Cycle;

        /// <summary>지금 라운드의 맵 번호(월드에 넘긴 맵 배열의 인덱스).</summary>
        public readonly int Current => UsesRoomDeck ? (int)(Order & ~RoomDeckFlag) : Count > 1 ? Get(Order, Slot) : 0;
        public readonly bool UsesRoomDeck => (Order & RoomDeckFlag) != 0;

        public static ArenaRotation Create(uint seed, int count)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count), "경기장이 하나 이상 필요합니다.");
            var rotation = new ArenaRotation { Seed = seed, Count = count };
            if (count > 1) rotation.SelectFromRoomDeck(null);
            return rotation;
        }

        internal static ArenaRotation CreatePacked(uint seed, int count)
        {
            if (count < 1 || count > PackedLimit) throw new ArgumentOutOfRangeException(nameof(count));
            return new ArenaRotation { Seed = seed, Count = count, Order = count > 1 ? Shuffle(seed, 0, count, -1) : 0 };
        }

        /// <summary>다음 라운드의 맵으로. 바퀴가 끝나면 새로 섞는다.</summary>
        public void Advance() => Advance(null);

        public void Advance(DeckCache cache)
        {
            if (Count <= 1)
                return;
            int previous = Current;
            Slot++;
            if (Slot == Count)
            {
                Slot = 0;
                Cycle = unchecked(Cycle + 1);
                if (!UsesRoomDeck) Order = Shuffle(Seed, Cycle, Count, previous);
            }
            if (UsesRoomDeck) SelectFromRoomDeck(cache);
        }

        public void AdvanceForRematch(ref SimRng rng, bool legacyRules, DeckCache cache = null)
        {
            if (!legacyRules && Count > 1)
            {
                uint seed = rng.NextUInt(); // 전투 난수는 이전과 같은 횟수만큼 소비한다.
                if (!UsesRoomDeck) { this = CreatePacked(seed, Count); return; }
            }
            Advance(cache);
        }

        // 두 맵이면 겹치지 않는 유일한 순서는 교대다. 나머지는 바퀴마다 새로 섞는다.
        void SelectFromRoomDeck(DeckCache cache)
        {
            int cycle = Count == 2 ? 0 : Cycle;
            // 첫 칸은 항상 첫 추첨이므로 방과 로비를 열 때 순서표 전체를 만들 필요가 없다.
            int map = Slot == 0 ? DeckRng(Seed, cycle).Range(0, Count) : (cache ?? new DeckCache()).MapAt(Seed, cycle, Count, Slot);
            Order = RoomDeckFlag | (uint)map;
        }

        static SimRng DeckRng(uint seed, int cycle)
        {
            var hash = Hasher.Create();
            hash.AddUInt(seed);
            hash.AddInt(cycle);
            return new SimRng(hash.Hash);
        }

        /// <summary>월드별 순서표. 다른 바퀴로 롤백하면 시드와 바퀴 번호로 복원하며, 스냅샷에는 배열을 넣지 않는다.</summary>
        public sealed class DeckCache
        {
            uint seed;
            int cycle;
            int[] maps;

            internal int MapAt(uint nextSeed, int nextCycle, int count, int slot)
            {
                if (maps == null || seed != nextSeed || cycle != nextCycle || maps.Length != count)
                {
                    maps = MakeOrder(nextSeed, nextCycle, count);
                    seed = nextSeed;
                    cycle = nextCycle;
                }
                return maps[slot];
            }

            static int[] MakeOrder(uint seed, int cycle, int count)
            {
                var order = Shuffled(seed, cycle, count, count - 1);
                int window = count / 3;
                if (window == 0) return order;

                // 다음 바퀴 첫 1/3은 그대로 두고, 그 맵들을 이번 바퀴 끝 1/3에서 가운데로 옮긴다.
                // 가운데가 끝 구간 이상이므로 항상 교환 상대가 있다. 이전 바퀴 전체를 재생할 필요도 없다.
                var next = Shuffled(seed, unchecked(cycle + 1), count, window);
                var opensNext = new bool[count];
                for (int i = 0; i < window; i++) opensNext[next[i]] = true;
                int middle = window;
                for (int end = count - window; end < count; end++)
                {
                    if (!opensNext[order[end]]) continue;
                    while (opensNext[order[middle]]) middle++;
                    (order[end], order[middle]) = (order[middle], order[end]);
                    middle++;
                }
                return order;
            }

            static int[] Shuffled(uint seed, int cycle, int count, int draws)
            {
                var rng = DeckRng(seed, cycle);
                var order = new int[count];
                for (int i = 0; i < count; i++) order[i] = i;
                for (int i = 0; i < draws; i++)
                {
                    int other = rng.Range(i, count);
                    (order[i], order[other]) = (order[other], order[i]);
                }
                return order;
            }
        }

        static int Get(uint order, int slot) => (int)((order >> (slot * 4)) & 0xFu);

        static uint Swap(uint order, int i, int j)
        {
            uint a = (uint)Get(order, i), b = (uint)Get(order, j);
            order &= ~((0xFu << (i * 4)) | (0xFu << (j * 4)));
            return order | (b << (i * 4)) | (a << (j * 4));
        }

        /// <summary>시드와 바퀴 번호로 정해지는 피셔-예이츠 섞기. 첫 맵이 avoidFirst면 두 번째와 바꾼다.</summary>
        static uint Shuffle(uint seed, int cycle, int count, int avoidFirst)
        {
            var h = Hasher.Create();
            h.AddUInt(seed);
            h.AddInt(cycle);
            var rng = new SimRng(h.Hash);
            uint order = 0;
            for (int i = 0; i < count; i++)
                order |= (uint)i << (i * 4);
            for (int i = count - 1; i > 0; i--)
                order = Swap(order, i, rng.Range(0, i + 1));
            if (Get(order, 0) == avoidFirst)
                order = Swap(order, 0, 1);
            return order;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Seed), Seed);
            v.Value(nameof(Order), Order);
            v.Value(nameof(Count), Count);
            v.Value(nameof(Slot), Slot);
            v.Value(nameof(Cycle), Cycle);
        }
    }
}
