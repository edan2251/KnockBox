using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Knockbox.Game.UI
{
    public enum OptionsGroup { Screen, Sound, Accessibility, Controls }

    /// <summary>
    /// 옵션 화면 한 번 동안의 값 변경(2026-11-30 옵션 개편). 소리·접근성·언어는 고르는 즉시 적용·저장하고,
    /// 화면 모드·해상도는 고른 값을 기다리게 둔 뒤 적용 → 10초 안에 유지하지 않으면 이전 값으로 되돌린다.
    /// GameSettings는 저장·적용만, FrontendView는 그림만 맡도록 그 사이의 대기·확인 상태를 여기서 가진다.
    /// </summary>
    public sealed class OptionsSession
    {
        public const float ConfirmSeconds = 10f;
        const float SaveDelaySeconds = .4f;
        readonly GameSettings settings;
        readonly MatchPresenter presenter;
        bool pendingNative, saveDirty;
        FullScreenMode keptMode;
        int keptWidth, keptHeight;
        float saveAt;

        public OptionsSession(GameSettings settings, MatchPresenter presenter)
        {
            this.settings = settings;
            this.presenter = presenter;
            Resolutions = settings.Resolutions();
            CancelPending();
        }

        public GameSettings Settings => settings;
        public List<Vector2Int> Resolutions { get; private set; }
        public IReadOnlyList<FullScreenMode> DisplayModes { get; } = GameSettings.SupportsExclusiveFullscreen
            ? new[] { FullScreenMode.ExclusiveFullScreen, FullScreenMode.FullScreenWindow, FullScreenMode.Windowed }
            : new[] { FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };
        public FullScreenMode PendingMode { get; private set; }
        public Vector2Int PendingSize { get; private set; }
        /// <summary>적용한 새 화면을 유지할지 묻는 중.</summary>
        public bool Confirming { get; private set; }
        public float ConfirmLeft { get; private set; }

        /// <summary>적용하지 않은 화면 모드·해상도가 있다(적용 버튼을 보인다).</summary>
        public bool HasPending => !Confirming && (PendingMode != settings.DisplayMode || PendingSize != settings.DisplaySize
            || (pendingNative && (settings.Width != 0 || settings.Height != 0)));

        public void Open()
        {
            Close();
            Resolutions = settings.Resolutions();
            CancelPending();
        }

        /// <summary>옵션을 떠날 때: 확인 중이면 이전 화면으로, 적용 안 한 값은 버리고, 미뤄 둔 저장을 끝낸다.</summary>
        public void Close()
        {
            Revert();
            CancelPending();
            FlushSave();
        }

        public void ChooseDisplayMode(FullScreenMode mode)
        {
            if (!Confirming && DisplayModes.Contains(mode)) PendingMode = mode;
        }

        public void ChooseSize(Vector2Int size)
        {
            if (Confirming) return;
            PendingSize = size;
            pendingNative = false;
        }

        public void CancelPending()
        {
            PendingMode = settings.DisplayMode;
            PendingSize = settings.DisplaySize;
            pendingNative = false;
        }

        public void ApplyDisplay()
        {
            if (!HasPending) return;
            keptMode = settings.DisplayMode; keptWidth = settings.Width; keptHeight = settings.Height;
            settings.DisplayMode = PendingMode;
            if (pendingNative) settings.Width = settings.Height = 0;
            else if (PendingSize != settings.DisplaySize) { settings.Width = PendingSize.x; settings.Height = PendingSize.y; }
            settings.ApplyDisplay();
            Confirming = true;
            ConfirmLeft = ConfirmSeconds;
        }

        public void Keep()
        {
            if (!Confirming) return;
            Confirming = false;
            settings.SaveDisplay();
            CancelPending();
        }

        public void Revert()
        {
            if (!Confirming) return;
            Confirming = false;
            settings.DisplayMode = keptMode; settings.Width = keptWidth; settings.Height = keptHeight;
            settings.ApplyDisplay();
            CancelPending();
        }

        public void Tick(float dt)
        {
            if (Confirming)
            {
                ConfirmLeft -= dt;
                if (ConfirmLeft <= 0f) Revert();
            }
            if (saveDirty && Time.unscaledTime >= saveAt) FlushSave();
        }

        public void SetVolume(float value) { settings.Volume = Mathf.Clamp01(value); Changed(true); }
        public void SetMusicVolume(float value) { settings.MusicVolume = Mathf.Clamp01(value); Changed(true); }
        public void SetShake(int level) { settings.ShakeLevel = Mathf.Clamp(level, 0, GameSettings.MaxLevel); Changed(false); }
        public void SetFlash(int level) { settings.FlashLevel = Mathf.Clamp(level, 0, GameSettings.MaxLevel); Changed(false); }
        public void SetLanguage(int index) { settings.Language = Mathf.Clamp(index, 0, GameSettings.Languages.Length - 1); Changed(false); }

        /// <summary>바뀐 값이 있어 기본값 복원을 누를 수 있는 묶음인지(화면은 적용 대기 중인 값도 본다).</summary>
        public bool GroupChanged(OptionsGroup group)
        {
            switch (group)
            {
                case OptionsGroup.Screen:
                    bool defaultSize = pendingNative || (settings.Width == 0 && settings.Height == 0 && PendingSize == settings.DisplaySize);
                    return !(PendingMode == GameSettings.DefaultDisplayMode && defaultSize) || Confirming;
                case OptionsGroup.Sound: return !settings.SoundIsDefault;
                case OptionsGroup.Accessibility: return !settings.AccessibilityIsDefault;
                default: return false;
            }
        }

        /// <summary>묶음 기본값 복원. 화면 모드·해상도는 적용을 기다리는 값으로 둔다(실제 창은 적용해야 바뀐다). 언어는 묶음 밖이라 바꾸지 않는다.</summary>
        public void ResetGroup(OptionsGroup group)
        {
            switch (group)
            {
                case OptionsGroup.Screen:
                    Revert();
                    PendingMode = GameSettings.DefaultDisplayMode; PendingSize = GameSettings.NativeSize; pendingNative = true;
                    break;
                case OptionsGroup.Sound: settings.ResetSound(); Changed(false); break;
                case OptionsGroup.Accessibility: settings.ResetAccessibility(); Changed(false); break;
            }
        }

        // 슬라이더를 끄는 동안은 저장을 조금 미룬다(매 프레임 PlayerPrefs를 쓰지 않게).
        void Changed(bool deferSave)
        {
            settings.ApplyEffects(presenter);
            saveDirty = true;
            saveAt = Time.unscaledTime + (deferSave ? SaveDelaySeconds : 0f);
            if (!deferSave) FlushSave();
        }

        internal void FlushSave()
        {
            if (!saveDirty) return;
            saveDirty = false;
            settings.Save();
        }
    }
}
