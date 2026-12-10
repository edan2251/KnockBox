using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Knockbox.Game;
using Knockbox.Game.Cards;
using Knockbox.Game.UI;
using UnityEngine;

namespace Knockbox.Trailer
{
    // Loaded only in the archived capture player. The game's saved preferences are left alone.
    [DefaultExecutionOrder(200)]
    public sealed class TrailerLanguage : MonoBehaviour
    {
        [Serializable]
        sealed class OutputLocation
        {
            public string output = "";
            public bool ceremony = false;
            public int captureFrom = 0;
        }

        [Serializable] sealed class CopyTable { public LanguageCopy[] languages = null; }
        [Serializable] sealed class LanguageCopy { public string code = ""; public CardCopy[] cards = null; }
        [Serializable] sealed class CardCopy
        {
            public int id = 0;
            public string description = "";
            public string[] effects = null;
            public string[] upgrade = null;
        }

        string languageCode;
        string receiptPath;
        bool nativeUi;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void Boot()
        {
            string code = Environment.GetEnvironmentVariable("KNOCKBOX_CAPTURE_LANGUAGE");
            string[] args = Environment.GetCommandLineArgs();
            int take = Array.IndexOf(args, "-knockbox-take");
            if (string.IsNullOrEmpty(code) || take < 0 || take + 1 >= args.Length) return;
            try
            {
                var location = JsonUtility.FromJson<OutputLocation>(File.ReadAllText(args[take + 1]));
                var obj = new GameObject("Trailer_Language");
                var capture = obj.AddComponent<TrailerLanguage>();
                capture.languageCode = code;
                capture.nativeUi = location.ceremony;
                capture.receiptPath = Path.Combine(location.output, "capture-language.txt");
                var cameraTape = Environment.GetEnvironmentVariable("KNOCKBOX_CAPTURE_CAMERA");
                if (!string.IsNullOrEmpty(cameraTape))
                    obj.AddComponent<TrailerCameraReplay>().Load(cameraTape, location.output, location.captureFrom);
            }
            catch (Exception failure) { Debug.LogException(failure); Application.Quit(2); }
        }

        IEnumerator Start()
        {
            yield return null;
            try
            {
                int index = Array.IndexOf(Localization.Codes(), languageCode);
                if (index < 0) throw new InvalidDataException("Unknown capture language: " + languageCode);
                var controller = FindFirstObjectByType<FrontendController>(FindObjectsInactive.Include);
                if (controller != null && controller.isActiveAndEnabled)
                {
                    // The frontend checks this in-memory field every update, as in the game's PlayMode tests.
                    var field = typeof(FrontendController).GetField("settings", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (field?.GetValue(controller) is GameSettings settings)
                    {
                        settings.Language = index;
                        settings.Nickname = GameSettings.DefaultNickname;
                        if (controller.View != null) controller.View.Nickname = settings.Nickname;
                    }
                    else if (controller.View != null)
                        throw new InvalidOperationException("The current build has no frontend settings.");
                }
                Localization.SetLanguage(index);
                string requestedCopy = Environment.GetEnvironmentVariable("KNOCKBOX_CAPTURE_TEXT");
                bool replaceCopy = nativeUi && index != Localization.Korean && !string.IsNullOrEmpty(requestedCopy);
                if (replaceCopy) ApplyCardCopy(requestedCopy);
                if (controller != null && controller.View != null) controller.View.ApplyLanguage();
                if (replaceCopy && (languageCode == "ja" || languageCode == "zh-Hans") && controller?.View != null)
                    StartCoroutine(BindCardFonts(controller));
                File.WriteAllText(receiptPath, Localization.Current.Code);
            }
            catch (Exception failure) { Debug.LogException(failure); Application.Quit(2); }
        }

        void ApplyCardCopy(string path)
        {
            var table = JsonUtility.FromJson<CopyTable>(File.ReadAllText(path));
            var entry = Array.Find(table.languages, item => item.code == languageCode);
            if (entry == null) throw new InvalidDataException("Missing trailer text for " + languageCode);
            int updated = 0;
            foreach (var catalog in Resources.FindObjectsOfTypeAll<CardFaceCatalog>())
            {
                if (!(catalog.Faces is CardFace[] faces)) continue;
                for (int i = 0; i < faces.Length; i++)
                {
                    int id = faces[i].cardId;
                    var copy = Array.Find(entry.cards, row => row.id == id);
                    if (copy == null) continue;
                    faces[i].description = copy.description;
                    SetLines(faces[i].effects, copy.effects);
                    SetLines(faces[i].upgradeEffects, copy.upgrade);
                    updated++;
                }
            }
            if (updated < entry.cards.Length) throw new InvalidDataException("The capture player's card catalog differs.");
        }

        static void SetLines(CardEffectLine[] lines, string[] text)
        {
            if ((lines?.Length ?? 0) != text.Length) throw new InvalidDataException("Unexpected card effect count.");
            for (int i = 0; i < text.Length; i++) lines[i].text = text[i];
        }

        IEnumerator BindCardFonts(FrontendController controller)
        {
            while (controller != null)
            {
                var monoliths = FindObjectsByType<MonolithView>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                if (monoliths.Length >= 3 && Array.TrueForAll(monoliths, item => item.Title != null))
                {
                    foreach (var item in monoliths)
                    {
                        Localization.BindFont(item.Title, controller.View.Theme);
                        Localization.BindFont(item.Description, controller.View.Theme);
                        for (int i = 0; i < CardFaceCatalog.EffectMaxLines; i++)
                            Localization.BindFont(item.Effect(i), controller.View.Theme);
                    }
                    yield break;
                }
                yield return null;
            }
        }
    }

