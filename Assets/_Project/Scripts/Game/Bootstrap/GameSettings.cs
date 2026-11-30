using System.Collections.Generic;
using UnityEngine;

namespace Knockbox.Game
{
    /// <summary>
    /// 효과음·배경음 음량, 화면 모드·해상도, 언어, 화면 흔들림·번쩍임 단계를 PlayerPrefs에 저장한다.
    /// 화면 모드·해상도는 옵션의 적용·확인을 거친 뒤에만 SaveDisplay로 저장한다(OptionsSession).
    /// </summary>
    public sealed class GameSettings
    {
        const string Prefix = "Knockbox.Settings.";
        /// <summary>닉네임(2026-11-21 메인 화면): 옵션이 아니라 프로필 값이라 기본값으로 되돌리기에서 지우지 않는다.</summary>
        const string NicknameKey = "Knockbox.Profile.Nickname";
        public const string DefaultNickname = "wombat";
        public const int NicknameMaxLength = 10;
        string nicknameKey = NicknameKeyForBuild(Application.buildGUID);
        /// <summary>효과음. 예전 저장 키 Volume을 그대로 읽는다.</summary>
        public float Volume = DefaultVolume;
        public float MusicVolume = DefaultVolume;
        public const float DefaultVolume = .5f;
        // 기존 선형 눈금 20의 출력이 새 눈금 50이 되도록 한 지수(log(0.2) / log(0.5)).
        public static float GainAtVolume(float value) => Mathf.Pow(Mathf.Clamp01(value), 2.321928f);
        /// <summary>정리된 닉네임. 비어 있으면 자리 이름(P1/P2)을 쓴다.</summary>
        public string Nickname = DefaultNickname;
        public const FullScreenMode DefaultDisplayMode = FullScreenMode.FullScreenWindow;
        public FullScreenMode DisplayMode = DefaultDisplayMode;
        public static bool SupportsExclusiveFullscreen =>
            (Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor)
            && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Vulkan;
        /// <summary>0이면 모니터 기본 해상도.</summary>
        public int Width, Height;
        /// <summary>화면 흔들림·번쩍임 단계: 0 끄기 · 1 하 · 2 중 · 3 상(기본).</summary>
        public int ShakeLevel = MaxLevel, FlashLevel = MaxLevel;
        public const int MaxLevel = 3;
        static readonly float[] ShakeScales = { 0f, .3f, .6f, 1f };
        public static float ShakeScaleOf(int level) => ShakeScales[Mathf.Clamp(level, 0, MaxLevel)];
        /// <summary>언어 번호(Languages 순서, Localization.Languages가 정한다). 저장은 언어 코드로 한다.</summary>
        public int Language;
        public static readonly string[] Languages = Knockbox.Game.UI.Localization.Names(); // 언어 목록은 Localization.Languages 한 곳에서 정한다
        static readonly string[] LanguageCodes = Knockbox.Game.UI.Localization.Codes();

        public static GameSettings Load() => LoadForBuild(Application.buildGUID);

        // buildGUID가 있으면 해당 빌드의 이름을 읽고, 빈 값이면 공통 프로필 키를 사용한다.
        static string NicknameKeyForBuild(string buildGuid) => string.IsNullOrEmpty(buildGuid) ? NicknameKey : NicknameKey + "." + buildGuid;

