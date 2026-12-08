namespace Knockbox.Simulation
{
    /// <summary>
    /// 캐릭터와 구조물 강체의 상호작용(09-props-physics.md 4절, CP14). 한 틱 순서(SimWorld.StepFighting):
    /// 구조물 적분(PropPhysics) → 캐릭터 이동과 지형 충돌 → 이 단계(겹침 해소, 운동량 교환, 돌진·맞기·벽꽝) →
    /// 캐릭터끼리 밀어내기 → 접지와 지형 반응 → 전투 판정.
    /// 두 캐릭터를 같은 규칙으로 따로 계산하고, 구조물에 주는 충격량은 틱 시작 상태로 계산해 더한 뒤 한 번에 준다(번호 우선 없음).
    /// 겹침은 캐릭터만 밀어낸다(구조물은 줄·축에 묶여 있어 속도로만 반응한다).
    /// </summary>
    public static class PropInteraction
    {
        /// <summary>좁은 연결 상자의 탑승 하중은 줄 제약을 푸는 서브스텝 안에서 전달한다.</summary>
        public static void PrepareConnectorLoads(in SimState s, ArenaDef arena, SimConfig config, PropScratch scratch, bool active)
        {
            for (int i = 0; i < PropState.Capacity; i++)
                scratch.RiderForce[i] = scratch.RiderTorque[i] = 0;
            if (!active || !config.Combat.Props.StableConnectorContacts) return;
            AddRiderLoad(s.Fighter0, s.Props, arena, config, scratch);
            AddRiderLoad(s.Fighter1, s.Props, arena, config, scratch);
        }

        static void AddRiderLoad(in FighterState f, in PropState props, ArenaDef arena, SimConfig config, PropScratch scratch)
        {
            int i = f.OnProp - 1;
            if (i < 0 || i >= props.Count || props.IsDestroyed(i) || f.Action == ActionState.KO || f.Action == ActionState.Held) return;
            ref readonly var def = ref arena.GetProp(arena.DynamicProp(i));
            if (!def.IsConnector) return;
            ref readonly var b = ref PropState.At(props, i);
            var probe = f.Position - new Vec2(0, config.Movement.GroundProbeDistance);
            if (!Overlap(probe, probe, config.HalfBody, b, def.HalfSize, out var n, out _) || n.Y < config.Combat.Props.StandCos) return;
            var point = ContactPoint(f.Position, config.HalfBody, b, def.HalfSize, n);
            float force = -config.Combat.Props.FighterMass * config.Combat.Props.Gravity;
            scratch.RiderForce[i] += force;
            scratch.RiderTorque[i] += (point.X - b.Position.X) * force;
        }

        public static void Resolve(ref SimState s, ArenaDef arena, SimConfig config, in FighterState prev0, in FighterState prev1,
            bool frozen0, bool frozen1, SimEventBuffer events, PropScratch scratch)
        {
            if (s.Props.Count == 0)
            {
                s.Fighter0.OnProp = 0;
                s.Fighter1.OnProp = 0;
                return;
            }
            var before = s.Props;
            BuildFighterBounds(before, arena, config.HalfBody, scratch.FighterBounds);
            var impulses = new PropImpulses(scratch.FighterImpulses);
            // 투척 점멸(카드 5단계): 점멸 대기 묶음의 던져진 몸이면 처음 닿은 구조물을 첫 충돌 후보로 남긴다.
            bool blink0 = config.Match.PowerCards && TerrainDestruction.BlinkTracksBody(s, 0);
            bool blink1 = config.Match.PowerCards && TerrainDestruction.BlinkTracksBody(s, 1);
            ResolveFighter(ref s.Fighter0, prev0, frozen0, 0, before, scratch.FighterBounds, ref impulses, arena, config, s.Tick, events, blink0);
            ResolveFighter(ref s.Fighter1, prev1, frozen1, 1, before, scratch.FighterBounds, ref impulses, arena, config, s.Tick, events, blink1);
            impulses.ApplyTo(ref s.Props, arena, config, scratch);
            // 캐릭터가 준 충격까지 더해 끊어짐을 판정(09 5절: 기준 충격 이상에서만).
            PropPhysics.CheckBreaks(ref s.Props, arena, scratch, s.Tick, events);
        }

        internal struct FighterBounds
        {
            public Vec2 Center, Reach;
        }

        // 두 선수는 같은 구조물 자세를 본다. 되감기 때도 적분이 끝난 현재 자세로 월드 X·Y축의 접촉 거리를 다시 구한다.
        static void BuildFighterBounds(in PropState props, ArenaDef arena, float fighterHalf, FighterBounds[] bounds)
        {
            for (int i = 0; i < props.Count; i++)
            {
                ref readonly var b = ref PropState.At(in props, i);
                var half = arena.GetProp(arena.DynamicProp(i)).HalfSize;
                float x = SimMath.Abs(b.Rotation.X), y = SimMath.Abs(b.Rotation.Y);
                bounds[i].Center = b.Position;
                bounds[i].Reach = new Vec2(half.X * x + half.Y * y + fighterHalf, half.X * y + half.Y * x + fighterHalf);
            }
        }

        /// <summary>한 몸이 이번 틱 두 캐릭터에게서 받은 충격과 표시. 상태가 아니며 틱 안에서만 쓴다.</summary>
        internal struct FighterImpulse
        {
            /// <summary>선 충격량과 각 충격량의 합(Add·Press).</summary>
            public Vec2 Linear;
            public float Angular;
            /// <summary>Add로 친 캐릭터가 있으면 true. Press(서 있는 무게)는 바꾸지 않는다.</summary>
            public bool Touched;
            public int Toucher;
            /// <summary>0이면 쿨다운을 바꾸지 않는다.</summary>
            public int HitCooldown0, HitCooldown1, StrikeCooldown0, StrikeCooldown1;
            /// <summary>돌진으로 상자를 쳐냄: 방향과 위력.</summary>
            public bool Knockout;
            public Vec2 KnockoutDirection;
            public float KnockoutPower;
        }

        /// <summary>틱 동안 두 캐릭터가 구조물에 준 충격량의 합. 칸은 PropScratch에 있어 할당하지 않는다.</summary>
        struct PropImpulses
        {
            readonly FighterImpulse[] sums;
            int count;

            public PropImpulses(FighterImpulse[] slots)
            {
                sums = slots;
                count = 0;
                System.Array.Clear(sums, 0, sums.Length);
            }

            ref FighterImpulse Slot(int body)
            {
                ref var sum = ref sums[body];
                if (body + 1 > count)
                    count = body + 1;
                return ref sum;
            }

            public void Add(int body, Vec2 impulse, Vec2 point, in PropBody b, int toucher)
            {
                ref var sum = ref Slot(body);
                sum.Linear += impulse;
                sum.Angular += PropBody.Cross(point - b.Position, impulse);
                sum.Touched = true;
                sum.Toucher = toucher;
            }

            /// <summary>서 있는 캐릭터의 무게(상자 전용): 깨우지도, 마지막 접촉자를 바꾸지도 않는다.</summary>
            public void Press(int body, Vec2 impulse, Vec2 point, in PropBody b)
            {
                ref var sum = ref Slot(body);
                sum.Linear += impulse;
                sum.Angular += PropBody.Cross(point - b.Position, impulse);
            }

            public void Strike(int body, int fighter, int cooldown)
            {
                ref var sum = ref Slot(body);
                if (fighter == 0)
                    sum.StrikeCooldown0 = cooldown;
                else
                    sum.StrikeCooldown1 = cooldown;
            }

            public void Hit(int body, int fighter, int cooldown)
            {
                ref var sum = ref Slot(body);
                if (fighter == 0)
                    sum.HitCooldown0 = cooldown;
                else
                    sum.HitCooldown1 = cooldown;
            }

            public void Knockout(int body, Vec2 direction, float power)
            {
                ref var sum = ref Slot(body);
                sum.Knockout = true;
                sum.KnockoutDirection = direction;
                sum.KnockoutPower = power;
            }

            public void ApplyTo(ref PropState props, ArenaDef arena, SimConfig config, PropScratch scratch)
            {
                for (int i = 0; i < count; i++)
                {
                    ref readonly var sum = ref sums[i];
                    ref var b = ref PropState.Get(ref props, i);
                    ref readonly var def = ref arena.GetProp(arena.DynamicProp(i));
                    float m = PropPhysics.Mass(def, config.Combat.Props);
                    scratch.TickImpulse[i] += SimMath.Sqrt(sum.Linear.LengthSquared);
                    b.Velocity += sum.Linear / m;
                    b.AngularVelocity += sum.Angular / PropPhysics.Inertia(def, m);
                    if (sum.Knockout)
                    {
                        var dir = sum.KnockoutDirection;
                        float along = Vec2.Dot(b.Velocity, dir);
                        ref readonly var pc = ref config.Combat.Props;
                        if (pc.SmoothBoxRelease)
                        {
                            // 임계점에서 속도를 12로 강제 올리지 않는다. 위력 1~1.5배 구간에서 부드럽게 보정한다.
                            float strength = SimMath.Clamp((sum.KnockoutPower - pc.KnockoutPower)
                                / SimMath.Max(1f, pc.KnockoutPower * 0.5f), 0f, 1f);
                            strength = strength * strength * (3f - 2f * strength);
                            if (along < pc.KnockoutSpeed)
                                b.Velocity += dir * ((pc.KnockoutSpeed - along) * strength);
                            b.LooseTicks = SimMath.Max(b.LooseTicks, SimMath.RoundToInt(pc.LooseTicks * strength));
                        }
                        else
                        {
                            // 과거 기록: 최소 속도와 0 마찰을 그대로 유지한다.
                            if (along < pc.KnockoutSpeed)
                                b.Velocity += dir * (pc.KnockoutSpeed - along);
                            b.LooseTicks = pc.LooseTicks;
                        }
                        b.SleepTicks = 0;
                    }
                    // 충격을 받으면 깬다.
                    if (sum.Touched)
                        b.SleepTicks = 0;
                    if (sum.Touched)
                        b.LastToucher = sum.Toucher;
                    if (sum.HitCooldown0 > 0)
                        b.HitCooldown0 = sum.HitCooldown0;
                    if (sum.HitCooldown1 > 0)
                        b.HitCooldown1 = sum.HitCooldown1;
                    if (sum.StrikeCooldown0 > 0)
                        b.StrikeCooldown0 = sum.StrikeCooldown0;
                    if (sum.StrikeCooldown1 > 0)
                        b.StrikeCooldown1 = sum.StrikeCooldown1;
                }
            }
        }

        static void ResolveFighter(ref FighterState f, in FighterState prev, bool frozen, int index, in PropState props,
            FighterBounds[] bounds, ref PropImpulses impulses, ArenaDef arena, SimConfig config, int tick, SimEventBuffer events, bool blink = false)
        {
            ref readonly var c = ref config.Combat.Props;
            float half = config.HalfBody;
            int wasOn = f.OnProp;
            if (wasOn > 0 && wasOn <= props.Count && (props.IsDestroyed(wasOn-1) || arena.GetProp(arena.DynamicProp(wasOn - 1)).PlayerPassThrough))
                wasOn = 0;
            f.OnProp = 0;
            if (f.Action == ActionState.Held || f.Action == ActionState.KO)
                return;

            // 서 있던 구조물을 따라 움직인다(같이 흔들림).
            if (wasOn > 0 && wasOn <= props.Count && !frozen)
            {
                ref readonly var under = ref PropState.At(in props, wasOn - 1);
                var feet = new Vec2(f.Position.X, f.Position.Y - half);
                Displace(ref f.Position, under.PointVelocity(feet) * SimConfig.Dt, half, arena, config);
            }

            int standing = 0;
            // 부분 붕괴는 한 번의 돌진에 상자 하나(캐릭터 중심 높이에 가장 가까운 상자)만 쳐낸다.
            int knockout = -1;
            float knockoutGap = float.MaxValue, knockoutPower = 0f;
            var knockoutDirection = Vec2.Zero;
            for (int i = 0; i < props.Count; i++)
            {
                // 앞 구조물이 선수를 밀 수 있으므로 매번 지금 위치로 검사한다. 꼭 맞닿은 경우는 기존 분리축 검사에 맡긴다.
                ref readonly var bound = ref bounds[i];
                if (SimMath.Abs(f.Position.X - bound.Center.X) > bound.Reach.X ||
                    SimMath.Abs(f.Position.Y - bound.Center.Y) > bound.Reach.Y)
                    continue;
                ref readonly var b = ref PropState.At(in props, i);
                ref readonly var def = ref arena.GetProp(arena.DynamicProp(i));
                if (props.IsDestroyed(i) || def.PlayerPassThrough)
                    continue;
                // 파괴 조각(2026-11-26): 막 떼어 낸·손에서 던진 조각은 그 몸과 잠깐(맞기 대기 동안) 닿지 않는다.
                // 뚫은 구멍 안에서 자기 잔해에 걸려 멈추지 않게. 파괴 조각 몸은 파괴 설정 맵에만 있어 기존 구조물·기록에는 영향이 없다.
                // 파편 채굴 카드를 가진 선수의 박치기와 돌진 잡기의 포획 돌진은 조각을 통과한다(2026-12-08, TerrainDestruction.PassesFragments).
                if (arena.IsFragmentBody(i) && (b.GetHitCooldown(index) > 0 || TerrainDestruction.PassesFragments(f, config)))
                    continue;
                // 결과 공간 숫자 발판(2026-11-20)은 깎은 조각마다 따로 닿는다(같은 몸에 돌진·맞기는 한 틱에 한 번). 모양 없는 몸은 상자 하나 그대로다.
                // 조각은 모두 몸 상자 안에 있으므로 몸 상자와 겹치지 않으면 어느 조각과도 겹치지 않는다. 멀리 있을 때 조각마다의 분리축 검사를 건너뛴다
                // (같은 결과, 온라인 예측은 한 화면 프레임에 여러 틱을 다시 돌려 이 검사가 그만큼 반복된다).
                if (def.HasShape && !Overlap(f.Position, prev.Position, half, b, def.HalfSize, out _, out _))
                    continue;
                int pieces = def.HasShape ? def.Shape.Length : 1;
                bool struck = false, hit = false, weighted = false;
                for (int piece = 0; piece < pieces; piece++)
                {
                    if (!(def.HasShape
                            ? OverlapPiece(f.Position, prev.Position, half, b, def.Shape[piece], out var n, out float depth)
                            : Overlap(f.Position, prev.Position, half, b, def.HalfSize, out n, out depth)))
                        continue;
                    bool stableConnector = def.IsConnector && c.StableConnectorContacts;
                    var point = stableConnector ? ContactPoint(f.Position, half, b, def.HalfSize, n) : f.Position - n * half;
                    float m = PropPhysics.Mass(def, c);
                    float invI = 1f / PropPhysics.Inertia(def, m);
                    var r = point - b.Position;
                    float rn = PropBody.Cross(r, n);
                    float kProp = 1f / m + invI * rn * rn;
                    var vp = b.PointVelocity(point);
                    float vn = Vec2.Dot(f.Velocity - vp, n);
                    bool onThis = wasOn == i + 1;
                    // 투척 점멸: 다가오는 접촉(맞음·부딪힘)이면 첫 충돌 후보(한 번만).
                    if (blink && vn < 0f)
                    {
                        blink = false;
                        TerrainDestruction.NoteBlinkProp(tick, index, prev, point, depth, events);
                    }

                    // 1) 돌진이 구조물을 침: 공격성 위력 × 1.0을 충격량으로. 무거우면 지형처럼 반사 × 0.6, 가벼우면 계속 나아감.
                    float power = frozen ? 0f : FighterCombat.Power(f, -n, config);
                    if (f.Action == ActionState.Lunge && power > 0f && b.GetStrikeCooldown(index) == 0 && !struck)
                    {
                        struck = true;
                        impulses.Add(i, -n * (power * c.LungeImpulseScale), point, b, index);
                        impulses.Strike(i, index, c.StrikeCooldownTicks);
                        float gap = SimMath.Abs(b.Position.Y - f.Position.Y);
                        if (power >= c.KnockoutPower && PropPhysics.IsBox(def.Kind) && gap < knockoutGap)
                        {
                            knockout = i;
                            knockoutGap = gap;
                            knockoutPower = power;
                            knockoutDirection = -n;
                        }
                        if (m >= c.LungeHeavyMass)
                            f.Velocity = (f.Velocity - n * (2f * Vec2.Dot(f.Velocity, n))) * c.LungeHeavyRestitution;
                        events.Add(new SimEvent(tick, SimEventType.PropStrike, index, point, -n, power));
                    }
                    // 2) 구조물이 캐릭터를 침: 상대 법선 속도 10 이상, 구조물이 다가오는 쪽, 그 위에 서 있지 않음, 쌍마다 20틱.
                    else if (-vn >= c.HitMinSpeed && Vec2.Dot(vp, n) > Vec2.Dot(f.Velocity, -n) && !onThis
                             && b.GetHitCooldown(index) == 0 && FighterCombat.CanBeHit(f, config)
                             && !(PropPhysics.IsBox(def.Kind) && f.BoxDamageSum >= c.BoxDamageCap) && !hit)
                    {
                        hit = true;
                        PropHit(ref f, -vn, m, n, point, index, i, b, PropPhysics.IsBox(def.Kind), ref impulses, config, tick, events);
                    }
                    // 3) 그 밖: 질량 비에 따른 운동량 교환(반발 0.15). 날아가던 캐릭터가 무거운 구조물에 세게 부딪히면 벽꽝.
                    else if (vn < 0f)
                    {
                        if (stableConnector && !onThis && -vn >= 1.5f)
                            events.Add(new SimEvent(tick, SimEventType.ConnectorContact, index, point, -n, -vn) { PropIndex = i });
                        float j = -(1f + c.FighterRestitution) * vn / (1f / c.FighterMass + kProp);
                        // 박힘 피해 규칙: 던진 힘이 남았으면 조작이 풀린 뒤에도 지형과 같은 기준(ThrownSplatSpeed)으로 벽꽝.
                        bool armed = FighterCombat.ThrowSlamArmed(f, config);
                        bool splat = (f.IsLaunched || armed) && m >= c.SplatMinMass
                            && -vn >= (armed ? config.Combat.Grab.ThrownSplatSpeed : config.Combat.WallSplatSpeed);
                        if (splat && !f.IsLaunched)
                        {
                            FighterCombat.EnterStun(ref f, ActionState.Hitstun);
                            f.StunTicks = 0;
                            f.ComboHits = 0;
                        }
                        if (!frozen)
                            f.Velocity += n * (j / c.FighterMass);
                        // 서 있는 캐릭터의 잔떨림은 무시하되 현재 경기는 옆에서 천천히 미는 힘도 전달한다.
                        // 구 기록은 모든 방향에 1을 적용했던 휴면 조건을 그대로 사용한다.
                        float wakeSpeed = c.SmoothBoxRelease && n.Y < c.StandCos && SimMath.Abs(n.X) >= c.StandCos ? c.SleepSpeed : 1f;
                        if (!PropPhysics.IsBox(def.Kind) || -vn >= wakeSpeed)
                            impulses.Add(i, -n * j, point, b, index);
                        else if (!PropPhysics.Asleep(b, c))
                            impulses.Press(i, -n * j, point, b);
                        if (splat)
                            Splat(ref f, n, -vn, point, index, config, tick, events);
                    }

                    // 겹침 해소: 캐릭터만 밀어낸다(히트스탑 중에도 위치는 밀어낸다: 구조물은 멈추지 않으므로 그대로 두면 몸을 지나간다).
                    // 위쪽 50° 이내 법선이면 그 구조물 위에 선 것.
                    Displace(ref f.Position, n * depth, half, arena, config);
                    if (n.Y >= c.StandCos && f.Velocity.Y <= vp.Y + 0.5f)
                    {
                        standing = i + 1;
                        // 구조물의 위 방향 속도는 0.5 이상일 때만 이어받는다(부드러운 접촉이 상자를 0.01~0.03 밀어 올리는 것까지 받으면 접지가 풀렸다, CP16).
                        float carry = vp.Y >= 0.5f ? vp.Y : SimMath.Min(vp.Y, 0f);
                        if (f.Velocity.Y < carry)
                            f.Velocity.Y = carry;
                        // 캐릭터 무게만큼 누른다(밟으면 기운다). 상자는 무게로 깨우지 않는다(CP16: 잠든 상자는 움직이지 않는 받침,
                        // 깨어 있으면 무게만 전하고 잠들기는 그대로 세어 위에 서 있어도 다시 잠든다).
                        // 여러 조각에 함께 서 있어도 무게는 한 번만 준다.
                        var weight = new Vec2(0f, -c.FighterMass * c.Gravity * SimConfig.Dt);
                        if (weighted)
                            continue;
                        weighted = true;
                        if (!PropPhysics.IsBox(def.Kind))
                            impulses.Add(i, weight, point, b, index);
                        else if (!stableConnector && !PropPhysics.Asleep(b, c))
                            impulses.Press(i, weight, point, b);
                    }
                }
            }
            if (knockout >= 0)
            {
                impulses.Knockout(knockout, knockoutDirection, knockoutPower);
                events.Add(new SimEvent(tick, SimEventType.BoxKnockout, index, PropState.At(in props, knockout).Position, knockoutDirection, knockoutPower));
            }
            // 서 있던 구조물에 겹치지 않고 딱 맞닿아 있으면(잠든 상자는 내려앉지 않는다) 지형처럼 접지 탐지 거리만큼 아래를 더듬어 계속 선 것으로 본다.
            if (standing == 0 && wasOn > 0 && wasOn <= props.Count && f.Velocity.Y <= 0f)
            {
                ref readonly var under = ref PropState.At(in props, wasOn - 1);
                var probe = new Vec2(0f, config.Movement.GroundProbeDistance);
                ref readonly var underDef = ref arena.GetProp(arena.DynamicProp(wasOn - 1));
                if (!underDef.HasShape)
                {
                    if (Overlap(f.Position - probe, prev.Position - probe, half, under, underDef.HalfSize, out var n, out _) && n.Y >= c.StandCos)
                        standing = wasOn;
                }
                else
                    for (int piece = 0; piece < underDef.Shape.Length && standing == 0; piece++)
                        if (OverlapPiece(f.Position - probe, prev.Position - probe, half, under, underDef.Shape[piece], out var n, out _) && n.Y >= c.StandCos)
                            standing = wasOn;
            }
            f.OnProp = standing;
        }

        // Use the overlapping support patch, not a foot point outside a narrow body's outline.
        static Vec2 ContactPoint(Vec2 fighter, float half, in PropBody body, Vec2 size, Vec2 n)
        {
            var tangent = new Vec2(-n.Y, n.X);
            var u = body.Rotation; var v = new Vec2(-u.Y, u.X);
            float reach = size.X * SimMath.Abs(Vec2.Dot(u, tangent)) + size.Y * SimMath.Abs(Vec2.Dot(v, tangent));
            float foot = half * (SimMath.Abs(tangent.X) + SimMath.Abs(tangent.Y));
            float center = Vec2.Dot(body.Position, tangent), other = Vec2.Dot(fighter, tangent);
            float lo = SimMath.Max(center - reach, other - foot), hi = SimMath.Min(center + reach, other + foot);
            float normal = size.X * SimMath.Abs(Vec2.Dot(u, n)) + size.Y * SimMath.Abs(Vec2.Dot(v, n));
            var point = n * (Vec2.Dot(body.Position, n) + normal) + tangent * ((lo + hi) * .5f);
            var offset = point - body.Position;
            return body.Position + u * SimMath.Clamp(Vec2.Dot(offset, u), -size.X, size.X)
                + v * SimMath.Clamp(Vec2.Dot(offset, v), -size.Y, size.Y);
        }

        /// <summary>위치를 옮기되 지형(임시 물체 상자 포함)과 경계를 지나치지 않게 지형 충돌로 쓸어 간다(속도는 바꾸지 않음).</summary>
        static void Displace(ref Vec2 position, Vec2 delta, float half, ArenaDef arena, SimConfig config)
        {
            var velocity = delta / SimConfig.Dt;
            var contacts = default(MoveContacts);
            TerrainCollision.Move(ref position, ref velocity, half, arena, config.Movement.SubstepMaxDistance, ref contacts);
        }

        /// <summary>구조물에 맞음(09 4절): 피해 clamp(round(속도 × 질량 × 0.15), 3, 18), 넉백 max(10, 속도 × 0.8), 경직은 공통 규칙. 가드·패링 적용.</summary>
        static void PropHit(ref FighterState f, float speed, float mass, Vec2 n, Vec2 point, int index, int body, in PropBody b, bool box,
            ref PropImpulses impulses, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var c = ref config.Combat;
            ref readonly var p = ref c.Props;
            impulses.Hit(body, index, p.HitCooldownTicks);
            int damage = SimMath.Clamp(SimMath.RoundToInt(speed * mass * p.HitDamageScale), p.HitMinDamage, p.HitMaxDamage);
            // 박힘 피해 규칙(2026-12-03): 상자·구조물·떨어진 파편에 맞아도 피해 0. 밀림·경직·충격 연출(히트스탑)은 그대로.
            int hitstop = FighterCombat.HitstopFor(damage, c);
            if (config.Rules.ThrowSlamOnly)
                damage = 0;
            if (box)
            {
                // 상자 피해 상한(CP16): 작은 상자 여러 개에 연속으로 맞아 순식간에 쓰러지지 않게, 창 안의 합을 BoxDamageCap까지.
                damage = SimMath.Min(damage, p.BoxDamageCap - f.BoxDamageSum);
                if (f.BoxDamageTicks == 0)
                    f.BoxDamageTicks = p.BoxDamageWindowTicks;
                f.BoxDamageSum += damage;
                if (!config.Rules.ThrowSlamOnly)
                    hitstop = FighterCombat.HitstopFor(damage, c);
            }
            float knockback = SimMath.Max(p.HitKnockbackMin, speed * p.HitKnockbackScale);
            int combo = f.IsLaunched ? f.ComboHits : 0;
            float scaled = knockback * SimMath.Pow(c.ComboKnockbackDecay, combo);
            // 거대화(2026-12-08): 구조물·상자·떨어진 파편에 맞아 날아가는 속도만 줄인다(경직은 원래 넉백으로 정한다).
            f.Velocity = n * (scaled * Augments.KnockbackScale(f.Augments, config));
            f.Health = SimMath.Max(0, f.Health - damage);
            f.StunTicks = FighterCombat.HitstunFor(scaled, combo, c);
            f.ComboHits = combo + 1;
            FighterCombat.EnterStun(ref f, ActionState.Hitstun);
            f.HitstopTicks = hitstop;
            events.Add(new SimEvent(tick, box ? SimEventType.BoxHit : SimEventType.PropHit, index, point, n, damage));
        }

        /// <summary>무거운 구조물에 벽꽝(03 3절과 같은 수치). 박힘 피해 규칙에서는 던진 힘으로 박힌 첫 충돌만 던지기 피해를 받는다.</summary>
        static void Splat(ref FighterState f, Vec2 n, float speed, Vec2 point, int index, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var c = ref config.Combat;
            if (config.Rules.ThrowSlamOnly)
                FighterCombat.TryThrowSlam(ref f, n, speed, config, index, tick, events);
            else
                f.Health = SimMath.Max(0, f.Health - c.WallSplatDamage);
            float along = Vec2.Dot(f.Velocity, n);
            f.Velocity = (f.Velocity - n * (2f * SimMath.Min(along, 0f))) * c.WallSplatRestitution;
            f.StunTicks += c.WallSplatHitstun;
            f.HitstopTicks = SimMath.Max(f.HitstopTicks, c.WallSplatHitstop);
            events.Add(new SimEvent(tick, SimEventType.WallSplat, index, point, n, speed));
        }

        /// <summary>
        /// 캐릭터 몸(축 정렬 정사각형)과 회전한 구조물: 분리축 검사. 법선은 구조물 → 캐릭터.
        /// 직전 틱에 떨어져 있던 축 중 가장 늦게 겹친 축(들어온 방향)을 접촉 축으로 고르고, 그런 축이 없으면(이미 겹쳐 있었으면)
        /// 가장 얕은 축. 방향은 직전 틱 위치 쪽(한 틱에 가운데를 지나쳐도 들어온 쪽으로 밀어낸다, 터널링 방지).
        /// </summary>
        public static bool Overlap(Vec2 position, Vec2 previous, float half, in PropBody b, Vec2 propHalf, out Vec2 normal, out float depth)
        {
            var u = b.Rotation;
            var v = new Vec2(-u.Y, u.X);
            var delta = position - b.Position;
            var before = previous - b.Position;
            normal = Vec2.Zero;
            depth = 0f;
            float shallow = float.MaxValue, latest = float.MinValue, enteredDepth = 0f;
            int shallowAxis = -1, enteredAxis = -1;
            for (int axis = 0; axis < 4; axis++)
            {
                var a = Axis(axis, u, v);
                float reach = propHalf.X * SimMath.Abs(Vec2.Dot(a, u)) + propHalf.Y * SimMath.Abs(Vec2.Dot(a, v)) + half * (SimMath.Abs(a.X) + SimMath.Abs(a.Y));
                float now = reach - SimMath.Abs(Vec2.Dot(delta, a));
                if (now <= 0f)
                    return false;
                if (now < shallow - 1e-5f)
                {
                    shallow = now;
                    shallowAxis = axis;
                }
                float was = reach - SimMath.Abs(Vec2.Dot(before, a));
                if (was <= 0f)
                {
                    // 이 축에서 겹치기 시작한 시점(0 직전 틱 … 1 지금). 가장 늦은 축이 들어온 면.
                    float t = -was / (now - was);
                    if (t > latest)
                    {
                        latest = t;
                        enteredAxis = axis;
                        enteredDepth = now;
                    }
                }
            }
            // 구조물이 빠르게 돌면 직전 위치를 지금 모양에 대 본 "들어온 축"이 엉뚱할 수 있다. 한 틱 이동량보다 깊으면 가장 얕은 축으로.
            int chosen = enteredAxis >= 0 && enteredDepth <= shallow + EntrySlack ? enteredAxis : shallowAxis;
            var axisVector = Axis(chosen, u, v);
            float r = propHalf.X * SimMath.Abs(Vec2.Dot(axisVector, u)) + propHalf.Y * SimMath.Abs(Vec2.Dot(axisVector, v)) + half * (SimMath.Abs(axisVector.X) + SimMath.Abs(axisVector.Y));
            float d = Vec2.Dot(delta, axisVector);
            float prior = Vec2.Dot(before, axisVector);
            float side = prior > 0f ? 1f : prior < 0f ? -1f : (d >= 0f ? 1f : -1f);
            normal = axisVector * side;
            depth = r - side * d;
            return true;
        }

        /// <summary>
        /// 캐릭터 몸(축 정렬 정사각형)과 회전한 몸의 볼록 조각 하나(몸 좌표, 결과 공간 숫자 발판 2026-11-20): 분리축 검사. 법선은 조각 → 캐릭터.
        /// 축은 조각의 변 법선(몸과 함께 회전)과 월드 x·y. 고르는 방식은 상자(Overlap)와 같다: 직전 틱에 떨어져 있던 축 중 가장 늦게 겹친 축,
        /// 없으면 가장 얕은 축. 방향은 들어온 축이면 직전 위치 쪽, 아니면 얕은 쪽.
        /// </summary>
        public static bool OverlapPiece(Vec2 position, Vec2 previous, float half, in PropBody b, ConvexPolygon piece, out Vec2 normal, out float depth)
        {
            var u = b.Rotation;
            var v = new Vec2(-u.Y, u.X);
            normal = Vec2.Zero;
            depth = 0f;
            int count = piece.Count;
            float shallow = float.MaxValue, latest = float.MinValue, enteredDepth = 0f;
            var shallowNormal = Vec2.Zero; var enteredNormal = Vec2.Zero;
            for (int axis = 0; axis < count + 2; axis++)
            {
                Vec2 a;
                if (axis < count) { var n = piece.Normal(axis); a = u * n.X + v * n.Y; }
                else a = axis == count ? new Vec2(1f, 0f) : new Vec2(0f, 1f);
                float lo = float.MaxValue, hi = float.MinValue;
                for (int k = 0; k < count; k++)
                {
                    var p = piece.Point(k);
                    float d = Vec2.Dot(b.Position + u * p.X + v * p.Y, a);
                    lo = SimMath.Min(lo, d);
                    hi = SimMath.Max(hi, d);
                }
                float r = half * (SimMath.Abs(a.X) + SimMath.Abs(a.Y));
                float c = Vec2.Dot(position, a), cPrev = Vec2.Dot(previous, a);
                // 위(+a)로 밀어낼 깊이와 아래(-a)로 밀어낼 깊이. 둘 중 작은 쪽이 이 축의 겹침.
                float up = hi - (c - r), down = (c + r) - lo;
                float now = SimMath.Min(up, down);
                if (now <= 0f)
                    return false;
                if (now < shallow - 1e-5f)
                {
                    shallow = now;
                    shallowNormal = up <= down ? a : -a;
                }
                float wasUp = hi - (cPrev - r), wasDown = (cPrev + r) - lo;
                float was = SimMath.Min(wasUp, wasDown);
                if (was <= 0f)
                {
                    float t = -was / (now - was);
                    if (t > latest)
                    {
                        latest = t;
                        // 직전 틱에 있던 쪽으로 밀어낸다.
                        bool fromAbove = wasUp <= wasDown;
                        enteredNormal = fromAbove ? a : -a;
                        enteredDepth = fromAbove ? up : down;
                    }
                }
            }
            if (latest > float.MinValue && enteredDepth <= shallow + EntrySlack)
            {
                normal = enteredNormal;
                depth = enteredDepth;
            }
            else
            {
                normal = shallowNormal;
                depth = shallow;
            }
            return true;
        }

        /// <summary>들어온 축을 믿는 깊이 차이 한계(최대 돌진 34 × 1틱 ≈ 0.57보다 작게, 회전하는 막대의 가짜 축을 거른다).</summary>
        const float EntrySlack = 0.35f;

        static Vec2 Axis(int axis, Vec2 u, Vec2 v) =>
            axis == 0 ? u : axis == 1 ? v : axis == 2 ? new Vec2(1f, 0f) : new Vec2(0f, 1f);
    }
}
