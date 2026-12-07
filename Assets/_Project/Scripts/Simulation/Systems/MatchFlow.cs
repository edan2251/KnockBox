namespace Knockbox.Simulation
{
    /// <summary>
    /// 라운드·세트·경기 흐름의 선택 단계(10-forms-and-growth.md 4.6·4.7 개정, CP22).
    /// 선택 입력은 버튼 비트를 선택 번호로 읽는다: 점프 = 1번, 공격 = 2번, 대시 = 3번, 가드 = 4번(누른 틱).
    /// 고르지 않으면 PickTimeoutTicks 뒤 상태의 난수로 정한다. 무엇을 골랐는지는 이벤트에 담지 않는다(D-040).
    /// 후보와 고른 카드는 상태에 있어 두 선수 화면 모두 볼 수 있다(모놀리스 선택은 공개).
    /// </summary>
    public static class MatchFlow
    {
        /// <summary>선택 번호 → 버튼(점프, 공격, 대시, 가드).</summary>
        public static InputButtons OptionButton(int index) =>
            index == 0 ? InputButtons.Jump : index == 1 ? InputButtons.Attack : index == 2 ? InputButtons.Dash : index == 3 ? InputButtons.Guard : InputButtons.None;

        /// <summary>이번 틱에 새로 누른 선택 번호(0~count-1), 없으면 -1. 여러 개면 앞 번호.</summary>
        public static int PressedOption(InputButtons pressed, int count)
        {
            for (int i = 0; i < count && i < MatchState.MaxOptions; i++)
            {
                if ((pressed & OptionButton(i)) != 0)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// 선택지 만들기: 카드 흐름이면 카드 후보, 아니면 없음. 보유 칸이 다 찼으면 0.
        /// 카드 뽑기(MatchParams.DrawCards)를 켠 설정은 그 선수 몫으로 무작위 후보를 뽑고(DrawCards), 끈 설정(그 전 기록)은 카드 목록 3장을 번호 순서로.
        /// </summary>
        public static int BuildOptions(ref MatchState m, ref SimRng rng, in FighterState f, SimConfig config)
        {
            for (int i = 0; i < MatchState.MaxOptions; i++)
                m.SetOption(i, PickOption.None);
            if (config.Match.CollectCardsOnly)
            {
                if (f.Augments.Count >= AugmentState.Capacity) return 0;
                if (config.Match.DrawCards)
                    return DrawCards(ref m, ref rng, f.Augments, config);
                for (int i = 0; i < CardCollectionRules.CardCount; i++)
                    m.SetOption(i, PickOption.AugmentBase + CardCollectionRules.FirstCardId + i);
                return CardCollectionRules.CardCount;
            }
            // 카드 흐름이 아닌 세트 흐름에는 고를 것이 없다(폼 획득·폼 증강 후보는 폼 전투와 함께 제거).
            return 0;
        }

        /// <summary>
        /// 그 선수에게 후보로 나올 수 있는 카드인지: 카드 번호, 등급 가중치가 0보다 큼, 그 선수가 더 가질 수 있음(<see cref="CanHoldMore"/>).
        /// 상대의 보유 장수는 보지 않는다.
        /// </summary>
        public static bool CanOffer(in AugmentDef card, in AugmentState held, in MatchParams match) =>
            CardCollectionRules.IsCard(card.Id) && match.RarityWeight(card.Rarity) > 0 && CanHoldMore(card, held, match);

        /// <summary>
        /// 그 선수가 이 카드를 한 장 더 가질 수 있는지: 중복 불가 카드는 아직 갖지 않음, 파워업 카드 설정(2026-12-08)은 카드별 최대 장수 미만.
        /// 그 전 설정(시험 카드)은 최대 장수를 보지 않는다(기록 재현).
        /// </summary>
        public static bool CanHoldMore(in AugmentDef card, in AugmentState held, in MatchParams match)
        {
            int stacks = held.Stacks(card.Id);
            if (card.Unique && stacks > 0) return false;
            return !match.PowerCards || stacks < card.MaxStacks;
        }

        /// <summary>
        /// 카드 뽑기(2026-12-05): 남은 후보의 등급 가중치 합에서 한 장씩 뽑아 빼기를 OfferCount번(후보가 모자라면 그만큼만).
        /// 한 번 뽑을 때마다 난수를 하나 쓴다. 뽑힌 순서가 비석 순서라 후보가 3장뿐이어도 순서가 섞인다. 두 선수의 후보는 따로 뽑으므로 겹칠 수 있다.
        /// </summary>
        static int DrawCards(ref MatchState m, ref SimRng rng, in AugmentState held, SimConfig config)
        {
            var cards = config.Augments;
            ref readonly var match = ref config.Match;
            int count = 0;
            for (; count < CardCollectionRules.OfferCount && count < MatchState.MaxOptions; count++)
            {
                int total = 0;
                for (int i = 0; i < cards.Length; i++)
                {
                    if (CanOffer(cards[i], held, match) && !Offered(m, cards[i].Id, count))
                        total += match.RarityWeight(cards[i].Rarity);
                }
                if (total <= 0)
                    break;
                int roll = rng.Range(0, total);
                for (int i = 0; i < cards.Length; i++)
                {
                    if (!CanOffer(cards[i], held, match) || Offered(m, cards[i].Id, count))
                        continue;
                    roll -= match.RarityWeight(cards[i].Rarity);
                    if (roll >= 0)
                        continue;
                    m.SetOption(count, PickOption.AugmentBase + cards[i].Id);
                    break;
                }
            }
            return count;
        }

        static bool Offered(in MatchState m, int id, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (m.GetOption(i) == PickOption.AugmentBase + id)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 경기 시작 선택(2026-12-05, MatchParams.OpeningPick): 새 경기(SimState.StartNewMatch — 로비 퇴장, 연습 대결 시작, 결과 공간·종료 화면의 재대결)의
        /// 1라운드 Countdown 대신 SetPick으로 들어가 두 선수가 차례로 1장씩 고른다. 처음부터 1라운드로 만든 상태(SimState.CreateMatch의 Countdown 시작:
        /// 메뉴 뒤 정지 배경·맵 제작기 시험·기록 재생의 시작 상태)에는 열지 않는다.
        /// 첫 선택자는 MatchState.OpeningNext(경기마다 번갈아). 후보가 없는 선수는 건너뛰고, 둘 다 없으면 바로 1라운드다.
        /// </summary>
        public static void BeginOpening(ref SimState s, SimConfig config, int tick, SimEventBuffer events)
        {
            ref var m = ref s.Match;
            int first = m.OpeningNext;
            m.OpeningNext = 1 - first;
            m.OpeningLeft = 2;
            OpenPick(ref s, config, first, tick, events);
        }

        /// <summary>경기 시작 선택의 다음 차례. 남은 차례가 없거나 후보가 없으면 1라운드 Countdown으로.</summary>
        static void OpenPick(ref SimState s, SimConfig config, int picker, int tick, SimEventBuffer events)
        {
            ref var m = ref s.Match;
            while (m.OpeningLeft > 0)
            {
                int options = m.GetPicks(picker) < config.Match.MaxPicks
                    ? BuildOptions(ref m, ref s.Rng, s.GetFighter(picker), config) : 0;
                if (options > 0)
                {
                    m.Picker = picker;
                    m.PickedAt = -1;
                    m.SetPhase(MatchPhase.SetPick);
                    events?.Add(new SimEvent(tick, SimEventType.PickStart, picker, Vec2.Zero, Vec2.Zero, options));
                    return;
                }
                m.OpeningLeft--;
                picker = 1 - picker;
            }
            m.Picker = -1;
            m.PickedAt = -1;
            m.SetPhase(MatchPhase.Countdown);
            // 경기 시작 선택은 선수를 새로 만들지 않고 바로 1라운드로 가므로, 고른 카드의 최대 체력(거대화)을 여기서 맞춘다(2026-12-08).
            SimState.ResetCardHealth(ref s, config);
        }

        /// <summary>
        /// SetPick이 끝난 뒤(StepSetPick의 done): 경기 시작 선택 중이면 다음 선수 차례나 1라운드 Countdown으로 가고 참을 돌려준다.
        /// 세트 패자 선택이면 거짓(호출한 쪽이 다음 라운드로 넘긴다).
        /// </summary>
        public static bool AfterPick(ref SimState s, SimConfig config, int picker, int tick, SimEventBuffer events)
        {
            ref var m = ref s.Match;
            if (m.OpeningLeft <= 0)
                return false;
            m.OpeningLeft--;
            OpenPick(ref s, config, 1 - picker, tick, events);
            return true;
        }

        /// <summary>
        /// 세트 패자 선택(D-050)과 경기 시작 선택. 고르면(또는 시간 초과) 적용하고 잠깐 멈춘다.
        /// done은 세트 패자 선택이 끝났을 때만 참(다음 라운드로), 경기 시작 선택은 여기서 다음 차례·1라운드로 넘긴다.
        /// </summary>
        public static void StepSetPick(ref SimState s, SimConfig config, InputButtons pressed0, InputButtons pressed1, int tick, SimEventBuffer events, out bool done)
        {
            done = false;
            ref var m = ref s.Match;
            int picker = m.Picker;
            if (m.PickedAt < 0)
            {
                int count = m.OptionCount;
                int pick = PressedOption(picker == 0 ? pressed0 : pressed1, count);
                bool timedOut = false;
                if (pick < 0 && m.PhaseTick >= config.Match.PickTimeoutTicks)
                {
                    pick = s.Rng.Range(0, count);
                    timedOut = true;
                }
                if (pick < 0)
                    return;
                ref var f = ref picker == 0 ? ref s.Fighter0 : ref s.Fighter1;
                Apply(ref f, m.GetOption(pick), config);
                if (picker == 0)
                    m.Picks0++;
                else
                    m.Picks1++;
                m.PickedAt = m.PhaseTick;
                events.Add(new SimEvent(tick, SimEventType.Picked, picker, Vec2.Zero, Vec2.Zero, timedOut ? 1 : 0));
            }
            if (m.PhaseTick - m.PickedAt < config.Match.PickHoldTicks)
                return;
            for (int i = 0; i < MatchState.MaxOptions; i++)
                m.SetOption(i, PickOption.None);
            m.Picker = -1;
            m.PickedAt = -1;
            done = true;
            if (AfterPick(ref s, config, picker, tick, events))
                done = false;
        }

        /// <summary>선택 적용: 증강(카드)을 획득 목록에 더한다(CP23).</summary>
        public static void Apply(ref FighterState f, int option, SimConfig config)
        {
            if (PickOption.IsAugment(option))
            {
                Augments.Grant(ref f, PickOption.AugmentOf(option), config);
            }
        }
    }

}
