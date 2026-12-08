namespace Knockbox.Simulation
{
    public enum SimEventType : byte
    {
        Jump,
        Land,
        WallSlideStart,
        WallJump,
        Dash,
        /// <summary>
        /// 명중. Fighter는 맞은 쪽, Direction은 넉백 방향, Strength는 타격 세기(히트스탑·화면 연출 기준).
        /// 보통은 체력 손실과 같지만, 박힘 피해 규칙(RuleSet.ThrowSlamOnly)의 박치기·파편은 체력이 고정 피해(CombatParams.FixedDamage)만큼 줄고
        /// Strength는 속도·크기로 계산한 예전 피해값이다(2026-12-03).
        /// </summary>
        Hit,
        Clash,
        Grab,
        Throw,
        WallSplat,
        BounceRebound,
        KO,
        RoundStart,
        RoundEnd,
        RoundTransition,
        AirJump,
        /// <summary>경기장 밖으로 나가 되돌려짐. 벽으로 닫힌 경기장에서는 일어나면 안 되는 버그 신호.</summary>
        OutOfBounds,
        /// <summary>공격 시작(연출이 팔을 내지르는 시점). Strength는 공격 번호.</summary>
        AttackStart,
        MatchEnd,
        /// <summary>모드 A 돌진 발사. Direction은 발사 방향, Strength는 속도.</summary>
        LungeStart,
        /// <summary>몸 충돌 판정에서 계산한 위력(F3 오버레이용). Fighter의 위력이 Strength.</summary>
        PowerCheck,
        /// <summary>잡기 시작(손을 뻗는 시점).</summary>
        GrabStart,
        /// <summary>잡기 풀기: 서로 잡아 반대로 튕김.</summary>
        GrabBreak,
        /// <summary>경계 튕김(CR-002). Position은 닿은 점, Direction은 안쪽 법선, Strength는 경계 자체의 피해. 던지기 피해는 ThrowLanded가 알린다.
        /// 박힘 피해 규칙(RuleSet.ThrowSlamOnly)에서는 던져서 박힌 경우 Strength가 박힘 피해이고 ThrowLanded는 나오지 않는다.</summary>
        BoundaryHit,
        /// <summary>구조물에 맞음(CP14). Fighter는 맞은 쪽, Direction은 넉백 방향, Strength는 데미지.</summary>
        PropHit,
        /// <summary>돌진이 구조물을 침(CP14). Fighter는 친 쪽, Direction은 구조물 쪽, Strength는 위력.</summary>
        PropStrike,
        /// <summary>구조물의 줄·축·경첩이 끊어짐(CP15). Fighter는 마지막 접촉자(없으면 NoFighter), Position은 연결점, Strength는 받은 충격.</summary>
        JointBreak,
        /// <summary>상자에 맞음(CP16). PropHit과 같은 뜻이지만 상자 피해 비중을 따로 재기 위해 나눈다. Strength는 데미지(상한 적용 뒤).</summary>
        BoxHit,
        /// <summary>돌진이 상자를 기둥에서 쳐냄(CP16 부분 붕괴). Fighter는 친 쪽, Position은 상자 중심, Direction은 친 방향, Strength는 위력.</summary>
        BoxKnockout,
        /// <summary>구조물이 지형·다른 구조물에 세게 부딪힘(CP16 연출용). Fighter는 NoFighter, Position은 접촉점, Direction은 법선, Strength는 다가온 속도. 몸마다 틱에 한 번.</summary>
        PropImpact,
        /// <summary>돌진 중 투사체에 맞아 돌진이 끊기고 짧게 기절함(CP20). Fighter는 기절한 쪽, Strength는 기절 틱.</summary>
        LungeStun,
        /// <summary>근접공격이 위력 있는 돌진에 져서 중단됨(CP20). Fighter는 중단된 쪽, Strength는 돌진 위력.</summary>
        AttackInterrupted,
        /// <summary>세트 종료(세트 흐름). Fighter는 세트 승자, Strength는 끝난 세트 번호.</summary>
        SetEnd,
        /// <summary>선택 단계 시작. Fighter는 고르는 쪽(초기 폼 선택은 NoFighter), Strength는 선택지 수.</summary>
        PickStart,
        /// <summary>한 선수가 선택을 마침(비공개: 무엇을 골랐는지는 담지 않는다). Strength는 시간 초과로 정해졌으면 1.</summary>
        Picked,
        /// <summary>증강이 발동함(CP23). Fighter는 가진 쪽, Strength는 증강 번호. 연출이 이름 아이콘을 잠깐 띄운다.</summary>
        AugmentActive,
        /// <summary>받아내기(CR-004 5.2): 잡기가 박치기 중인 상대를 잡음. Fighter는 잡힌 쪽. Grab 이벤트도 함께 나온다.</summary>
        LungeCaught,
        /// <summary>잡기 해제(CR-004 몸 폼: 최대 유지 시간 동안 던지지 않음). Fighter는 풀려난 쪽.</summary>
        GrabRelease,
        /// <summary>표면에 붙음(CR-004 7절). Direction은 표면 바깥쪽 법선, Strength는 외곽이면 1.</summary>
        SurfaceAttach,
        /// <summary>독립 연결 상자에 일반 접촉. PropIndex는 몸체, Strength는 접근 속도, Fighter는 접촉한 선수.</summary>
        ConnectorContact,
        /// <summary>독립 연결 상자 파괴. PropIndex는 몸체, Direction은 공격 방향, Strength는 충격 속도/펀치 위력.</summary>
        ConnectorBreak,
        /// <summary>리워크 3단계: 지형 칸이 깨짐. Fighter는 부딪힌 선수, Position은 충돌점, Direction은 진행 방향, Strength는 깨진 칸 수.</summary>
        TerrainBreak,
        /// <summary>큰 파편이 떨어져 나옴. Position은 파편 중심, Strength는 파편 자리 번호.</summary>
        FragmentSpawn,
        /// <summary>선수가 파편을 집음. Fighter는 집은 선수, Strength는 파편 자리 번호.</summary>
        FragmentPickup,
        /// <summary>파편 던지기. Direction은 처음 속도, Strength는 파편 자리 번호.</summary>
        FragmentThrow,
        /// <summary>던진 파편이 선수를 맞히고 가루가 됨(맞을 수 있으면 Hit 사건도 함께 나온다). Fighter는 맞은 선수, Direction은 날던 방향, Strength는 넓이.</summary>
        FragmentHit,
        /// <summary>날아가던 파편이 지형에 부딪혀 멈춤. Strength는 부딪힌 속력.</summary>
        FragmentLand,
        /// <summary>리워크 3단계(2026-11-24): 지형에 금이 가거나 늘어남. Position은 금 시작점, Direction은 금 방향, Strength는 금 길이.</summary>
        TerrainCrack,
        /// <summary>작아서 집을 수 없는 부스러기가 떨어짐(연출만). Position은 중심, Direction은 튕긴 속도, Strength는 넓이.</summary>
        FragmentDebris,
        /// <summary>리워크(2026-11-26): 던져진 몸의 비행이 끝나 던지기 피해가 들어감. Strength = 피해.</summary>
        ThrowLanded,
        /// <summary>리워크(2026-11-26): 지형에 부딪혔지만 지형은 그대로(1단 박치기·느린 넉백). 짧은 소리·가벼운 먼지만. Strength = 부딪힌 속도.</summary>
        TerrainBump,
        /// <summary>던진 파편이 가루가 됨. Position·SurfaceNormal은 맞은 면의 접점·법선, Direction은 날던 방향, Strength는 넓이.</summary>
        FragmentShatter,
        /// <summary>2026-11-26: 박치기·날아가는 몸이 떨어진 파편을 부숨(피해 없음, 부순 몸이 짧게 멈춤). Fighter는 부순 선수, Direction은 진행 방향, Strength는 넓이.</summary>
        FragmentSmash,
        /// <summary>
        /// 파워업 카드 경기(2026-12-08 카드 3단계): 던진 힘으로 면(지형·무거운 구조물)에 박힘(박힘 피해가 들어간 순간). Fighter는 박힌 선수,
        /// Position은 그때 몸 위치, Direction은 면에서 몸 쪽 법선, Strength는 박힘 피해. 경계(장외)에 박힌 것은 알리지 않는다. 유성화 폭발이 이 사건을 읽는다.
        /// </summary>
        ThrowSlam,
        /// <summary>
        /// 유성화 폭발(2026-12-08 카드 3단계). Fighter는 던진(폭발을 일으킨) 선수, Position은 폭발 중심, Direction은 날던 방향,
        /// SurfaceNormal은 맞은 면의 법선(상대 직격이면 0), Strength는 폭발 반경, Target은 박힘·직격으로 이미 맞은 상대(없으면 NoFighter).
        /// 연출은 이 사건만 보고 반경까지 퍼지는 고리를 그린다.
        /// </summary>
        MeteorBlast,
        /// <summary>
        /// 싹쓸이 잡기(2026-12-08 카드 4단계): 사건 "잡기 판정"에서 반경 안을 끌어옴(잡은 것이 없어도). Fighter는 잡는 선수, Position은 몸 중심,
        /// Strength는 몸 중심에서 끌어오는 거리(몸 반 크기 + 반경). 연출 전용(판정은 이 사건을 읽지 않는다).
        /// </summary>
        SweepGrab,
        /// <summary>
        /// 투척 점멸(2026-12-09 카드 5단계) 판정용: 점멸 대기 중인 묶음의 투척물이 처음 닿음(사건 "투척물 첫 충돌"의 후보). Fighter는 던진 사람,
        /// Position은 접촉점, Direction은 날아오던 방향(단위), Strength는 이 틱 안에서 닿은 때(0~1, 작을수록 먼저), Amount는 동률 순서(던진 상대 0, 파편은 자리 + 1).
        /// 같은 틱 끝(ResolveBlinks)에 하나를 골라 던진 사람을 옮긴다. 연출은 읽지 않는다.
        /// </summary>
        ThrowContact,
        /// <summary>
        /// 투척 점멸 도착(연출 전용). Fighter는 옮겨진 선수, Position은 도착 위치, Direction은 출발 위치 − 도착 위치(출발 = Position + Direction),
        /// Strength는 옮겨졌으면 1, 도착할 빈자리가 없어 점멸만 쓰고 제자리면 0. SurfaceNormal은 법선이 아니라 충돌점 − 도착 위치(충돌점 = Position + SurfaceNormal).
        /// 연출은 충돌점 고리 → 출발 자리에서 빠져나감·번쩍이는 이동선 → 도착 윤곽·몸 늘림 순으로 띄운다.
        /// </summary>
        ThrowBlink,
    }

    /// <summary>
    /// 연출이 소비하는 사건. 상태에는 포함하지 않는다.
    /// 롤백 대비로 (Tick, Type, Fighter)로 식별할 수 있다.
    /// 전투 이벤트의 Fighter는 맞은 쪽(Hit, GuardHit, WallSplat, BounceRebound, KO) 또는 패링한 쪽(Parry)이고,
    /// 클래시는 NoFighter다. Position은 접촉점, Direction은 넉백 방향 또는 지형 법선, Strength는 데미지나 속도.
    /// RoundEnd·MatchEnd의 Fighter는 이긴 쪽(무승부면 NoFighter).
    /// </summary>
    public struct SimEvent
    {
        public const sbyte NoFighter = -1;

        public int Tick;
        public SimEventType Type;
        public sbyte Fighter;
        public Vec2 Position;
        public Vec2 Direction;
        /// <summary>파편이 맞은 면에서 빈 공간 쪽으로 향하는 연출용 법선. 접촉면이 없으면 0.</summary>
        public Vec2 SurfaceNormal;
        public float Strength;
        /// <summary>상단에 던져진 선수가 경계 피해 없이도 강한 충돌 연출을 받는 경우.</summary>
        public bool TopThrowImpact;
        public readonly bool IsStrongBoundaryHit => Type == SimEventType.BoundaryHit && (Strength > 0f || TopThrowImpact);
        /// <summary>연출 대상 구조물 번호. -1은 없음. 경기 상태·기록 입력 형식에는 포함하지 않는다.</summary>
        public int PropIndex;
        /// <summary>사건이 이미 맞힌 상대(MeteorBlast). 없으면 NoFighter. 경기 상태·기록 입력 형식에는 포함하지 않는다.</summary>
        public sbyte Target;
        /// <summary>판정용 사건의 정수 값(MeteorBlast: 이 폭발의 체력 피해). 경기 상태·기록 입력 형식에는 포함하지 않는다.</summary>
        public int Amount;

        public SimEvent(int tick, SimEventType type, int fighter, Vec2 position, Vec2 direction, float strength)
        {
            Target = NoFighter;
            Tick = tick;
            Type = type;
            Fighter = (sbyte)fighter;
            Position = position;
            Direction = direction;
            SurfaceNormal = Vec2.Zero;
            Strength = strength;
            TopThrowImpact = false;
            PropIndex = -1;
            Amount = 0;
        }

        public override string ToString() => $"[{Tick}] {Type} P{Fighter + 1} {Position}";
    }

    /// <summary>고정 용량 이벤트 버퍼. 매 Step 시작 시 비워진다. 넘치면 버리고 개수를 센다.</summary>
    public sealed class SimEventBuffer
    {
        public const int DefaultCapacity = 64;

        /// <summary>판정에 쓰는 사건(박힘·유성 폭발)의 상한. 연출 사건이 넘쳐도 이 목록은 버리지 않는다.</summary>
        public const int RuleCapacity = 32;

        readonly SimEvent[] items;
        readonly SimEvent[] rules = new SimEvent[RuleCapacity];

        public SimEventBuffer(int capacity = DefaultCapacity)
        {
            items = new SimEvent[capacity < 32 ? 32 : capacity];
        }

        public int Count { get; private set; }
        public int Capacity => items.Length;

        /// <summary>마지막 Clear 이후 용량 초과로 버린 개수.</summary>
        public int Dropped { get; private set; }

        public ref readonly SimEvent this[int index] => ref items[index];

        /// <summary>
        /// 이번 틱의 판정용 사건(2026-12-08 카드 3단계: ThrowSlam·MeteorBlast). 연출 목록(Count)은 64개가 넘으면 버리므로,
        /// 같은 틱 안에서 판정이 다시 읽는 사건은 이 목록에 따로 둔다(상태가 아니며 Step마다 비운다).
        /// </summary>
        public int RuleCount { get; private set; }

        public ref readonly SimEvent Rule(int index) => ref rules[index];

        public void Clear()
        {
            Count = 0;
            Dropped = 0;
            RuleCount = 0;
        }

        /// <summary>판정용 사건을 더한다(연출 목록에도 함께 넣는다). 판정 목록이 차면 연출 목록에만 남는다.</summary>
        public void AddRule(in SimEvent e)
        {
            if (RuleCount < rules.Length)
                rules[RuleCount++] = e;
            Add(e);
        }

        public void Add(in SimEvent e)
        {
            if (Count < items.Length)
                items[Count++] = e;
            else
                Dropped++;
        }

        /// <summary>start 이후에 쌓인 사건의 위치·방향을 중력 g 좌표계에서 월드로 돌린다(CR-004 E, SpiderMovement).</summary>
        public void RotateSince(int start, int g)
        {
            if (g == 0)
                return;
            for (int i = start; i < Count; i++)
            {
                items[i].Position = SpiderMovement.ToWorld(items[i].Position, g);
                items[i].Direction = SpiderMovement.ToWorld(items[i].Direction, g);
                items[i].SurfaceNormal = SpiderMovement.ToWorld(items[i].SurfaceNormal, g);
            }
        }

        /// <summary>start 이후에 쌓인 판정용 사건도 같은 방식으로 월드 좌표로 돌린다.</summary>
        public void RotateRulesSince(int start, int g)
        {
            if (g == 0)
                return;
            for (int i = start; i < RuleCount; i++)
            {
                rules[i].Position = SpiderMovement.ToWorld(rules[i].Position, g);
                rules[i].Direction = SpiderMovement.ToWorld(rules[i].Direction, g);
                rules[i].SurfaceNormal = SpiderMovement.ToWorld(rules[i].SurfaceNormal, g);
            }
        }
    }
}
