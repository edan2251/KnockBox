using System;
using System.Collections.Generic;
using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Knockbox.EditorTools
{
    /// <summary>Runs the team workbench on the authoring scene and temporarily opens the real Main for a local trial.</summary>
    [InitializeOnLoad]
    public sealed class MapWorkbench
    {
        const string PreviousStart = "Knockbox.Workbench.PreviousStart";
        const string OwnsMain = "Knockbox.Workbench.OwnsMain";
        static MapWorkbench current;
        internal static bool TrialActive => current != null && current.inTrial;
        readonly MapWorkbenchSession session;
        readonly MapWorkbenchView view = new MapWorkbenchView();
        readonly MapWorkbenchCanvas canvas;
        readonly Camera camera;
        readonly List<Renderer> hidden = new List<Renderer>();
        Scene trial;
        bool inTrial, changing;
        string error;
        MapDefinition framed;
        MatchRunner trialRunner;
        bool waitingForStart;
        double startupDeadline;
        MapDefinition expectedStage;

        static MapWorkbench()
        {
            EditorApplication.playModeStateChanged += OnMode;
            SceneManager.sceneLoaded += OnLoaded;
            SceneManager.sceneUnloaded += scene =>
            {
                if (current != null && current.inTrial && current.trial == scene) current.RestoreWorkspace();
            };
            AssemblyReloadEvents.beforeAssemblyReload += Detach;
            EditorApplication.delayCall += Attach;
        }

        [MenuItem("Knockbox/맵/게임 화면에서 맵 편집")]
        public static void Open()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (SceneManager.GetActiveScene().path != MapAuthoringOperations.ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(MapAuthoringOperations.ScenePath);
            }
            SessionState.SetString(PreviousStart, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
            // Start from the open scene so a hand-placed, unsaved draft comes into Play too.
            EditorSceneManager.playModeStartScene = null;
            EditorApplication.isPlaying = true;
        }

        static void OnMode(PlayModeStateChange mode)
        {
            if (mode == PlayModeStateChange.EnteredPlayMode) Attach();
            if (mode == PlayModeStateChange.ExitingPlayMode)
            {
                Detach();
                SessionState.EraseBool(OwnsMain);
            }
            if (mode == PlayModeStateChange.EnteredEditMode)
            {
                ClearTrialKeys();
                string previous = SessionState.GetString(PreviousStart, "#");
                if (previous == "#") return;
                EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
                SessionState.EraseString(PreviousStart);
            }
        }

        static void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.path == MapAuthoringOperations.ScenePath) Attach();
            if (scene.path == MapAuthoringOperations.MainPath && SessionState.GetBool(OwnsMain, false))
                SceneManager.SetActiveScene(scene);
        }

        static void Attach()
        {
            if (!EditorApplication.isPlaying) return;
            var scene = SceneManager.GetSceneByPath(MapAuthoringOperations.ScenePath);
            if (!scene.IsValid() || !scene.isLoaded || (current != null && current.session.Authoring != null)) return;
            MapAuthoring authoring = null;
            Camera camera = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (authoring == null) authoring = root.GetComponentInChildren<MapAuthoring>();
                if (camera == null) camera = root.GetComponentInChildren<Camera>();
            }
            if (authoring != null && camera != null) current = new MapWorkbench(authoring, camera);
        }

        static void Detach()
        {
            if (current == null) return;
            current.StopWatching();
            if (current.session.Authoring != null) current.session.Authoring.DrawWorkbench -= current.Draw;
            if (current.inTrial && current.camera != null) current.ShowWorkspace();
            current.view.EndCardPreview();
            current.session.CloseWorkspace();
            ClearTrialKeys();
            current = null;
        }

        static void ClearTrialKeys()
        {
            SessionState.EraseString(MapAuthoring.WorkbenchTrialKey);
            SessionState.EraseString(MapAuthoring.RehearsalLobbyKey);
            SessionState.EraseString(MapAuthoring.RehearsalArenaKey);
        }

        MapWorkbench(MapAuthoring authoring, Camera camera)
        {
            this.camera = camera;
            session = new MapWorkbenchSession(authoring);
            canvas = new MapWorkbenchCanvas(camera);
            view.FocusPosition = canvas.Focus;
            framed = authoring.definition;
            canvas.Frame(framed, view.CanvasRect);
            authoring.DrawWorkbench += Draw;
            // Scripts may have reloaded during a trial. Keep its exit action available.
            trial = SceneManager.GetSceneByPath(MapAuthoringOperations.MainPath);
            inTrial = SessionState.GetBool(OwnsMain, false) && trial.IsValid() && trial.isLoaded;
            if (inTrial) { HideWorkspace(); BindTrialRunner(); }
        }

        void Draw()
        {
            GUI.depth = -10000;
            if (inTrial)
            {
                view.DrawTrial(TrialName(),
                    changing ? (waitingForStart ? "선수와 입력 준비 중" : "장면 전환 중") : error, EndTrial);
                return;
            }
            if (framed != session.Authoring.definition)
            {
                framed = session.Authoring.definition;
                canvas.Frame(framed, view.CanvasRect);
                error = null;
            }
            canvas.SetBounds(session.Columns, session.Rows);
            canvas.Layout(view.CanvasRect);
            int canvasId = GUIUtility.GetControlID(FocusType.Passive);
            canvas.DrawMarkers(session, view);
            view.Draw(session, StartTrial, () => canvas.Frame(framed, view.CanvasRect), error, StartRehearsal);
            canvas.HandleInput(session, view, canvasId);
        }

        void StartTrial() => OpenTrial(null, null);

        string TrialName()
        {
            if (trialRunner != null && trialRunner.IsAuthoringRehearsal && trialRunner.World != null)
            {
                var world = trialRunner.World;
                string stage = world.InLobby || world.InLobbyExit ? "로비" : world.InResultsSpace ? "결과"
                    : world.State.Match.Phase == Knockbox.Simulation.MatchPhase.SetPick ? "모놀리스 선택" : "경기";
                return "로컬 리허설 · " + stage;
            }
            return expectedStage != null ? expectedStage.DisplayName : session.Authoring.definition?.DisplayName;
        }

        void StartRehearsal(MapDefinition lobby, MapDefinition arena)
        {
            if (lobby == null || lobby.Usage != MapUsage.Lobby || arena == null || arena.Usage != MapUsage.Match)
            { error = "로비와 경기 맵을 선택하세요."; return; }
            OpenTrial(lobby, arena);
        }

        void OpenTrial(MapDefinition lobby, MapDefinition arena)
        {
            if (inTrial || changing) return;
            try
            {
                session.EndDrag();
                if (session.Dirty) { error = "변경한 배치를 먼저 저장하세요."; return; }
                string guid = MapAuthoringOperations.SavedTrialGuid(session.Authoring);
                var existing = SceneManager.GetSceneByPath(MapAuthoringOperations.MainPath);
                if (existing.IsValid() && existing.isLoaded)
                { error = "열려 있는 Main 씬을 닫은 뒤 시험하세요."; return; }
                ClearTrialKeys();
                if (lobby != null)
                {
                    SessionState.SetString(MapAuthoring.RehearsalLobbyKey, SavedGuid(lobby));
                    SessionState.SetString(MapAuthoring.RehearsalArenaKey, SavedGuid(arena));
                }
                SessionState.SetString(MapAuthoring.WorkbenchTrialKey, guid);
                SessionState.SetBool(OwnsMain, true);
                expectedStage = lobby != null ? lobby : session.Authoring.definition;
                error = null;
                changing = inTrial = true;
                HideWorkspace();
                var loading = EditorSceneManager.LoadSceneAsyncInPlayMode(MapAuthoringOperations.MainPath,
                    new LoadSceneParameters(LoadSceneMode.Additive));
                loading.completed += _ =>
                {
                    if (current != this) return;
                    ClearTrialKeys();
                    trial = SceneManager.GetSceneByPath(MapAuthoringOperations.MainPath);
                    if (!trial.IsValid() || !trial.isLoaded) { RestoreWorkspace(); error = "Main 씬을 열지 못했습니다."; return; }
                    SceneManager.SetActiveScene(trial);
                    BindTrialRunner();
                    waitingForStart = true;
                    startupDeadline = EditorApplication.timeSinceStartup + 20;
                    EditorApplication.update += CheckStartup;
                };
            }
            catch (Exception e)
            {
                ClearTrialKeys();
                RestoreWorkspace();
                error = e.Message;
            }
        }

        static string SavedGuid(MapDefinition map)
        {
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(map));
            if (string.IsNullOrEmpty(guid)) throw new InvalidOperationException("프로젝트에 저장한 맵을 선택하세요.");
            return guid;
        }

        void BindTrialRunner()
        {
            foreach (var root in trial.GetRootGameObjects())
            {
                trialRunner = root.GetComponentInChildren<MatchRunner>();
                if (trialRunner == null) continue;
                trialRunner.AuthoringExitRequested += EndTrial;
                return;
            }
        }

        void StopWatching()
        {
            EditorApplication.update -= CheckStartup;
            waitingForStart = false;
            if (trialRunner != null) trialRunner.AuthoringExitRequested -= EndTrial;
            trialRunner = null;
        }

        void CheckStartup()
        {
            if (EditorApplication.isPaused) { startupDeadline = EditorApplication.timeSinceStartup + 20; return; }
            string reason = StartupIssue();
            if (reason == null)
            {
                EditorApplication.update -= CheckStartup;
                waitingForStart = changing = false;
            }
            else if (EditorApplication.timeSinceStartup >= startupDeadline)
            {
                error = "시험을 시작하지 못했습니다. " + reason;
                EndTrial();
            }
        }

        string StartupIssue()
        {
            var runner = trialRunner;
            if (runner == null || !runner.IsAuthoringPreview || runner.World == null) return "Main에서 시험 맵을 받지 못했습니다.";
            if (!runner.Running || runner.TicksRun < 2 || runner.MenuInputBlocked || !(runner.Player1Input is FrontendInputSource routed)
                || !(routed.Combat is MouseAimInputSource)) return "경기 진행 또는 P1 입력을 확인하세요.";
            var frontend = runner.GetComponent<FrontendController>();
            var view = frontend != null ? frontend.View : null;
            var events = EventSystem.current;
            if (view == null || view.Canvas == null || !view.Canvas.isActiveAndEnabled || events == null ||
                events.gameObject.scene != trial || events.currentInputModule == null || !events.currentInputModule.isActiveAndEnabled)
                return "Main의 화면과 UI 입력 연결을 확인하세요.";
            var presenter = runner.GetComponent<MatchPresenter>();
            var cam = presenter != null && presenter.CameraRig != null ? presenter.CameraRig.GetComponent<Camera>() : null;
            if (cam == null || !cam.isActiveAndEnabled || cam.gameObject.scene != trial) return "Main 카메라를 찾을 수 없습니다.";
            if (expectedStage == null) return "시험할 맵이 사라졌습니다.";
            var expectedScreen = expectedStage.Usage == MapUsage.Lobby ? FrontendScreen.Lobby
                : expectedStage.Usage == MapUsage.Results ? FrontendScreen.Podium : FrontendScreen.Hidden;
            if (view.Screen != expectedScreen) return "현재 화면 " + view.Screen + "에서 시험 화면 " + expectedScreen + "으로 전환되지 않았습니다.";
            var shown = presenter.BuiltArena;
            if (shown == null || shown.Name != expectedStage.MatchName) return "화면에 선택한 맵이 표시되지 않았습니다.";
            if (expectedStage.Usage == MapUsage.Reward && (presenter.CardPickStage == null || !presenter.CardPickStage.Active))
                return "모놀리스 선택 무대가 열리지 않았습니다.";
            if (!FighterVisible(presenter, cam, 0) || (runner.AbsentSlot < 0 && expectedStage.Usage != MapUsage.Reward && !FighterVisible(presenter, cam, 1)))
                return "선수의 등장 위치와 카메라 구도를 확인하세요.";
            return null;
        }

        static bool FighterVisible(MatchPresenter presenter, Camera cam, int slot)
        {
            var fighter = presenter.Fighter(slot);
            if (fighter == null || !fighter.isActiveAndEnabled) return false;
            Renderer body = fighter.SlimeActive && fighter.Slime?.Root != null
                ? (Renderer)fighter.Slime.Root.GetComponent<MeshRenderer>() : fighter.Body;
            if (body == null || !body.enabled || !body.gameObject.activeInHierarchy || body.bounds.size.sqrMagnitude < .01f) return false;
            var p = cam.WorldToViewportPoint(body.bounds.center);
            return (cam.cullingMask & (1 << body.gameObject.layer)) != 0 && p.z > 0 && p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1;
        }

        void EndTrial()
        {
            if ((changing && !waitingForStart) || !inTrial) return;
            if (!trial.IsValid() || !trial.isLoaded) { RestoreWorkspace(); return; }
            SceneManager.SetActiveScene(session.Authoring.gameObject.scene);
            var unload = SceneManager.UnloadSceneAsync(trial);
            if (unload == null) { error = "시험 장면을 닫지 못했습니다. 다시 시도하세요."; return; }
            StopWatching();
            changing = true;
            unload.completed += _ => { if (current == this && inTrial) RestoreWorkspace(); };
        }

        void HideWorkspace()
        {
            camera.enabled = false;
            foreach (var root in session.Authoring.gameObject.scene.GetRootGameObjects())
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                    if (renderer.enabled) { hidden.Add(renderer); renderer.enabled = false; }
        }

        void RestoreWorkspace()
        {
            StopWatching();
            ShowWorkspace();
            expectedStage = null;
            SessionState.EraseBool(OwnsMain);
            changing = inTrial = false;
            trial = default;
        }

        void ShowWorkspace()
        {
            foreach (var renderer in hidden)
                if (renderer != null) renderer.enabled = true;
            hidden.Clear();
            camera.enabled = true;
        }
    }
}
