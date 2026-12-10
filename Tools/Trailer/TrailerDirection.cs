using System;
using System.Collections.Generic;
using System.IO;
using Knockbox.Game;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Trailer
{
    // Only sends the same aim, movement and button inputs as the local device.
    internal sealed class TrailerDirection : IInputSource
    {
        readonly Func<SimWorld> world;
        readonly IInputSource fight;
        readonly int slot, hold, card;
        int landed = -1, enteredPick = -1;
        bool opening;

        public TrailerDirection(Func<SimWorld> world, IInputSource fight, int slot, int hold, int card)
        {
            this.world = world;
            this.fight = fight;
            this.slot = slot;
            this.hold = hold;
            this.card = card;
            opening = hold > 0;
        }

        public InputFrame Poll(int tick)
        {
            var w = world();
            ref var s = ref w.State;
            var m = s.Match;
            if (m.Phase == MatchPhase.SetPick)
            {
                if (enteredPick < 0) enteredPick = tick;
                if (m.Picker != slot || m.PickedAt >= 0 || tick - enteredPick < 144) return default;
                int index = 0;
                for (int i = 0; i < m.OptionCount; i++)
                    if (PickOption.AugmentOf(m.GetOption(i)) == card) index = i;
                return new InputFrame(0, 0, MatchFlow.OptionButton(index));
            }
            enteredPick = -1;
            if (m.Phase == MatchPhase.MatchEnd) return Podium(w);
            if (m.Phase != MatchPhase.Fighting) return default;
            if (opening)
            {
                if (landed < 0 && s.Fighter0.Grounded && s.Fighter1.Grounded) landed = tick;
                if (landed < 0 || tick - landed < hold)
                    return new InputFrame(0, 0, InputButtons.None, AimDirections.Encode(slot == 0 ? 0 : 32));
                opening = false;
            }
            return fight.Poll(tick);
        }

        InputFrame Podium(SimWorld w)
        {
            int elapsed = w.State.Match.PhaseTick - w.FreeSpaceUnlockTick;
            if (elapsed < 10 + slot*8) return default;
            var arena = w.Arena;
            var me = w.State.GetFighter(slot);
            ref var props = ref w.State.Props;
            for (int i = 0; i < Math.Min(arena.DynamicPropCount, props.Count); i++)
            {
                ref readonly var def = ref arena.GetProp(arena.DynamicProp(i));
                if (def.ScoreSlot != slot+1 || def.ScoreDigit != (slot == 0 ? w.State.Match.SetScore0 : w.State.Match.SetScore1)
                    || props.IsDestroyed(i)) continue;
                var p = PropState.At(props,i).Position - me.Position;
                int stride = Math.Abs(p.X) > .55f ? Math.Sign(p.X) : 0;
                int cycle = (elapsed-slot*8) % 76;
                var buttons = cycle < 23 ? InputButtons.Charge : InputButtons.None;
                if (me.Grounded && p.Y > 1.1f && cycle == 0) buttons |= InputButtons.Jump;
                return new InputFrame(stride,0,buttons,AimInput.Quantize(new Vector2(p.X,p.Y)));
            }
            return fight.Poll(w.State.Tick);
        }

        static string Pair(int tick, InputFrame a, InputFrame b) => string.Join(",",tick,tick+1,
            a.MoveX,a.MoveY,(int)a.Buttons,a.Aim,b.MoveX,b.MoveY,(int)b.Buttons,b.Aim);

        static int ActiveDigit(SimWorld w, int slot)
        {
            int score=slot==0?w.State.Match.SetScore0:w.State.Match.SetScore1;
            for(int i=0;i<w.Arena.DynamicPropCount;i++)
            {
                ref readonly var def=ref w.Arena.GetProp(w.Arena.DynamicProp(i));
                if(def.ScoreSlot==slot+1 && def.ScoreDigit==score) return i;
            }
            throw new InvalidOperationException("No active numeral on the podium");
        }

        static InputFrame TryDigit(SimWorld w,int slot,int digit,int now,int hold,int jump,int second)
        {
            int age=now-slot*5;
            if(age<0) return default;
            int cycle=age%107;
            var p=PropState.At(w.State.Props,digit).Position-w.State.GetFighter(slot).Position;
            int stride=Math.Abs(p.X)>.50f?Math.Sign(p.X):0;
            int chargeStart=jump<0?0:jump;
            var buttons=(cycle>=chargeStart && cycle<chargeStart+hold)?InputButtons.Charge:InputButtons.None;
            int firstJump=jump<0?hold+jump:0;
            if(cycle==firstJump || (second>0 && cycle==firstJump+second)) buttons|=InputButtons.Jump;
            return new InputFrame(stride,0,buttons,AimInput.Quantize(new Vector2(p.X,p.Y)));
        }

        // First replay the actual match through its unlock. Every candidate below steps a separate
        // world through unmodified player inputs. Only the selected input tape is used for filming.
        public static void Rehearse(MatchRunner runner,ArenaDef[] arenas,int frames,string directory)
        {
            var w=runner.World;
            var prefix=new List<string>{"frame,tick,p1x,p1y,p1buttons,p1aim,p2x,p2y,p2buttons,p2aim"};
            while(w.State.Tick<frames && !(w.InResultsSpace && w.State.Match.PhaseTick>=w.FreeSpaceUnlockTick))
            {
                int t=w.State.Tick;
                var a=runner.Player1Input.Poll(t); var b=runner.Player2Input.Poll(t);
                prefix.Add(Pair(t,a,b)); w.Step(a,b);
            }
            if(!w.InResultsSpace) throw new InvalidOperationException("Replay never reached the podium");
            var snapshot=w.State;
            int d0=ActiveDigit(w,0), d1=ActiveDigit(w,1);
            float best=float.NegativeInfinity;
            List<string> selected=null;
            using(var log=new StreamWriter(Path.Combine(directory,"rehearsal.csv")))
            {
                log.WriteLine("hold,jump,airJump,firstContact,score");
                foreach(int hold in new[]{17,30,49,59})
                foreach(int jump in new[]{-18,-9,1,8,14,20})
                foreach(int second in new[]{0,10,17})
                {
                    var test=new SimWorld(w.Config,arenas,snapshot);
                    var tape=new List<string>();
                    int contact=999, strikes=0;
                    float travel=0;
                    for(int t=snapshot.Tick;t<frames;t++)
                    {
                        int age=t-snapshot.Tick;
                        var a=TryDigit(test,0,d0,age,hold,jump,second);
                        var b=TryDigit(test,1,d1,age,hold,jump,second);
                        tape.Add(Pair(t,a,b)); test.Step(a,b);
                        for(int i=0;i<test.Events.Count;i++)
                        {
                            var kind=test.Events[i].Type;
                            if(kind==SimEventType.PropStrike || kind==SimEventType.JointBreak ||
                               kind==SimEventType.ConnectorBreak || kind==SimEventType.BoxHit)
                            { contact=Math.Min(age,contact); strikes++; }
                        }
                        if(contact<999 && age<=190)
                        {
                            var delta=PropState.At(test.State.Props,d0).Position-PropState.At(snapshot.Props,d0).Position;
                            var delta1=PropState.At(test.State.Props,d1).Position-PropState.At(snapshot.Props,d1).Position;
                            travel=Math.Max(travel,Mathf.Sqrt(delta.LengthSquared)+Mathf.Sqrt(delta1.LengthSquared));
                        }
                    }
                    float score=travel*2+Math.Min(strikes,10)*.3f-contact*.035f;
                    log.WriteLine(string.Join(",",hold,jump,second,contact,score.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    if(score>best){best=score;selected=tape;}
                }
            }
            prefix.AddRange(selected);
            File.WriteAllLines(Path.Combine(directory,"directed.csv"),prefix);
        }
    }
}
