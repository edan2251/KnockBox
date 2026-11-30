using Knockbox.Presentation;
using NUnit.Framework;
using System;
using System.Reflection;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    /// <summary>CP10-3: 효과음 볼륨 여유와 최종 출력 리미터(CP9 QA F-2).</summary>
    public class AudioLimiterTests
    {
        [Test]
        public void EscapeMenu_PreservesBassSoftensTrebleAndRestoresBothChannels()
        {
            var probe = new GameObject("Menu_Audio_Probe");
            probe.SetActive(false); // 현재 테스트 씬의 리스너와 분리한다.
            try
            {
                var output = probe.AddComponent<OutputLimiter>();
                const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(OutputLimiter).GetMethod("ConfigureFilter", hidden).Invoke(output, new object[] { false });
                var render = (Action<float[], int>)typeof(OutputLimiter).GetMethod("OnAudioFilterRead", hidden)
                    .CreateDelegate(typeof(Action<float[], int>), output);
                int rate = AudioSettings.outputSampleRate;
                if (rate <= 0) rate = 48000;
                const int frames = 4096;
                int bassBin = Mathf.Max(1, Mathf.RoundToInt(375f * frames / rate));
                int trebleBin = Mathf.RoundToInt(Mathf.Min(9000f, rate * .4f) * frames / rate);
                var original = new float[frames * 2];
                for (int frame = 0; frame < frames; frame++)
                {
                    float angle = 2f * Mathf.PI * frame / frames;
                    original[2 * frame] = .1f * Mathf.Sin(angle * bassBin);
                    original[2 * frame + 1] = .1f * Mathf.Sin(angle * trebleBin);
                }
                float[] RenderSteady(float focus)
                {
                    output.EscapeMenuFocus = focus;
                    render((float[])original.Clone(), 2); // 직전 UI 값에서 새 값으로 이어지는 버퍼
                    var block = (float[])original.Clone();
                    render(block, 2);
                    return block;
                }
                var muffled = RenderSteady(1f);
                double GainDb(int channel)
                {
                    double originalPower = 0, filteredPower = 0;
                    for (int i = channel; i < original.Length; i += 2)
                    {
                        originalPower += original[i] * original[i];
                        filteredPower += muffled[i] * muffled[i];
                    }
                    return 10 * Math.Log10(filteredPower / originalPower);
                }
                double bass = GainDb(0), treble = GainDb(1);
                TestContext.WriteLine($"Menu response at {rate} Hz: bass {bass:F2} dB, treble {treble:F2} dB");
                Assert.That(bass, Is.InRange(-.35, .05), "저음의 무게");
                Assert.That(treble, Is.InRange(-10.5, -4.5), "고역은 완만하게 감쇠");
                CollectionAssert.AreEqual(original, RenderSteady(0f), "메뉴 복귀 뒤 작은 신호는 양쪽 모두 원본과 일치");
            }
            finally { UnityEngine.Object.DestroyImmediate(probe); }
        }

        [Test]
        public void Limit_LeavesQuietSamples_AndNeverExceedsOne()
        {
            for (float x = -SfxMaster.Knee; x <= SfxMaster.Knee; x += 0.01f)
                Assert.AreEqual(x, SfxMaster.Limit(x), 1e-6f, "무릎 아래는 그대로");
            float previous = SfxMaster.Limit(SfxMaster.Knee);
            for (float x = SfxMaster.Knee; x <= 20f; x += 0.01f)
            {
                float y = SfxMaster.Limit(x);
                Assert.LessOrEqual(y, 1f, $"{x} → {y}");
                Assert.GreaterOrEqual(y, previous - 1e-6f, "단조 증가");
                Assert.AreEqual(-y, SfxMaster.Limit(-x), 1e-6f, "부호 대칭");
                previous = y;
            }
        }

        /// <summary>
        /// CP9 봇 영상 16편에서 효과음 합의 최대는 볼륨 1 기준 2.01이었다. 볼륨 여유를 곱하면 1.21,
        /// 리미터를 거치면 1 미만이고, 효과음 하나(최대 0.85)는 무릎 아래라 그대로 들린다.
        /// </summary>
        [Test]
        public void GainAndLimiter_KeepWorstCaseBelowOne()
        {
            const float WorstMixAtFullVolume = 2.01f;
            const float SingleClipPeak = 0.85f;
            Assert.Less(SfxMaster.Limit(WorstMixAtFullVolume * SfxMaster.Gain), 1f);
            Assert.LessOrEqual(SingleClipPeak * SfxMaster.Gain, SfxMaster.Knee);
        }
    }
}
