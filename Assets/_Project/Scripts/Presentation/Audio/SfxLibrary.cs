using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>전투·화면·무대에서 사용하는 효과음. 필드 이름은 Audio/Sfx의 파일 이름과 같다.</summary>
    [CreateAssetMenu(menuName = "Knockbox/Sfx Library", fileName = "SfxLibrary")]
    public sealed class SfxLibrary : ScriptableObject
    {
        public AudioClip jump;
        public AudioClip land;
        public AudioClip dash;
        public AudioClip hitWeak;
        public AudioClip hitStrong;
        public AudioClip clash;
        public AudioClip parry;
        public AudioClip guard;
        public AudioClip wallSplat;
        public AudioClip grab;
        public AudioClip @throw;
        public AudioClip countdown;
        public AudioClip ko;
        public AudioClip boundary;
        public AudioClip snap;
        public AudioClip cardAbsorb;
        public AudioClip cardLight;
        public AudioClip cardSlam;
        public AudioClip cardTouch;
        public AudioClip cardWake;
        public AudioClip charge1;
        public AudioClip charge2;
        public AudioClip charge3;
        public AudioClip fragHit;
        public AudioClip fragLand;
        public AudioClip fragPick;
        public AudioClip fragShatter;
        public AudioClip fragThrow;
        public AudioClip go;
        public AudioClip joint;
        public AudioClip koScatter;
        public AudioClip peerEnter;
        public AudioClip prop;
        public AudioClip ready;
        public AudioClip score;
        public AudioClip scoreHook;
        public AudioClip setPoint;
        public AudioClip stageRise;
        public AudioClip stageStop;
        public AudioClip uiBack;
        public AudioClip uiConfirm;
        public AudioClip uiError;
        public AudioClip uiFocus;
        public AudioClip wallBreak;

        public AudioClip Get(Sfx sfx)
        {
            switch (sfx)
            {
                case Sfx.Jump: return jump;
                case Sfx.Land: return land;
                case Sfx.Dash: return dash;
                case Sfx.HitWeak: return hitWeak;
                case Sfx.HitStrong: return hitStrong;
                case Sfx.Clash: return clash;
                case Sfx.Parry: return parry;
                case Sfx.Guard: return guard;
                case Sfx.WallSplat: return wallSplat;
                case Sfx.Grab: return grab;
                case Sfx.Throw: return @throw;
                case Sfx.Countdown: return countdown;
                case Sfx.KO: return ko;
                case Sfx.Boundary: return boundary;
                case Sfx.Snap: return snap;
                case Sfx.CardAbsorb: return cardAbsorb;
                case Sfx.CardLight: return cardLight;
                case Sfx.CardSlam: return cardSlam;
                case Sfx.CardTouch: return cardTouch;
                case Sfx.CardWake: return cardWake;
                case Sfx.Charge1: return charge1;
                case Sfx.Charge2: return charge2;
                case Sfx.Charge3: return charge3;
                case Sfx.FragHit: return fragHit;
                case Sfx.FragLand: return fragLand;
                case Sfx.FragPick: return fragPick;
                case Sfx.FragShatter: return fragShatter;
                case Sfx.FragThrow: return fragThrow;
                case Sfx.Go: return go;
                case Sfx.Joint: return joint;
                case Sfx.KoScatter: return koScatter;
                case Sfx.PeerEnter: return peerEnter;
                case Sfx.Prop: return prop;
                case Sfx.Ready: return ready;
                case Sfx.Score: return score;
                case Sfx.ScoreHook: return scoreHook;
                case Sfx.SetPoint: return setPoint;
                case Sfx.StageRise: return stageRise;
                case Sfx.StageStop: return stageStop;
                case Sfx.UiBack: return uiBack;
                case Sfx.UiConfirm: return uiConfirm;
                case Sfx.UiError: return uiError;
                case Sfx.UiFocus: return uiFocus;
                case Sfx.WallBreak: return wallBreak;
                default: return null;
            }
        }
    }
}
