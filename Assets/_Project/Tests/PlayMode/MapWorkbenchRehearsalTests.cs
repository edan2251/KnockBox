#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Game.Online;
using Knockbox.Game.UI;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Knockbox.Tests.PlayMode
{
    public partial class MapWorkbenchPlayTests
    {
        [UnityTest]
        public IEnumerator QuickStage_ShowsSelectedMap_AcceptsP1Input_ReturnsToEdit(
            [Values(MapUsage.Lobby, MapUsage.Reward, MapUsage.Results)] MapUsage usage)
        {
            yield return OpenTestWorkbench();
            string source = usage == MapUsage.Lobby ? "Lobby/Lobby_Stage" : usage == MapUsage.Reward
                ? "CardPick/CardPick_Stage" : "Results/Results_Stage";
            var template = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/" + source + ".asset");
            Assert.IsNotNull(template, source);
            var map = UnityEngine.Object.Instantiate(template);
            string title = "Workbench" + usage + Guid.NewGuid().ToString("N").Substring(0, 8);
            map.MakeEditableCopy(title, title);
            testMapPath = "Assets/_Project/" + title + ".asset";
            AssetDatabase.CreateAsset(map, testMapPath);
            Call(session, "ResetHistory", false);
            Assert.IsTrue((bool)Call(session, "Load", map));
            if (usage == MapUsage.Results)
            {
                Assert.IsTrue((bool)Call(session, "SetResultsTiming", 52, 106, 111, 22, 147, 204));
                Assert.IsTrue((bool)Call(session, "Save"));
            }
            var selected = usage == MapUsage.Reward ? authoring.rewardStand : authoring.spawn0;
            Call(session, "Select", selected);
            startedTrial = true;
            Call(workbench, "StartTrial");
            yield return WaitFor(() => !Field<bool>(workbench, "changing"), usage + " 빠른 시험 준비");
            Assert.IsTrue(Field<bool>(workbench, "inTrial"), Field<string>(workbench, "error"));
            var main = SceneManager.GetActiveScene();
            Assert.AreEqual(MainPath, main.path);
            var runner = main.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MatchRunner>()).Single();
            var presenter = runner.GetComponent<MatchPresenter>();
            var frontend = runner.GetComponent<FrontendController>().View;
            Assert.AreEqual(usage, runner.PreviewUsage);
            Assert.IsFalse(runner.IsAuthoringRehearsal || runner.GetComponent<OnlineMatch>().Active);
            Assert.AreEqual(map.MatchName, presenter.BuiltArena.Name, "Main에 연결된 원본 대신 선택한 사본이 보이는지 확인");
            var expectedScreen = usage == MapUsage.Lobby ? FrontendScreen.Lobby
                : usage == MapUsage.Reward ? FrontendScreen.Hidden : FrontendScreen.Podium;
            Assert.AreEqual(expectedScreen, frontend.Screen);
            Assert.IsFalse(frontend.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Main_and_lobby/Menu")).gameObject.activeInHierarchy);

            var previousKeyboard = Keyboard.current;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                keyboard.MakeCurrent();
                if (usage == MapUsage.Reward)
                {
                    var stage = presenter.CardPickStage;
                    Assert.AreEqual(MatchPhase.SetPick, runner.World.State.Match.Phase);
                    Assert.AreSame(stage.Arena, presenter.BuiltArena);
                    Assert.AreNotEqual(map.MatchName, runner.World.Arena.Name, "경기 판정은 원래 경기장에 유지됩니다.");
                    yield return AdvanceTrial(runner, () => stage.EntranceSettled);
                    var stele = stage.Monolith(Enumerable.Range(0, stage.MonolithCount).Single(i => stage.OptionOf(i) == 1));
                    Assert.IsTrue(stele.Hit.isActiveAndEnabled && stele.Hit.interactable);
                    // 후보 순서는 선수별 뽑기로 섞인다(2026-12-05). 고른 후보의 카드를 상태에서 읽는다.
                    int chosen = PickOption.AugmentOf(runner.World.State.Match.GetOption(1));
                    stele.Hit.onClick.Invoke();
                    yield return AdvanceTrial(runner, () => runner.World.State.Fighter0.Augments.Count == 1);
                    Assert.AreEqual(chosen, runner.World.State.Fighter0.Augments.Get(0));
                }
                else
                {
                    Assert.AreSame(runner.World.Arena, presenter.BuiltArena);
                    Assert.IsTrue(usage == MapUsage.Lobby ? runner.InSoloLobby : runner.World.InResultsSpace);
                    if (usage == MapUsage.Results)
                    {
                        Assert.AreEqual(204,runner.World.Config.Match.ResultsCeremonyTicks);
                        Assert.AreEqual(147,runner.World.Config.Match.ResultsPropReleaseTick);
                    }
                    yield return AdvanceTrial(runner, () => !runner.World.State.Fighter0.Arriving
                        && runner.World.State.Match.PhaseTick >= runner.World.FreeSpaceUnlockTick);
                    float x = runner.World.State.Fighter0.Position.X;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
                    yield return WaitFor(() => runner.World.State.Fighter0.Position.X > x + .1f, usage + "에서 P1 이동");
                }
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                yield return WaitFor(() => !Field<bool>(workbench, "inTrial"), usage + " 작업실 복귀");
                Assert.AreEqual(authoringScene, SceneManager.GetActiveScene());
                Assert.AreSame(selected, session.GetType().GetProperty("Selected").GetValue(session));
                Assert.AreSame(map, authoring.definition);
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            }
        }

        [UnityTest]
        public IEnumerator Rehearsal_ReadyAndMoveInLobby_PlayChosenArena_PickReward_ReachPodium_ExitToEdit()
        {
            yield return OpenTestWorkbench();
            var lobbyMap = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/Lobby/Lobby_Stage.asset");
            var arena = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/BrawlTrial.asset");
            var reward = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/CardPick/CardPick_Stage.asset");
            Call(session, "ResetHistory", false);
            Assert.IsTrue((bool)Call(session, "Load", reward));
            var selected = authoring.rewardStand;
            Call(session, "Select", selected);
            startedTrial = true;
            AttachGuiDriver();
            yield return ClickControl("리허설");
            yield return ClickControl(lobbyMap.DisplayName);
            yield return ClickControl(arena.DisplayName);
            yield return ClickControl("리허설 시작");
            Assert.IsTrue(Field<bool>(workbench, "inTrial"), Field<string>(workbench, "error") + " / " + string.Join(" / ", clicks));
            yield return WaitFor(() => Field<bool>(workbench, "inTrial") && !Field<bool>(workbench, "changing"), "리허설 로비 준비");
            Assert.IsTrue(Field<bool>(workbench, "inTrial"), Field<string>(workbench, "error"));
            var main = SceneManager.GetSceneByPath(MainPath);
            var runner = main.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MatchRunner>()).Single();
            var control = runner.GetComponent<FrontendController>();
            var presenter = runner.GetComponent<MatchPresenter>();
            Assert.IsTrue(runner.IsAuthoringRehearsal && runner.World.InLobby);
            Assert.IsFalse(runner.GetComponent<OnlineMatch>().Active);
            Assert.AreEqual(-1, runner.AbsentSlot);
            Assert.AreEqual(lobbyMap.MatchName, runner.World.Arena.Name);
            Assert.AreEqual(FrontendScreen.Lobby, control.View.Screen);
            yield return WaitFor(() => runner.IsReadyToggled(1) && !runner.World.State.Fighter0.Arriving, "로컬 상대 준비·P1 착지");
            yield return FocusGameInput();
            var previousKeyboard = Keyboard.current;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                keyboard.MakeCurrent();
                float x = runner.World.State.Fighter0.Position.X;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
                yield return WaitFor(() => runner.World.State.Fighter0.Position.X > x + .1f, "실제 P1 키 입력으로 이동");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
                yield return WaitFor(() => runner.World.InLobbyExit || !runner.World.InLobby, "R 준비로 로비 퇴장");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return AdvanceTrial(runner, () => runner.World.State.Match.Phase == MatchPhase.Fighting);
                Assert.AreEqual(arena.MatchName, runner.World.Arena.Name);
                Assert.AreEqual(FrontendScreen.Hidden, control.View.Screen);
                Assert.IsFalse(control.View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Main_and_lobby/Menu")).gameObject.activeInHierarchy);
                // Use the existing local KO input to shorten each fight; score, choice and next-round logic run normally.
                for (int round = 0; round < runner.World.Config.Match.RoundsToWinSet; round++)
                {
                    Assert.IsTrue(runner.TryDebugKnockout(0));
                    bool last = round + 1 == runner.World.Config.Match.RoundsToWinSet;
                    yield return AdvanceTrial(runner, () => runner.World.State.Match.Phase == (last ? MatchPhase.SetPick : MatchPhase.Fighting));
                }
                yield return AdvanceTrial(runner, () => presenter.CardPickStage.EntranceSettled);
                Assert.AreEqual(reward.MatchName, presenter.CardPickStage.Arena.Name);
                Assert.AreEqual(0, presenter.CardPickStage.Picker);
                control.ChooseCard(0);
                yield return AdvanceTrial(runner, () => runner.World.State.Match.Phase == MatchPhase.Fighting);
                Assert.AreEqual(2, runner.World.State.Fighter0.Augments.Count, "경기 시작 선택 1장 + 세트 패배 보상 1장");
                Assert.IsTrue(runner.TryDebugMatchWin(0));
                yield return AdvanceTrial(runner, () => runner.World.InResultsSpace);
                Assert.AreEqual(FrontendScreen.Podium, control.View.Screen);
                Assert.AreEqual(runner.ResultsMap.MatchName, presenter.BuiltArena.Name);
                Assert.IsFalse(runner.GetComponent<OnlineMatch>().Active);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                yield return WaitFor(() => !Field<bool>(workbench, "inTrial"), "Esc로 작업실 복귀");
                Assert.AreEqual(authoringScene, SceneManager.GetActiveScene());
                Assert.AreSame(selected, session.GetType().GetProperty("Selected").GetValue(session));
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            }
        }

        [UnityTest]
        public IEnumerator PillarShadow_ActualMainKeepsTheWholeFaceClearAndBothExteriorShadowsVisible()
        {
            yield return OpenTestWorkbench();
            var map = AssetDatabase.LoadAssetAtPath<MapDefinition>(FixtureMap);
            Call(session, "ResetHistory", false);
            Assert.IsTrue((bool)Call(session, "Load", map));
            startedTrial = true;
            Call(workbench, "StartTrial");
            yield return WaitFor(() => !Field<bool>(workbench, "changing"), "CP5 경기장 준비");
            Assert.IsTrue(Field<bool>(workbench, "inTrial"), Field<string>(workbench, "error"));
            var runner = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MatchRunner>()).Single();
            var presenter = runner.GetComponent<MatchPresenter>();
            yield return AdvanceTrial(runner, () => runner.World.State.Match.Phase == MatchPhase.Fighting);
            Assert.AreEqual(map.MatchName, presenter.BuiltArena.Name);
            presenter.RenderFrame();
            var rig = presenter.CameraRig;
            var camera = rig.GetComponent<Camera>();
            var propShadows = presenter.GetComponentInChildren<PropShadowView>().GetComponent<MeshRenderer>();
            Assert.IsTrue(propShadows.enabled);
            Assert.AreEqual(0f, rig.CloseWeight, "경기 기본 구도에서 촬영합니다.");
            var originalPosition = camera.transform.position;
            float originalSize = camera.orthographicSize;
            float shadowVisibility = presenter.Background.ShadowVisibility;
            Texture2D frame = null, withoutProps = null, withoutShadows = null;
            try
            {
                // Match the crop in the report. The retained 4 x 4 terrain rectangle spans 163 pixels.
                rig.SetCloseFraming(new Vector2(2.66f, -2.97f), 3.35f, 1f);
                const int w = 460, h = 273;
                frame = VisualDirectionTests.RenderCamera(camera, w, h);
                string path = UnityEditor.SessionState.GetString("Knockbox.Tests.PillarCapturePath",
                    Environment.GetEnvironmentVariable("KNOCKBOX_TEST_PILLAR_CAPTURE") ?? "");
                if (!string.IsNullOrEmpty(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                    File.WriteAllBytes(path, frame.EncodeToPNG());
                }

                // Render the same instant with only the prop projections off. Subtracting the pair
                // isolates shadows from the palette's gradient, the transparent fill and post-processing.
                propShadows.enabled = false;
                withoutProps = VisualDirectionTests.RenderCamera(camera, w, h);
                presenter.Background.SetShadowVisibility(0);
                withoutShadows = VisualDirectionTests.RenderCamera(camera, w, h);
                float ShadowAt(Texture2D reference, int x, int topY)
                {
                    int y = h - 1 - topY;
                    var lit = reference.GetPixel(x, y);
                    var shaded = frame.GetPixel(x, y);
                    return (lit.r - shaded.r) + (lit.g - shaded.g) + (lit.b - shaded.b);
                }
                float neighborOutside = ShadowAt(withoutProps, 325, 202);
                float pillarOutside = ShadowAt(withoutProps, 407, 199);
                float terrainOutside = ShadowAt(withoutShadows, 217, 202) - ShadowAt(withoutProps, 217, 202);
                float maxInside = 0;
                for (int x = 338; x <= 392; x += 2)
                    for (int y = 183; y <= 251; y += 2)
                        maxInside = Mathf.Max(maxInside, Mathf.Abs(ShadowAt(withoutShadows, x, y)));
                TestContext.WriteLine($"RGB drop: pillar interior max {maxInside:F4}, outside stack {neighborOutside:F4}, outside pillar {pillarOutside:F4}, outside terrain {terrainOutside:F4}.");
                Assert.Greater(terrainOutside, .035f, "큰 고정 지형 오른쪽에는 지형 그림자가 보입니다.");
                Assert.Greater(neighborOutside, .035f, "상자와 기둥 사이에는 왼쪽 상자의 그림자가 보입니다.");
                Assert.Greater(pillarOutside, .035f, "기둥 오른쪽 바깥에는 기둥의 그림자가 보입니다.");
                Assert.That(maxInside, Is.LessThan(.015f), "이웃 상자에서 드리운 그림자도 기둥 면을 가로지르지 않습니다.");
            }
            finally
            {
                propShadows.enabled = true;
                presenter.Background.SetShadowVisibility(shadowVisibility);
                rig.SetCloseFraming(Vector2.zero, 1, 0);
                camera.transform.position = originalPosition;
                camera.orthographicSize = originalSize;
                if (frame != null) UnityEngine.Object.Destroy(frame);
                if (withoutProps != null) UnityEngine.Object.Destroy(withoutProps);
                if (withoutShadows != null) UnityEngine.Object.Destroy(withoutShadows);
            }
            Call(workbench, "EndTrial");
            yield return WaitFor(() => !Field<bool>(workbench, "inTrial"), "촬영 후 편집 복귀");
        }

        static IEnumerator AdvanceTrial(MatchRunner runner, Func<bool> reached)
        {
            for (int frame = 0; frame < 240 && !reached(); frame++)
            {
                for (int tick = 0; tick < 12 && !reached(); tick++) runner.StepOnce();
                yield return null;
            }
            Assert.IsTrue(reached(), "리허설이 다음 단계에 도달하지 않았습니다. 현재 단계 " + runner.World.State.Match.Phase);
            yield return null;
        }
    }
}
#endif
