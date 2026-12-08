using System.Collections.Generic;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 투척물을 넓히는 파워업 카드(2026-12-08 카드 3단계): 유성화(1006)와 관통 투척(1007).
    /// - 유성화: 투척물의 비행이 끝나는 곳에서 한 번 폭발한다(MeteorBlast 사건, 카드 연결 규칙 6). 던진 상대는 비행을 끝내는 박힘(지형·구조물·경계, ThrowSlam 사건),
    ///   던진 파편은 지형·경계·구조물에 닿음, 맵 밖으로 나감, 최대 비행 시간, 상대 직격.
    ///   틱 끝(ResolveBlasts)에 폭발마다 반경 안 칸(가운데가 반경 안)을 부스러기로 떼어 내고, 선수마다 그 틱의 폭발 피해를 가장 큰 것 하나만 준다(규칙 8).
    ///   박힘·직격으로 맞았거나 이번 틱 다른 공격에 이미 맞은 상대는 체력만(밀림은 한 틱에 한 번), 그 밖에 반경에 든 상대는 그 폭발 중심에서 밀려난다. 던진 사람은 면역.
    /// - 관통 투척: 던진 파편은 지형에 닿으면 가루가 되는 대신 닿은 칸을 떼어 내고 계속 난다(CarveCells, StepShot).
    ///   던져진 상대는 CellImpact가 정면 충격을 늘 뚫기로 보고, Sweep이 그 비행의 파괴 기회를 쓰지 않는다(벽마다 PassThroughKeep 감속).
    /// - 시너지(2026-12-08 피드백): 둘을 함께 가지면 폭발을 비행이 끝나는 곳(마지막 벽·더 뚫지 못한 면·속도가 다한 곳)으로 미루고 뚫은 벽마다 키운다.
    ///   팽창 파편과 함께면 팽창 단계만큼 키운다(Augments.MeteorBlastRadius·MeteorBlastDamage).
    /// 기존 파일에 두지 않은 이유: 카드 효과가 파편 비행·몸 충격·칸 파괴에 걸쳐 있어 한곳에 모아 4·5단계 카드가 같은 자리에 붙게 한다.
    /// </summary>
    public static partial class TerrainDestruction
    {
        /// <summary>관통 + 유성화로 센 벽 수의 상한(기록 한 바이트의 위 2비트: 던진 상대 FighterState.PierceWalls, 던진 파편 TerrainFragment.TargetAim).</summary>
        const int MaxPierceWalls = 3;

        /// <summary>
        /// 틱 끝, 선수 이동·전투·파편 비행이 모두 끝난 뒤(KO 확인 전). 이번 틱의 박힘을 유성 폭발로 바꾸고, 폭발마다 지형을 부수고,
        /// 선수마다 폭발 피해를 한 번 준다(같은 틱에 겹친 폭발은 한 번, 박힘·직격 피해는 따로 이미 들어갔다). 파워업 카드 설정이 아니면 아무것도 하지 않는다.
        /// </summary>
        public static void ResolveBlasts(ref SimState s, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!config.Match.PowerCards)
                return;
            int slams = events.RuleCount;
            for (int e = 0; e < slams; e++)
            {
                var ev = events.Rule(e);
                if (ev.Type != SimEventType.ThrowSlam || ev.Tick != s.Tick || (ev.Fighter != 0 && ev.Fighter != 1))
                    continue;
                ref var victim = ref ev.Fighter == 0 ? ref s.Fighter0 : ref s.Fighter1;
                int walls = PierceWallsOf(victim.PierceWalls);
                victim.PierceWalls = 0;
                int owner = 1 - ev.Fighter;
                float radius = Augments.MeteorBlastRadius(Augments.MeteorRadius(s.GetFighter(owner).Augments, config), 0, walls, config);
                if (radius <= 0f)
                    continue;
                // 박힌 면(몸 가장자리)에서 터진다.
                AddBlast(s.Tick, owner, ev.Position - ev.Direction * config.HalfBody, ev.Direction * -1f, ev.Direction, radius,
                    Augments.MeteorBlastDamage(walls, config), ev.Fighter, events);
            }
            EndPiercedFlight(ref s, 0, config, events);
            EndPiercedFlight(ref s, 1, config, events);
            if (events.RuleCount == 0)
                return;
            bool carve = arena != null && Active(s, arena) && (arena.HasCells || arena.HasBreakableBoxes);
            for (int e = 0; e < events.RuleCount; e++)
            {
                var ev = events.Rule(e);
                if (ev.Type == SimEventType.MeteorBlast && ev.Tick == s.Tick && carve)
                    CarveCells(ref s, ev.Position, ev.Strength, true, ev.Direction, arena, events);
            }
            BlastFighter(ref s, 0, config, events);
            BlastFighter(ref s, 1, config, events);
        }

        static void AddBlast(int tick, int owner, Vec2 center, Vec2 direction, Vec2 normal, float radius, int damage, int target, SimEventBuffer events) =>
            events.AddRule(new SimEvent(tick, SimEventType.MeteorBlast, owner, center, direction, radius)
            {
                SurfaceNormal = normal,
                Target = (sbyte)target,
                Amount = damage,
            });

        /// <summary>
        /// 관통 + 유성화: 던진 사람이 두 카드를 가졌고 던진 힘이 남아 있으면 벽을 뚫을 때 박힘·폭발을 미룬다(Sweep이 벽 수를 센다).
        /// </summary>
        static bool DefersMeteor(in SimState s, in FighterState f, int index, SimConfig config) =>
            (index == 0 || index == 1) && FighterCombat.ThrowSlamArmed(f, config) && Augments.MeteorRadius(s.GetFighter(1 - index).Augments, config) > 0f;

        /// <summary>
        /// 관통 + 유성화로 벽을 뚫고 나간 선수 t가 박히지 않고 비행을 마쳤으면(던진 방향 속도가 박힘 기준 아래, 잡힘, KO, 경계에 박혀 던진 힘이 지워짐)
        /// 그 자리에서 뚫은 벽만큼 커진 폭발을 한 번 낸다. 던진 힘이 남아 있었으면 미뤄 둔 박힘 피해도 이때 준다(관통만 가진 경우 첫 벽에서 받던 피해).
        /// SettleThrowDamage(UpdateThrowSlam)가 던진 힘을 지우기 전에 부른다.
        /// </summary>
        static void EndPiercedFlight(ref SimState s, int t, SimConfig config, SimEventBuffer events)
        {
            ref var f = ref t == 0 ? ref s.Fighter0 : ref s.Fighter1;
            if (f.PierceWalls == 0)
                return;
            bool armed = FighterCombat.ThrowSlamArmed(f, config);
            if (armed && f.Action != ActionState.Held && f.Action != ActionState.KO
                && Vec2.Dot(f.Velocity, f.SlamDirection) >= config.Combat.Grab.ThrownSplatSpeed)
                return;
            int walls = PierceWallsOf(f.PierceWalls);
            f.PierceWalls = 0;
            if (armed)
            {
                int damage = f.PendingThrowDamage;
                FighterCombat.EndThrowSlam(ref f);
                f.Health = SimMath.Max(0, f.Health - damage);
                f.SplatDamageTaken += damage;
            }
            int owner = 1 - t;
            float radius = Augments.MeteorBlastRadius(Augments.MeteorRadius(s.GetFighter(owner).Augments, config), 0, walls, config);
            if (radius <= 0f)
                return;
            float speed = SimMath.Length(f.Velocity);
            var direction = speed > 1e-4f ? f.Velocity * (1f / speed) : f.SlamDirection;
            AddBlast(s.Tick, owner, f.Position, direction, Vec2.Zero, radius, Augments.MeteorBlastDamage(walls, config), t, events);
        }

        /// <summary>점이 맵(가운데가 원점인 Columns × Rows) 안인가.</summary>
        static bool InMap(Vec2 p, ArenaDef arena) => SimMath.Abs(p.X) <= arena.HalfWidth && SimMath.Abs(p.Y) <= arena.HalfHeight;

        /// <summary>관통 기록 한 바이트에서 센 벽 수(위 2비트).</summary>
        static int PierceWallsOf(byte packed) => packed >> 6;

        /// <summary>관통 기록 한 바이트에서 마지막으로 뚫은 지형 덩어리(아래 6비트 − 1, 없으면 −1).</summary>
        static int PierceLastOf(byte packed) => (packed & 63) - 1;

        static byte PackPierce(int walls, int lastPiece) =>
            (byte)((SimMath.Clamp(walls, 0, MaxPierceWalls) << 6) | (SimMath.Clamp(lastPiece + 1, 0, 63)));

        /// <summary>지형 덩어리 chunk를 뚫었을 때 기록을 갱신한다. 마지막으로 뚫은 덩어리와 같으면 그대로(같은 덩어리는 한 벽).</summary>
        static byte CountPierce(byte packed, int chunk) =>
            chunk >= 0 && PierceLastOf(packed) == chunk ? packed : PackPierce(PierceWallsOf(packed) + 1, chunk);

        /// <summary>
        /// 조각 자리 slot이 속한 지형 덩어리: 맵에 그린 원래 지형 상자 번호(PieceSourceCount 미만). 칸 맵의 칸 조각은 그 조각이 들어 있는 원래 상자다.
        /// 칸 하나하나가 아니라 그린 벽 하나를 "벽 하나"로 세기 위해 쓴다. 기록 칸(6비트)에 맞춰 62를 넘는 번호는 62로 본다(지금 맵은 최대 27).
        /// </summary>
        static int TerrainChunk(ArenaDef arena, int slot)
        {
            if (slot <= -2) return SimMath.Min(62, arena.PieceSourceCount + (-2 - slot));
            if (slot < 0) return -1;
            int chunk = slot < arena.PieceSourceCount || !arena.HasCells ? slot : arena.PartSource(slot - arena.PieceSourceCount);
            return SimMath.Min(chunk, 62);
        }

        /// <summary>
        /// 선수 t가 이번 틱 상대의 폭발에 맞았으면 피해를 한 번 준다(카드 연결 규칙 8: 같은 틱 폭발은 가장 큰 피해 Amount 하나, 같으면 먼저 난 것).
        /// 박힘·직격으로 맞은 상대, 이번 틱 다른 공격(맞음 사건)에 이미 맞은 상대는 체력만 깎는다(밀림은 한 틱에 한 번).
        /// 그 밖에는 고른 폭발 중심에서 밀려난다. 폭발에 맞은 상대의 관통 기록은 지운다(규칙 7: 폭발이 미뤄 둔 다른 유성을 터뜨리지 않음).
        /// </summary>
        static void BlastFighter(ref SimState s, int t, SimConfig config, SimEventBuffer events)
        {
            ref var victim = ref t == 0 ? ref s.Fighter0 : ref s.Fighter1;
            int direct = -1;
            int pick = -1;
            bool struck = false;
            for (int e = 0; e < events.RuleCount; e++)
            {
                ref readonly var ev = ref events.Rule(e);
                if (ev.Tick != s.Tick)
                    continue;
                if (ev.Type == SimEventType.Hit)
                {
                    struck |= ev.Fighter == t;
                    continue;
                }
                if (ev.Type != SimEventType.MeteorBlast || ev.Fighter != 1 - t)
                    continue;
                if (ev.Target == t)
                    direct = SimMath.Max(direct, ev.Amount);
                else if (BodyDistance(victim.Position, config.HalfBody, ev.Position) <= ev.Strength && (pick < 0 || ev.Amount > events.Rule(pick).Amount))
                    pick = e;
            }
            if (direct >= 0)
            {
                victim.Health = SimMath.Max(0, victim.Health - SimMath.Max(direct, pick >= 0 ? events.Rule(pick).Amount : 0));
                return;
            }
            if (pick < 0 || !FighterCombat.CanBeHit(victim, config))
                return;
            victim.PierceWalls = 0;
            int damage = events.Rule(pick).Amount;
            if (struck)
            {
                victim.Health = SimMath.Max(0, victim.Health - damage);
                return;
            }
            var center = events.Rule(pick).Position;
            var away = victim.Position - center;
            float length = SimMath.Length(away);
            var direction = length > 1e-4f ? away * (1f / length) : new Vec2(0f, 1f);
            FighterCombat.ProjectileHit(ref victim, t, damage, direction, config.Combat.PowerCards.MeteorKnockback, ClosestOnBody(victim.Position, config.HalfBody, center),
                config, s.Tick, events, damage);
        }

        static Vec2 ClosestOnBody(Vec2 body, float half, Vec2 p) =>
            new Vec2(SimMath.Clamp(p.X, body.X - half, body.X + half), SimMath.Clamp(p.Y, body.Y - half, body.Y + half));

        /// <summary>점 p에서 몸 상자(가운데 body, 반 크기 half)까지 거리(안이면 0).</summary>
        static float BodyDistance(Vec2 body, float half, Vec2 p) => SimMath.Length(ClosestOnBody(body, half, p) - p);

        /// <summary>
        /// 원(center, radius)에 걸친 칸을 떼어 내 부스러기로 만든다(조각은 만들지 않음). byCentroid가 참이면 가운데가 원 안인 칸만(폭발: 구멍이 반경과 비슷하게),
        /// 거짓이면 한 점이라도 원 안인 칸 모두(관통: 지나갈 자리가 확실히 빈다). 떼어 낸 칸이 있으면 참.
        /// </summary>
        static bool CarveCells(ref SimState s, Vec2 center, float radius, bool byCentroid, Vec2 direction, ArenaDef arena, SimEventBuffer events)
        {
            Scratch sc = null;
            List<int> take = null;
            for (int c = 0; c < arena.CellCount && c < TerrainState.CellCapacity; c++)
            {
                if (s.Terrain.GetCell(c) == TerrainState.CellRemoved || CellDistance(arena, c, center) > radius)
                    continue;
                if (byCentroid)
                {
                    sc = sc ?? new Scratch();
                    int n = CellHull(arena, c, sc.H);
                    if (n < 3 || (Centroid(sc.H, n) - center).LengthSquared > radius * radius)
                        continue;
                }
                (take = take ?? new List<int>()).Add(c);
            }
            bool boxes = CarveBoxes(ref s, center, radius, byCentroid, direction, arena, events);
            if (take == null)
                return boxes;
            sc = sc ?? new Scratch();
            float removed = 0f;
            foreach (int c in take)
            {
                removed += CellAreaOf(arena, c, sc);
                s.Terrain.SetCell(c, TerrainState.CellRemoved);
            }
            Apply(s.Terrain, arena);
            var velocity = SimMath.Normalize(direction) * 4f;
            foreach (int c in take)
            {
                int n = CellHull(arena, c, sc.H);
                if (n >= 3)
                    Debris(ref s, sc.H, n, velocity, events);
            }
            events.Add(new SimEvent(s.Tick, SimEventType.TerrainBreak, SimEvent.NoFighter, center, SimMath.Normalize(direction), removed));
            return true;
        }

        /// <summary>
        /// 관통 투척: 던져져 날아가는 몸의 통로 폭 배율(0이면 관통 없음). 던진 사람(상대)이 카드를 가졌고, 던져짐 상태이며, 박힘 기준 속도 이상일 때만.
        /// 칸 맵에서만 쓴다(그 전 방식의 조각 맵은 예전 그대로).
        /// </summary>
        static float ThrownPierce(in SimState s, in FighterState f, int index, SimConfig config, ArenaDef arena)
        {
            if ((!arena.HasCells && !arena.HasBreakableBoxes) || f.Action != ActionState.Thrown || (index != 0 && index != 1)
                || SimMath.Length(f.Velocity) < config.Combat.Grab.ThrownSplatSpeed)
                return 0f;
            return Augments.PierceWidth(s.GetFighter(1 - index).Augments, config);
        }

        static void SetCooldown(ref SimState s, int index, byte ticks)
        {
            if (index == 0) s.Terrain.Cooldown0 = ticks; else s.Terrain.Cooldown1 = ticks;
        }
    }
}
