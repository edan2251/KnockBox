using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// AudioListener의 최종 출력에 리미터를 걸고, 경기 메뉴가 열리면 고역을 부드럽게 줄인다.
    /// </summary>
    [RequireComponent(typeof(AudioListener))]
    public sealed class OutputLimiter : MonoBehaviour
    {
        const float MenuCutoffHz = 2600f;
        const float FilteredShare = .72f; // 나머지 원음이 버튼과 충돌의 첫 타격을 남긴다.
        readonly float[] low = new float[8]; // 스테레오·서라운드(최대 7.1)의 채널별 상태
        volatile float menuFocus;
        volatile float coefficient = 1f;
        float previousWet;
        int previousChannels;

        void OnEnable()
        {
            ConfigureFilter(false);
            AudioSettings.OnAudioConfigurationChanged += ConfigureFilter;
        }

        void OnDisable()
        {
            AudioSettings.OnAudioConfigurationChanged -= ConfigureFilter;
            menuFocus = 0f;
        }

        void ConfigureFilter(bool deviceWasChanged)
        {
            int rate = AudioSettings.outputSampleRate;
            coefficient = 1f - Mathf.Exp(-2f * Mathf.PI * MenuCutoffHz / (rate > 0 ? rate : 48000));
        }

        public float EscapeMenuFocus
        {
            get => menuFocus;
            set => menuFocus = Mathf.Clamp01(value);
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            float wet = menuFocus * FilteredShare;
            if ((wet == 0f && previousWet == 0f) || channels > low.Length)
            {
                for (int i = 0; i < data.Length; i++) data[i] = SfxMaster.Limit(data[i]);
                previousWet = 0f;
                return;
            }
            if (channels < 1 || data.Length < channels) return;
            if (previousWet == 0f || channels != previousChannels)
                System.Array.Copy(data, low, channels);
            previousChannels = channels;
            // UI가 전달한 페이드 사이도 오디오 샘플 단위로 이어 빠르게 다시 눌러도 튀지 않는다.
            float mix = previousWet;
            float step = (wet - mix) / (data.Length / channels);
            float alpha = coefficient;
            for (int i = 0; i < data.Length;)
            {
                mix += step;
                for (int ch = 0; ch < channels; ch++, i++)
                {
                    float dry = data[i];
                    low[ch] += alpha * (dry - low[ch]);
                    data[i] = SfxMaster.Limit(dry + mix * (low[ch] - dry));
                }
            }
            previousWet = wet;
        }
    }
}
