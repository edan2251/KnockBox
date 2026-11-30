using Knockbox.Game;
using Knockbox.Game.UI;
using NUnit.Framework;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 옵션 개편(2026-11-30): 흔들림·번쩍임 단계, 예전 저장값 읽기, 화면 비율 글자, 화면 모드·해상도의 적용 대기·확인·되돌림.
    /// 사용자 설정(PlayerPrefs)에 쓰는 동작(유지·단계 변경 저장)은 부르지 않는다. 에디터에서 화면 적용은 창을 바꾸지 않는다.
    /// </summary>
    public class OptionsSettingsTests
    {
        [Test]
        public void Levels_ReadStoredValue_OrMapLegacyReduceToLowAndOffToHigh()
        {
            Assert.AreEqual(2, GameSettings.ResolveLevel(2, true), "새 단계가 저장돼 있으면 예전 값보다 우선");
            Assert.AreEqual(0, GameSettings.ResolveLevel(-5, false));
            Assert.AreEqual(GameSettings.MaxLevel, GameSettings.ResolveLevel(9, false));
            Assert.AreEqual(1, GameSettings.ResolveLevel(null, true), "예전 줄이기 켬은 하");
            Assert.AreEqual(GameSettings.MaxLevel, GameSettings.ResolveLevel(null, false), "예전 줄이기 끔은 상(기존 기본)");
        }

        [Test]
        public void DefaultVolume_IsHalf()
        {
            var settings = new GameSettings();
            Assert.AreEqual(.5f, settings.Volume, 1e-5f, "기본 음량 50");
            Assert.AreEqual(.5f, settings.MusicVolume);
            var session = new OptionsSession(settings, null);
            session.SetMusicVolume(0f);
            Assert.IsFalse(settings.SoundIsDefault);
            Assert.AreEqual(.5f, settings.Volume);
            session.SetVolume(1f);
            Assert.AreEqual(0f, settings.MusicVolume);
            settings.ResetSound();
            Assert.AreEqual(.5f, settings.MusicVolume);
            Assert.AreEqual(.5f, settings.Volume, 1e-5f);
            Assert.IsTrue(settings.SoundIsDefault);
        }

        [Test]
        public void Volume_MidpointMatchesPreviousTwentyAndCoversFullRange()
        {
            Assert.Zero(GameSettings.GainAtVolume(-.1f));
            Assert.AreEqual(.2f, GameSettings.GainAtVolume(.5f), .000001f);
            Assert.AreEqual(1f, GameSettings.GainAtVolume(1.1f));
            for (int i = 1; i <= 100; i++)
                Assert.Greater(GameSettings.GainAtVolume(i / 100f), GameSettings.GainAtVolume((i - 1) / 100f));
        }

        [TestCase(0, true, FullScreenMode.Windowed)]
        [TestCase(1, true, FullScreenMode.FullScreenWindow)]
        [TestCase(2, true, FullScreenMode.ExclusiveFullScreen)]
        [TestCase(2, false, FullScreenMode.FullScreenWindow)]
        [TestCase(99, true, FullScreenMode.FullScreenWindow)]
        public void DisplayMode_LegacyOptionsAndPlatformFallback(int stored, bool exclusiveAvailable, FullScreenMode expected)
            => Assert.AreEqual(expected, GameSettings.DecodeDisplayMode(stored, exclusiveAvailable));

        [Test]
        public void DisplayReset_OffersBorderlessAndRestoresPreviousModeOnTimeout()
        {
            var settings = new GameSettings { Width = 1280, Height = 720 };
            var session = new OptionsSession(settings, null);
            foreach (var mode in session.DisplayModes)
            {
                settings.DisplayMode = mode;
                session.Open();
                session.ResetGroup(OptionsGroup.Screen);
                Assert.AreEqual(FullScreenMode.FullScreenWindow, session.PendingMode);
                Assert.AreEqual(mode, settings.DisplayMode);
                session.ApplyDisplay();
                session.ChooseDisplayMode(FullScreenMode.Windowed);
                Assert.AreEqual(FullScreenMode.FullScreenWindow, session.PendingMode);
                Assert.IsTrue(settings.ScreenIsDefault);
                session.Tick(OptionsSession.ConfirmSeconds);
                Assert.AreEqual(mode, settings.DisplayMode);
                Assert.AreEqual(new Vector2Int(1280, 720), settings.DisplaySize);
            }
        }

        [Test]
        public void ShakeScale_MatchesOffLowMidHigh_AndLowEqualsOldReduce()
        {
            Assert.AreEqual(0f, GameSettings.ShakeScaleOf(0));
            Assert.AreEqual(Knockbox.Presentation.CameraRig.ReducedShakeScale, GameSettings.ShakeScaleOf(1), "하 = 예전 흔들림 줄이기(30%)");
            Assert.AreEqual(.6f, GameSettings.ShakeScaleOf(2), 1e-5f);
            Assert.AreEqual(1f, GameSettings.ShakeScaleOf(3));
        }

        [TestCase(1920, 1080, "16:9")] [TestCase(2560, 1440, "16:9")] [TestCase(1366, 768, "16:9")]
        [TestCase(1440, 1080, "4:3")] [TestCase(1920, 1200, "16:10")] [TestCase(2560, 1080, "21:9")]
        [TestCase(3440, 1440, "21:9")] [TestCase(1600, 1024, "25:16")] [TestCase(1280, 1024, "5:4")]
        public void RatioLabel_UsesKnownNamesOrReducedFraction(int w, int h, string expected)
            => Assert.AreEqual(expected, GameSettings.RatioLabel(w, h));

        [Test]
        public void Display_PendingApplyThenTimeout_RevertsToPrevious()
        {
            var settings = new GameSettings { Width = 1920, Height = 1080, DisplayMode = FullScreenMode.FullScreenWindow };
            var session = new OptionsSession(settings, null);
            Assert.IsFalse(session.HasPending);
            session.ChooseSize(new Vector2Int(1440, 1080));
            session.ChooseDisplayMode(FullScreenMode.Windowed);
            Assert.IsTrue(session.HasPending, "고른 값은 적용 전까지 기다린다");
            Assert.AreEqual(1920, settings.Width, "고르기만 해서는 실제 값이 바뀌지 않는다");

            session.ApplyDisplay();
            Assert.IsTrue(session.Confirming);
            Assert.IsFalse(session.HasPending);
            Assert.AreEqual(1440, settings.Width); Assert.AreEqual(FullScreenMode.Windowed, settings.DisplayMode);
            session.ChooseSize(new Vector2Int(1280, 720));
            Assert.AreEqual(new Vector2Int(1440, 1080), session.PendingSize, "확인 중에는 다른 해상도를 고르지 않는다");

            session.Tick(OptionsSession.ConfirmSeconds - .1f);
            Assert.IsTrue(session.Confirming);
            session.Tick(.2f);
            Assert.IsFalse(session.Confirming, "유지하지 않으면 시간이 지나 되돌린다");
            Assert.AreEqual(1920, settings.Width); Assert.AreEqual(1080, settings.Height); Assert.AreEqual(FullScreenMode.FullScreenWindow, settings.DisplayMode);
            Assert.IsFalse(session.HasPending);
        }

        [Test]
        public void Display_CloseWhileConfirming_RevertsAndDropsPending()
        {
            var settings = new GameSettings { Width = 1920, Height = 1080, DisplayMode = FullScreenMode.FullScreenWindow };
            var session = new OptionsSession(settings, null);
            session.ChooseSize(new Vector2Int(1440, 1080));
            session.ApplyDisplay();
            session.Revert();
            Assert.AreEqual(1920, settings.Width, "이전 화면을 누르면 바로 되돌린다");
            session.ChooseSize(new Vector2Int(1440, 1080));
            session.ApplyDisplay();
            session.Close();
            Assert.IsFalse(session.Confirming); Assert.AreEqual(1920, settings.Width, "옵션을 떠나면 확인 중인 화면을 되돌린다");
            session.ChooseSize(new Vector2Int(1440, 1080));
            session.Close();
            Assert.IsFalse(session.HasPending, "적용하지 않은 값은 옵션을 떠나면 버린다");
        }

        [Test]
        public void GroupChanged_FollowsDefaults()
        {
            var settings = new GameSettings();
            var session = new OptionsSession(settings, null);
            Assert.IsFalse(session.GroupChanged(OptionsGroup.Sound));
            Assert.IsFalse(session.GroupChanged(OptionsGroup.Accessibility));
            Assert.IsFalse(session.GroupChanged(OptionsGroup.Screen));
            Assert.IsFalse(session.GroupChanged(OptionsGroup.Controls), "조작은 아직 바꿀 값이 없다");
            settings.Language = 2;
            Assert.IsFalse(session.GroupChanged(OptionsGroup.Screen), "언어는 화면 묶음 밖(기본값 복원과 무관)");
            session.ResetGroup(OptionsGroup.Screen);
            Assert.AreEqual(2, settings.Language, "화면 기본값 복원은 언어를 바꾸지 않는다");
            settings.ResetToDefaults();
            Assert.AreEqual(2, settings.Language, "전체 기본값도 언어를 바꾸지 않는다");
            settings.Volume = .4f; settings.FlashLevel = 1;
            Assert.IsTrue(session.GroupChanged(OptionsGroup.Sound));
            Assert.IsTrue(session.GroupChanged(OptionsGroup.Accessibility));
            session.ChooseDisplayMode(FullScreenMode.Windowed);
            Assert.IsTrue(session.GroupChanged(OptionsGroup.Screen), "적용 대기 중인 화면 값도 바뀐 값으로 본다");
            settings.ResetAccessibility(); settings.ResetSound();
            Assert.IsFalse(session.GroupChanged(OptionsGroup.Sound));
            Assert.IsFalse(session.GroupChanged(OptionsGroup.Accessibility));
        }
    }
}
