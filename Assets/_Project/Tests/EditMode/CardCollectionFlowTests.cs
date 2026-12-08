using System.Collections.Generic;
using Knockbox.Game;
using Knockbox.Game.Online;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using SessionState = Knockbox.Game.Online.SessionState;

namespace Knockbox.Tests.EditMode
{
    public class CardCollectionFlowTests
    {
        static ArenaDef Arena => ArenaFiles.LoadByName(MatchRunner.BrawlArenaName);
        static SimConfig Config(bool fast = false, bool online = false)
        {
            var combat = BrawlParams.Combat(CombatParams.Default,
                combinedAttackInput:true, revisedBalance:true);
            var original = new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
            var config = CardCollectionRules.Apply(original);
            var match = config.Match;
            match.RematchBothHold=online;
            if(fast) { match.IntroCountdownTicks=6;match.CountdownTicks=6;match.KoTicks=6;match.PickHoldTicks=4;match.MatchEndMinTicks=60;combat.MaxHealth=1; }
            return new SimConfig(config.Movement,match,combat,config.Rules,config.Augments);
        }

        static SimWorld World(SimConfig config=null)
        {
            config ??= Config();var arena=Arena;
            return new SimWorld(config,arena,SimState.CreateRound(config,arena,7u,MatchPhase.Countdown));
        }
        static InputFrame Press(InputButtons b) => new InputFrame(0,0,b);
        static void Fighting(SimWorld w)
        {
            for(int i=0;i<500 && w.State.Match.Phase!=MatchPhase.Fighting;i++)w.Step(default,default);
            Assert.AreEqual(MatchPhase.Fighting,w.State.Match.Phase);
        }
        static void LoseRound(SimWorld w,int loser)
        {
            Fighting(w);
            if(loser!=1)w.State.Fighter0.Health=0;
            if(loser!=0)w.State.Fighter1.Health=0;
            for(int i=0;i<200;i++)
            {
                w.Step(default,default);
                var phase=w.State.Match.Phase;
                if(phase==MatchPhase.RoundTransition||phase==MatchPhase.SetPick||phase==MatchPhase.MatchEnd)return;
            }
            Assert.Fail("KO 후 진행 실패");
        }
        static void LoseSet(SimWorld w,int loser) {LoseRound(w,loser);LoseRound(w,loser);}
        static void Pick(SimWorld w,int index)
        {
            int slot=w.State.Match.Picker;w.Step(default,default);
            var input=Press(MatchFlow.OptionButton(index));
            w.Step(slot==0?input:default,slot==1?input:default);
        }

        [Test]
        public void ApprovedRules_TwoRoundsFiveSets_NoFormSelection()
        {
            var w=World();var c=w.Config;
            Assert.AreEqual(2,c.Match.RoundsToWinSet);Assert.AreEqual(5,c.Match.SetsToWinMatch);
            Assert.IsFalse(c.Rules.LegacyMatch);Assert.IsTrue(c.Match.CollectCardsOnly);
            Assert.AreEqual(MatchPhase.Countdown,w.State.Match.Phase);
            LoseRound(w,1);
            Assert.AreEqual(MatchPhase.RoundTransition,w.State.Match.Phase);
            Assert.AreEqual(1,w.State.Match.Score0);Assert.AreEqual(0,w.State.Match.SetScore0);
            LoseRound(w,-1);
            Assert.AreEqual(1,w.State.Match.Score0);Assert.AreEqual(0,w.State.Match.Picks0+w.State.Match.Picks1);
            LoseRound(w,1);
            Assert.AreEqual(MatchPhase.SetPick,w.State.Match.Phase);
            Assert.AreEqual(1,w.State.Match.SetScore0);Assert.AreEqual(1,w.State.Match.Picker);
            Assert.AreEqual(0,w.State.Match.Score0+w.State.Match.Score1);
            Assert.AreEqual(3,w.State.Match.OptionCount);
        }

        [TestCase(0,0)] [TestCase(0,2)] [TestCase(1,1)] [TestCase(1,2)]
        public void OnlyLoserAcquiresExactlyOne_ThenNextRoundPreservesCard(int loser,int option)
        {
            var w=World();LoseSet(w,loser);int round=w.State.Match.Round;
            var input=Press(MatchFlow.OptionButton(option));
            w.Step(loser==1?input:default,loser==0?input:default);
            Assert.Less(w.State.Match.PickedAt,0,"승자 입력은 무시");
            Pick(w,option);
            Assert.AreEqual(CardCollectionRules.FirstCardId+option,w.State.GetFighter(loser).Augments.Get(0));
            Assert.AreEqual(1,w.State.Match.GetPicks(loser));
            for(int t=0;t<10;t++)w.Step(Press(InputButtons.Jump),Press(InputButtons.Attack));
            Assert.AreEqual(1,w.State.GetFighter(loser).Augments.Count,"연타로 추가 획득 금지");
            Fighting(w);
            Assert.AreEqual(round+1,w.State.Match.Round);
            Assert.AreEqual(1,w.State.GetFighter(loser).Augments.Count);
            Assert.AreEqual(1,loser==1?w.State.Match.SetScore0:w.State.Match.SetScore1);
        }

        [Test]
        public void FiveSets_EndWithoutFifthPick_RematchClearsCollection()
        {
            var w=World(Config(true));
            for(int set=0;set<5;set++)
            {
                LoseSet(w,1);
                if(set<4){Assert.AreEqual(MatchPhase.SetPick,w.State.Match.Phase);Pick(w,0);Fighting(w);}
            }
            Assert.AreEqual(MatchPhase.MatchEnd,w.State.Match.Phase);
            Assert.AreEqual(5,w.State.Match.SetScore0);
            Assert.AreEqual(4,w.State.Fighter1.Augments.Count,"동일 카드도 네 번까지 보유");
            for(int i=0;i<150&&w.State.Match.Phase==MatchPhase.MatchEnd;i++)w.Step(i%2==0?Press(InputButtons.Attack):default,default);
            Assert.AreEqual(MatchPhase.Countdown,w.State.Match.Phase);
            Assert.AreEqual(0,w.State.Fighter0.Augments.Count+w.State.Fighter1.Augments.Count);
            Assert.AreEqual(0,w.State.Match.SetScore0+w.State.Match.SetScore1);
        }

        [Test]
        public void CardsHaveNoEffects_AndSnapshotRestoresSelectionAndRng()
        {
            var w=World();LoseSet(w,0);var before=w.State;uint sum=w.ComputeChecksum();
            Pick(w,2);uint picked=w.ComputeChecksum();var selected=w.State;
            Assert.AreEqual(Augments.Compute(default,w.Config),Augments.Compute(w.State.Fighter0.Augments,w.Config));
            Assert.AreNotEqual(sum,picked,"획득 목록은 체크섬에 포함");
            w.State=before;Pick(w,2);Assert.AreEqual(picked,w.ComputeChecksum());
            Assert.AreEqual(selected.Fighter0.Augments,w.State.Fighter0.Augments);
            foreach(var def in w.Config.Augments)
            {
                Assert.AreEqual(AugmentStat.None,def.AddStat);Assert.AreEqual(AugmentStat.None,def.MulStat);
                Assert.AreEqual(AugmentFlag.None,def.Flag);Assert.AreEqual(AugmentSlot.None,def.Slot);
                Assert.AreEqual(AugmentTrigger.None,def.Trigger);
            }
        }

