using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Knockbox.Tests.PlayMode
{
    /// <summary>UI fixtures own an empty runtime scene; a preceding Main test must not leak its camera/audio.</summary>
    internal static class PlayModeSceneScope
    {
        static readonly string artifactRoot=System.IO.Path.Combine("Captures","Automated-"+System.DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+System.Guid.NewGuid().ToString("N"));
        public static string CapturePath(string filename)
        {
            System.IO.Directory.CreateDirectory(artifactRoot);
            return System.IO.Path.Combine(artifactRoot,filename);
        }
        public static System.IDisposable SuspendPointerInput() => new PointerScope();
        sealed class PointerScope : System.IDisposable
        {
            readonly UnityEngine.EventSystems.BaseInputModule module;
            readonly bool wasEnabled;
            public PointerScope()
            {
                module = UnityEngine.EventSystems.EventSystem.current?.currentInputModule;
                wasEnabled = module != null && module.enabled;
                if (module != null) module.enabled = false;
            }
            public void Dispose() { if (module != null) module.enabled = wasEnabled; }
        }
        /// <summary>
        /// 화면 문구를 확인하는 검사는 한국어 원문 기준이다. 사용자가 저장한 언어(PlayerPrefs)와 무관하게, 저장하지 않고 메모리의 설정만 한국어로 맞춘다.
        /// </summary>
        public static void PinKoreanLanguage()
        {
            var controller = Object.FindFirstObjectByType<Knockbox.Game.UI.FrontendController>();
            var field = typeof(Knockbox.Game.UI.FrontendController).GetField("settings", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (controller != null && field?.GetValue(controller) is Knockbox.Game.GameSettings settings) settings.Language = Knockbox.Game.UI.Localization.Korean;
            Knockbox.Game.UI.Localization.SetLanguage(Knockbox.Game.UI.Localization.Korean);
            if (controller != null && controller.View != null) controller.View.ApplyLanguage();
        }

        public static IEnumerator OpenEmpty()
        {
            var previous = new Scene[SceneManager.sceneCount];
            for (int i = 0; i < previous.Length; i++) previous[i] = SceneManager.GetSceneAt(i);
            var scene = SceneManager.CreateScene("UI fixture " + System.Guid.NewGuid().ToString("N"));
            SceneManager.SetActiveScene(scene);
            foreach (var old in previous)
                if (old.IsValid() && old.isLoaded &&
                    (old.name == "Main" || old.name.StartsWith("UI fixture ")))
                    yield return SceneManager.UnloadSceneAsync(old);
            yield return null;
        }
    }
}
