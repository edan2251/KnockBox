using UnityEngine;

namespace Knockbox.Presentation
{
    public enum MusicScene { Menu, Battle, Cards }

    /// <summary>화면 사이에서 이어지는 음악. 두 Singularity 편곡은 같은 DSP 샘플에서 시작한다.</summary>
    public sealed class MusicPlayer : MonoBehaviour
    {
        const double ScheduleAhead = .12;
        // 승인 시안에서 맞춘 트랙별 게인에 옵션의 채널 게인을 곱한다.
        const float MenuGain = .1434f, DarkGain = .1650f, ActionGain = .2145f, CalmGain = .1915f;
        AudioClip introClip, menuClip, actionClip, calmClip, darkClip;
        AudioSource intro, menu, battle, cards;
        MusicScene scene;
        Vector3 from, target, mix; // 메뉴, 전투, 카드
        double fadeAt, fadeDuration;
        bool active, fading, menuStarted, battleStarted, cardsStarted, darkMatch, nextDark, related;
        float volume = .5f;

        public void SetVolume(float value)
        {
            volume = Mathf.Clamp01(value);
            ApplyMix();
        }

        AudioSource Voice()
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.priority = 32;
            source.volume = 0f;
            return source;
        }

        void Load()
        {
            const string path = "KnockboxMusic/";
            introClip = Resources.Load<AudioClip>(path + "DarkMenuIntro");
            menuClip = Resources.Load<AudioClip>(path + "DarkMenuLoop");
            darkClip = Resources.Load<AudioClip>(path + "DarkCombat");
            actionClip = Resources.Load<AudioClip>(path + "SingularityAction");
            calmClip = Resources.Load<AudioClip>(path + "SingularityCalm");
            if (!menuClip || !introClip || !darkClip)
                Debug.LogWarning("Dark Sci Fi 음악 준비: Tools/import_dark_music.py (에셋 권리 안내 참고).");
            intro = Voice();
            menu = Voice();
            battle = Voice();
            cards = Voice();
        }

        static void StartVoice(AudioSource source, AudioClip clip, bool loop, double at)
        {
            if (!clip) return;
            source.clip = clip;
            source.loop = loop;
            source.PlayScheduled(at);
        }

        public void SetScene(MusicScene next)
        {
            if (active && scene == next) return;
            if (!menu) Load();
            double now = AudioSettings.dspTime;
            if (fading) Advance(now);
            double start = now + ScheduleAhead;
            bool scheduling = false;
            if (next == MusicScene.Menu && !menuStarted)
            {
                bool hasIntro = introClip && menuClip;
                if (hasIntro) StartVoice(intro, introClip, false, start);
                double introDuration = hasIntro ? introClip.samples / (double)introClip.frequency : 0;
                StartVoice(menu, menuClip ? menuClip : calmClip, true, start + introDuration);
                menuStarted = scheduling = true;
            }
            if (next != MusicScene.Menu && !battleStarted)
            {
                darkMatch = nextDark && darkClip;
                nextDark = !nextDark;
                StartVoice(battle, darkMatch ? darkClip : actionClip, true, start);
                battleStarted = scheduling = true;
                if (!darkMatch)
                {
                    StartVoice(cards, calmClip, true, start);
                    cardsStarted = true;
                }
            }
            if (next == MusicScene.Cards && !cardsStarted)
            {
                StartVoice(cards, calmClip, true, start);
                cardsStarted = scheduling = true;
            }
            related = active && !darkMatch && scene != MusicScene.Menu && next != MusicScene.Menu;
            fadeDuration = related ? (next == MusicScene.Cards ? .44 : .24) : .32;
            fadeAt = scheduling ? start : now;
            from = mix;
            target = next == MusicScene.Menu ? Vector3.right : next == MusicScene.Battle ? Vector3.up : Vector3.forward;
            scene = next;
            active = fading = true;
        }

        void Update()
        {
            if (fading) Advance(AudioSettings.dspTime);
        }

        void Advance(double now)
        {
            float progress = Mathf.Clamp01((float)((now - fadeAt) / fadeDuration));
            float blend = Mathf.SmoothStep(0, 1, progress);
            if (related) mix = Vector3.LerpUnclamped(from, target, blend);
            else
            {
                for (int i = 0; i < 3; i++)
                    mix[i] = Mathf.Sqrt(Mathf.Lerp(from[i] * from[i], target[i] * target[i], blend));
            }
            ApplyMix();
            if (progress < 1f) return;
            fading = false;
            if (scene != MusicScene.Menu && menuStarted)
            {
                intro.Stop(); menu.Stop(); menuStarted = false;
            }
            if (scene == MusicScene.Menu && battleStarted)
            {
                battle.Stop(); cards.Stop(); battleStarted = cardsStarted = false;
            }
        }

        void ApplyMix()
        {
            if (!menu) return;
            intro.volume = menu.volume = volume * mix.x * (menuClip ? MenuGain : CalmGain);
            battle.volume = volume * mix.y * (darkMatch ? DarkGain : ActionGain);
            cards.volume = volume * mix.z * CalmGain;
        }

        void OnDisable()
        {
            if (!menu) return;
            intro.Stop(); menu.Stop(); battle.Stop(); cards.Stop();
            active = fading = menuStarted = battleStarted = cardsStarted = false;
            mix = Vector3.zero;
            ApplyMix();
        }
    }
}