        [Test]
        public void OnlineRematch_RequiresBothHolds_ThenClearsCards()
        {
            var w=World(Config(true,true));
            for(int set=0;set<5;set++) {LoseSet(w,1);if(set<4){Pick(w,1);Fighting(w);}}
            for(int i=0;i<150;i++)w.Step(Press(InputButtons.Attack),default);
            Assert.AreEqual(MatchPhase.MatchEnd,w.State.Match.Phase,"한 쪽만 눌러서는 재시작하지 않음");
            w.Step(Press(InputButtons.Attack),Press(InputButtons.Attack));
            Assert.AreEqual(MatchPhase.Countdown,w.State.Match.Phase);
            Assert.AreEqual(0,w.State.Fighter0.Augments.Count+w.State.Fighter1.Augments.Count);
        }

        [Test]
        public void PickTimeout_SameSeedSameChoice_Continues()
        {
            var a=World();LoseSet(a,0);var b=World();b.State=a.State;
            for(int i=0;i<=a.Config.Match.PickTimeoutTicks+1;i++){a.Step(default,default);b.Step(default,default);}
            Assert.AreEqual(1,a.State.Fighter0.Augments.Count);Assert.AreEqual(a.ComputeChecksum(),b.ComputeChecksum());
            Fighting(a);Assert.AreEqual(1,a.State.Fighter0.Augments.Count);
        }

        sealed class HeldInput : IInputSource
        {
            public InputButtons Buttons=InputButtons.Attack;
            public InputFrame Poll(int tick)=>new InputFrame(1,0,Buttons,AimDirections.Encode(12));
        }

        [TestCase(0)] [TestCase(1)]
        public void InputRouting_ClickOnlyCorrectSlot_RejectsDuplicateAndStaleClick(int slot)
        {
            var w=World();LoseSet(w,slot);var held=new HeldInput();bool blocked=false;
            var local=new FrontendInputSource(()=>w,()=>blocked,held,slot);
            var other=new FrontendInputSource(()=>w,()=>false,held,1-slot);
            Assert.IsFalse(other.Choose(1));Assert.IsFalse(local.Choose(3));
            Assert.IsTrue(local.Choose(2));Assert.IsFalse(local.Choose(1));
            Assert.AreEqual(default(InputFrame),local.Poll(0),"단계 진입은 중립 입력");
            Assert.AreEqual(InputButtons.Dash,local.Poll(1).Buttons);
            Assert.AreEqual(InputButtons.None,local.Poll(2).Buttons,"홀드한 공격은 카드 선택으로 쓰지 않음");
            Assert.IsTrue(local.Choose(0));blocked=true;Assert.AreEqual(default(InputFrame),local.Poll(3));
            blocked=false;local.Poll(4);Assert.AreEqual(default(InputFrame),local.Poll(5),"메뉴 이전 예약 선택 폐기");
            w.State.Match.SetPhase(MatchPhase.Fighting);
            Assert.AreEqual(default(InputFrame),local.Poll(6));
            Assert.AreEqual(InputButtons.None,local.Poll(7).Buttons,"계속 누른 클릭은 차징으로 이어지지 않음");
            held.Buttons=0;local.Poll(8);held.Buttons=InputButtons.Attack;
            Assert.AreEqual(InputButtons.Attack,local.Poll(9).Buttons);
            Assert.AreEqual(AimDirections.Encode(12),local.Poll(10).Aim);
        }

        [TestCase(true)] [TestCase(false)]
        public void CollectedCards_ReplayAndRollbackSevenFrames_ExactChecksum(bool fast)
        {
            var config=Config(fast);
            if(!fast){var combat=config.Combat;combat.MaxHealth=1;config=new SimConfig(config.Movement,config.Match,combat,config.Rules,config.Augments);}
            var w=World(config);var arena=Arena;
            var rec=InputRecording.Begin(config,arena,7u,w.State.Fighter0.Position,w.State.Fighter1.Position,MatchPhase.Countdown,config.Rules.Format());
            w.State=rec.BuildState(config,new[]{arena});
            var sync=new SyncTest<SimWorld>(w,7);
            var p1=new FrontendInputSource(()=>w,()=>false,new BrawlChaserBot(()=>w,0,10),0,true);
            var p2=new FrontendInputSource(()=>w,()=>false,new BrawlBot(()=>w,1,0xB22u),1,true);
            bool picked=false;
            for(int t=0;t<30000 && w.State.Match.Phase!=MatchPhase.MatchEnd;t++)
            {
                var a=p1.Poll(t);var b=p2.Poll(t);rec.Append(a,b);sync.Advance(a,b);
                picked|=w.State.Fighter0.Augments.Count+w.State.Fighter1.Augments.Count>0;
            }
            Assert.IsTrue(picked);Assert.AreEqual(MatchPhase.MatchEnd,w.State.Match.Phase);
            Assert.AreEqual(0,sync.MismatchCount,sync.FirstMismatch?.ToString());
            rec.Finish(w.ComputeChecksum());var restored=InputRecording.FromBytes(rec.ToBytes());
            Assert.AreEqual(rec.FinalChecksum,restored.Replay(config,arena));
            TestContext.WriteLine($"{rec.Count} ticks, collected {w.State.Fighter0.Augments.Count}/{w.State.Fighter1.Augments.Count}, checksum {rec.FinalChecksum:X8}, SyncTest(7)=0");
        }

        [TestCase(false,0)] [TestCase(true,0)] [TestCase(false,1)] [TestCase(true,1)] [TestCase(false,2)] [TestCase(true,2)]
        [TestCase(false,3)] [TestCase(true,3)] [TestCase(false,4)] [TestCase(true,4)]
        public void RecordingConfigLookup_FindsCardFlowAndKeepsV8Format(bool online,int previousPresentation)
        {
            var root=new GameObject("Card lookup");root.SetActive(false);
            try
            {
                var r=root.AddComponent<MatchRunner>();r.BrawlExperiment=true;r.Rules=RuleSet.Brawl;
                r.Tuning=AssetDatabase.LoadAssetAtPath<MovementTuning>("Assets/_Project/Data/Tuning/MovementTuning.asset");
                r.CombatTuning=AssetDatabase.LoadAssetAtPath<CombatTuning>("Assets/_Project/Data/Tuning/CombatTuning.asset");
                r.OnlineRematch=online;r.FrontendEnabled=true;
                var c=r.CreateConfig();
                if(previousPresentation > 0)
                {
                    r.FrontendEnabled=false;
                    // 4: 2026-11-14 확정 대기 연장 전의 현재 설정(84틱). 1~3은 그보다 앞선 설정이다.
                    c=previousPresentation==4?CardCollectionRules.Apply(r.CreateConfig(),longPickHold:false)
                        :CardCollectionRules.Apply(r.CreateConfig(),motion:previousPresentation>=2,
                        cinematic:previousPresentation==3,extendedIntro:false,longPickHold:false);
                    if(previousPresentation==4)Assert.AreEqual(84,c.Match.PickHoldTicks,"연장 전 기록의 확정 대기 보존");
                    r.FrontendEnabled=true;
                    if(previousPresentation==3)
                        Assert.AreEqual(348,c.Match.CountdownForRound(1),"90틱 VS를 쓰던 v8 설정 보존");
                }
                var w=World(c);
                var recording=InputRecording.Begin(c,Arena,7u,w.State.Fighter0.Position,w.State.Fighter1.Position,MatchPhase.Countdown,c.Rules.Format());
                var found=r.FindRecordedConfig(recording);Assert.IsNotNull(found);
                Assert.IsTrue(found.Match.CollectCardsOnly);Assert.AreEqual(c.ComputeChecksum(),found.ComputeChecksum());
                var replayWorld=new SimWorld(c,Arena,recording.BuildState(c,new[]{Arena}));
                for(int tick=0;tick<c.Match.CountdownForRound(1)+90;tick++){recording.Append(default,default);replayWorld.Step(default,default);}
                recording.Finish(replayWorld.ComputeChecksum());
                Assert.AreEqual(recording.FinalChecksum,InputRecording.FromBytes(recording.ToBytes()).Replay(found,Arena));
                Assert.AreEqual(8,InputRecording.FormatVersion);
            }
            finally{Object.DestroyImmediate(root);}
        }