    // Apply the recorded optical pose after the capture rig's native LateUpdate and before rendering.
    [DefaultExecutionOrder(31990)]
    public sealed class TrailerCameraReplay : MonoBehaviour
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static readonly BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        readonly Dictionary<int, Vector3> poses = new Dictionary<int, Vector3>();
        readonly FieldInfo frameField = typeof(TrailerTake).GetField("frame", Fields);
        readonly FieldInfo exposureField = typeof(TrailerTake).GetField("exposure", Fields);
        readonly FieldInfo cameraField = typeof(TrailerTake).GetField("cameraToRecord", Fields);
        TrailerTake take;
        StreamWriter log;
        int first, previous = -1;

        public void Load(string path, string output, int firstFrame)
        {
            first = firstFrame;
            using (var input = File.OpenText(path))
            {
                var header = input.ReadLine().Split(',');
                int media = Array.IndexOf(header, "mediaFrame"), x = Array.IndexOf(header, "x");
                int y = Array.IndexOf(header, "y"), size = Array.IndexOf(header, "halfHeight");
                string row;
                while ((row = input.ReadLine()) != null)
                {
                    var values = row.Split(',');
                    poses.Add(int.Parse(values[media], Invariant), new Vector3(float.Parse(values[x], Invariant),
                              float.Parse(values[y], Invariant), float.Parse(values[size], Invariant)));
                }
            }
            log = new StreamWriter(Path.Combine(output, "applied-camera.csv")) { AutoFlush = true };
            log.WriteLine("frame,mediaFrame,x,y,halfHeight");
        }

        void LateUpdate()
        {
            if (take == null) take = Array.Find(Resources.FindObjectsOfTypeAll<TrailerTake>(),
                                                candidate => candidate.gameObject.scene.IsValid());
            if (take == null) return;
            int frame = (int)frameField.GetValue(take), exposure = (int)exposureField.GetValue(take);
            if (frame < 0 || !poses.TryGetValue(exposure, out var pose)) return;
            var camera = (Camera)cameraField.GetValue(take);
            if (camera == null) return;
            camera.transform.position = new Vector3(pose.x, pose.y, camera.transform.position.z);
            camera.orthographicSize = pose.z;
            if (frame < first || exposure == previous) return;
            previous = exposure;
            var actual = camera.transform.position;
            log.WriteLine(string.Format(Invariant, "{0},{1},{2:R},{3:R},{4:R}",
                          frame, exposure, actual.x, actual.y, camera.orthographicSize));
        }

        void OnDestroy() => log?.Dispose();
    }
}
