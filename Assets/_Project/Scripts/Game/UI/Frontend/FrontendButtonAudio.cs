using Knockbox.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Knockbox.Game.UI
{
    /// <summary>버튼의 실제 포커스·확정에만 소리를 낸다. 목록을 복제하거나 클릭 동작을 다시 연결해도 유지된다.</summary>
    public sealed class FrontendButtonAudio : MonoBehaviour, IPointerEnterHandler, ISelectHandler, IPointerClickHandler, ISubmitHandler
    {
        [SerializeField] Sfx click = Sfx.UiConfirm;
        Button button;
        FrontendView view;

        public static void Bind(Button target, Sfx cue)
        {
            if (!target || !Application.isPlaying) return;
            if (!target.TryGetComponent<FrontendButtonAudio>(out var audio))
                audio = target.gameObject.AddComponent<FrontendButtonAudio>();
            audio.click = cue;
        }

        void Play(Sfx cue, float level)
        {
            if (cue == Sfx.Count) return;
            if (!button) button = GetComponent<Button>();
            if (!view) view = GetComponentInParent<FrontendView>(true);
            if (button && button.IsInteractable() && view) view.PlayButtonSound(cue, level);
        }

        public void OnPointerEnter(PointerEventData data) => Play(Sfx.UiFocus, .2f);
        public void OnSelect(BaseEventData data) => Play(Sfx.UiFocus, .2f);
        public void OnSubmit(BaseEventData data) => Play(click, .45f);
        public void OnPointerClick(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left) Play(click, .45f);
        }
    }
}