        [TestCase(true)] [TestCase(false)]
        public void OnlinePairedSessions_CollectCardsAndFinish_WithLossAndDelay(bool fast)
        {
            var config=Config(fast,true);
            if(!fast){var combat=config.Combat;combat.MaxHealth=1;config=new SimConfig(config.Movement,config.Match,combat,config.Rules,config.Augments);}
            var worlds=new[]{World(config),World(config)};
            MemoryTransport.Pair(out var ma,out var mb);double now=0;
            var a=new SimulatedLink(ma,()=>now,.035,.01,.08,.04,11);
            var b=new SimulatedLink(mb,()=>now,.035,.01,.08,.04,12);
            var sessions=new[]{new LockstepSession(a,true,config.ComputeChecksum(),Arena.ComputeChecksum(),7u,4),
                new LockstepSession(b,false,config.ComputeChecksum(),Arena.ComputeChecksum(),0u,0)};
            try
            {
                for(int i=0;i<120;i++){now+=1d/60;sessions[0].Poll(now);sessions[1].Poll(now);}
                for(int i=0;i<2;i++)Assert.AreEqual(SessionState.Running,sessions[i].State);
                sessions[0].Begin(0,new FrontendInputSource(()=>worlds[0],()=>false,new BrawlChaserBot(()=>worlds[0],0,10),0,true));
                sessions[1].Begin(0,new FrontendInputSource(()=>worlds[1],()=>false,new BrawlBot(()=>worlds[1],1,0xB22u),1,true));
                var sums=new[]{new List<uint>(),new List<uint>()};bool[] finished={false,false};bool picked=false;
                for(int frame=0;frame<35000 && !(finished[0]&&finished[1]);frame++)
                {
                    now+=1d/60;
                    for(int side=0;side<2;side++)
                    {
                        var s=sessions[side];var w=worlds[side];s.Poll(now);
                        for(int step=0;step<2&&s.TryGetInputs(w.State.Tick,out var p1,out var p2);step++)
                        {
                            w.Step(p1,p2);uint sum=w.ComputeChecksum();sums[side].Add(sum);s.ReportChecksum(w.State.Tick,sum);
                            picked|=w.State.Fighter0.Augments.Count+w.State.Fighter1.Augments.Count>0;
                            finished[side]|=w.State.Match.Phase==MatchPhase.MatchEnd;
                        }
                    }
                }
                Assert.IsTrue(picked);Assert.IsTrue(finished[0]&&finished[1],"5세트 승리까지 진행");
                for(int i=0;i<2;i++)Assert.AreEqual(SessionState.Running,sessions[i].State,sessions[i].EndDetail);
                int n=System.Math.Min(sums[0].Count,sums[1].Count);
                for(int tick=0;tick<n;tick++)Assert.AreEqual(sums[0][tick],sums[1][tick],$"tick {tick}");
                TestContext.WriteLine($"paired {n} ticks, lost {a.Dropped}/{b.Dropped}, checksums {sessions[0].ChecksumsCompared}/{sessions[1].ChecksumsCompared}");
            }
            finally{sessions[0].Dispose();sessions[1].Dispose();}
        }

        // ── 2026-12-05 모놀리스 개편: 경기 시작 선택, 선수별 카드 뽑기(등급 가중치·중복 속성), 보유 5장 ──

        static SimConfig DraftConfig(bool fast = false, AugmentDef[] cards = null)
        {
            var combat = BrawlParams.Combat(CombatParams.Default, combinedAttackInput:true, revisedBalance:true);
            var original = new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
            var config = CardCollectionRules.Apply(original, cardDraft:true);
            var match = config.Match;
            if(fast) { match.IntroCountdownTicks=6;match.CountdownTicks=6;match.KoTicks=6;match.PickHoldTicks=4;match.MatchEndMinTicks=60;combat.MaxHealth=1; }
            return new SimConfig(config.Movement,match,combat,config.Rules,cards ?? config.Augments);
        }

        /// <summary>실제 경기 시작(로비 퇴장·연습 대결·재대결)과 같은 SimState.StartNewMatch로 새 경기를 연다.</summary>
        static SimWorld DraftWorld(SimConfig config, uint seed = 7u)
        {
            var arena=Arena;
            var state=SimState.CreateMatch(config,new[]{arena},seed,MatchPhase.Countdown);
            SimState.StartNewMatch(ref state,config,arena);
            return new SimWorld(config,arena,state);
        }

        /// <summary>지금 차례의 선택을 마치고(고른 뒤 확정 대기까지) 다음 단계로 넘어간 틱까지 진행한다.</summary>
        static void FinishPick(SimWorld w,int index)
        {
            int picker=w.State.Match.Picker;int left=w.State.Match.OpeningLeft;
            Pick(w,index);
            for(int i=0;i<400 && w.State.Match.Phase==MatchPhase.SetPick && w.State.Match.Picker==picker && w.State.Match.OpeningLeft==left;i++)w.Step(default,default);
        }

        static AugmentDef DraftCard(int index,AugmentRarity rarity,bool unique) => new AugmentDef
        {
            Id=CardCollectionRules.FirstCardId+index,Name="C"+index,Target=AugmentTarget.Common,MaxStacks=4,Rarity=rarity,Unique=unique,
        };

        [Test]
        public void Draft_RulesAreOptIn_AndOldConfigKeepsChecksumFields()
        {
            var old=Config();var draft=DraftConfig();
            Assert.IsFalse(old.Match.DrawCards);Assert.IsFalse(old.Match.OpeningPick);Assert.AreEqual(4,old.Match.MaxPicks);
            Assert.IsTrue(draft.Match.DrawCards);Assert.IsTrue(draft.Match.OpeningPick);Assert.AreEqual(5,draft.Match.MaxPicks);
            Assert.AreEqual(5,AugmentState.Capacity);
            Assert.AreEqual(CardCollectionRules.Cards.Length,draft.Augments.Length);
            Assert.AreNotEqual(old.ComputeChecksum(),draft.ComputeChecksum());
            // 중복 불가는 켤 때만 체크섬에 들어간다(기본값인 중복 가능 카드의 설정 해시는 그 전 기록과 같다).
            var plain=new AugmentDef{Id=1000,Target=AugmentTarget.Common,MaxStacks=4};
            var cfgA=new SimConfig(old.Movement,old.Match,old.Combat,old.Rules,new[]{plain});
            plain.Unique=true;var cfgB=new SimConfig(old.Movement,old.Match,old.Combat,old.Rules,new[]{plain});
            Assert.AreNotEqual(cfgA.ComputeChecksum(),cfgB.ComputeChecksum());
            // 빈 다섯째 칸·경기 시작 선택 없음(0)은 상태 체크섬에 들어가지 않는다.
            var w=World();uint before=w.ComputeChecksum();
            w.State.Match.OpeningLeft=0;w.State.Match.OpeningNext=0;w.State.Fighter0.Augments.Slot4=0;
            Assert.AreEqual(before,w.ComputeChecksum());
            w.State.Fighter0.Augments.Slot4=1001;Assert.AreNotEqual(before,w.ComputeChecksum(),"쓰인 다섯째 칸은 체크섬에 포함");
        }