        static GameSettings LoadForBuild(string buildGuid) => new GameSettings
        {
            nicknameKey = NicknameKeyForBuild(buildGuid),
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "Volume", DefaultVolume)),
            MusicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "MusicVolume", DefaultVolume)),
            DisplayMode = DecodeDisplayMode(PlayerPrefs.GetInt(Prefix + "Fullscreen", 1), SupportsExclusiveFullscreen),
            Width = PlayerPrefs.GetInt(Prefix + "Width", 0),
            Height = PlayerPrefs.GetInt(Prefix + "Height", 0),
            ShakeLevel = LoadLevel("ShakeLevel", "ReduceShake"),
            FlashLevel = LoadLevel("FlashLevel", "ReduceFlash"),
            Language = Mathf.Max(0, System.Array.IndexOf(LanguageCodes, PlayerPrefs.GetString(Prefix + "Language", LanguageCodes[0]))),
            Nickname = CleanNickname(PlayerPrefs.GetString(NicknameKeyForBuild(buildGuid), DefaultNickname)),
        };

        /// <summary>단계 값. 예전 저장값(줄이기 켬/끔)만 있으면 켬은 하, 끔은 상으로 읽는다(예전 키는 지우지 않는다).</summary>
        static int LoadLevel(string key, string legacyKey)
            => ResolveLevel(PlayerPrefs.HasKey(Prefix + key) ? PlayerPrefs.GetInt(Prefix + key, MaxLevel) : (int?)null,
                PlayerPrefs.GetInt(Prefix + legacyKey, 0) != 0);

        /// <summary>저장된 단계가 있으면 그 값(범위 안으로), 없으면 예전 줄이기 켬 → 하, 끔 → 상.</summary>
        public static int ResolveLevel(int? stored, bool legacyReduce)
            => stored.HasValue ? Mathf.Clamp(stored.Value, 0, MaxLevel) : legacyReduce ? 1 : MaxLevel;

        // 기존 Fullscreen 키 0·1의 실제 창 동작을 보존한다. 새 독점 전체 화면은 2로 저장한다.
        public static FullScreenMode DecodeDisplayMode(int stored, bool supportsExclusive) => stored switch
        {
            0 => FullScreenMode.Windowed,
            2 when supportsExclusive => FullScreenMode.ExclusiveFullScreen,
            _ => DefaultDisplayMode
        };

        /// <summary>
        /// 화면에 그대로 써도 되는 닉네임으로 정리한다(입력·저장값·상대가 보낸 값 공통): 글자·숫자·공백과 몇 가지 기호만 남기고
        /// (서식 태그·줄바꿈·이모지처럼 글꼴에 없는 문자는 뺀다) 연속 공백을 하나로, 앞뒤 공백을 지운 뒤 최대 길이로 자른다.
        /// </summary>
        public static string CleanNickname(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new System.Text.StringBuilder(NicknameMaxLength);
            bool space = false;
            foreach (char c in raw)
            {
                if (sb.Length >= NicknameMaxLength) break;
                if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
                bool keep = !char.IsSurrogate(c) && (char.IsLetterOrDigit(c) || "-_.!?~♥".IndexOf(c) >= 0);
                if (!keep) continue;
                if (space && sb.Length < NicknameMaxLength - 1) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>화면에 쓰는 이름: 닉네임이 비어 있으면 자리 이름(P1/P2).</summary>
        public static string DisplayName(string nickname, int slot) => string.IsNullOrEmpty(nickname) ? SlotName(slot) : nickname;

        static readonly string[] SlotNames = { "P1", "P2" };
        /// <summary>자리 이름(P1/P2). 매 프레임 쓰므로 미리 만든 글자를 돌려준다.</summary>
        public static string SlotName(int slot) => SlotNames[slot == 1 ? 1 : 0];

        /// <summary>닉네임만 바꿔 저장한다(옵션 값은 건드리지 않는다).</summary>
        public void SaveNickname(string value)
        {
            Nickname = CleanNickname(value);
            PlayerPrefs.SetString(nicknameKey, Nickname);
            PlayerPrefs.Save();
        }

        /// <summary>옵션 전체를 기본값으로(닉네임·언어는 사람이 고른 값이라 그대로). 묶음별 기본값 복원은 아래 메서드.</summary>
        public void ResetToDefaults() { ResetScreen(); ResetSound(); ResetAccessibility(); }
        /// <summary>화면 묶음 기본값은 테두리 없는 창과 모니터 기본 해상도다.</summary>
        public void ResetScreen() { DisplayMode = DefaultDisplayMode; Width = Height = 0; }
        public void ResetSound() => Volume = MusicVolume = DefaultVolume;
        public void ResetAccessibility() => ShakeLevel = FlashLevel = MaxLevel;
        public bool ScreenIsDefault => DisplayMode == DefaultDisplayMode && Width == 0 && Height == 0;
        public bool SoundIsDefault => Mathf.Approximately(Volume, DefaultVolume) && Mathf.Approximately(MusicVolume, DefaultVolume);
        public bool AccessibilityIsDefault => ShakeLevel == MaxLevel && FlashLevel == MaxLevel;

        /// <summary>화면 모드·해상도를 뺀 값을 저장한다(바로 적용되는 옵션).</summary>
        public void Save()
        {
            PlayerPrefs.SetFloat(Prefix + "Volume", Volume);
            PlayerPrefs.SetFloat(Prefix + "MusicVolume", MusicVolume);
            PlayerPrefs.SetInt(Prefix + "ShakeLevel", ShakeLevel);
            PlayerPrefs.SetInt(Prefix + "FlashLevel", FlashLevel);
            PlayerPrefs.SetString(Prefix + "Language", LanguageCodes[Mathf.Clamp(Language, 0, LanguageCodes.Length - 1)]);
            PlayerPrefs.Save();
        }

        /// <summary>화면 모드·해상도 저장(적용 뒤 새 화면을 유지했을 때만).</summary>
        public void SaveDisplay()
        {
            int mode = DisplayMode switch { FullScreenMode.Windowed => 0, FullScreenMode.ExclusiveFullScreen => 2, _ => 1 };
            PlayerPrefs.SetInt(Prefix + "Fullscreen", mode);
            PlayerPrefs.SetInt(Prefix + "Width", Width);
            PlayerPrefs.SetInt(Prefix + "Height", Height);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// 소리는 채널별 음량, 흔들림은 카메라 흔들림 배율, 번쩍임은 KO 화면 섬광·색수차·빛 번짐.
        /// 화면 모드·해상도는 ApplyDisplay.
        /// </summary>
        public void Apply(MatchPresenter presenter)
        {
            AudioListener.volume = 1f;
            ApplyEffects(presenter);
            ApplyDisplay();
        }

        public void ApplyEffects(MatchPresenter presenter)
        {
            if (presenter == null) return;
            presenter.SfxPlayer?.SetVolume(GainAtVolume(Volume));
            presenter.Music?.SetVolume(GainAtVolume(MusicVolume));
            if (presenter.CameraRig != null) presenter.CameraRig.ShakeScale = ShakeScaleOf(ShakeLevel);
            presenter.ShakeLevel = ShakeLevel;
            presenter.FlashLevel = FlashLevel;
        }

        /// <summary>창 크기·모드를 바꾼다. 에디터에서는 창 크기를 바꾸지 않는다.</summary>
        public void ApplyDisplay()
        {
            if (Application.isEditor) return;
            var desktop = NativeSize; // 독점 모드가 운영체제 해상도를 바꾸기 전에 기억한다.
            var size = Width > 0 && Height > 0 ? new Vector2Int(Width, Height) : desktop;
            Screen.SetResolution(size.x, size.y, DisplayMode);
        }

        /// <summary>실제로 쓸 해상도(0이면 모니터 기본).</summary>
        public Vector2Int DisplaySize => Width > 0 && Height > 0 ? new Vector2Int(Width, Height) : NativeSize;
        static Vector2Int desktopSize;
        public static Vector2Int NativeSize
        {
            get
            {
                if (desktopSize == Vector2Int.zero || Screen.fullScreenMode != FullScreenMode.ExclusiveFullScreen)
                {
                    var resolution = Screen.currentResolution;
                    desktopSize = new Vector2Int(resolution.width, resolution.height);
                }
                return desktopSize;
            }
        }

        /// <summary>옵션 목록에 보일 해상도: 모니터가 알려 주는 크기(가로 1024 이상, 중복 없음)와 지금 크기, 큰 것부터.</summary>
        public List<Vector2Int> Resolutions()
        {
            var list = new List<Vector2Int>();
            foreach (var r in Screen.resolutions)
            {
                var size = new Vector2Int(r.width, r.height);
                if (size.x >= 1024 && !list.Contains(size)) list.Add(size);
            }
            foreach (var size in new[] { NativeSize, DisplaySize })
                if (size.x > 0 && size.y > 0 && !list.Contains(size)) list.Add(size);
            list.Sort((a, b) => a.x != b.x ? b.x.CompareTo(a.x) : b.y.CompareTo(a.y));
            return list;
        }

        /// <summary>화면 비율 글자(16:9, 16:10, 4:3, 21:9 …). 알려진 비율에 2% 안으로 가까우면 그 이름, 아니면 약분한 값.</summary>
        public static string RatioLabel(int width, int height)
        {
            if (width <= 0 || height <= 0) return "";
            float r = width / (float)height;
            foreach (var (name, value) in KnownRatios)
                if (Mathf.Abs(r / value - 1f) < .02f) return name;
            int a = width, b = height;
            while (b != 0) { int t = a % b; a = b; b = t; }
            return width / a + ":" + height / a;
        }

        static readonly (string, float)[] KnownRatios =
        {
            ("16:9", 16f / 9f), ("16:10", 1.6f), ("4:3", 4f / 3f), ("5:4", 1.25f), ("3:2", 1.5f), ("21:9", 64f / 27f), ("32:9", 32f / 9f),
        };
    }
}
