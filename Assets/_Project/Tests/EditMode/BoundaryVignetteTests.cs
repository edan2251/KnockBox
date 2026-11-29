using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 살아 있는 경계 비네트(2026-11-28 사용자 선택 A + E, 도트 게임 방식): 움직이지 않는 단계 띠, 팔레트 순환 파동, 사건 파동·물결, 위험 반응, 반짝이는 도트.
    /// 표시 전용이라 시뮬레이션 없이 BoundaryView만 확인한다. 36 × 20 경계 맵이라 비네트 안쪽 면은 ±17 × ±9다.
    /// </summary>
    public class BoundaryVignetteTests
    {
        const float Dt = 1f / 60f;
        GameObject root;
        PaletteAsset palette;
        ShapeLibrary shapes;
        BoundaryView view;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("BoundaryVignetteTest");
            palette = ScriptableObject.CreateInstance<PaletteAsset>();
            shapes = ScriptableObject.CreateInstance<ShapeLibrary>();
            view = root.AddComponent<BoundaryView>();
            view.Setup(palette, shapes);
            view.SetArena(new ArenaDef("vignette_test", 36, 20, true,
                new[] { new ArenaBox(TerrainKind.Solid, -4f, -9f, 4f, -6f) }, new Vec2(-1f, -6f), new Vec2(1f, -6f)));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(palette);
            Object.DestroyImmediate(shapes);
        }

        void Frame(Vector2 body0, Vector2 body1, float dt = Dt) => Frame(body0, body1, Vector2.zero, Vector2.zero, dt);

        void Frame(Vector2 body0, Vector2 body1, Vector2 velocity0, Vector2 velocity1, float dt = Dt)
        {
            view.Render(body0, body1, 0.45f, velocity0, velocity1);
            view.Tick(dt);
        }

        void Idle(float seconds)
        {
            for (float t = 0f; t < seconds; t += Dt) Frame(new Vector2(-2f, -3f), new Vector2(2f, -3f));
        }

        int At(float x, float y) => view.NearestVignetteSample(new Vector2(x, y));

        [Test]
        public void ViewportFrame_ContinuesTheVignetteThroughTheOuter21Pixels()
        {
            Idle(Dt);
            int right = At(17f, 0f), top = At(0f, 9f);
            int outside = BoundaryView.Bands - 1;
            var rightEdge = view.BandOuter(right, outside - 1);
            var topEdge = view.BandOuter(top, outside - 1);

            var views = new[]
            {
                (new Vector2(160f / 9f, 10f), new Vector2Int(1920, 1080)),
                (new Vector2(18.133333f, 10.2f), new Vector2Int(1920, 1080)),
                (new Vector2(23f, 10f), new Vector2Int(2300, 1000)),
                (new Vector2(17.5f, 13.125f), new Vector2Int(1440, 1080))
            };
            foreach (var (halfSize, pixels) in views)
            {
                view.SetViewport(halfSize, pixels);
                Idle(Dt);
                float xPixelsPerUnit = pixels.x / (2f * halfSize.x);
                float yPixelsPerUnit = pixels.y / (2f * halfSize.y);
                float rightWidth = Mathf.Max(0f, halfSize.x - view.BandInner(right, outside).x) * xPixelsPerUnit;
                float topWidth = Mathf.Max(0f, halfSize.y - view.BandInner(top, outside).y) * yPixelsPerUnit;
                float available = Mathf.Min((halfSize.x - rightEdge.x) * xPixelsPerUnit, (halfSize.y - topEdge.y) * yPixelsPerUnit);
                float expected = Mathf.Clamp(available, 0f, 21f);
                Assert.AreEqual(expected, rightWidth, 1e-4f);
                Assert.AreEqual(expected, topWidth, 1e-4f);
                Assert.AreEqual(rightEdge, view.BandOuter(right, outside - 1));
                Assert.AreEqual(topEdge, view.BandOuter(top, outside - 1));
                Assert.AreEqual(expected, (view.BandOuter(right, outside).x - view.BandInner(right, outside).x) * xPixelsPerUnit, 1e-4f);
                Assert.AreEqual(expected, (view.BandOuter(top, outside).y - view.BandInner(top, outside).y) * yPixelsPerUnit, 1e-4f);
                if (expected > 0f)
                {
                    foreach (int sample in new[] { right, top })
                    {
                        var start = view.BandOuter(sample, outside - 1);
                        float bridge = Vector2.Distance(start, view.BandInner(sample, outside));
                        float depth = Vector2.Distance(start, view.BandOuter(sample, outside));
                        var expectedColor = Color.Lerp(view.BandOuterColor(sample, outside - 1),
                            view.BandOuterColor(sample, outside), bridge / depth);
                        var joinColor = view.BandColor(sample, outside);
                        Assert.AreEqual(0f, RgbDistance(expectedColor, joinColor), 1e-5f, "여분과 21px 구간의 색이 이어진다");
                        Assert.AreEqual(expectedColor.a, joinColor.a, 1e-5f, "두 구간의 진하기 경사가 이어진다");
                    }
                }
            }

            var transitionView = new Vector2(18.5f, 10.8f);
            view.SetViewport(transitionView, new Vector2Int(1850, 1080));
            view.SetEntrance(.02f);
            float scale = view.transform.Find("Boundary_Vignette").localScale.x;
            Assert.AreEqual(transitionView.x - scale * view.BandInner(right, outside).x,
                transitionView.y - scale * view.BandInner(top, outside).y, 1e-4f);
            view.SetEntrance(0f);
            view.SetViewport(Vector2.zero, Vector2Int.zero);
            Assert.AreEqual(rightEdge, view.BandInner(right, outside));
            Assert.AreEqual(topEdge, view.BandInner(top, outside));
        }

        /// <summary>안쪽 면(±17 × ±9) 바깥으로 나간 거리.</summary>
        static float Outside(Vector2 p) => Mathf.Max(Mathf.Abs(p.x) - 17f, Mathf.Abs(p.y) - 9f);

        static float RgbDistance(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);

        [Test]
        public void Beat_SweepsInwardOnce_ThenAllBandsEaseTogether()
        {
            Idle(Dt);
            int right = At(17f, 0f);
            var rest = new float[BoundaryView.Bands];
            for (int band = 0; band < rest.Length; band++) rest[band] = view.BandOuterColor(right, band).a;
            view.SetEntrance(1f);
            view.SetEntrance(0f);
            for (int front = rest.Length - 1; front >= 0; front--)
            {
                view.Tick(front == rest.Length - 1 ? 0f : .052f);
                for (int band = 0; band < rest.Length; band++)
                {
                    float alpha = view.BandOuterColor(right, band).a;
                    if (band < front)
                        Assert.AreEqual(rest[band], alpha, 1e-5f);
                    else
                        Assert.Greater(alpha, rest[band]);
                }
            }

            var peak = new float[BoundaryView.Bands];
            for (int band = 0; band < peak.Length; band++)
                peak[band] = view.BandOuterColor(right, band).a;
            void CheckRelease(float strength)
            {
                for (int band = 0; band < peak.Length; band++)
                    Assert.AreEqual(Mathf.Lerp(rest[band], peak[band], strength), view.BandOuterColor(right, band).a, 1e-5f);
            }
            view.Tick(.082f);
            CheckRelease(.6f);
            view.Tick(.10f);
            CheckRelease(.3f);
            view.Tick(.13f);
            CheckRelease(0f);
        }

        [Test]
        public void Beat_IgnoresTheAbsentSeat_AndFinishesBeforeTheNextFastBeat()
        {
            view.Render(Vector2.zero, new Vector2(0f, -10000f), .45f, Vector2.zero, Vector2.zero, absentSlot: 1);
            view.Tick(0f);
            Assert.AreEqual(BoundaryView.BeatSlowPeriod, view.BeatPeriod);

            int right = At(17f, 0f);
            float rest = view.BandColor(right, 0).a;
            view.SetMatchTension(1f);
            view.Render(Vector2.zero, new Vector2(0f, -10000f), .45f, Vector2.zero, Vector2.zero, absentSlot: 1);
            Assert.AreEqual(BoundaryView.BeatFastPeriod, view.BeatPeriod);
            view.SetEntrance(1f);
            view.SetEntrance(0f);
            view.Tick(.20f);
            Assert.Greater(view.BandColor(right, 0).a, rest);
            view.Tick(.26f);
            Assert.AreEqual(rest, view.BandColor(right, 0).a, 1e-5f, "0.45초 뒤 모든 띠가 풀려 다음 빠른 박까지 쉰다");
        }

        [Test]
        public void Vignette_StartsAtTheBorderCellsInnerFace_InSteppedBandsThatNeverMove()
        {
            view.ReduceMotion = true; // 평소 파동이 단 진하기를 잠깐 바꾸므로 쉬는 모양을 본다.
            Idle(Dt);
            Assert.IsTrue(view.VignetteVisible);
            int right = At(17f, 0f);
            Assert.AreEqual(17f, view.BandInner(right, 0).x, 1e-4f, "안쪽 가장자리 = 테두리 칸 안쪽 면");
            var mesh = view.transform.Find("Boundary_Vignette").GetComponent<MeshFilter>().sharedMesh;
            Assert.Greater(mesh.bounds.max.x, 50f, "바깥은 화면 밖까지 덮는다");
            for (int band = 1; band < BoundaryView.Bands; band++)
            {
                Assert.Greater(view.BandOuterColor(right, band).a, view.BandOuterColor(right, band - 1).a + .1f, "바깥으로 갈수록 짙어진다");
                Assert.AreEqual(view.BandOuter(right, band - 1).x, view.BandInner(right, band).x, 1e-4f, "단계끼리 틈 없이 맞닿는다");
            }
            int outer = BoundaryView.Bands - 1;
            Assert.AreEqual(view.BandOuterColor(right, outer - 1), view.BandColor(right, outer), "가장 바깥 구간은 앞 띠의 색에서 시작한다");
            var shape = new Vector2[BoundaryView.Bands];
            for (int band = 0; band < BoundaryView.Bands; band++) shape[band] = view.BandInner(right, band);
            view.Pulse(1f);
            for (int i = 0; i < 4; i++) Frame(new Vector2(15.8f, 0f), new Vector2(2f, -3f));
            view.Hit(new Vector2(17f, 0f), Vector2.left, Color.red);
            Idle(2f);
            for (int band = 0; band < BoundaryView.Bands; band++)
                Assert.AreEqual(shape[band], view.BandInner(right, band), "숨쉬기·사건·위험 반응 어느 것도 띠 모양을 움직이지 않는다(색만 바뀜)");
        }

        /// <summary>오른쪽 변 가운데 band 단의 진하기를 seconds 동안 프레임마다 모은다.</summary>
        float[] Alphas(int band, float seconds, Vector2 body0, Vector2 body1)
        {
            int right = At(17f, 0f);
            var list = new System.Collections.Generic.List<float>();
            for (float t = 0f; t < seconds; t += Dt)
            {
                Frame(body0, body1);
                list.Add(view.BandColor(right, band).a);
            }
            return list.ToArray();
        }

        /// <summary>쉬는 진하기에서 짙어지는 순간(박)의 수.</summary>
        static int Beats(float[] alphas, float rest)
        {
            int n = 0;
            for (int f = 1; f < alphas.Length; f++)
                if (alphas[f] > rest + 1e-4f && alphas[f - 1] <= rest + 1e-4f) n++;
            return n;
        }

        [Test]
        public void Beat_DarkensInAQuickSweep_StepsBack_AndRepeatsOnTheSlowBeat_WithoutHighlighting()
        {
            // 2026-11-28 사용자 선택 A + E: "둥 ~ 둥 ~". 밝히지 않고 짙어지기만 한다(하이라이트처럼 시선을 끌지 않게).
            Idle(Dt);
            int right = At(17f, 0f);
            var rgb = new Color[BoundaryView.Bands];
            for (int b = 0; b < BoundaryView.Bands; b++) rgb[b] = view.BandOuterColor(right, b);
            float rest2 = rgb[2].a, rest0 = rgb[0].a, outer = rgb[3].a;
            int first3 = -1, first2 = -1, first0 = -1;
            var levels = new System.Collections.Generic.HashSet<int>();
            var band2 = new System.Collections.Generic.List<float>();
            for (int f = 0; f < 220; f++)
            {
                Idle(Dt);
                for (int b = 0; b < BoundaryView.Bands; b++)
                    Assert.AreEqual(0f, RgbDistance(rgb[b], view.BandOuterColor(right, b)), 1e-5f, "평소 박은 밝히지 않는다(색은 그대로)");
                float a3 = view.BandOuterColor(right, 3).a, a2 = view.BandColor(right, 2).a, a0 = view.BandColor(right, 0).a;
                Assert.GreaterOrEqual(a3, outer);
                band2.Add(a2);
                if (first3 < 0 && a3 > outer + 1e-4f) first3 = f;
                if (first2 < 0 && a2 > rest2 + 1e-4f) first2 = f;
                if (first0 < 0 && a0 > rest0 + 1e-4f) first0 = f;
                levels.Add(Mathf.RoundToInt(a2 * 10000f));
            }
            Assert.GreaterOrEqual(first3, 0, "화면 가장자리에서 박이 친다");
            Assert.Greater(first2, first3, "바깥 구간부터 짙은 띠로");
            Assert.Greater(first0, first2, "짙은 띠부터 안쪽 띠로");
            Assert.LessOrEqual(first0 - first2, 8, "훑기는 순간적(한 박으로 읽히게)");
            Assert.LessOrEqual(levels.Count, 4, "쉼과 세 단계 감쇠로만(도트 게임식으로 끊어서)");
            Assert.AreEqual(3, Beats(band2.ToArray(), rest2), "느린 박(1.1초)으로 220프레임에 세 번");
            Assert.AreEqual(BoundaryView.BeatSlowPeriod, view.BeatPeriod, 1e-4f);

            view.ReduceMotion = true;
            var still = Alphas(1, 2.5f, new Vector2(-2f, -3f), new Vector2(2f, -3f));
            for (int f = 1; f < still.Length; f++) Assert.AreEqual(still[0], still[f], 1e-5f, "움직임 줄이기면 박 없음");
        }

        [Test]
        public void Beat_SpeedsUpWithTension_NearTheEdgeOrAtMatchPoint()
        {
            Idle(Dt);
            float rest = view.BandColor(At(17f, 0f), 2).a;
            int calm = Beats(Alphas(2, 4f, new Vector2(-2f, -3f), new Vector2(2f, -3f)), rest);
            Assert.AreEqual(0f, view.Tension, 1e-4f);

            view.SetMatchTension(.6f);
            int matchPoint = Beats(Alphas(2, 4f, new Vector2(-2f, -3f), new Vector2(2f, -3f)), rest);
            Assert.AreEqual(.6f, view.Tension, 1e-4f);
            Assert.Less(view.BeatPeriod, BoundaryView.BeatSlowPeriod);
            Assert.Greater(matchPoint, calm, "매치 포인트에는 박이 빨라진다");

            view.SetMatchTension(0f);
            Frame(new Vector2(-16.2f, 0f), new Vector2(2f, -3f));
            Assert.Greater(view.Tension, .6f, "경계 바로 앞이면 긴장도가 높다");
            Assert.Less(view.BeatPeriod, .8f);
        }

        [Test]
        public void Beat_ResyncsToAnEventPulse()
        {
            Idle(Dt);
            int right = At(17f, 0f);
            float rest = view.BandColor(right, 2).a;
            Idle(.5f);
            view.Pulse(.6f); // 사건의 밝은 파동이 이번 박이다.
            var after = Alphas(2, BoundaryView.BeatSlowPeriod + .2f, new Vector2(-2f, -3f), new Vector2(2f, -3f));
            int beat = -1;
            for (int f = 0; f < after.Length && beat < 0; f++) if (after[f] > rest + 1e-4f) beat = f;
            Assert.Greater(beat * Dt, BoundaryView.BeatSlowPeriod - .1f, "다음 평소 박은 사건으로부터 한 박 뒤");
            Assert.Less(beat * Dt, BoundaryView.BeatSlowPeriod + .1f);
        }

        [Test]
        public void Entrance_ClosesInWithTheWallFrame_RevealsOutsideIn_AndLandsOnABeat()
        {
            Idle(Dt);
            int right = At(17f, 0f);
            float rest0 = view.BandColor(right, 0).a, rest2 = view.BandColor(right, 2).a;
            float rest3 = view.BandOuterColor(right, 3).a;

            view.SetEntrance(1f);
            Frame(new Vector2(15.8f, 0f), new Vector2(2f, -3f));
            Assert.AreEqual(1f + ArenaView.FrameZoom, view.transform.Find("Boundary_Vignette").localScale.x, 1e-4f, "벽 틀과 같은 배율로 커져 있다");
            for (int b = 0; b < BoundaryView.Bands; b++) Assert.AreEqual(0f, view.BandOuterColor(right, b).a, 1e-5f, "아직 안 보인다");
            Assert.AreEqual(0f, view.StrongestWarning, 1e-5f, "등장 중에는 접근 표시가 없다");
            for (int d = 0; d < view.DotCount; d++) Assert.AreEqual(0f, view.DotColor(d).a, 1e-5f, "도트도 자리 잡은 뒤에");

            view.SetEntrance(.5f);
            Frame(new Vector2(-2f, -3f), new Vector2(2f, -3f));
            Assert.Greater(view.BandOuterColor(right, 3).a, 0f, "바깥 구간부터 나타난다");
            Assert.AreEqual(0f, view.BandColor(right, 0).a, 1e-5f, "안쪽 띠는 나중에");

            view.SetEntrance(0f);
            Frame(new Vector2(-2f, -3f), new Vector2(2f, -3f), 0f);
            Assert.AreEqual(1f, view.transform.Find("Boundary_Vignette").localScale.x, 1e-4f, "제자리");
            Assert.AreEqual(rest0, view.BandColor(right, 0).a, .2f, "다 나타났다");
            Assert.AreEqual(rest2, view.BandColor(right, 2).a, 1e-5f, "아직 안쪽 띠에는 박이 닿지 않는다");
            Assert.Greater(view.BandOuterColor(right, 3).a, rest3 + 1e-4f, "자리 잡는 순간 화면 가장자리에서 첫 박");
        }

        [Test]
        public void Pulse_SendsAFastBrightWaveInward_ThenEnds()
        {
            view.ReduceMotion = true; // 순환 파동을 빼고 사건 파동만 본다.
            Idle(.1f);
            int right = At(17f, 0f);
            var rest0 = view.BandColor(right, 0);
            var rest3 = view.BandOuterColor(right, 3);
            view.ReduceMotion = false;
            Idle(2.16f - .1f - Dt); // 순환 파동이 쉬는 구간 끝까지 보내 놓지 않으면 겹칠 수 있어, 아래에서는 사건 파동 세기로 비교한다.
            view.Pulse(1f);
            Assert.Greater(view.PulseLevel, .9f);
            Frame(new Vector2(-2f, -3f), new Vector2(2f, -3f), 0f);
            float outerFlash = RgbDistance(rest3, view.BandOuterColor(right, 3));
            Assert.Greater(outerFlash, .1f, "가장 바깥 구간부터 밝게 번쩍");
            Idle(.19f);
            Assert.Greater(RgbDistance(rest0, view.BandColor(right, 0)), .1f, "곧 가장 안쪽 띠까지 온다");
            Idle(1.5f);
            Assert.AreEqual(0f, view.PulseLevel, 1e-3f, "곧 끝난다");
        }

        [Test]
        public void Proximity_TintsOnlyTheEdgeInFrontOfTheNearFighter_InSteps_AndLooksAhead()
        {
            view.ReduceMotion = true;
            Idle(.1f);
            int front = At(17f, 0f), along = At(17f, 8f), opposite = At(-17f, 0f);
            Color frontRest = view.BandColor(front, 0), alongRest = view.BandColor(along, 0), oppositeRest = view.BandColor(opposite, 0);

            for (int i = 0; i < 3; i++) Frame(new Vector2(15.5f, 0f), new Vector2(-2f, -3f));
            float frontTint = RgbDistance(frontRest, view.BandColor(front, 0));
            Assert.Greater(frontTint, .05f, "가까운 선수 앞 가장자리는 선수 색으로 물든다");
            Assert.Less(RgbDistance(alongRest, view.BandColor(along, 0)), frontTint * .3f, "같은 변이라도 선수에게서 멀면 약하게");
            Assert.AreEqual(0f, RgbDistance(oppositeRest, view.BandColor(opposite, 0)), 1e-5f, "반대쪽 변은 그대로");

            // 멀리 있어도 경계 쪽으로 빠르게 날아오면 미리 물든다.
            for (int i = 0; i < 3; i++) Frame(new Vector2(11f, 0f), new Vector2(-2f, -3f));
            float still = RgbDistance(frontRest, view.BandColor(front, 0));
            for (int i = 0; i < 3; i++) Frame(new Vector2(11f, 0f), new Vector2(-2f, -3f), new Vector2(30f, 0f), Vector2.zero);
            Assert.Greater(RgbDistance(frontRest, view.BandColor(front, 0)), still + .02f, "날아오는 쪽을 조금 먼저 본다");

            palette.p1Body = Color.red;
            palette.p2Body = Color.blue;
            for (int i = 0; i < 3; i++) Frame(new Vector2(15.5f, 0f), new Vector2(-2f, -3f));
            var byP1 = view.BandColor(front, 0);
            for (int i = 0; i < 3; i++) Frame(new Vector2(-2f, -3f), new Vector2(15.5f, 0f));
            var byP2 = view.BandColor(front, 0);
            Assert.Greater(byP1.r, byP2.r + .02f, "P1 앞은 P1 색");
            Assert.Greater(byP2.b, byP1.b + .02f, "P2 앞은 P2 색");
        }

        [Test]
        public void BoundaryHit_AndObjectsCrossing_RippleAlongTheEdge()
        {
            view.ReduceMotion = true;
            Idle(.1f);
            view.ReduceMotion = false;
            int origin = At(17f, 0f), away = At(17f, 4.2f);
            Color originRest = view.BandColor(origin, 1), awayRest = view.BandColor(away, 1);

            view.Hit(new Vector2(17f, 0f), Vector2.left, Color.red);
            Assert.Greater(view.PulseLevel, .5f, "닿으면 사건 파동도 지나간다");
            Assert.Greater(RgbDistance(originRest, view.BandColor(origin, 1)), .05f, "닿은 점에서 시작");
            Assert.Less(RgbDistance(awayRest, view.BandColor(away, 1)), .05f, "아직 멀리는 닿지 않음");
            view.ReduceMotion = true;
            Idle(.35f);
            view.ReduceMotion = false;
            Idle(1.2f);

            // 물체가 지나간 자리: 사건 파동 없이 작은 물결만.
            view.ReduceMotion = true;
            Idle(Dt);
            var before = view.BandColor(origin, 1);
            view.Cross(new Vector2(17f, 0f), Color.green);
            Frame(new Vector2(-2f, -3f), new Vector2(2f, -3f), 0f);
            Assert.AreEqual(0f, view.PulseLevel, 1e-4f, "물체는 사건 파동을 내지 않는다");
            Assert.Greater(RgbDistance(before, view.BandColor(origin, 1)), .02f, "작은 물결");
        }

        [Test]
        public void Dots_TwinkleInSteps_AndRiseInwardOnAPixelGrid()
        {
            Idle(Dt);
            Assert.Greater(view.DotCount, 20, "가장자리를 따라 고르게");
            Assert.LessOrEqual(view.DotCount, BoundaryView.MaxDots);
            int visible = 0;
            for (int d = 0; d < view.DotCount; d++)
            {
                var p = view.DotCenter(d);
                if (view.DotColor(d).a <= 0f) continue;
                visible++;
                bool outside = Mathf.Abs(p.x) > 17f - 1e-3f || Mathf.Abs(p.y) > 9f - 1e-3f;
                Assert.IsTrue(outside, "도트는 비네트 안(안쪽 면 바깥)에만");
                Assert.AreEqual(0f, Mathf.Abs(p.x / .06f - Mathf.Round(p.x / .06f)), 1e-3f, "도트 격자에 맞춘다");
            }
            Assert.Greater(visible, 5, "늘 몇 개는 보인다");

            // 도트들은 대체로 안쪽 면 쪽으로 다가온다(그사이 수명이 다해 다시 생긴 도트는 바깥에서 시작할 수 있어 다수로 본다).
            var depth = new float[view.DotCount];
            for (int d = 0; d < view.DotCount; d++) depth[d] = Outside(view.DotCenter(d));
            Idle(.4f);
            int inward = 0, outward = 0;
            for (int d = 0; d < view.DotCount; d++)
            {
                float now = Outside(view.DotCenter(d));
                if (now < depth[d] - 1e-4f) inward++;
                else if (now > depth[d] + 1e-4f) outward++;
            }
            Assert.Greater(inward, outward * 2, "안쪽으로 떠오른다");

            view.ReduceMotion = true;
            Idle(Dt);
            for (int d = 0; d < view.DotCount; d++)
                Assert.AreEqual(0f, view.DotColor(d).a, 1e-5f, "움직임 줄이기면 도트 없음");
        }
    }
}