        [Test]
        public void Draft_CountdownCreatedState_HasNoOpeningPick()
        {
            // 메뉴 뒤 정지 배경·맵 제작기 시험·기록 재생의 시작 상태는 1라운드 그대로(경기 시작 선택은 StartNewMatch에서만).
            var config=DraftConfig(true);var arena=Arena;
            var w=new SimWorld(config,arena,SimState.CreateMatch(config,new[]{arena},7u,MatchPhase.Countdown));
            Assert.AreEqual(MatchPhase.Countdown,w.State.Match.Phase);Assert.AreEqual(0,w.State.Match.OpeningLeft);Assert.AreEqual(-1,w.State.Match.Picker);
        }

        [Test]
        public void Draft_OpeningPick_P1ThenP2_ThenRoundOneCountdown()
        {
            var w=DraftWorld(DraftConfig(true));
            var m=w.State.Match;
            Assert.AreEqual(MatchPhase.SetPick,m.Phase);Assert.AreEqual(0,m.Picker);Assert.AreEqual(2,m.OpeningLeft);Assert.IsTrue(m.InOpening);
            Assert.AreEqual(1,m.Round);Assert.AreEqual(3,m.OptionCount);
            FinishPick(w,1);
            m=w.State.Match;
            Assert.AreEqual(MatchPhase.SetPick,m.Phase,"P1이 고른 뒤 P2 차례");Assert.AreEqual(1,m.Picker);Assert.AreEqual(1,m.OpeningLeft);
            Assert.AreEqual(1,m.Round,"라운드 번호는 그대로");Assert.AreEqual(3,m.OptionCount);
            Assert.AreEqual(1,w.State.Fighter0.Augments.Count);Assert.AreEqual(0,w.State.Fighter1.Augments.Count);
            FinishPick(w,0);
            m=w.State.Match;
            Assert.AreEqual(MatchPhase.Countdown,m.Phase);Assert.AreEqual(0,m.PhaseTick);Assert.AreEqual(1,m.Round);
            Assert.AreEqual(-1,m.Picker);Assert.AreEqual(0,m.OpeningLeft);
            Assert.AreEqual(1,w.State.Fighter1.Augments.Count);Assert.AreEqual(1,m.Picks0);Assert.AreEqual(1,m.Picks1);
            Fighting(w);
        }

        [Test]
        public void Draft_FullMatch_HoldsFiveCards_LoserOnlyPicks_RematchAlternatesFirstPicker()
        {
            var w=DraftWorld(DraftConfig(true));
            Assert.AreEqual(0,w.State.Match.Picker,"첫 경기는 P1부터");
            FinishPick(w,0);FinishPick(w,0);
            for(int set=0;set<5;set++)
            {
                LoseSet(w,1);
                if(set<4){Assert.AreEqual(MatchPhase.SetPick,w.State.Match.Phase);Assert.AreEqual(1,w.State.Match.Picker);Assert.AreEqual(0,w.State.Match.OpeningLeft);FinishPick(w,0);Fighting(w);}
            }
            Assert.AreEqual(MatchPhase.MatchEnd,w.State.Match.Phase);
            Assert.AreEqual(5,w.State.Fighter1.Augments.Count,"경기 시작 1장 + 세트 패배 4장");
            Assert.AreEqual(1,w.State.Fighter0.Augments.Count,"세트를 지지 않은 선수는 시작 카드만");
            Assert.AreEqual(5,w.State.Match.Picks1);
            for(int i=0;i<150&&w.State.Match.Phase==MatchPhase.MatchEnd;i++)w.Step(i%2==0?Press(InputButtons.Attack):default,default);
            var m=w.State.Match;
            Assert.AreEqual(MatchPhase.SetPick,m.Phase,"재대결도 경기 시작 선택부터");Assert.AreEqual(1,m.Picker,"재대결은 선공 교대");
            Assert.AreEqual(0,w.State.Fighter0.Augments.Count+w.State.Fighter1.Augments.Count);
            FinishPick(w,2);Assert.AreEqual(0,w.State.Match.Picker);FinishPick(w,2);
            Assert.AreEqual(MatchPhase.Countdown,w.State.Match.Phase);
        }

        [Test]
        public void Draft_CandidatesAreDistinct_WeightedByRarity_AndSkipOwnedUniqueCards()
        {
            var cards=new[]
            {
                DraftCard(0,AugmentRarity.Common,false),DraftCard(1,AugmentRarity.Common,true),DraftCard(2,AugmentRarity.Rare,false),
                DraftCard(3,AugmentRarity.Rare,true),DraftCard(4,AugmentRarity.Legendary,false),DraftCard(5,AugmentRarity.Legendary,true),
            };
            var config=DraftConfig(false,cards);
            var rng=new SimRng(12345u);var counts=new int[cards.Length];int trials=20000;
            AugmentState held=default;held.Add(cards[1].Id);held.Add(cards[2].Id);
            var fighter=default(FighterState);fighter.Augments=held;
            for(int t=0;t<trials;t++)
            {
                MatchState m=default;
                Assert.AreEqual(3,MatchFlow.BuildOptions(ref m,ref rng,fighter,config));
                var seen=new HashSet<int>();
                for(int i=0;i<3;i++)
                {
                    int id=PickOption.AugmentOf(m.GetOption(i));
                    Assert.IsTrue(seen.Add(id),"한 선수의 후보 3장은 서로 다름");
                    Assert.AreNotEqual(cards[1].Id,id,"가진 중복 불가 카드는 나오지 않음");
                    if(i==0)counts[id-CardCollectionRules.FirstCardId]++;
                }
            }
            Assert.Greater(counts[2],0,"가진 중복 가능 카드는 다시 나옴");
            // 첫 장의 확률 = 등급 가중치 / 남은 후보 가중치 합(일반 70, 희귀 25×2, 전설 5×2 → 130).
            float total=CardCollectionRules.CommonWeight+CardCollectionRules.RareWeight*2+CardCollectionRules.LegendaryWeight*2;
            Assert.AreEqual(CardCollectionRules.CommonWeight/total,counts[0]/(float)trials,.015f);
            Assert.AreEqual(CardCollectionRules.RareWeight/total,counts[3]/(float)trials,.015f);
            Assert.AreEqual(CardCollectionRules.LegendaryWeight/total,counts[4]/(float)trials,.01f);
        }

