#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Knockbox.Tests.PlayMode
{
    public partial class MapWorkbenchPlayTests
    {
        const string AuthoringPath = "Assets/_Project/Scenes/MapAuthoring.unity";
        const string MainPath = "Assets/_Project/Scenes/Main.unity";
        const string FixtureMap = "Assets/_Project/Data/Maps/Validation/CP5_Integrated_Trial.asset";
        const string CapturePathKey = "Knockbox.Tests.WorkbenchCapturePath";
        const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        Scene authoringScene, fixtureScene;
        bool ownsAuthoring, startedTrial;
        object originalWorkbench;
        MapAuthoring originalAuthoring;
        bool originalEnabled, originalViewHidden, originalCameraEnabled;
        FieldInfo currentWorkbench;
        object workbench, session, view;
        MapAuthoring authoring;
        string testMapPath;
        readonly Dictionary<string, Vector2> controls = new Dictionary<string, Vector2>();
        readonly List<string> clicks = new List<string>();
        WorkbenchInputTestWindow inputWindow;

        // The player test assembly cannot reference the editor-only workbench assembly.
        static T Field<T>(object target, string name) =>
            (T)target.GetType().GetField(name, InstanceMembers).GetValue(target);

        static object Call(object target, string name, params object[] args) =>
            target.GetType().GetMethod(name, InstanceMembers).Invoke(target, args);

        static bool Loaded(Scene scene) => scene.IsValid() && scene.isLoaded;

        static IEnumerator WaitFor(Func<bool> condition, string detail)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 20;
            while (!condition() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.IsTrue(condition(), detail);
        }

        IEnumerator OpenTestWorkbench()
        {
            authoringScene = fixtureScene = default;
            startedTrial = ownsAuthoring = originalViewHidden = false;
            originalWorkbench = null;
            originalAuthoring = null;
            testMapPath = null;
            controls.Clear();
            clicks.Clear();
            var type = Type.GetType("Knockbox.EditorTools.MapWorkbench, Knockbox.Editor", true);
            currentWorkbench = type.GetField("current", BindingFlags.Static | BindingFlags.NonPublic);
            var activeWorkbench = currentWorkbench.GetValue(null);
            if (activeWorkbench != null && Field<bool>(activeWorkbench, "inTrial") && Loaded(SceneManager.GetSceneByPath(MainPath)))
                Assert.Ignore("이미 실행 중인 작업실 시험을 종료한 뒤 검사하세요.");
            yield return PlayModeSceneScope.OpenEmpty();
            fixtureScene = SceneManager.GetActiveScene();
            var existingScene = SceneManager.GetSceneByPath(AuthoringPath);
            void RememberCopy(Scene scene, LoadSceneMode mode)
            {
                if (scene.path == AuthoringPath && scene != existingScene)
                { authoringScene = scene; ownsAuthoring = true; }
            }
            SceneManager.sceneLoaded += RememberCopy;
            try { yield return EditorSceneManager.LoadSceneAsyncInPlayMode(AuthoringPath, new LoadSceneParameters(LoadSceneMode.Additive)); }
            finally { SceneManager.sceneLoaded -= RememberCopy; }
            Assert.IsTrue(ownsAuthoring && Loaded(authoringScene));
            SceneManager.SetActiveScene(authoringScene);
            workbench = currentWorkbench.GetValue(null);
            Assert.NotNull(workbench, "MapAuthoring을 열면 Game 화면 작업실이 시작되어야 합니다.");
            if (Loaded(existingScene))
            {
                // Keep the pre-existing live session and its draft. Only the test-owned copy is edited.
                originalWorkbench = workbench;
                var previousSession = Field<object>(originalWorkbench, "session");
                originalAuthoring = (MapAuthoring)previousSession.GetType().GetProperty("Authoring").GetValue(previousSession);
                Assert.AreEqual(existingScene, originalAuthoring.gameObject.scene);
                originalEnabled = originalAuthoring.enabled;
                originalCameraEnabled = Field<Camera>(originalWorkbench, "camera").enabled;
                originalViewHidden = true;
                originalAuthoring.enabled = false;
                Call(originalWorkbench, "HideWorkspace");
                var roots = authoringScene.GetRootGameObjects();
                var copy = roots.SelectMany(root => root.GetComponentsInChildren<MapAuthoring>()).Single();
                var copyCamera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>()).Single();
                workbench = Activator.CreateInstance(type, InstanceMembers, null, new object[] { copy, copyCamera }, null);
                currentWorkbench.SetValue(null, workbench);
            }
            yield return null;
            session = Field<object>(workbench, "session");
            view = Field<object>(workbench, "view");
            authoring = (MapAuthoring)session.GetType().GetProperty("Authoring").GetValue(session);
            Assert.AreEqual(authoringScene, authoring.gameObject.scene);
        }

        [UnityTest]
        public IEnumerator UnregisteredMap_RunsInMainAndReturnsToSelection()
        {
            yield return OpenTestWorkbench();
            bool dirty = (bool)session.GetType().GetProperty("Dirty").GetValue(session);
            var map = authoring.definition;
            if (dirty || map == null || map.Usage != MapUsage.Match || map.PhysicalBoxCount == 0 || authoring.catalog.Find(map.MatchName) != null)
            {
                map = AssetDatabase.LoadAssetAtPath<MapDefinition>(FixtureMap);
                // A fresh runtime copy has no user edits to confirm. The real Load below rebuilds and validates its layout.
                Call(session, "ResetHistory", false);
                Assert.IsTrue((bool)Call(session, "Load", map));
            }
            Assert.IsNull(authoring.catalog.Find(map.MatchName));
            var selected = authoring.physicsRoot.GetComponentsInChildren<MapPhysicalBoxHandle>().First().transform;
            Call(session, "Select", selected);
            if (Screen.width < 800 && Field<object>(view, "sheet").ToString() != "Properties")
            {
                var sheet = view.GetType().GetNestedType("Sheet", BindingFlags.NonPublic);
                Call(view, "ToggleSheet", Enum.Parse(sheet, "Properties"));
            }
            yield return null;
            // A fresh "frame all" would match the initial camera. Use an off-centre, zoomed view to detect it.
            var canvas = Field<object>(workbench, "canvas");
            canvas.GetType().GetField("center", InstanceMembers).SetValue(canvas, new Vector2(1f, -.5f));
            canvas.GetType().GetField("zoom", InstanceMembers).SetValue(canvas, 1.08f);
            Call(canvas, "Layout", view.GetType().GetProperty("CanvasRect").GetValue(view));
            var camera = Field<Camera>(workbench, "camera");
            Assert.IsTrue(camera.isActiveAndEnabled);
            var renderer = selected.GetComponent<Renderer>();
            Assert.IsTrue(renderer.enabled);
            var position = camera.transform.position;
            float size = camera.orthographicSize;
            var viewport = camera.rect;
            var revision = map.Revision;

            string capturePath = SessionState.GetString(CapturePathKey, "");
            if (!string.IsNullOrEmpty(capturePath))
            {
                Assert.IsFalse(Application.isBatchMode, "Game 화면 캡처는 그래픽 에디터에서 실행하세요.");
                yield return new WaitForEndOfFrame();
                Assert.AreSame(selected, Field<Transform>(view, "inspected"), "선택한 물체의 속성을 그렸습니다.");
                var texture = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(capturePath)));
                    File.WriteAllBytes(capturePath, texture.EncodeToPNG());
                }
                finally { UnityEngine.Object.Destroy(texture); }
            }

            startedTrial = true;
            Call(workbench, "StartTrial");
            Assert.IsTrue(Field<bool>(workbench, "inTrial"), Field<string>(workbench, "error"));
            yield return WaitFor(() => !Field<bool>(workbench, "changing"), "Main 시험을 여는 중 시간이 초과됐습니다.");
            var main = SceneManager.GetSceneByPath(MainPath);
            Assert.AreEqual(main, SceneManager.GetActiveScene());
            Assert.IsFalse(camera.enabled);
            Assert.IsFalse(renderer.enabled);
            var runner = main.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MatchRunner>()).Single();
            Assert.IsTrue(runner.IsAuthoringPreview);
            Assert.AreEqual(map.MatchName, runner.World.Arena.Name);
            Assert.IsTrue(runner.Running);

            Call(workbench, "EndTrial");
            yield return WaitFor(() => !Field<bool>(workbench, "inTrial"), "편집 복귀 중 시간이 초과됐습니다.");
            Assert.IsFalse(Loaded(SceneManager.GetSceneByPath(MainPath)));
            Assert.AreEqual(authoringScene, SceneManager.GetActiveScene());
            Assert.IsTrue(camera.enabled && renderer.enabled);
            Assert.AreEqual(position, camera.transform.position);
            Assert.AreEqual(size, camera.orthographicSize);
            Assert.AreEqual(viewport, camera.rect);
            Assert.AreSame(selected, session.GetType().GetProperty("Selected").GetValue(session));
            Assert.AreSame(map, authoring.definition);
            Assert.AreEqual(revision, map.Revision);
        }

        void ObserveControl(string name, Vector2 center) => controls[name] = center;

        void AttachGuiDriver(int width = 960)
        {
            // Unity Test Runner owns Game view focus. Send native IMGUI events to an isolated window
            // hosting the same Draw delegate, so groups, scroll views, focus and mouse capture run normally.
            var draw = (Action)Delegate.CreateDelegate(typeof(Action), workbench, "Draw");
            authoring.DrawWorkbench -= draw;
            inputWindow = ScriptableObject.CreateInstance<WorkbenchInputTestWindow>();
            inputWindow.titleContent = new GUIContent("맵 작업실 입력 검사");
            inputWindow.draw = draw;
            inputWindow.ShowUtility();
            inputWindow.position = new Rect(48, 64, width, 680);
            var focusPosition = Field<Action<Vector2>>(view, "FocusPosition");
            view = Activator.CreateInstance(view.GetType(), new object[] { inputWindow.position.size });
            view.GetType().GetField("FocusPosition", InstanceMembers).SetValue(view, focusPosition);
            workbench.GetType().GetField("view", InstanceMembers).SetValue(workbench, view);
            Action<string, Vector2> observer = ObserveControl;
            view.GetType().GetEvent("ControlPainted", InstanceMembers).GetAddMethod(true).Invoke(view, new object[] { observer });
        }

        IEnumerator Click(Vector2 point, EventModifiers modifiers = EventModifiers.None)
        {
            inputWindow.SendEvent(new Event { type = EventType.MouseDown, mousePosition = point, button = 0, clickCount = 1, modifiers = modifiers });
            yield return null;
            inputWindow.SendEvent(new Event { type = EventType.MouseUp, mousePosition = point, button = 0, clickCount = 1, modifiers = modifiers });
            inputWindow.Repaint();
            yield return null;
            yield return null;
        }

        IEnumerator ClickControl(string name)
        {
            controls.Clear();
            inputWindow.Repaint();
            yield return WaitFor(() => controls.ContainsKey(name), "표시되지 않은 컨트롤: " + name
                + ". 화면 " + Screen.width + "×" + Screen.height + ". 최근 입력 " + string.Join(" / ", clicks));
            clicks.Add(name + " " + controls[name]);
            yield return Click(controls[name]);
        }

        IEnumerator ReadVisibleControls()
        {
            controls.Clear();
            inputWindow.Repaint();
            yield return WaitFor(() => controls.Count > 0, "작업실 목록을 다시 그리지 못했습니다.");
        }

        IEnumerator TypeForm(string field, string value)
        {
            yield return ClickControl("workbench-form-" + field);
            inputWindow.SendEvent(Event.KeyboardEvent("^a"));
            foreach (char letter in value) inputWindow.SendEvent(Event.KeyboardEvent(letter.ToString()));
            inputWindow.Repaint();
            yield return null;
        }

        [UnityTest]
        public IEnumerator NewMonolithMap_PreviewsBothPlayersAndRunsItsSavedOrderInMain()
        {
            yield return OpenTestWorkbench();
            AttachGuiDriver();
            Call(session, "ResetHistory", false);
            string title = "workbench" + Guid.NewGuid().ToString("N").Substring(0, 8);
            testMapPath = "Assets/_Project/Data/Maps/Map_" + title + ".asset";
            yield return ClickControl("맵 열기");
            yield return ClickControl("새 맵");
            yield return ClickControl("모놀리스");
            yield return TypeForm("맵 이름", title);
            yield return ClickControl("맵 만들기");
            Assert.AreEqual(title, authoring.definition.DisplayName);
            Assert.AreEqual(MapUsage.Reward, authoring.definition.Usage);
            Assert.IsFalse(File.Exists(testMapPath));
            yield return ChooseTool("맵 설정");
            yield return ClickControl("장면 연출");
            yield return ClickControl("3 → 2 → 1");
            yield return ClickControl("카드 미리보기");
            yield return ClickControl("P2 시점");
            yield return ClickControl("2번 점등");
            var preview = Type.GetType("Knockbox.EditorTools.MapRewardPreview, Knockbox.Editor", true);
            var sample = (MonolithView)preview.GetMethod("View").Invoke(null, new object[] { authoring, 1 });
            Assert.IsTrue(authoring.rewardPreviewMirror); Assert.AreEqual(1, authoring.rewardPreviewHover);
            Assert.That(sample.transform.position.x, Is.LessThan(0));
            Assert.That(sample.LitHue, Is.Not.EqualTo(0));
            yield return ClickControl("등장 재생");
            Assert.NotNull(Field<object>(view, "entrancePreview"));
            CollectionAssert.AreEqual(new[] { 2, 1, 0 }, Field<int[]>(view, "stoneOrder"));
            yield return ClickControl("편집 복귀");
            Assert.AreEqual(0, preview.GetMethod("Count").Invoke(null, new object[] { authoring }));
            yield return ClickControl("적용");
            startedTrial = true;
            yield return ClickControl("저장 후 시험");
            yield return WaitFor(() => Field<bool>(workbench, "inTrial") && !Field<bool>(workbench, "changing"), "새 모놀리스 맵의 Main 시험");
            var saved = AssetDatabase.LoadAssetAtPath<MapDefinition>(testMapPath);
            Assert.IsNotNull(saved);
            Assert.AreEqual(RewardRiseOrder.RightCenterLeft, saved.Reward.riseOrder);
            var stage = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MatchPresenter>()).Single().CardPickStage;
            Assert.AreEqual(saved.Reward.riseOrder, stage.Settings.riseOrder);
            CollectionAssert.AreEqual(new[] {2,1,0}, Field<int[]>(stage, "riseOrder"));
            yield return ClickControl("편집 복귀");
            yield return WaitFor(() => !Field<bool>(workbench, "inTrial"), "새 모놀리스 편집 복귀");
        }

        [UnityTest]
        public IEnumerator PrecisionControls_RebindGroupMoveConfirmDeletionUndoAndSave()
        {
            yield return OpenTestWorkbench();
            string title = "WorkbenchGroup" + Guid.NewGuid().ToString("N").Substring(0,8);
            var map = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<MapDefinition>(FixtureMap));
            map.MakeEditableCopy(title, title);
            var floor = new MapBox { id="floor",kind=TerrainKind.Solid,minX=-17,maxX=17,minY=-10,maxY=-8 };
            map.SaveLayout(new[]{floor},Array.Empty<MapPhysicalBox>(),Array.Empty<MapRope>(),new Vector2(-10,-8),new Vector2(10,-8));
            testMapPath = "Assets/_Project/" + title + ".asset";
            AssetDatabase.CreateAsset(map, testMapPath);
            Call(session, "ResetHistory", false);
            Assert.IsTrue((bool)Call(session, "Load", map));
            AttachGuiDriver();
            yield return ChooseTool("정밀 배치");
            yield return TypeForm("격자 간격", "0.5");
            yield return ClickControl("상자 밑면 스냅 켜짐");
            yield return ClickControl("선수 발 스냅 켜짐");
            yield return ClickControl("적용");
            Assert.AreEqual(.5f, authoring.gridStep); Assert.IsFalse(authoring.boxTopSnap || authoring.spawnEdgeSnap);
            yield return ChooseTool("물리 상자"); yield return ClickWorld(new Vector2(-4,2));
            yield return ChooseTool("물리 상자"); yield return ClickWorld(new Vector2(4,2));
            yield return Click(WorldPointInWindow(new Vector2(-4,2)), EventModifiers.Shift);
            yield return ClickControl("마주 보는 면 연결");
            var rope = authoring.ropeRoot.GetComponentInChildren<MapRopeHandle>();
            Assert.IsTrue(rope.SourceIsBody);
            yield return ClickControl("연결점 편집");
            yield return ClickControl("시작점 교체");
            yield return ClickWorld(new Vector2(-4,6));
            Assert.IsFalse(rope.SourceIsBody);
            yield return ClickWorld(new Vector2(-4.55f,1.75f));
            yield return Click(WorldPointInWindow(new Vector2(4.35f,1.65f)), EventModifiers.Shift);
            var selected = (IReadOnlyList<Transform>)session.GetType().GetProperty("Selection").GetValue(session);
            Assert.That(selected.Count, Is.EqualTo(2));
            Assert.IsTrue(selected.All(t => t.GetComponent<MapPhysicalBoxHandle>() != null), string.Join(", ",selected.Select(t => t.name)));
            yield return ClickControl("상자 일괄 속성");
            yield return ClickControl("workbench-body-role-2");
            yield return TypeForm("관통 감속 (%)", "37.5");
            yield return ClickControl("적용");
            Assert.IsTrue(authoring.ReadOrderedPhysicalBoxes().All(b => b.connector && b.connectorSpeedLoss == .375f));
            yield return DragWorld(new Vector2(4,1.8f),new Vector2(5,2.8f));
            Assert.AreEqual(new Vector2(-3,7),rope.Anchor);
            yield return ClickControl("묶음 삭제");
            yield return ClickControl("닫기");
            Assert.AreEqual(2, authoring.ReadOrderedPhysicalBoxes().Length);
            yield return ClickControl("묶음 삭제"); yield return ClickControl("함께 삭제");
            Assert.IsEmpty(authoring.ReadOrderedRopes());
            yield return ClickControl("실행 취소");
            Assert.AreEqual(2,authoring.ReadOrderedPhysicalBoxes().Length);
            yield return ClickControl("저장");
            Assert.AreEqual(new Vector2(-3,7),map.Rope(0).anchor);
            CollectionAssert.AreEqual(authoring.ReadOrderedPhysicalBoxes(),new[]{map.PhysicalBox(0),map.PhysicalBox(1)});
            var first = authoring.physicsRoot.GetComponentsInChildren<MapPhysicalBoxHandle>().Single(b => b.Order == 0);
            Call(session, "Select", first.transform);
            Call(session, "SetProperties", new Vector2(80, 5), (Vector2)first.transform.localScale, first.Mass);
            yield return ClickControl("저장");
            yield return ClickControl("위치 보기 · " + first.name);
            Assert.AreSame(first.transform, session.GetType().GetProperty("Selected").GetValue(session));
            Assert.AreEqual(new Vector2(80,5), Field<Vector2>(Field<object>(workbench,"canvas"),"center"));
            Assert.AreNotEqual(new Vector2(80,5),map.PhysicalBox(0).center);
        }

        static IEnumerator FocusGameInput()
        {
            // The fixture's utility window handles button clicks. The Input System routes
            // keyboard events to the focused Game view once the user is playing Main.
            var gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView", true));
            gameView.Focus();
            yield return WaitFor(() => EditorWindow.focusedWindow == gameView, "경기 입력을 받을 Game 뷰 포커스");
            yield return null;
        }

        IEnumerator ChooseTool(string name)
        {
            if (inputWindow.position.width < 800) yield return ClickControl("도구");
            yield return ClickControl(name);
        }

        Vector2 WorldPointInWindow(Vector2 position)
        {
            var canvas = Field<object>(workbench, "canvas");
            var viewport = Field<Rect>(canvas, "viewport");
            return viewport.position + (Vector2)Call(canvas, "Pixel", position);
        }

        IEnumerator ClickWorld(Vector2 position) => Click(WorldPointInWindow(position));

        IEnumerator DragWorld(Vector2 from, Vector2 to)
        {
            var start = WorldPointInWindow(from);
            var end = WorldPointInWindow(to);
            inputWindow.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = start });
            inputWindow.SendEvent(new Event { type = EventType.MouseDrag, button = 0, mousePosition = end, delta = end - start });
            inputWindow.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = end });
            inputWindow.Repaint();
            yield return null;
        }

        [UnityTest]
        public IEnumerator MapChooser_TrashesOnlyTheConfirmedFileAndKeepsUnrelatedEdits()
        {
            yield return OpenTestWorkbench();
            string prefix = "0000_DeleteProbe" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var source = AssetDatabase.LoadAssetAtPath<MapDefinition>(FixtureMap);
            var baseline = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/BrawlOriginal.asset");
            MapDefinition CreateCopy(string suffix, out string file)
            {
                var copy = UnityEngine.Object.Instantiate(source);
                copy.MakeEditableCopy(prefix + suffix, prefix);
                file = "Assets/_Project/" + prefix + suffix + ".asset";
                AssetDatabase.CreateAsset(copy, file);
                return copy;
            }
            var opened = CreateCopy("_A", out testMapPath);
            var other = CreateCopy("_B", out var otherPath);
            string removeOpened = "workbench-delete-" + testMapPath;
            string removeOther = "workbench-delete-" + otherPath;
            try
            {
                AttachGuiDriver();
                Call(session, "ResetHistory", false);
                Assert.IsTrue((bool)Call(session, "Load", opened));
                Call(session, "AddTerrain", new Vector2(4, 3));
                yield return ClickControl("workbench-number-0");
                inputWindow.SendEvent(Event.KeyboardEvent("^a"));
                inputWindow.SendEvent(Event.KeyboardEvent("9"));
                yield return null;
                Assert.IsTrue(Field<bool>(view, "pendingFields"));
                yield return ClickControl("맵 열기");
                yield return ClickControl("보호 원본");
                yield return ClickControl("workbench-delete-" + AssetDatabase.GetAssetPath(baseline));
                Assert.IsNotEmpty(Field<string>(view, "deleteReason"));
                yield return ClickControl("목록으로");
                yield return ClickControl("경기");
                yield return ClickControl("미등록");
                yield return ClickControl("workbench-search");
                foreach (char c in "deleteprobe") inputWindow.SendEvent(Event.KeyboardEvent(c.ToString()));
                yield return null;
                yield return ClickControl(removeOther);
                Assert.AreEqual(otherPath, Field<string>(view, "deletePath"));
                yield return ClickControl("취소");
                Assert.IsTrue(File.Exists(otherPath));
                Assert.AreEqual("deleteprobe", Field<string>(view, "query"));
                Assert.AreEqual((int)MapUsage.Match, Field<int>(view, "selectedUsage"));

                yield return ClickControl(removeOther);
                yield return ClickControl("휴지통으로 이동");
                Assert.IsFalse(File.Exists(otherPath));
                Assert.IsFalse(File.Exists(otherPath + ".meta"));
                Assert.AreSame(opened, authoring.definition);
                Assert.IsTrue(File.Exists(testMapPath));
                Assert.IsTrue(Field<bool>(view, "pendingFields"), "다른 맵을 삭제해도 입력 중인 좌표는 남습니다.");
                Assert.AreEqual("9", Field<string[]>(view, "values")[0]);
                Assert.AreEqual("Maps", Field<object>(view, "dialog").ToString());
                CollectionAssert.DoesNotContain(Field<List<MapDefinition>>(view, "maps"), other);
                yield return ClickControl(removeOpened);
                yield return ClickControl("휴지통으로 이동");
                Assert.IsFalse(File.Exists(testMapPath));
                Assert.IsNull(authoring.definition);
                Assert.IsFalse(Field<bool>(view, "pendingFields"));
                Assert.IsEmpty(authoring.terrainRoot.GetComponentsInChildren<MapBoxHandle>(true));
                yield return ClickControl("workbench-search");
                inputWindow.SendEvent(Event.KeyboardEvent("^a"));
                inputWindow.SendEvent(Event.KeyboardEvent("backspace"));
                yield return null;
                yield return ClickControl("보호 원본");
                yield return ClickControl(baseline.DisplayName);
                Assert.AreSame(baseline, authoring.definition, "삭제 후 목록에서 다음 맵을 열 수 있습니다.");
            }
            finally
            {
                if (File.Exists(otherPath)) AssetDatabase.DeleteAsset(otherPath);
            }
        }

        [UnityTest]
        public IEnumerator RegistrationInToolbarAndFilteredChooserUsesTheSameSavedRotation()
        {
            yield return OpenTestWorkbench();
            string id = "0000_Rotation" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var candidate = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<MapDefinition>(FixtureMap));
            candidate.MakeEditableCopy(id, id);
            testMapPath = "Assets/_Project/" + id + ".asset";
            AssetDatabase.CreateAsset(candidate, testMapPath);
            var original = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/BrawlOriginal.asset");
            var previousCatalog = authoring.catalog;
            string catalogPath = "Assets/_Project/" + id + "_Catalog.asset";
            var catalog = ScriptableObject.CreateInstance<MapCatalog>();
            catalog.Register(original);
            AssetDatabase.CreateAsset(catalog, catalogPath);
            try
            {
                authoring.catalog = catalog;
                AttachGuiDriver(390);
                Call(session, "ResetHistory", false);
                Assert.IsTrue((bool)Call(session, "Load", candidate));
                Call(session, "AddTerrain", new Vector2(-4, 5));
                int revision = candidate.Revision;
                string registerCandidate = "workbench-register-" + testMapPath;
                string unregisterCandidate = "workbench-unregister-" + testMapPath;
                string originalAction = "workbench-unregister-" + AssetDatabase.GetAssetPath(original);
                string guid = AssetDatabase.AssetPathToGUID(testMapPath);
                yield return ClickControl("저장 후 등록");
                Assert.Greater(candidate.Revision, revision);
                Assert.IsNotNull(catalog.Find(candidate.MatchName));
                StringAssert.Contains(guid, File.ReadAllText(catalogPath));
                yield return ClickControl("등록 해제");
                CollectionAssert.DoesNotContain(catalog.Maps, candidate);
                StringAssert.DoesNotContain(guid, File.ReadAllText(catalogPath));
                yield return ClickControl("맵 열기");
                yield return ReadVisibleControls();
                Assert.IsFalse(controls.ContainsKey(originalAction), "작업 맵 탭에는 보호 원본을 섞지 않습니다.");
                yield return ClickControl("경기");
                yield return ReadVisibleControls();
                Assert.IsTrue(controls.ContainsKey(originalAction), "등록됨에는 정식 경기에 쓰는 보호 원본도 표시합니다.");
                Assert.IsFalse(controls.ContainsKey(registerCandidate));
                yield return ClickControl("미등록");
                yield return ReadVisibleControls();
                Assert.IsFalse(controls.ContainsKey(originalAction));
                yield return ClickControl(registerCandidate);
                Assert.IsTrue(catalog.CreateRotation().Any(arena => arena.Name == candidate.MatchName));
                yield return ClickControl("등록됨");
                yield return ClickControl(unregisterCandidate);
                CollectionAssert.DoesNotContain(catalog.Maps, candidate);
                yield return ClickControl("보호 원본");
                yield return ClickControl(originalAction);
                StringAssert.Contains("마지막 경기 맵", Field<string>(view, "libraryNotice"));
                yield return ClickControl("닫기");
                Assert.AreSame(candidate, authoring.definition);
                Assert.IsTrue(File.Exists(testMapPath));
                CollectionAssert.AreEqual(new[] { original }, catalog.Maps);
            }
            finally
            {
                authoring.catalog = previousCatalog;
                AssetDatabase.DeleteAsset(catalogPath);
            }
        }

        [UnityTest]
        public IEnumerator GameButtons_OpenPlaceSavePlayMoveAndReturn()
        {
            yield return OpenTestWorkbench();
            // Every asset this test can save belongs to this run. The user's workbench is in a separate scene.
            var map = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<MapDefinition>(FixtureMap));
            // First unregistered row, regardless of which other maps are in the project.
            string title = "0000_WorkbenchProbe" + Guid.NewGuid().ToString("N").Substring(0, 8);
            map.MakeEditableCopy(title, title);
            testMapPath = "Assets/_Project/" + title + ".asset";
            AssetDatabase.CreateAsset(map, testMapPath);
            AttachGuiDriver();
            Call(session, "ResetHistory", false);
            int revision = map.Revision, originalCount = map.BoxCount, originalRopes = map.RopeCount;

            yield return ClickControl("맵 열기");
            yield return ClickControl("workbench-search");
            foreach (char letter in "probe") inputWindow.SendEvent(Event.KeyboardEvent(letter.ToString()));
            inputWindow.Repaint();
            yield return null;
            Assert.AreEqual("probe", Field<string>(view, "query"));
            yield return ClickControl(title);
            Assert.AreSame(map, authoring.definition, "맵 열기: " + session.GetType().GetProperty("Status").GetValue(session) + " / " + string.Join(" / ", clicks));
            Assert.AreEqual(revision, map.Revision);
            yield return ChooseTool("사각 지형");
            yield return ClickWorld(new Vector2(4, 5));
            var terrain = (Transform)session.GetType().GetProperty("Selected").GetValue(session);
            Assert.NotNull(terrain, "클릭한 자리에 지형이 선택되어야 합니다.");
            Assert.That(Vector2.Distance(terrain.position, new Vector2(4, 5)), Is.LessThan(.04f));
            yield return ChooseTool("두 점 절단");
            authoring.gridSnap = true;
            authoring.gridStep = .25f;
            yield return ClickControl("스냅 켜짐");
            Assert.IsFalse(authoring.gridSnap);
            yield return ClickControl("스냅 꺼짐");
            Assert.IsTrue(authoring.gridSnap);
            yield return ClickWorld(new Vector2(3, 5));
            yield return ClickWorld(new Vector2(4.42f, 5.51f));
            yield return ClickControl("절단 적용");
            var cut = terrain.GetComponent<MapBoxHandle>().Read();
            Assert.IsTrue(cut.IsPolygon);
            Assert.IsTrue(cut.vertices.Any(vertex => Vector2.Distance(vertex, new Vector2(4.5f, 5.5f)) < .001f));
            yield return ChooseTool("사각 지형");
            yield return ClickWorld(new Vector2(7, 6));
            var insideCut = cut.vertices.Aggregate(Vector2.zero, (sum, v) => sum + v) / cut.vertices.Length;
            yield return Click(WorldPointInWindow(insideCut), EventModifiers.Shift);
            yield return ClickControl("좌우 대칭 복사");
            Assert.AreEqual(originalCount + 4, authoring.ReadOrderedBoxes().Length);
            yield return ClickControl("실행 취소");
            Assert.AreEqual(originalCount + 2, authoring.ReadOrderedBoxes().Length);
            yield return ClickControl("다시 실행");
            Assert.AreEqual(originalCount + 4, authoring.ReadOrderedBoxes().Length);
            yield return ChooseTool("조명 위치");
            var lightPosition = new Vector2(1.5f, 3.5f);
            yield return ClickWorld(lightPosition);
            Assert.AreEqual(lightPosition, session.GetType().GetProperty("LightPosition").GetValue(session));
            var location = session.GetType().GetProperty("LightPosition");
            yield return ClickControl("기본 위치로");
            var gameDefault = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/BrawlOriginal.asset").Metadata().Light;
            Assert.AreEqual(gameDefault, location.GetValue(session), session.GetType().GetProperty("Status").GetValue(session)?.ToString());
            yield return ClickControl("실행 취소");
            Assert.AreEqual(lightPosition, location.GetValue(session));
            yield return ClickControl("다시 실행");
            Assert.AreEqual(gameDefault, location.GetValue(session));
            foreach (var preset in new[] { ("메인 · 로비", "Lobby/Lobby_Stage"), ("결과", "Results/Results_Stage"),
                ("인게임", "BrawlOriginal"), ("모놀리스", "CardPick/CardPick_Stage") })
            {
                yield return ClickControl("장면 선택");
                yield return ClickControl(preset.Item1);
                var reference = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/" + preset.Item2 + ".asset");
                lightPosition = reference.IsRewardMap
                    ? CardPickLayout.FixedLight(reference.LoserStand, 0, reference.Reward.lightHeight, reference.Reward.lightOffsetX)
                    : reference.Metadata().Light;
                Assert.AreEqual(lightPosition, location.GetValue(session), preset.Item1);
                StringAssert.Contains(preset.Item1, (string)session.GetType().GetProperty("Status").GetValue(session));
            }
            yield return ChooseTool("로프 연결");
            yield return ClickWorld(new Vector2(-8, 6));
            var body = authoring.physicsRoot.GetComponentsInChildren<MapPhysicalBoxHandle>().First(b => b.Order == 0);
            yield return ClickWorld(body.transform.position);
            var selected = (Transform)session.GetType().GetProperty("Selected").GetValue(session);
            Assert.AreEqual(body, selected.GetComponent<MapRopeHandle>().Target);
            var other = authoring.physicsRoot.GetComponentsInChildren<MapPhysicalBoxHandle>().First(b => b.Order == 1);
            yield return ChooseTool("로프 연결");
            yield return DragWorld(body.transform.position, other.transform.position);
            selected = (Transform)session.GetType().GetProperty("Selected").GetValue(session);
            var bodyLink = selected.GetComponent<MapRopeHandle>();
            Assert.IsNotNull(bodyLink);
            Assert.AreSame(body, bodyLink.Source);
            Assert.AreSame(other, bodyLink.Target);
            yield return ChooseTool("배경 · 맵 색상");
            Assert.AreEqual("Theme", Field<object>(view, "sheet").ToString(),
                "테마 버튼 " + controls["배경 · 맵 색상"] + ", 창 " + inputWindow.position.size
                + ", 상태 " + session.GetType().GetProperty("Status").GetValue(session));
            yield return ClickControl("직접 편집");
            yield return ClickControl("보랏빛 밤");
            var violet = (Knockbox.Presentation.ArenaTheme)session.GetType().GetProperty("PreviewPalette").GetValue(session);
            yield return ClickControl("배색 추천");
            yield return ClickControl("지형색 가져오기");
            var basis = Field<Color>(view, "basis");
            Assert.AreEqual(violet.terrain, basis);
            yield return ClickControl("workbench-hex");
            inputWindow.SendEvent(Event.KeyboardEvent("^a"));
            foreach (char letter in "25b99f") inputWindow.SendEvent(Event.KeyboardEvent(letter.ToString()));
            inputWindow.Repaint();
            yield return null;
            basis = Field<Color>(view, "basis");
            Assert.AreEqual("25B99F", ColorUtility.ToHtmlStringRGB(basis));
            Assert.AreEqual(violet.name, ((Knockbox.Presentation.ArenaTheme)session.GetType().GetProperty("PreviewPalette").GetValue(session)).name);
            yield return ClickControl("삼각 배색");
            var triad = (Knockbox.Presentation.ArenaTheme)session.GetType().GetProperty("PreviewPalette").GetValue(session);
            yield return ClickControl("보색");
            var suggested = (Knockbox.Presentation.ArenaTheme)session.GetType().GetProperty("PreviewPalette").GetValue(session);
            Assert.AreEqual(basis, Field<Color>(view, "basis"), "다른 배색을 비교해도 기준색을 유지합니다.");
            Assert.AreNotEqual(triad.name, suggested.name);
            Assert.AreNotEqual(violet.prop, suggested.prop);
            Assert.AreNotEqual(violet.gradientTop, suggested.gradientTop);
            Assert.AreNotEqual(violet.gradientBottom, suggested.gradientBottom);
            Assert.AreNotEqual(violet.highlight, suggested.highlight);
            Assert.AreNotEqual(suggested.highlight, suggested.mote);
            var previewMote = authoring.GetComponentInChildren<Knockbox.Presentation.BackgroundView>()
                .GetComponentsInChildren<SpriteRenderer>().First(sr => sr.name.StartsWith("Mote"));
            Assert.Greater(previewMote.color.a, 0f);
            Assert.AreEqual(suggested.mote.r, previewMote.color.r, .005f);
            yield return ClickControl("실행 취소");
            Assert.AreEqual(triad.name, ((Knockbox.Presentation.ArenaTheme)session.GetType().GetProperty("PreviewPalette").GetValue(session)).name);
            yield return ClickControl("다시 실행");
            yield return ClickControl("닫기");
            Assert.AreEqual(originalCount, map.BoxCount, "명시적으로 저장하기 전에는 파일을 바꾸지 않습니다.");
            startedTrial = true;
            yield return ClickControl("저장 후 시험");
            yield return WaitFor(() => Field<bool>(workbench, "inTrial") && !Field<bool>(workbench, "changing"),
                "저장 후 시험이 시작되지 않았습니다.");
            var runner = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MatchRunner>()).Single();
            Assert.AreEqual(map.MatchName, runner.World.Arena.Name);
            Assert.AreEqual(revision + 1, map.Revision);
            Assert.AreEqual(originalCount + 4, map.BoxCount);
            var placed = map.Box(originalCount);
            CollectionAssert.AreEqual(cut.vertices, placed.vertices);
            Assert.AreEqual(originalRopes + 2, map.RopeCount);
            Assert.AreEqual(Knockbox.Presentation.MapThemeMode.Custom, map.Metadata().MapTheme.mode);
            Assert.AreEqual(suggested.terrain, map.Metadata().MapTheme.terrain);
            Assert.AreEqual(suggested.mote, map.Metadata().MapTheme.mote);
            Assert.AreEqual(lightPosition, map.Metadata().Light);
            var expected = TerrainDestruction.PrepareArena(map.ToArena(), runner.World.Config);
            Assert.AreEqual(expected.ComputeChecksum(), runner.World.Arena.ComputeChecksum());
            yield return WaitFor(() => runner.World.State.Match.Phase == MatchPhase.Fighting, "경기가 진행되지 않았습니다.");
            var frontend = runner.GetComponent<FrontendController>();
            Assert.AreEqual(FrontendScreen.Hidden, frontend.View.Screen, "경기 위에 로비 메뉴가 남았습니다.");
            var presenter = runner.GetComponent<MatchPresenter>();
            // These are the maps Main actually bound. Guard the direct-dependency lookup even
            // while several maps happen to ship with identical light coordinates.
            var paths = AssetDatabase.GetDependencies(MainPath, false);
            using (var stage = new SerializedObject(presenter.CardPickStage))
            using (var match = new SerializedObject(runner))
            {
                var rewardMap = stage.FindProperty("stageMap").objectReferenceValue;
                var selectedMap = match.FindProperty("selectedMap").objectReferenceValue;
                var directMaps = paths.Where(p => AssetDatabase.GetMainAssetTypeAtPath(p) == typeof(MapDefinition))
                    .Select(AssetDatabase.LoadAssetAtPath<MapDefinition>).ToArray();
                CollectionAssert.AreEquivalent(new[] { runner.LobbyMap, runner.ResultsMap, rewardMap, selectedMap }, directMaps);
                Assert.AreSame(runner.MapCatalog, paths.Where(p => AssetDatabase.GetMainAssetTypeAtPath(p) == typeof(MapCatalog))
                    .Select(AssetDatabase.LoadAssetAtPath<MapCatalog>).Single());
            }
            Assert.AreEqual(suggested.name, presenter.CurrentTheme.name);
            var moteSprite = presenter.Background.GetComponentsInChildren<SpriteRenderer>().First(sr => sr.name.StartsWith("Mote"));
            Assert.AreEqual(suggested.mote.r, moteSprite.color.r, .005f);
            Assert.AreEqual(suggested.mote.g, moteSprite.color.g, .005f);
            Assert.AreEqual(suggested.mote.b, moteSprite.color.b, .005f);
            Assert.AreEqual(lightPosition, presenter.LightPosition(runner.World.Arena));
            for (int p = 0; p < 2; p++)
                Assert.IsTrue(presenter.Fighter(p).GetComponentsInChildren<Renderer>().Any(x => x.enabled && x.isVisible), "선수 표시 P" + (p + 1));
            yield return FocusGameInput();
            var previousKeyboard = Keyboard.current;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                float x = runner.World.State.Fighter0.Position.X;
                keyboard.MakeCurrent();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
                yield return WaitFor(() => runner.World.State.Fighter0.Position.X > x + .25f, "P1이 D 입력으로 움직이지 않았습니다.");
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            }
            yield return ClickControl("편집 복귀");
            yield return WaitFor(() => !Field<bool>(workbench, "inTrial"), "편집으로 복귀하지 못했습니다.");
            Assert.AreSame(selected, session.GetType().GetProperty("Selected").GetValue(session));
            var saved = File.ReadAllText(testMapPath);
            StringAssert.Contains("revision: " + (revision + 1), saved);
            AssetDatabase.ImportAsset(testMapPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var fromDisk = AssetDatabase.LoadAssetAtPath<MapDefinition>(testMapPath);
            var fromDiskRope = fromDisk.Rope(originalRopes + 1);
            Assert.AreEqual(body.Id, fromDiskRope.sourceBoxId);
            Assert.AreEqual(other.Id, fromDiskRope.boxId);
            var reloaded = fromDisk.Box(originalCount);
            CollectionAssert.AreEqual(cut.vertices, reloaded.vertices);
            CollectionAssert.AreEquivalent(cut.vertices.Select(v => new Vector2(-v.x, v.y)), fromDisk.Box(originalCount + 2).vertices);
            Assert.AreEqual(suggested.terrain, fromDisk.Metadata().MapTheme.terrain);
            Assert.AreEqual(suggested.name, fromDisk.Metadata().ResolveTheme(authoring.palette).name);
            Assert.AreEqual(lightPosition, fromDisk.Metadata().Light);
        }

        [UnityTearDown]
        public IEnumerator CloseTestScenes()
        {
            if (inputWindow != null) { inputWindow.draw = null; inputWindow.Close(); inputWindow = null; }
            if (Loaded(fixtureScene)) SceneManager.SetActiveScene(fixtureScene);
            var main = SceneManager.GetSceneByPath(MainPath);
            if (startedTrial && Loaded(main)) yield return SceneManager.UnloadSceneAsync(main);
            if (ownsAuthoring && Loaded(authoringScene)) yield return SceneManager.UnloadSceneAsync(authoringScene);
            if (originalWorkbench != null && originalAuthoring != null)
            {
                currentWorkbench.SetValue(null, originalWorkbench);
                if (originalViewHidden)
                {
                    originalAuthoring.enabled = originalEnabled;
                    Call(originalWorkbench, "ShowWorkspace");
                    Field<Camera>(originalWorkbench, "camera").enabled = originalCameraEnabled;
                }
            }
            if (startedTrial) SessionState.EraseString(MapAuthoring.WorkbenchTrialKey);
            if (File.Exists(testMapPath)) AssetDatabase.DeleteAsset(testMapPath);
        }
    }

    sealed class WorkbenchInputTestWindow : EditorWindow
    {
        internal Action draw;
        void OnGUI() => draw?.Invoke();
        void OnInspectorUpdate() => Repaint();
    }
}
#endif
