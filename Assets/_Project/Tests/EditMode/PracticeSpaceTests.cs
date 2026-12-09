using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 연습 자유 공간(2026-11-30 연습 모드 개편, MatchPhase.Practice)과 연습 체크리스트 집계.
    /// 경기 맵에서 바로 움직이고, KO는 그 선수만 다시 떨어지며 점수·단계가 바뀌지 않고, P1 혼자 준비하면 같은 맵으로 새 경기를 시작한다.
    /// 체크리스트는 보고 있는 페이지의 내 성공만 센다.
    /// </summary>
    public class PracticeSpaceTests
    {
        const string ResultsMapPath = "Assets/_Project/Data/Maps/Results/Results_Stage.asset";
        static ArenaDef MatchArena => ArenaFiles.LoadByName(MatchRunner.BrawlArenaName);
        static ArenaDef ResultsArena => AssetDatabase.LoadAssetAtPath<MapDefinition>(ResultsMapPath).ToArena();

        /// <summary>Main과 같은 리워크 조작(좌클릭 잡기, 우클릭 박치기 단계)과 결과 공간 설정.</summary>
        static SimConfig Config()
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true);
            var original = new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
            return CardCollectionRules.Apply(original, resultsSpace: true);
        }

        static SimWorld World(SimConfig config, uint seed = 7u)
        {
            var arenas = new[] { MatchArena, ResultsArena };
            return new SimWorld(config, arenas, SimState.CreateMatch(config, arenas, seed, MatchPhase.Practice));
        }

        static InputFrame Ready => new InputFrame(0, 0, SimWorld.ReadyButton);

        static void Settle(SimWorld w, int ticks = 30)
        {
            for (int i = 0; i < ticks; i++) w.Step(default, default);
        }

        [Test]
        public void StartsOnMatchArena_AndMovesWithoutCountdown()
        {
            var w = World(Config());
            Assert.IsTrue(w.InPractice);
            Assert.IsFalse(w.InFreeSpace, "결과 공간·로비 화면 경로와 따로 다룬다");
            Assert.AreSame(w.GetArena(0), w.Arena, "경기 맵에서 연습한다");
            Settle(w);
            float x = w.State.Fighter0.Position.X;
            for (int i = 0; i < 20; i++) w.Step(new InputFrame(1, 0, InputButtons.None), default);
            Assert.Greater(w.State.Fighter0.Position.X, x + .5f, "카운트다운 없이 바로 움직인다");
            Assert.AreEqual(MatchPhase.Practice, w.State.Match.Phase);
        }

        [Test]
        public void Knockout_RespawnsOnlyThatFighter_WithoutScoreOrPhaseChange()
        {
            var config = Config();
            var w = World(config);
            Settle(w);
            var p1Before = w.State.Fighter0.Position;
            w.State.Fighter1.Health = 0;
            w.Step(default, default);
            Assert.AreEqual(ActionState.KO, w.State.Fighter1.Action);
            Assert.AreEqual(MatchPhase.Practice, w.State.Match.Phase, "KO해도 연습 단계 그대로");
            for (int i = 0; i < config.Match.ResultsRespawnTicks + 180; i++) w.Step(default, default);
            Assert.AreNotEqual(ActionState.KO, w.State.Fighter1.Action, "잠시 뒤 다시 떨어진다");
            Assert.IsFalse(w.State.Fighter1.Arriving, "착지까지 끝남");
            Assert.AreEqual(config.Combat.MaxHealth, w.State.Fighter1.Health);
            Assert.AreEqual(0, w.State.Match.Score0 + w.State.Match.Score1 + w.State.Match.SetScore0 + w.State.Match.SetScore1, "점수 없음");
            Assert.AreEqual(p1Before.X, w.State.Fighter0.Position.X, 1e-4f, "쓰러지지 않은 선수는 제자리");
            Assert.AreEqual(MatchPhase.Practice, w.State.Match.Phase);
        }

        [Test]
        public void OnlyP1ReadyStartsDuel_OnTheSameArena()
        {
            var w = World(Config());
            Settle(w);
            var arena = w.Arena;
            for (int i = 0; i < 10; i++) w.Step(default, Ready);
            Assert.AreEqual(MatchPhase.Practice, w.State.Match.Phase, "연습 상대(P2)의 준비는 보지 않는다");
            w.Step(Ready, default);
            Assert.AreEqual(MatchPhase.Countdown, w.State.Match.Phase, "P1 혼자 준비하면 새 경기");
            Assert.AreEqual(1, w.State.Match.Round);
            Assert.AreSame(arena, w.Arena, "같은 맵으로 대결");
        }

        [Test]
        public void SameInputs_SameChecksum()
        {
            uint Run()
            {
                var w = World(Config(), 11u);
                for (int t = 0; t < 240; t++)
                    w.Step(new InputFrame(t % 90 < 45 ? 1 : -1, 0, t % 30 == 0 ? InputButtons.Jump : InputButtons.None), new InputFrame(0, 0, t % 50 == 0 ? InputButtons.Jump : InputButtons.None));
                return w.ComputeChecksum();
            }
            Assert.AreEqual(Run(), Run());
        }

        [Test]
        public void Checklist_CountsOnlyMyJump_OnTheShownPage()
        {
            var w = World(Config());
            var list = new PracticeChecklist();
            Settle(w);
            void Step(InputFrame p1, InputFrame p2) { w.Step(p1, p2); list.Observe(w, p1); }
            for (int i = 0; i < 20; i++) Step(default, new InputFrame(0, 0, i < 4 ? InputButtons.Jump : InputButtons.None));
            Assert.AreEqual(0, list.Count(PracticeChecklist.BasicsPage, PracticeChecklist.Jump), "상대의 점프는 세지 않는다");
            list.Flip(1);
            for (int i = 0; i < 40; i++) Step(new InputFrame(0, 0, i < 4 ? InputButtons.Jump : InputButtons.None), default);
            Assert.AreEqual(0, list.Count(PracticeChecklist.BasicsPage, PracticeChecklist.Jump), "보지 않는 페이지는 진행하지 않는다");
            list.Flip(-1);
            for (int i = 0; i < 40; i++) Step(new InputFrame(0, 0, i < 4 ? InputButtons.Jump : InputButtons.None), default);
            Assert.AreEqual(1, list.Count(PracticeChecklist.BasicsPage, PracticeChecklist.Jump), "내 점프");
            Assert.IsTrue(list.IsDone(PracticeChecklist.BasicsPage, PracticeChecklist.Jump));
        }

        [Test]
        public void Checklist_Walk_NeedsHalfSecondOnGround()
        {
            var w = World(Config());
            var list = new PracticeChecklist();
            Settle(w);
            var right = new InputFrame(1, 0, InputButtons.None);
            for (int i = 0; i < 10; i++) { w.Step(right, default); list.Observe(w, right); }
            for (int i = 0; i < 5; i++) { w.Step(default, default); list.Observe(w, default); }
            Assert.AreEqual(0, list.Count(PracticeChecklist.BasicsPage, PracticeChecklist.Move), "잠깐 걸은 것은 세지 않는다");
            for (int i = 0; i < PracticeChecklist.WalkTicks + 10; i++) { w.Step(right, default); list.Observe(w, right); }
            Assert.AreEqual(1, list.Count(PracticeChecklist.BasicsPage, PracticeChecklist.Move));
        }

        [Test]
        public void Checklist_LungeStages_QuickAndStrong()
        {
            var config = Config();
            var w = World(config);
            var list = new PracticeChecklist();
            list.ShowPage(PracticeChecklist.LungePage);
            Settle(w);
            void Lunge(int holdTicks)
            {
                var hold = new InputFrame(0, 0, InputButtons.Charge);
                for (int i = 0; i < holdTicks; i++) { w.Step(hold, default); list.Observe(w, hold); }
                for (int i = 0; i < 90; i++) { w.Step(default, default); list.Observe(w, default); }
            }
            Lunge(config.Combat.Grip.Stage1Ticks + 4);
            Assert.AreEqual(1, list.Count(PracticeChecklist.LungePage, PracticeChecklist.QuickLunge), "1단은 빠른 박치기");
            Assert.AreEqual(0, list.Count(PracticeChecklist.LungePage, PracticeChecklist.StrongLunge));
            Lunge(config.Combat.Grip.Stage3Ticks + 4);
            Assert.AreEqual(1, list.Count(PracticeChecklist.LungePage, PracticeChecklist.StrongLunge), "3단은 강한 박치기");
            Lunge(4);
            Assert.AreEqual(1, list.Count(PracticeChecklist.LungePage, PracticeChecklist.QuickLunge), "1단 전에 떼면 취소라 세지 않는다");
        }

        [Test]
        public void Checklist_CountdownDoesNotCount_AndNextUnfinishedSkipsDonePages()
        {
            var w = World(Config());
            var list = new PracticeChecklist();
            Settle(w);
            w.Step(Ready, default);
            Assert.AreEqual(MatchPhase.Countdown, w.State.Match.Phase);
            for (int i = 0; i < 6; i++) { var jump = new InputFrame(0, 0, InputButtons.Jump); w.Step(jump, default); list.Observe(w, jump); }
            Assert.AreEqual(0, list.Count(PracticeChecklist.BasicsPage, PracticeChecklist.Jump), "카운트다운은 세지 않는다");
            Assert.AreEqual(1, list.NextUnfinished(0));
            Assert.AreEqual(0, list.NextUnfinished(PracticeChecklist.Pages.Length - 1));
            Assert.IsFalse(list.AllDone);
        }

        /// <summary>5쪽 "봇과 대결"(2026-12-09 QA 반영): B·R은 화면 쪽이 Mark로 센다. 다른 과제처럼 펼친 페이지만 센다.</summary>
        [Test]
        public void Checklist_BotPage_MarkedByPracticeSession_OnlyOnShownPage()
        {
            var list = new PracticeChecklist();
            Assert.AreEqual("봇과 대결", PracticeChecklist.Pages[PracticeChecklist.BotPage].Title);
            int progressed = 0;
            list.Progressed += (page, task, done) => progressed++;
            list.Mark(PracticeChecklist.BotPage, PracticeChecklist.BotToggle);
            Assert.AreEqual(0, list.Count(PracticeChecklist.BotPage, PracticeChecklist.BotToggle), "보지 않는 페이지는 세지 않는다");
            list.ShowPage(PracticeChecklist.BotPage);
            list.Mark(PracticeChecklist.BotPage, PracticeChecklist.BotToggle);
            list.Mark(PracticeChecklist.BotPage, PracticeChecklist.BotDuel);
            Assert.IsTrue(list.PageDone(PracticeChecklist.BotPage));
            Assert.AreEqual(2, progressed);
            Assert.IsFalse(list.AllDone, "다른 쪽이 남아 있으면 튜토리얼 완료가 아니다");
            Assert.AreEqual(0, list.NextUnfinished(PracticeChecklist.BotPage));
        }
    }
}