        [Test]
        public void Draft_ZeroWeightRarityNeverOffered_AndShortPoolOffersWhatIsLeft()
        {
            var cards=new[]{DraftCard(0,AugmentRarity.Common,true),DraftCard(1,AugmentRarity.Legendary,false),DraftCard(2,AugmentRarity.Rare,true)};
            var source=DraftConfig(false,cards);var match=source.Match;match.LegendaryWeight=0;
            var config=new SimConfig(source.Movement,match,source.Combat,source.Rules,cards);
            var rng=new SimRng(9u);var fighter=default(FighterState);
            MatchState m=default;
            Assert.AreEqual(2,MatchFlow.BuildOptions(ref m,ref rng,fighter,config),"가중치 0 등급은 빼고 남은 만큼만");
            fighter.Augments.Add(cards[0].Id);fighter.Augments.Add(cards[2].Id);
            Assert.AreEqual(0,MatchFlow.BuildOptions(ref m,ref rng,fighter,config),"후보가 없으면 0장");
        }

        [Test]
        public void Draft_ThreeCardPool_OrderIsShuffledPerPlayer_AndSameSeedSameOptions()
        {
            var orders=new HashSet<string>();
            for(uint seed=1;seed<=40;seed++)
            {
                var a=DraftWorld(DraftConfig(true),seed);var b=DraftWorld(DraftConfig(true),seed);
                Assert.AreEqual(a.ComputeChecksum(),b.ComputeChecksum());
                var m=a.State.Match;orders.Add(m.Option0+","+m.Option1+","+m.Option2);
            }
            Assert.Greater(orders.Count,3,"세 장뿐이어도 비석 순서가 섞인다");
        }

        [Test]
        public void PracticeCheatNextCard_CyclesListOrder_SkipsHeldAndOtherSlots_HonorsRarity()
        {
            // 2026-12-08: 1·2·3은 무작위 다시 뽑기 대신 카드 목록의 다음 카드(Shift는 이전 카드)로 바꾼다.
            var cards=new[]
            {
                DraftCard(0,AugmentRarity.Common,false),DraftCard(1,AugmentRarity.Common,true),DraftCard(2,AugmentRarity.Rare,false),
                DraftCard(3,AugmentRarity.Rare,false),DraftCard(4,AugmentRarity.Common,false),DraftCard(5,AugmentRarity.Common,false),
            };
            var config=DraftConfig(false,cards);
            MatchState m=default;
            m.SetOption(0,PickOption.AugmentBase+cards[0].Id);m.SetOption(1,PickOption.AugmentBase+cards[2].Id);m.SetOption(2,PickOption.AugmentBase+cards[4].Id);
            AugmentState held=default;held.Add(cards[1].Id);
            Assert.AreEqual(cards[3].Id,DebugHotkeys.PracticeCheatNextCard(config,m,held,0,null),"가진 중복 불가 카드(1)와 다른 비석의 카드(2)를 건너뛴다");
            Assert.AreEqual(cards[5].Id,DebugHotkeys.PracticeCheatNextCard(config,m,held,0,null,-1),"이전 카드는 목록 끝에서 돌아온다");
            Assert.AreEqual(cards[3].Id,DebugHotkeys.PracticeCheatNextCard(config,m,held,2,AugmentRarity.Rare),"희귀를 정하면 다른 비석에 없는 희귀 카드");
            Assert.AreEqual(cards[5].Id,DebugHotkeys.PracticeCheatNextCard(config,m,held,2,AugmentRarity.Legendary),"전설 카드가 없으면 아무 등급의 다음 카드");
            // 같은 키를 계속 누르면 고를 수 있는 카드를 목록 순서대로 돌아 원래 카드로 돌아온다.
            var seen=new System.Collections.Generic.List<int>();
            for(int t=0;t<4;t++)
            {
                int next=DebugHotkeys.PracticeCheatNextCard(config,m,held,0,null);
                seen.Add(next);m.SetOption(0,PickOption.AugmentBase+next);
            }
            CollectionAssert.AreEqual(new[]{cards[3].Id,cards[5].Id,cards[0].Id,cards[3].Id},seen);
            // 카드 3장·비석 3개(시험 카드 설정): 다른 비석과 겹치지 않는 다른 카드가 없으면 지금 카드 그대로(표시만 다시).
            var main=DraftConfig(true);
            var w=DraftWorld(main);var opening=w.State.Match;
            for(int i=0;i<3;i++)
                Assert.AreEqual(PickOption.AugmentOf(opening.GetOption(i)),DebugHotkeys.PracticeCheatNextCard(main,opening,default,i,AugmentRarity.Legendary));
            // 파워업 카드 8종: 최대 장수까지 가진 카드는 건너뛴다.
            var combat=BrawlParams.Combat(CombatParams.Default,combinedAttackInput:true,revisedBalance:true);
            var power=CardCollectionRules.Apply(new SimConfig(BrawlParams.Movement(MovementParams.Default),BrawlParams.Match(MatchParams.Default),combat,RuleSet.Brawl),cardDraft:true,powerCards:true);
            MatchState pm=default;
            pm.SetOption(0,PickOption.AugmentBase+CardCollectionRules.ShardMining);pm.SetOption(1,PickOption.AugmentBase+CardCollectionRules.Meteor);pm.SetOption(2,PickOption.AugmentBase+CardCollectionRules.Giant);
            AugmentState two=default;two.Add(CardCollectionRules.SwellingShard);two.Add(CardCollectionRules.SwellingShard);
            Assert.AreEqual(CardCollectionRules.SweepGrab,DebugHotkeys.PracticeCheatNextCard(power,pm,two,0,null),"팽창 파편 2/2장이면 건너뛴다");
            Assert.AreEqual(CardCollectionRules.LungeGrab,DebugHotkeys.PracticeCheatNextCard(power,pm,two,0,null,-1));
        }

        [TestCase(true)] [TestCase(false)]
        public void Draft_ReplayAndRollbackSevenFrames_ExactChecksum(bool fast)
        {
            var config=DraftConfig(fast);
            if(!fast){var combat=config.Combat;combat.MaxHealth=1;config=new SimConfig(config.Movement,config.Match,combat,config.Rules,config.Augments);}
            var arena=Arena;var w=DraftWorld(config);
            var rec=InputRecording.Begin(config,arena,7u,SimState.SpawnCenter(config,arena,0),SimState.SpawnCenter(config,arena,1),MatchPhase.Countdown,config.Rules.Format());
            w.State=rec.BuildState(config,new[]{arena});
            Assert.AreEqual(MatchPhase.Countdown,w.State.Match.Phase,"처음부터 1라운드로 만든 기록은 경기 시작 선택 없이");
            var sync=new SyncTest<SimWorld>(w,7);
            var p1=new FrontendInputSource(()=>w,()=>false,new BrawlChaserBot(()=>w,0,10),0,true);
            var p2=new FrontendInputSource(()=>w,()=>false,new BrawlBot(()=>w,1,0xB22u),1,true);
            int t=0;
            for(;t<40000 && w.State.Match.Phase!=MatchPhase.MatchEnd;t++)
            {
                var a=p1.Poll(t);var b=p2.Poll(t);rec.Append(a,b);sync.Advance(a,b);
            }
            Assert.AreEqual(MatchPhase.MatchEnd,w.State.Match.Phase);
            Assert.GreaterOrEqual(w.State.Fighter0.Augments.Count+w.State.Fighter1.Augments.Count,1);
            // 재대결(StartNewMatch)의 경기 시작 선택 두 번과 1라운드 진입까지 같은 기록·되감기로 확인한다.
            for(int i=0;i<400 && w.State.Match.Phase==MatchPhase.MatchEnd;i++,t++)
            {
                var a=i%2==0?Press(InputButtons.Attack):default;rec.Append(a,default);sync.Advance(a,default);
            }
            Assert.IsTrue(w.State.Match.InOpening,"재대결은 경기 시작 선택부터");
            for(int i=0;i<4000 && w.State.Match.Phase!=MatchPhase.Fighting;i++,t++)
            {
                var a=p1.Poll(t);var b=p2.Poll(t);rec.Append(a,b);sync.Advance(a,b);
            }
            Assert.AreEqual(MatchPhase.Fighting,w.State.Match.Phase);
            Assert.AreEqual(1,w.State.Fighter0.Augments.Count);Assert.AreEqual(1,w.State.Fighter1.Augments.Count);
            Assert.AreEqual(0,sync.MismatchCount,sync.FirstMismatch?.ToString());
            rec.Finish(w.ComputeChecksum());
            Assert.AreEqual(rec.FinalChecksum,InputRecording.FromBytes(rec.ToBytes()).Replay(config,arena));
            TestContext.WriteLine($"{rec.Count} ticks, collected {w.State.Fighter0.Augments.Count}/{w.State.Fighter1.Augments.Count}, checksum {rec.FinalChecksum:X8}");
        }

