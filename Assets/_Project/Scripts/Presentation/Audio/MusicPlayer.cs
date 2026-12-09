using UnityEngine;

namespace Knockbox.Presentation
{
    public enum MusicScene { Menu, Battle, Cards }

    /// <summary>메뉴·모놀리스·전투의 음악을 DSP 시계로 전환한다. 전투곡은 표현 전용 순서표를 쓴다.</summary>
    public sealed class MusicPlayer : MonoBehaviour
    {
        const double ScheduleAhead = .12;
        const double FadeDuration = .32;
        const double SongCrossfade = .8;
        const float MenuGain = .1434f, BattleGain = .23f, CalmGain = .1915f;
        static readonly string[] BattleTracks = { "LowScramble", "BankShot", "Switchback" };
        readonly AudioClip[] battleClips = new AudioClip[BattleTracks.Length];
        readonly AudioClip[] bag = new AudioClip[BattleTracks.Length];
        readonly System.Random musicRandom = new System.Random();
        readonly AudioSource[] battle = new AudioSource[2];
        AudioClip introClip, menuClip, calmClip;
        AudioClip lastBattleClip;
        AudioSource intro, menu, cards;
        MusicScene scene;
        Vector4 from, target, mix; // 메뉴, 카드, 전투 소스 두 개
        double fadeAt, fadeSeconds, songStart, songEnd;
        bool active, fading, menuStarted, cardsStarted, songPending;
        int remaining, lead = -1;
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
            calmClip = Resources.Load<AudioClip>(path + "SingularityCalm");
            for (int i = 0; i < BattleTracks.Length; i++)
                battleClips[i] = Resources.Load<AudioClip>(path + BattleTracks[i]);
            if (!menuClip || !introClip)
                Debug.LogWarning("Dark Sci Fi 음악 준비: Tools/import_dark_music.py (에셋 권리 안내 참고).");
            intro = Voice();
            menu = Voice();
            cards = Voice();
            for (int i = 0; i < battle.Length; i++) battle[i] = Voice();
        }

        AudioClip PeekBattleClip()
        {
            if (remaining == 0)
            {
                foreach (var clip in battleClips)
                    if (clip) bag[remaining++] = clip;
                for (int i = remaining - 1; i > 0; i--)
                    Swap(i, musicRandom.Next(i + 1));
                int first = remaining - 1;
                if (first > 0 && bag[first] == lastBattleClip)
                    Swap(first, musicRandom.Next(first));
            }
            return remaining > 0 ? bag[remaining - 1] : null;
        }

        void Swap(int a, int b)
        {
            (bag[a], bag[b]) = (bag[b], bag[a]);
        }

        static void StartVoice(AudioSource source, AudioClip clip, bool loop, double at)
        {
            source.clip = clip;
            if (!clip) return;
            source.loop = loop;
            source.PlayScheduled(at);
        }

        public void SetScene(MusicScene next) => ChangeScene(next, ScheduleAhead, FadeDuration);

        public void StartMenuSplash(double delay, double fade) => ChangeScene(MusicScene.Menu, delay, fade);

        void ChangeScene(MusicScene next, double delay, double menuFade)
        {
            if (active && scene == next) return;
            if (!menu) Load();
            double now = AudioSettings.dspTime;
            Advance(now);
            // 카드나 결과가 예약된 다음 곡보다 먼저 오면, 아직 듣지 않은 곡을 순서표에 남긴다.
            if (songPending)
            {
                battle[lead].Stop();
                songPending = false;
            }
            lead = -1;
            double start = now + delay;
            bool entering = !active || scene == MusicScene.Menu;
            scene = next;
            active = true;
            if (next == MusicScene.Menu && !menuStarted)
            {
                bool hasIntro = introClip && menuClip;
                if (hasIntro) StartVoice(intro, introClip, false, start);
                double introDuration = hasIntro ? introClip.samples / (double)introClip.frequency : 0;
                StartVoice(menu, menuClip ? menuClip : calmClip, true, start + introDuration);
                menuStarted = true;
                FadeTo(0, start, menuFade);
                return;
            }
            if (next != MusicScene.Menu && !cardsStarted)
            {
                StartVoice(cards, calmClip, true, start);
                cardsStarted = true;
            }
            if (next == MusicScene.Battle && ScheduleSong(start, FadeDuration)) return;
            // 파일이 없는 PC에서는 전투 중에도 Calm을 한 소스로 이어간다.
            FadeTo(next == MusicScene.Menu ? 0 : 1, entering ? start : now, FadeDuration);
        }

        bool ScheduleSong(double at, double fade)
        {
            var clip = PeekBattleClip();
            if (!clip) return false;
            int voice = lead >= 0 ? 1 - lead : (mix.z <= mix.w ? 0 : 1);
            lead = voice;
            battle[voice].Stop();
            battle[voice].volume = 0;
            mix[2 + voice] = 0;
            StartVoice(battle[voice], clip, false, at);
            songStart = at;
            songEnd = at + clip.samples / (double)clip.frequency;
            songPending = true;
            FadeTo(2 + voice, at, fade);
            return true;
        }

        void FadeTo(int lane, double at, double seconds)
        {
            from = mix;
            target = Vector4.zero;
            target[lane] = 1;
            fadeAt = at;
            fadeSeconds = seconds;
            fading = true;
        }

        void Update()
        {
            double now = AudioSettings.dspTime;
            Advance(now);
            if (scene != MusicScene.Battle || lead < 0 || songPending) return;
            double blend = System.Math.Min(SongCrossfade, (songEnd - songStart) * .25);
            double at = songEnd - blend;
            if (now + ScheduleAhead >= at)
                ScheduleSong(System.Math.Max(now, at), blend);
        }

        void Advance(double now)
        {
            if (songPending && now >= songStart)
            {
                lastBattleClip = bag[--remaining];
                songPending = false;
            }
            if (!fading) return;
            float progress = Mathf.Clamp01((float)((now - fadeAt) / fadeSeconds));
            float blend = Mathf.SmoothStep(0, 1, progress);
            for (int i = 0; i < 4; i++)
                mix[i] = Mathf.Sqrt(Mathf.Lerp(from[i] * from[i], target[i] * target[i], blend));
            ApplyMix();
            if (progress < 1f) return;
            fading = false;
            if (scene != MusicScene.Menu && menuStarted)
            {
                intro.Stop(); menu.Stop(); menuStarted = false;
            }
            if (scene == MusicScene.Menu && cardsStarted)
            {
                cards.Stop(); cardsStarted = false;
            }
            for (int i = 0; i < battle.Length; i++)
                if (i != lead) battle[i].Stop();
        }

        void ApplyMix()
        {
            if (!menu) return;
            intro.volume = menu.volume = volume * mix.x * (menuClip ? MenuGain : CalmGain);
            cards.volume = volume * mix.y * CalmGain;
            for (int i = 0; i < battle.Length; i++)
                battle[i].volume = volume * mix[2 + i] * BattleGain;
        }

        void OnDisable()
        {
            if (!menu) return;
            intro.Stop(); menu.Stop(); cards.Stop();
            foreach (var source in battle) source.Stop();
            active = fading = menuStarted = cardsStarted = songPending = false;
            lead = -1;
            mix = Vector4.zero;
            ApplyMix();
        }
    }
}
