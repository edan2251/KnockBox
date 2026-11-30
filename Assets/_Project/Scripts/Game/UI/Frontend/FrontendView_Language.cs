using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 화면 언어 적용(2026-11-30). 프리팹에 저장되었거나 화면을 묶을 때 만든 글자 중 번역표에 있는 원문을 지금 언어로 바꾸고,
    /// 글꼴은 글자 상자마다 묶어 글자가 바뀔 때마다 내용에 맞춘다(<see cref="Localization.BindFont"/>: 영문·숫자·부호만 있으면 원래 글꼴).
    /// 원문은 처음 적용할 때 한 번 기억해 두어 언어를 여러 번 바꿔도 원래 값에서 다시 정한다. 매 프레임 코드가 정하는 글자는 정할 때 번역을 거친다. 연습 체크리스트 줄은 새 언어로 다시 만든다.
    /// </summary>
    public sealed partial class FrontendView
    {
        struct LanguageOriginal
        {
            public string Text;
        }

        readonly Dictionary<Text, LanguageOriginal> languageOriginals = new Dictionary<Text, LanguageOriginal>();
        bool languageCaptured;

        /// <summary>지금 언어로 화면 글자와 글꼴을 맞춘다(시작 때, 옵션에서 언어를 바꿀 때).</summary>
        public void ApplyLanguage()
        {
            var root = Canvas != null ? Canvas.transform : transform;
            if (!languageCaptured)
            {
                languageCaptured = true;
                foreach (var text in root.GetComponentsInChildren<Text>(true))
                    languageOriginals[text] = new LanguageOriginal { Text = text.text };
            }
            foreach (var pair in languageOriginals)
            {
                var text = pair.Key;
                if (text == null) continue;
                var original = pair.Value;
                if (Localization.Has(original.Text)) text.text = Localization.T(original.Text);
                Localization.BindFont(text, Theme);
            }
            RebuildPracticePages();
        }

        /// <summary>연습 체크리스트의 과제 줄·제목 옆 글자를 지금 언어로 다시 만든다(줄 높이·줄바꿈이 언어마다 다르다).</summary>
        void RebuildPracticePages()
        {
            if (clList == null) return;
            foreach (var page in clPages) if (page != null) Destroy(page.gameObject);
            clPages.Clear();
            clPageRows.Clear();
            BuildPracticePages();
            clShownPage = -1;
            SetMapChangeLabel();
        }

        void SetMapChangeLabel()
        {
            if (clReset != null)
                clReset.text = "<color=#" + ColorUtility.ToHtmlStringRGB(ClSub) + ">[T]</color> " + Localization.T("맵 변경");
        }
    }
}