        // 파워업 카드 8종(2026-12-08 카드 개발 1단계) -------------------------------------------------------------

        static SimConfig PowerConfig(bool fast = false, AugmentDef[] cards = null)
        {
            var combat = BrawlParams.Combat(CombatParams.Default, combinedAttackInput:true, revisedBalance:true);
            var original = new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
            var config = CardCollectionRules.Apply(original, cardDraft:true, powerCards:true);
            var match = config.Match; combat = config.Combat;
            if(fast) { match.IntroCountdownTicks=6;match.CountdownTicks=6;match.KoTicks=6;match.PickHoldTicks=4;match.MatchEndMinTicks=60;combat.MaxHealth=1; }
            return new SimConfig(config.Movement,match,combat,config.Rules,cards ?? config.Augments);
        }

        static AugmentState Held(params int[] ids)
        {
            var held=new AugmentState();
            foreach(int id in ids)held.Add(id);
            return held;
        }

        static AugmentDef Def(SimConfig config,int id)
        {
            Assert.IsTrue(Augments.TryGet(config,id,out var def),"카드 "+id);
            return def;
        }

        [Test]
        public void PowerCards_OptIn_EightCardsFrom1003_OldDraftConfigUnchanged()
        {
            var draft=DraftConfig();var power=PowerConfig();
            Assert.IsFalse(draft.Match.PowerCards);Assert.IsTrue(power.Match.PowerCards);
            Assert.AreEqual(CardCollectionRules.Cards.Length,draft.Augments.Length,"카드 뽑기만 켠 그 전 설정은 시험 카드 3장 그대로");
            Assert.AreEqual(0,draft.Combat.PowerCards.GiantMaxHealth1,"그 전 설정은 카드 수치가 비어 있다");
            Assert.AreNotEqual(draft.ComputeChecksum(),power.ComputeChecksum());
            // 카드 수치는 파워업 카드 설정에서만 체크섬에 들어간다.
            var combat=draft.Combat;combat.PowerCards=PowerCardParams.Default;
            Assert.AreEqual(draft.ComputeChecksum(),new SimConfig(draft.Movement,draft.Match,combat,draft.Rules,draft.Augments).ComputeChecksum());
            combat=power.Combat;combat.PowerCards.GiantMaxHealth1++;
            Assert.AreNotEqual(power.ComputeChecksum(),new SimConfig(power.Movement,power.Match,combat,power.Rules,power.Augments).ComputeChecksum());
            // powerCards는 카드 뽑기와 함께만 켜진다.
            var plain=CardCollectionRules.Apply(new SimConfig(draft.Movement,BrawlParams.Match(MatchParams.Default),draft.Combat,RuleSet.Brawl),powerCards:true);
            Assert.IsFalse(plain.Match.PowerCards);
            int[] ids={1003,1004,1005,1006,1007,1008,1009,1010};
            Assert.AreEqual(ids.Length,power.Augments.Length);
            for(int i=0;i<ids.Length;i++)
            {
                var def=power.Augments[i];
                Assert.AreEqual(ids[i],def.Id);Assert.AreEqual(CardCollectionRules.PowerCards[i].Name,def.Name);
                bool blink=def.Id==CardCollectionRules.ThrowBlink;
                Assert.AreEqual(blink?1:2,def.MaxStacks,def.Name);Assert.AreEqual(blink,def.Unique,def.Name);
            }
            for(int id=1000;id<1003;id++)Assert.IsFalse(Augments.TryGet(power,id,out _),"시험 카드는 파워업 카드 설정에 없다");
        }

        [Test]
        public void PowerCards_RarityFollowsNotion_GiantIsCommon_DrawWeightsAreEqual()
        {
            // 2026-12-09: 등급은 Notion 카드 목록 기준(거대화 일반). 뽑기는 등급 가중치를 쓰지 않아 세 등급이 같은 가중치다.
            var power=PowerConfig();
            var expected=new Dictionary<int,AugmentRarity>
            {
                {CardCollectionRules.ShardMining,AugmentRarity.Rare},{CardCollectionRules.SwellingShard,AugmentRarity.Rare},
                {CardCollectionRules.SweepGrab,AugmentRarity.Legendary},{CardCollectionRules.Meteor,AugmentRarity.Legendary},
                {CardCollectionRules.PierceThrow,AugmentRarity.Legendary},{CardCollectionRules.Giant,AugmentRarity.Common},
                {CardCollectionRules.ThrowBlink,AugmentRarity.Legendary},{CardCollectionRules.LungeGrab,AugmentRarity.Rare},
            };
            foreach(var pair in expected)Assert.AreEqual(pair.Value,Def(power,pair.Key).Rarity,Def(power,pair.Key).Name);
            Assert.IsFalse(CardCollectionRules.PowerRarityOdds,"지금은 등급 가중치를 쓰지 않는다");
            var m=power.Match;
            Assert.AreEqual(CardCollectionRules.EqualOddsWeight,m.CommonWeight);
            Assert.AreEqual(CardCollectionRules.EqualOddsWeight,m.RareWeight);
            Assert.AreEqual(CardCollectionRules.EqualOddsWeight,m.LegendaryWeight);
            // 시험 카드 뽑기 설정(2026-12-05 기록)은 등급 가중치 70/25/5 그대로.
            var draft=DraftConfig().Match;
            Assert.AreEqual(CardCollectionRules.CommonWeight,draft.CommonWeight);Assert.AreEqual(CardCollectionRules.RareWeight,draft.RareWeight);
            Assert.AreEqual(CardCollectionRules.LegendaryWeight,draft.LegendaryWeight);
        }

        [Test]
        public void PowerCards_Draw_EveryHoldableCardEquallyLikely_NoDuplicateInOneOffer()
        {
            var power=PowerConfig();int n=power.Augments.Length;
            var first=new Dictionary<int,int>();var any=new Dictionary<int,int>();
            const int trials=40000;var rng=new SimRng(12345u);
            for(int t=0;t<trials;t++)
            {
                var m=new MatchState();
                int count=MatchFlow.BuildOptions(ref m,ref rng,new FighterState(),power);
                Assert.AreEqual(CardCollectionRules.OfferCount,count);
                var seen=new HashSet<int>();
                for(int i=0;i<count;i++)
                {
                    int id=PickOption.AugmentOf(m.GetOption(i));
                    Assert.IsTrue(seen.Add(id),"한 번 뽑을 때 같은 카드는 한 번");
                    any[id]=any.TryGetValue(id,out int a)?a+1:1;
                    if(i==0)first[id]=first.TryGetValue(id,out int f)?f+1:1;
                }
            }
            // 등급과 무관하게 모든 카드가 같은 확률: 첫 비석 1/8, 후보에 오를 확률 3/8.
            foreach(var def in power.Augments)
            {
                Assert.AreEqual(1f/n,first[def.Id]/(float)trials,.01f,def.Name+" 첫 비석");
                Assert.AreEqual(3f/n,any[def.Id]/(float)trials,.015f,def.Name+" 후보");
            }
        }

