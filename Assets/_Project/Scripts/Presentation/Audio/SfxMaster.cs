namespace Knockbox.Presentation
{
    /// <summary>
    /// 효과음 전체의 볼륨 여유와 동시 충돌을 위한 최종 출력 리미터. 게임과 봇 녹화가 같은 계산을 쓴다.
    /// </summary>
    public static class SfxMaster
    {
        /// <summary>사용자가 정한 채널 음량과 별도로 적용하는 효과음 여유.</summary>
        public const float Gain = 0.6f;

        // 점프는 잡기·타격과의 균형을 위해 4 dB 낮춘다. 필터링한 던지기·벽 파괴는 기준 녹화의 레벨을 쓴다.
        public static float ClipGain(Sfx cue) => cue switch
        {
            Sfx.Jump => .63f,
            Sfx.Throw => 3.2f,
            Sfx.WallBreak => 1.3f,
            _ => 1f
        };

        /// <summary>이 진폭까지는 그대로 두고, 넘는 부분만 tanh로 눌러 1을 넘지 않게 한다.</summary>
        public const float Knee = 0.8f;

        public static float Limit(float sample)
        {
            float magnitude = sample < 0f ? -sample : sample;
            if (magnitude <= Knee)
                return sample;
            float over = (magnitude - Knee) / (1f - Knee);
            float limited = Knee + (1f - Knee) * (float)System.Math.Tanh(over);
            return sample < 0f ? -limited : limited;
        }
    }
}
