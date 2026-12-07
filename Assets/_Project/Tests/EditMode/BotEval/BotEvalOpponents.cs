using System;
using Knockbox.Game;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Tests.EditMode.BotEval
{
    /// <summary>
    /// 봇 평가용 스크립트 상대의 플레이 방식(2026-12-07). 앞 다섯은 개발(조정)용, 뒤 넷은 조정에 쓰지 않는 검증용이다.
    /// 스크립트 상대는 실제 상태를 그대로 본다(평가 대상이 아니라 시험 조건이다).
    /// </summary>
    public enum Style : byte
    {
        /// <summary>제자리에서 90틱마다 상대 쪽으로 박치기(LungePracticeBot).</summary>
        Lunger,
        /// <summary>상대를 향해 잡기 자세를 70틱 잡고 20틱 쉬기를 되풀이.</summary>
        Stancer,
        /// <summary>걸어 다가가다 상대가 8틱 넘게 충전하거나 박치기하면 잡기 자세로 받는다.</summary>
        Catcher,
        /// <summary>걸어 붙어 한 걸음 잡기를 노린다.</summary>
        Grabber,
        /// <summary>6~8칸 거리를 지키다 닿는 거리면 2단 박치기, 붙으면 물러난다.</summary>
        Kiter,
        // ---- 검증용(조정에 쓰지 않음) ----
        /// <summary>600틱마다 앞 다섯 방식 중 하나로 바꾼다(순서는 시드).</summary>
        Switcher,
        /// <summary>다가가 미끼로 서 있다가 충전을 보면 받고, 빈틈(헛잡기·박치기 뒤)을 보면 1단 박치기, 붙으면 잡기.</summary>
        Baiter,
        /// <summary>다가가 5칸 안이면 1단 박치기.</summary>
        Rusher,
        /// <summary>240틱마다 일곱 방식 중 무작위 + 15% 무작위 입력.</summary>
        Chaos,
    }

    /// <summary>스크립트 상대(P1이든 P2든). 잡으면 10틱 들고 가까운 옆 경계 쪽으로 던진다.</summary>
    public sealed class ScriptedOpponent : IInputSource
    {
        public const int SwitchTicks = 600;
        const int ChaosTicks = 240;
        static readonly Style[] Basic = { Style.Lunger, Style.Catcher, Style.Stancer, Style.Grabber, Style.Kiter };

        readonly Func<SimWorld> world;
        readonly int fighter;
        readonly Style style;
        readonly LungePracticeBot lunger;
        readonly Style[] order;
        SimRng rng;
        int ticks, holding, cooldown, charge, chargeTarget, stance, grabTap;
        Style current;

        public ScriptedOpponent(Func<SimWorld> world, int fighter, Style style, uint seed)
        {
            this.world = world;
            this.fighter = fighter;
            this.style = style;
            lunger = new LungePracticeBot(world, fighter);
            rng = new SimRng(seed * 747796405u + 2891336453u);
            order = (Style[])Basic.Clone();
            for (int i = order.Length - 1; i > 0; i--)
            {
                int j = rng.Range(0, i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            current = style == Style.Switcher ? order[0] : style == Style.Chaos ? Pick() : style;
        }

        /// <summary>지금 쓰는 기본 방식(Switcher·Chaos는 바뀐다).</summary>
        public Style Current => current;

        static readonly Style[] Primitive = { Style.Lunger, Style.Stancer, Style.Catcher, Style.Grabber, Style.Kiter, Style.Baiter, Style.Rusher };

        Style Pick() => Primitive[rng.Range(0, Primitive.Length)];

        public InputFrame Poll(int tick)
        {
            var w = world();
            if (w == null)
                return default;
            ticks++;
            if (style == Style.Switcher && ticks % SwitchTicks == 0)
                Switch(order[(ticks / SwitchTicks) % order.Length]);
            else if (style == Style.Chaos && ticks % ChaosTicks == 0)
                Switch(Pick());
            var me = w.State.GetFighter(fighter);
            var other = w.State.GetFighter(1 - fighter);
            var to = new Vector2(other.Position.X - me.Position.X, other.Position.Y - me.Position.Y);
            byte aim = AimInput.Quantize(to);
            if (me.Action == ActionState.Holding)
            {
                // 잡았다: 10틱 들고(떼어 둠) 가까운 옆 경계 쪽 조금 위로 던진다.
                holding++;
                var side = AimInput.Quantize(new Vector2(me.Position.X >= 0f ? 1f : -1f, .25f));
                return new InputFrame(0, 0, holding == 10 ? InputButtons.Grab : InputButtons.None, side);
            }
            holding = 0;
            var frame = Act(w, me, other, to, aim);
            if (style == Style.Chaos && rng.NextFloat01() < .15f)
                frame = new InputFrame(rng.Range(-1, 2), 0, rng.NextFloat01() < .3f ? InputButtons.Jump : frame.Buttons, frame.Aim);
            return frame;
        }

        void Switch(Style next)
        {
            current = next;
            charge = stance = grabTap = 0;
            cooldown = 20;
            lunger.Reset();
        }

        InputFrame Act(SimWorld w, in FighterState me, in FighterState other, Vector2 to, byte aim)
        {
            var cfg = w.Config;
            float dist = to.magnitude;
            float reach = PracticeBot.GrabReach(cfg);
            if (cooldown > 0) cooldown--;
            switch (current)
            {
                case Style.Lunger:
                    return lunger.Poll(0);
                case Style.Stancer:
                    return new InputFrame(0, 0, ticks % 90 < 70 ? InputButtons.Grab : InputButtons.None, aim);
                case Style.Catcher:
                {
                    bool threat = other.Action == ActionState.Charge && other.ActionTick >= 8 || other.Action == ActionState.Lunge;
                    int walk = !threat && Mathf.Abs(to.x) > 3f ? Math.Sign(to.x) : 0;
                    return new InputFrame(walk, 0, threat ? InputButtons.Grab : InputButtons.None, aim);
                }
                case Style.Grabber:
                {
                    if (grabTap > 0)
                    {
                        grabTap = 0;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    if (me.InMovementState && cooldown == 0 && dist < reach * .85f && Mathf.Abs(to.y) < 1f && me.GrabLockTicks == 0)
                    {
                        grabTap = 1;
                        cooldown = 24;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    return Walk(me, to, dist > reach * .7f ? Math.Sign(to.x) : 0, aim);
                }
                case Style.Kiter:
                {
                    if (Charging(w, me, aim, out var held))
                        return held;
                    bool facingStance = other.Action == ActionState.GripReady && Vector2.Dot(new Vector2(other.AttackDir.X, other.AttackDir.Y), -to) > 0f;
                    if (me.InMovementState && cooldown == 0 && !facingStance && dist > 3.5f && dist < PracticeBot.LungeReach(cfg, 2) * .85f)
                        return StartCharge(cfg, 2, aim);
                    int dir = dist < 5.5f ? -Math.Sign(to.x) : dist > 8.5f ? Math.Sign(to.x) : 0;
                    if (dir != 0 && Mathf.Abs(me.Position.X + dir * 2f) > w.Arena.HalfWidth - 2.5f)
                        dir = 0;
                    return Walk(me, to, dir, aim);
                }
                case Style.Baiter:
                {
                    if (Charging(w, me, aim, out var held))
                        return held;
                    bool threat = other.Action == ActionState.Charge && other.ActionTick >= 6 || other.Action == ActionState.Lunge;
                    if (threat && stance < 60)
                    {
                        stance++;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    stance = 0;
                    bool exposed = other.GrabLockTicks > 0 || other.IsLaunched || other.Action == ActionState.Grab && other.ActionTick > 8;
                    if (exposed && me.InMovementState && cooldown == 0 && dist < PracticeBot.LungeReach(cfg, 1) * .9f && dist > 1.5f)
                        return StartCharge(cfg, 1, aim);
                    if (grabTap > 0)
                    {
                        grabTap = 0;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    if (me.InMovementState && cooldown == 0 && dist < reach * .8f && Mathf.Abs(to.y) < 1f && me.GrabLockTicks == 0)
                    {
                        grabTap = 1;
                        cooldown = 30;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    return Walk(me, to, dist > 4.5f ? Math.Sign(to.x) : 0, aim);
                }
                default: // Rusher
                {
                    if (Charging(w, me, aim, out var held))
                        return held;
                    if (me.InMovementState && cooldown == 0 && dist < 5f && dist > 1.2f)
                        return StartCharge(cfg, 1, aim);
                    return Walk(me, to, dist > 2.5f ? Math.Sign(to.x) : 0, aim);
                }
            }
        }

        InputFrame StartCharge(SimConfig cfg, int stage, byte aim)
        {
            charge = 1;
            chargeTarget = PracticeBot.ChargeTarget(cfg, stage);
            cooldown = 50;
            return new InputFrame(0, 0, InputButtons.Charge, aim);
        }

        /// <summary>충전 중이면 목표 틱까지 누르고 뗀다(그 틱의 조준으로 출발).</summary>
        bool Charging(SimWorld w, in FighterState me, byte aim, out InputFrame frame)
        {
            frame = default;
            if (charge == 0)
                return false;
            if (me.Action != ActionState.Charge && charge > 3)
            {
                charge = 0;
                return false;
            }
            charge++;
            bool hold = me.Action != ActionState.Charge || me.ActionTick < chargeTarget;
            if (!hold)
                charge = 0;
            frame = new InputFrame(0, 0, hold ? InputButtons.Charge : InputButtons.None, aim);
            return true;
        }

        static InputFrame Walk(in FighterState me, Vector2 to, int dir, byte aim)
        {
            bool jump = me.Grounded && (to.y > 1.8f || me.WallSide != 0 && me.WallSide == dir);
            return new InputFrame(dir, me.WallSide != 0 && me.WallSide == dir ? 1 : 0, jump ? InputButtons.Jump : InputButtons.None, aim);
        }
    }
}