        [Test]
        public void PowerCards_EqualOddsDraw_SameCardsAndRngAsAllCommonDraw()
        {
            // 난수 사용 순서 확인: 등급을 Notion 값으로 바꾸고 같은 확률로 뽑아도, 모두 일반이던 1~5단계 뽑기(70/25/5)와
            // 같은 난수 상태에서 같은 카드가 같은 순서로 나오고 난수도 같은 만큼 쓴다.
            var power=PowerConfig();
            var common=new AugmentDef[power.Augments.Length];
            for(int i=0;i<common.Length;i++){common[i]=power.Augments[i];common[i].Rarity=AugmentRarity.Common;}
            var oldMatch=power.Match;
            oldMatch.CommonWeight=CardCollectionRules.CommonWeight;oldMatch.RareWeight=CardCollectionRules.RareWeight;oldMatch.LegendaryWeight=CardCollectionRules.LegendaryWeight;
            var allCommon=new SimConfig(power.Movement,oldMatch,power.Combat,power.Rules,common);
            var holds=new[]{Held(),Held(CardCollectionRules.ThrowBlink),Held(CardCollectionRules.Meteor,CardCollectionRules.Meteor,CardCollectionRules.Giant)};
            for(uint seed=1;seed<=500;seed++)
            foreach(var held in holds)
            {
                var a=new MatchState();var ra=new SimRng(seed);var b=new MatchState();var rb=new SimRng(seed);
                var f=new FighterState{Augments=held};
                Assert.AreEqual(MatchFlow.BuildOptions(ref b,ref rb,f,allCommon),MatchFlow.BuildOptions(ref a,ref ra,f,power));
                for(int i=0;i<MatchState.MaxOptions;i++)Assert.AreEqual(b.GetOption(i),a.GetOption(i));
                Assert.AreEqual(rb.State,ra.State,"난수를 같은 만큼 쓴다");
            }
        }

        [Test]
        public void PowerCards_CapAndUnique_CheckedOnOfferAndGrant_OldDraftHasNoCap()
        {
            var power=PowerConfig();var m=power.Match;
            var meteor=Def(power,CardCollectionRules.Meteor);var blink=Def(power,CardCollectionRules.ThrowBlink);
            Assert.IsTrue(MatchFlow.CanOffer(meteor,Held(CardCollectionRules.Meteor),m),"1장이면 2장째 후보");
            Assert.IsFalse(MatchFlow.CanOffer(meteor,Held(CardCollectionRules.Meteor,CardCollectionRules.Meteor),m),"상한 2장");
            Assert.IsTrue(MatchFlow.CanOffer(blink,default,m));
            Assert.IsFalse(MatchFlow.CanOffer(blink,Held(CardCollectionRules.ThrowBlink),m),"투척 점멸은 1장");
            Assert.IsTrue(MatchFlow.CanOffer(meteor,Held(CardCollectionRules.ThrowBlink,CardCollectionRules.Giant),m),"다른 카드 보유는 상관없다");
            // 지급도 같은 기준: 상한에 닿은 카드는 칸을 쓰지 않는다.
            var f=new FighterState();
            Augments.Grant(ref f,CardCollectionRules.Meteor,power);Augments.Grant(ref f,CardCollectionRules.Meteor,power);
            Augments.Grant(ref f,CardCollectionRules.Meteor,power);
            Assert.AreEqual(2,f.Augments.Count);Assert.AreEqual(2,f.Augments.Stacks(CardCollectionRules.Meteor));
            Augments.Grant(ref f,CardCollectionRules.ThrowBlink,power);Augments.Grant(ref f,CardCollectionRules.ThrowBlink,power);
            Assert.AreEqual(1,f.Augments.Stacks(CardCollectionRules.ThrowBlink));Assert.AreEqual(3,f.Augments.Count);
            Augments.Grant(ref f,999,power);Assert.AreEqual(3,f.Augments.Count,"목록에 없는 카드는 주지 않는다");
            // 그 전 설정(시험 카드)은 최대 장수를 보지 않는다(기록 재현).
            var draft=DraftConfig();var test=draft.Augments[0];
            var four=Held(test.Id,test.Id,test.Id,test.Id);
            Assert.IsTrue(MatchFlow.CanOffer(test,four,draft.Match),"시험 카드는 MaxStacks 4를 넘어도 후보");
            var g=new FighterState{Augments=four};Augments.Grant(ref g,test.Id,draft);Assert.AreEqual(5,g.Augments.Count);
            // 상대의 보유 장수는 내 후보에 영향이 없다: 후보 판정은 그 선수의 목록만 받는다.
        }

        [Test]
        public void PowerCards_Draw_NeverOffersCappedCards_AndShortPoolsOfferTwoOneZero()
        {
            var power=PowerConfig();
            var held=Held(CardCollectionRules.Meteor,CardCollectionRules.Meteor,CardCollectionRules.ThrowBlink,CardCollectionRules.Giant);
            for(uint seed=1;seed<=300;seed++)
            {
                var m=new MatchState();var rng=new SimRng(seed);
                var fighter=new FighterState{Augments=held};
                int count=MatchFlow.BuildOptions(ref m,ref rng,fighter,power);
                Assert.AreEqual(3,count);
                var seen=new HashSet<int>();
                for(int i=0;i<count;i++)
                {
                    int id=PickOption.AugmentOf(m.GetOption(i));
                    Assert.IsTrue(seen.Add(id),"한 화면에 같은 카드는 한 번");
                    Assert.AreNotEqual(CardCollectionRules.Meteor,id,"상한 도달");Assert.AreNotEqual(CardCollectionRules.ThrowBlink,id,"중복 불가");
                }
            }
            // 후보가 모자라면 남은 만큼만, 없으면 0(선택을 건너뛴다).
            var three=new[]{Def(power,CardCollectionRules.Meteor),Def(power,CardCollectionRules.Giant),Def(power,CardCollectionRules.ThrowBlink)};
            var small=PowerConfig(cards:three);
            int Offer(params int[] ids){var m=new MatchState();var rng=new SimRng(7u);return MatchFlow.BuildOptions(ref m,ref rng,new FighterState{Augments=Held(ids)},small);}
            Assert.AreEqual(3,Offer());
            Assert.AreEqual(2,Offer(CardCollectionRules.ThrowBlink));
            Assert.AreEqual(1,Offer(CardCollectionRules.ThrowBlink,CardCollectionRules.Meteor,CardCollectionRules.Meteor));
            Assert.AreEqual(0,Offer(CardCollectionRules.ThrowBlink,CardCollectionRules.Meteor,CardCollectionRules.Meteor,CardCollectionRules.Giant,CardCollectionRules.Giant));
        }

