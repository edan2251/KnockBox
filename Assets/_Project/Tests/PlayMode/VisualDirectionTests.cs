using System.Collections;
using System.Collections.Generic;
using Knockbox.Game;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Knockbox.Tests.PlayMode
{
    /// <summary>
    /// 대비·광원과 현재 S-182의 선명한 그림자: 테마 3종을 1080p 렌더 텍스처(후처리 포함)로 그려 픽셀로 잰다.
    /// 두 파이터는 Box 가운데 발판 위(x ±1.5, y 6)에 세우고 틱을 진행하지 않는다.
    /// "밝기"는 화면 sRGB 값의 감마 휘도(Rec.601: 0.299R + 0.587G + 0.114B)다. 사용자가 Rounds 캡처에서 잰 비율과 같은 척도.
    /// 그림자는 가운데 발판(x −4~4, 윗면 y 4) 바로 아래(0, 2.5)와 같은 높이의 빛 받는 곳(−6.5, 2.5)을 비교한다.
    /// </summary>
    public class VisualDirectionTests
    {
        const int Width = 1920;
        const int Height = 1080;
        MatchRunner runner;
        MatchPresenter presenter;
        Camera camera;


        static float Linear(float srgb) => srgb <= 0.04045f ? srgb / 12.92f : Mathf.Pow((srgb + 0.055f) / 1.055f, 2.4f);
        static float Luminance(Color c) => 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b);
        static float Contrast(float a, float b) => (Mathf.Max(a, b) + 0.05f) / (Mathf.Min(a, b) + 0.05f);

        /// <summary>카메라를 렌더 텍스처로 한 장 그린다(2026-11-27 Sandbox·시나리오 도구 정리 때 ScenarioPlayer에서 옮김).</summary>
        /// <summary>새 경기의 경기 시작 선택(2026-12-05)을 두 선수가 첫 후보로 마치고 1라운드 Countdown까지 진행한다.</summary>
        static void ResolveOpening(MatchRunner runner)
        {
            for (int i = 0; i < 2000 && runner.World.State.Match.InOpening; i++)
            {
                runner.RequestCardSelection(runner.World.State.Match.Picker, 0);
                runner.StepOnce();
            }
            Assert.IsFalse(runner.World.State.Match.InOpening, "경기 시작 선택을 마침");
        }

        internal static Texture2D RenderCamera(Camera camera, int width, int height)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = rt;
                // 화면비에 맞춘 프레이밍을 렌더 텍스처 크기로 다시 계산한다.
                var rig = camera.GetComponent<CameraRig>();
                if (rig != null)
                    rig.Tick(0f);
                camera.Render();
                RenderTexture.active = rt;
                var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                return texture;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                rt.Release();
                Object.Destroy(rt);
            }
        }
        static float Luma(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        Vector2Int ToPixel(Vector2 world)
        {
            float halfH = camera.orthographicSize;
            float halfW = halfH * Width / Height;
            Vector3 c = camera.transform.position;
            return new Vector2Int(Mathf.RoundToInt((world.x - c.x + halfW) / (2f * halfW) * Width),
                Mathf.RoundToInt((world.y - c.y + halfH) / (2f * halfH) * Height));
        }

        /// <summary>반경 안 픽셀 휘도의 중앙값(먼지 입자 같은 작은 점을 피한다).</summary>
        static float MedianLuminance(Texture2D tex, Vector2Int p, int radius) => Median(tex, p, radius, Luminance);
        static float MedianLuma(Texture2D tex, Vector2Int p, int radius) => Median(tex, p, radius, Luma);

        static float Median(Texture2D tex, Vector2Int p, int radius, System.Func<Color, float> measure)
        {
            var values = new List<float>();
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
                values.Add(measure(tex.GetPixel(p.x + dx, p.y + dy)));
            values.Sort();
            return values[values.Count / 2];
        }

        /// <summary>테두리 벽만 있는 빈 경기장(광원 측정용).</summary>
        static ArenaDef EmptyArena()
        {
            var rows = new System.Text.StringBuilder("name: Empty\n---\n");
            for (int r = 0; r < ArenaDef.ClassicRows; r++)
            {
                for (int c = 0; c < ArenaDef.ClassicColumns; c++)
                {
                    bool border = r == 0 || r == ArenaDef.ClassicRows - 1 || c == 0 || c == ArenaDef.ClassicColumns - 1;
                    rows.Append(border ? '#' : r == ArenaDef.ClassicRows - 2 && c == 3 ? '1' : r == ArenaDef.ClassicRows - 2 && c == ArenaDef.ClassicColumns - 4 ? '2' : '.');
                }
                rows.Append('\n');
            }
            return ArenaFiles.Parse(rows.ToString(), "Empty");
        }






        float PeakLightFromHit(float damage,bool reduced)
        {
            var rig=presenter.CameraRig;rig.ResetEffects();rig.ReduceMotion=reduced;
            var hit=new SimEvent(runner.World.State.Tick,SimEventType.Hit,1,runner.World.State.Fighter1.Position,new Vec2(1,0),damage);
            typeof(MatchPresenter).GetMethod("Consume",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(presenter,new object[]{hit});
            float peak=0;
            for(int i=0;i<480;i++)
            {
                rig.Tick(1f/60);presenter.RenderFrame();
                peak=Mathf.Max(peak,rig.LightOffset.magnitude);
                Assert.Less(Vector2.Distance(presenter.Background.BaseLightPosition+rig.LightOffset,presenter.Background.LightPosition),.00001f);
            }
            Assert.AreEqual(Vector2.zero,rig.LightOffset,"타격이 끝나면 광원 원위치");
            return peak;
        }





        IEnumerator StartLightingPractice(Knockbox.Game.UI.FrontendView view)
        {
            // The fixed sample points below sit under Brawl's center platform. Other rotation maps have open sky there.
            runner.ArenaName = MatchRunner.BrawlArenaName;
            view.Stage.Find(SceneObjectName.Path("Main_and_lobby/Menu/Practice")).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            runner.Running = false;
            Assert.AreEqual(MatchRunner.BrawlArenaName, runner.World.Arena.Name);
            // 연습(2026-11-30 개편)은 연습 자유 공간에서 시작한다. 조명·카운트다운 검사는 대결 시작(P1 준비) 뒤 3·2·1로 한다.
            Assert.IsTrue(runner.World.InPractice);
            Assert.IsTrue(runner.ToggleReady(0));
            runner.StepOnce();
            ResolveOpening(runner);
            Assert.AreEqual(MatchPhase.Countdown, runner.World.State.Match.Phase);
            yield return null;
            foreach (int direction in new[] { -1, 1 })
            {
                Assert.AreEqual(1f, presenter.Background.ShadowAmount(new Vector2(direction * 4, 2)));
                Assert.AreEqual(0f, presenter.Background.ShadowAmount(new Vector2(direction * 8, 2)));
            }
        }

        [UnityTest]
        public IEnumerator MainLightingStaysSteadyFromTheLastCountToGo()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single); yield return null;
            runner = Object.FindFirstObjectByType<MatchRunner>();
            presenter = Object.FindFirstObjectByType<MatchPresenter>(); camera = Camera.main;
            typeof(Knockbox.Game.Online.OnlineMatch).GetMethod("Attach", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);
            yield return null;
            var view = runner.GetComponent<Knockbox.Game.UI.FrontendController>().View;
            yield return StartLightingPractice(view);
            int go = view.IntroRevealTick + CardCollectionRules.RebuildTicks + 3 * CardCollectionRules.CountBeatTicks;
            var terrain = new float[2]; var fighter = new float[2];
            var lit = new float[2, 2]; var shadow = new float[2, 2];
            var texture = presenter.Background.ShadowMaterial.GetTexture("_BackgroundTex");
            for (int frame = 0; frame < 2; frame++)
            {
                runner.World.State.Match.PhaseTick = frame == 0 ? go - 5 : go;
                uint before = runner.World.ComputeChecksum();
                yield return null; yield return new WaitForEndOfFrame();
                var cue = view.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Round_start_cue")).GetComponent<UnityEngine.UI.Text>();
                Assert.AreEqual(frame == 0 ? "1" : "GO", cue.text);
                Assert.AreEqual(Color.white, cue.color);
                Assert.IsTrue(presenter.Background.RoundLightOn);
                Assert.AreEqual(1f, presenter.PreparedWorldBrightness, .0001f);
                Assert.AreEqual(before, runner.World.ComputeChecksum(), "조명과 그림자는 표시만 변경");
                Assert.AreSame(texture, presenter.Background.ShadowMaterial.GetTexture("_BackgroundTex"));
                int visibleMotes=0;
                foreach(var sprite in presenter.Background.GetComponentsInChildren<SpriteRenderer>())
                    if(sprite.name=="Mote" && sprite.enabled && sprite.color.a>.1f)visibleMotes++;
                Assert.Greater(visibleMotes,0,"카운트다운과 GO에 반짝이는 입자가 남음");
                // 실제 GameView를 읽어 화면 전체 덮개에 의한 오염도 검출한다. 영상 촬영은 하지 않는다.
                var pixels = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    terrain[frame] = ScreenLuma(pixels, new Vector2(0, 3.5f));
                    fighter[frame] = ScreenLuma(pixels, (Vector2)presenter.Fighter(0).BodyCenter + new Vector2(-.15f, -.1f));
                    for (int side = 0; side < 2; side++)
                    {
                        float direction = side == 0 ? -1 : 1;
                        lit[frame, side] = ScreenLuma(pixels, new Vector2(direction * 8, 2));
                        shadow[frame, side] = ScreenLuma(pixels, new Vector2(direction * 4, 2));
                    }
                    System.IO.File.WriteAllBytes(PlayModeSceneScope.CapturePath(System.DateTime.Now.ToString("HHmmssfff") + (frame == 0 ? "-round-one.png" : "-round-go.png")), pixels.EncodeToPNG());
                }
                finally { Object.Destroy(pixels); }
            }
            Assert.AreEqual(terrain[0], terrain[1], .005f, "1에서 GO로 바뀔 때 지형 밝기가 일정하다");
            Assert.AreEqual(fighter[0], fighter[1], .005f, "1에서 GO로 바뀔 때 선수 밝기가 일정하다");
            for (int side = 0; side < 2; side++)
            {
                Assert.AreEqual(shadow[0, side], shadow[1, side], .005f, "그림자 영역은 GO에도 같은 어둠 유지");
                Assert.Greater(lit[0, side], shadow[0, side], "맵이 자리 잡으면 빛과 그림자가 구분된다");
                Assert.AreEqual(lit[0, side], lit[1, side], .005f, "빛 받는 배경도 GO에서 밝기가 일정하다");
                TestContext.WriteLine($"GO side {side}: lit {lit[0, side]:F4}->{lit[1, side]:F4}; shadow {shadow[0, side]:F4}->{shadow[1, side]:F4}");
            }
            TestContext.WriteLine($"GO terrain {terrain[0]:F4}->{terrain[1]:F4}; fighter {fighter[0]:F4}->{fighter[1]:F4}");
            LogAssert.NoUnexpectedReceived();
        }


        [UnityTest]
        public IEnumerator MainGoDoesNotBoostLitBackground()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single); yield return null;
            runner = Object.FindFirstObjectByType<MatchRunner>();
            presenter = Object.FindFirstObjectByType<MatchPresenter>(); camera = Camera.main;
            typeof(Knockbox.Game.Online.OnlineMatch).GetMethod("Attach", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);
            yield return null;
            var view = runner.GetComponent<Knockbox.Game.UI.FrontendController>().View;
            yield return StartLightingPractice(view);
            int go = view.IntroRevealTick + CardCollectionRules.RebuildTicks + 3 * CardCollectionRules.CountBeatTicks;
            var lit = new float[4, 2]; var shadow = new float[4, 2]; var terrain = new float[4];
            var offsets = new[] { 0, 6, 12, 20 };
            var motes = new List<SpriteRenderer>();
            foreach (var sprite in presenter.Background.GetComponentsInChildren<SpriteRenderer>())
                if (sprite.name == "Mote") motes.Add(sprite);
            Color[] moteColors = null;
            var texts = view.Points.Root.GetComponentsInChildren<UnityEngine.UI.Text>(true);
            Color[] textColors = null;
            for (int frame = 0; frame < offsets.Length; frame++)
            {
                runner.World.State.Match.PhaseTick = go + offsets[frame];
                uint checksum = runner.World.ComputeChecksum();
                yield return null; yield return new WaitForEndOfFrame();
                Assert.AreEqual(checksum, runner.World.ComputeChecksum(), "장면 밝기는 경기 상태에 쓰지 않는다");
                Assert.AreEqual(0f, presenter.Background.RoundLightPulse, "GO의 배경 밝기 펄스는 0이다");
                Assert.AreEqual(0f, presenter.Background.SurfaceBackground.GetFloat("_LightBoost"));
                Assert.AreEqual(0, presenter.Background.ShadowMaterial.GetFloat("_LightBoost"), "공유 그림자 재질은 밝히지 않는다");
                if (frame == 0)
                {
                    moteColors = new Color[motes.Count];
                    for (int i = 0; i < motes.Count; i++) moteColors[i] = motes[i].color;
                    textColors = new Color[texts.Length];
                    for (int i = 0; i < texts.Length; i++) textColors[i] = texts[i].color;
                }
                else
                {
                    for (int i = 0; i < motes.Count; i++) Assert.AreEqual(moteColors[i], motes[i].color, "입자 밝기 유지");
                    for (int i = 0; i < texts.Length; i++) Assert.AreEqual(textColors[i], texts[i].color, "점수 HUD 밝기 유지");
                }
                var pixels = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    terrain[frame] = ScreenLuma(pixels, new Vector2(0, 3.5f));
                    for (int side = 0; side < 2; side++)
                    {
                        float direction = side == 0 ? -1 : 1;
                        lit[frame, side] = ScreenLuma(pixels, new Vector2(direction * 8, 2));
                        shadow[frame, side] = ScreenLuma(pixels, new Vector2(direction * 4, 2));
                    }
                }
                finally { Object.Destroy(pixels); }
            }
            Assert.Greater(motes.Count, 0); Assert.Greater(texts.Length, 0);
            for (int frame = 0; frame < 4; frame++)
            {
                Assert.AreEqual(terrain[3], terrain[frame], .005f, "GO 동안 지형 밝기 유지");
                for (int side = 0; side < 2; side++)
                {
                    Assert.AreEqual(shadow[3, side], shadow[frame, side], .005f, "실제 그림자 픽셀의 명암 유지");
                    Assert.AreEqual(lit[3, side], lit[frame, side], .005f, "GO 동안 빛 받는 배경의 실제 밝기 유지");
                }
            }
            presenter.Background.SetRoundLight(false);
            presenter.Background.SetRoundLightPulse(0);
            Assert.AreEqual(0, presenter.Background.RoundLightPulse, "소등 중 잔여 플래시 없음");
            presenter.Background.SetRoundLight(true);
            Assert.AreEqual(0, presenter.Background.RoundLightPulse, "다음 라운드에 이전 플래시가 남지 않음");
            LogAssert.NoUnexpectedReceived();
        }

        float ScreenLuma(Texture2D texture, Vector2 world)
        {
            var p = camera.WorldToViewportPoint(world);
            return MedianLuma(texture, new Vector2Int(Mathf.RoundToInt(p.x * texture.width), Mathf.RoundToInt(p.y * texture.height)), 2);
        }

        [UnityTest]
        public IEnumerator ResetBeforeAwakePreservesCameraDepth_AndMainPracticeRendersWorld()
        {
            // 실제 Main에서는 MatchPresenter.Awake가 CameraRig.Awake보다 먼저 올 수 있다.
            var cold = new GameObject("Camera before Awake");
            cold.SetActive(false);
            var original = new Vector3(2, 3, -10);
            cold.transform.localPosition = original;
            cold.AddComponent<Camera>();
            var coldRig = cold.AddComponent<CameraRig>();
            coldRig.ResetEffects();
            Assert.AreEqual(original, cold.transform.localPosition, "Awake 전 Reset이 미초기화 좌표로 카메라를 옮기면 안 됨");
            cold.SetActive(true);
            yield return null;
            coldRig.Tick(0);
            Assert.AreEqual(original, cold.transform.localPosition);
            Object.Destroy(cold);

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            runner = Object.FindFirstObjectByType<MatchRunner>();
            presenter = Object.FindFirstObjectByType<MatchPresenter>();
            camera = Camera.main;
            // 테스트 도중 SceneManager로 로드하면 최초 Play의 RuntimeInitialize 콜백이 재실행되지 않는다.
            typeof(Knockbox.Game.Online.OnlineMatch).GetMethod("Attach", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);
            yield return null;
            var frontend = runner.GetComponent<Knockbox.Game.UI.FrontendController>();
            frontend.View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Main_and_lobby/Menu/Practice")).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            runner.Running = false;
            // 연습(2026-11-30 개편)은 연습 자유 공간에서 시작한다. 대결을 시작해 싸움 단계까지 간다.
            Assert.IsTrue(runner.World.InPractice);
            Assert.IsTrue(runner.ToggleReady(0));
            runner.StepOnce();
            ResolveOpening(runner);
            for (int i = 0; i < 800 && runner.World.State.Match.Phase == MatchPhase.Countdown; i++) runner.StepOnce();
            Assert.AreEqual(MatchPhase.Fighting, runner.World.State.Match.Phase);
            yield return null;
            yield return new WaitForEndOfFrame();
            var point = camera.WorldToViewportPoint(presenter.Fighter(0).BodyCenter);
            Assert.Greater(point.z, camera.nearClipPlane, "Main의 캐릭터/경기장이 카메라 앞에 있어야 함");
            var tex = RenderCamera(camera, Width, Height);
            try
            {
                int bright = 0;
                foreach (var pixel in tex.GetPixels32()) if (Mathf.Max(pixel.r, pixel.g, pixel.b) > 100) bright++;
                Assert.Greater(bright, 10000, "UI 점수만 남은 검은 화면이 아니라 실제 지형/캐릭터가 렌더링됨");
                TestContext.WriteLine($"Main camera depth={camera.transform.position.z}, world pixels above threshold={bright}");
            }
            finally { Object.Destroy(tex); }
            LogAssert.NoUnexpectedReceived();
        }

    }
}
