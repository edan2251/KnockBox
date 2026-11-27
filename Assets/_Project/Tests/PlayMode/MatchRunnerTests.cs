using System.Collections;
using System.IO;
using Knockbox.Game;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Knockbox.Tests.PlayMode
{
    /// <summary>
    /// CP1-9(실시간 틱 속도)와 ALL-4(showcase 시나리오 실행 중 콘솔 오류 0).
    /// 에디터가 백그라운드면 플레이 모드가 멈추므로 Unity 창을 앞으로 가져와 실행한다(D-015).
    /// </summary>
    public class MatchRunnerTests
    {
        GameObject root;

        [TearDown]
        public void TearDown()
        {
            if (root != null)
                Object.Destroy(root);
        }

        /// <summary>튜닝 에셋 없이(명세 초기값) 바로 경기를 시작하는 MatchRunner.</summary>
        MatchRunner CreateRunner()
        {
            root = new GameObject("Match");
            return root.AddComponent<MatchRunner>();
        }

        [UnityTest]
        public IEnumerator TenSecondsOfRealTime_Runs600Ticks()
        {
            var runner = CreateRunner();
            yield return null;

            long startTicks = runner.TicksRun;
            long startDropped = runner.Clock.DroppedTicks;
            double start = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - start < 10.0)
                yield return null;
            double elapsed = Time.realtimeSinceStartupAsDouble - start;
            long ticks = runner.TicksRun - startTicks;
            long dropped = runner.Clock.DroppedTicks - startDropped;

            string report = $"[Knockbox][CP1-9] {elapsed:F4}초 동안 {ticks}틱 (기대 {elapsed * 60:F1}), 버린 틱 {dropped}, 프레임 {Time.frameCount}";
            Debug.Log(report);
            TestContext.WriteLine(report);
            Assert.That(ticks, Is.InRange(598, 602), report);
        }
    }
}