        [Test]
        public void PowerCards_GiantPickedAtOpening_RoundOneStartsWithCardMaxHealth_RematchResets()
        {
            var power=PowerConfig(true);var combat=power.Combat;combat.MaxHealth=100;
            power=new SimConfig(power.Movement,power.Match,combat,power.Rules,power.Augments);
            Assert.AreEqual(100,Augments.MaxHealth(default,power));
            Assert.AreEqual(125,Augments.MaxHealth(Held(CardCollectionRules.Giant),power));
            Assert.AreEqual(150,Augments.MaxHealth(Held(CardCollectionRules.Giant,CardCollectionRules.Giant),power));
            Assert.AreEqual(100,Augments.MaxHealth(Held(CardCollectionRules.Giant),DraftConfig()),"그 전 설정은 카드와 상관없이 기본 최대 체력");
            var w=DraftWorld(power);
            Assert.AreEqual(MatchPhase.SetPick,w.State.Match.Phase);Assert.AreEqual(0,w.State.Match.Picker);
            w.State.Match.SetOption(0,PickOption.AugmentBase+CardCollectionRules.Giant);
            FinishPick(w,0);
            Assert.AreEqual(1,w.State.Match.Picker);
            for(int i=0;i<3;i++)if(PickOption.AugmentOf(w.State.Match.GetOption(i))==CardCollectionRules.Giant)
                w.State.Match.SetOption(i,PickOption.AugmentBase+CardCollectionRules.Meteor);
            FinishPick(w,0);
            Assert.AreEqual(MatchPhase.Countdown,w.State.Match.Phase,"경기 시작 선택 뒤 바로 1라운드");
            Assert.AreEqual(125,w.State.Fighter0.Health,"첫 카드로 고른 거대화가 1라운드부터");
            Assert.AreEqual(100,w.State.Fighter1.Health);
            // 다음 라운드도 보유 카드 기준 최대 체력으로 시작한다.
            LoseRound(w,1);Fighting(w);
            Assert.AreEqual(125,w.State.Fighter0.Health);Assert.AreEqual(100,w.State.Fighter1.Health);
            // 재대결은 카드를 지우고 기본 최대 체력으로(경기 시작 선택 전).
            var state=w.State;SimState.StartNewMatch(ref state,power,Arena);
            Assert.AreEqual(0,state.Fighter0.Augments.Count);Assert.AreEqual(100,state.Fighter0.Health);Assert.AreEqual(100,state.Fighter1.Health);
        }

        [Test]
        public void RecordingConfigLookup_FindsDraftBeforeAndAfterPowerCards()
        {
            var root=new GameObject("Power card lookup");root.SetActive(false);
            try
            {
                var r=root.AddComponent<MatchRunner>();r.BrawlExperiment=true;r.Rules=RuleSet.Brawl;
                r.Tuning=AssetDatabase.LoadAssetAtPath<MovementTuning>("Assets/_Project/Data/Tuning/MovementTuning.asset");
                r.CombatTuning=AssetDatabase.LoadAssetAtPath<CombatTuning>("Assets/_Project/Data/Tuning/CombatTuning.asset");
                r.FrontendEnabled=true;
                var current=r.CreateConfig();
                Assert.IsTrue(current.Match.PowerCards,"Main 설정은 파워업 카드");
                r.FrontendEnabled=false;
                var before=CardCollectionRules.Apply(r.CreateConfig(),vsIntro:false,lobbyExit:true,cardDraft:true);
                r.FrontendEnabled=true;
                Assert.IsFalse(before.Match.PowerCards);
                foreach(var c in new[]{current,before})
                {
                    var w=World(c);
                    var recording=InputRecording.Begin(c,Arena,7u,w.State.Fighter0.Position,w.State.Fighter1.Position,MatchPhase.Countdown,c.Rules.Format());
                    var found=r.FindRecordedConfig(recording);
                    Assert.IsNotNull(found);Assert.AreEqual(c.ComputeChecksum(),found.ComputeChecksum());
                    Assert.AreEqual(c.Match.PowerCards,found.Match.PowerCards);Assert.AreEqual(c.Augments.Length,found.Augments.Length);
                }
            }
            finally{Object.DestroyImmediate(root);}
        }

        [Test]
        public void PowerCards_ReplayAndRollbackSevenFrames_ExactChecksum()
        {
            var config=PowerConfig(true);
            // 빠른 경기: 기본 최대 체력 1, 거대화는 2·3(최대 체력을 바꾸는 경로를 짧게 지난다).
            var combat=config.Combat;combat.PowerCards.GiantMaxHealth1=2;combat.PowerCards.GiantMaxHealth2=3;
            config=new SimConfig(config.Movement,config.Match,combat,config.Rules,config.Augments);
            var arena=Arena;var w=DraftWorld(config);
            var rec=InputRecording.Begin(config,arena,7u,SimState.SpawnCenter(config,arena,0),SimState.SpawnCenter(config,arena,1),MatchPhase.Countdown,config.Rules.Format());
            w.State=rec.BuildState(config,new[]{arena});
            var sync=new SyncTest<SimWorld>(w,7);
            var p1=new FrontendInputSource(()=>w,()=>false,new BrawlChaserBot(()=>w,0,10),0,true);
            var p2=new FrontendInputSource(()=>w,()=>false,new BrawlBot(()=>w,1,0xB22u),1,true);
            int t=0;
            for(;t<40000 && w.State.Match.Phase!=MatchPhase.MatchEnd;t++)
            {
                // 고르는 선수에게 거대화가 나오면 그것을 고르게 해 최대 체력 경로를 지나게 한다(입력으로만, 상태 주입 없음).
                InputFrame a=p1.Poll(t),b=p2.Poll(t);
                if(w.State.Match.Phase==MatchPhase.SetPick && w.State.Match.PickedAt<0 && w.State.Match.PhaseTick>2)
                    for(int i=0;i<w.State.Match.OptionCount;i++)
                        if(PickOption.AugmentOf(w.State.Match.GetOption(i))==CardCollectionRules.Giant && w.State.Match.PhaseTick%2==1)
                        {
                            var press=Press(MatchFlow.OptionButton(i));
                            if(w.State.Match.Picker==0)a=press;else b=press;
                        }
                rec.Append(a,b);sync.Advance(a,b);
            }
            Assert.AreEqual(MatchPhase.MatchEnd,w.State.Match.Phase);
            Assert.GreaterOrEqual(w.State.Fighter0.Augments.Count+w.State.Fighter1.Augments.Count,1);
            for(int k=0;k<2;k++)
            {
                var held=w.State.GetFighter(k).Augments;
                for(int i=0;i<held.Count;i++)Assert.LessOrEqual(held.Stacks(held.Get(i)),Def(config,held.Get(i)).MaxStacks,"상한");
            }
            Assert.AreEqual(0,sync.MismatchCount,sync.FirstMismatch?.ToString());
            rec.Finish(w.ComputeChecksum());
            Assert.AreEqual(rec.FinalChecksum,InputRecording.FromBytes(rec.ToBytes()).Replay(config,arena));
            int giants=w.State.Fighter0.Augments.Stacks(CardCollectionRules.Giant)+w.State.Fighter1.Augments.Stacks(CardCollectionRules.Giant);
            TestContext.WriteLine($"{rec.Count} ticks, cards {w.State.Fighter0.Augments.Count}/{w.State.Fighter1.Augments.Count}, giant {giants}, checksum {rec.FinalChecksum:X8}");
        }
    }
}
