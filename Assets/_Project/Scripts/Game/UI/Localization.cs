using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 화면 글자 번역(2026-11-30 언어 설정). 한국어 원문을 열쇠로 다른 언어 문구를 찾는다(없으면 원문 그대로).
    /// 언어 목록·글꼴·줄바꿈 방식은 <see cref="Languages"/> 한 곳에 둔다. 새 언어는 (1) Languages에 한 줄, (2) 번역표 각 줄 끝에 한 칸을
    /// 더하면 된다(칸이 모자란 줄은 원문을 쓴다). 옵션의 언어 목록(GameSettings.Languages)도 여기서 만든다. 판정·기록과 무관한 화면 전용이다.
    /// 화면은 글자를 정할 때 <see cref="T"/>·<see cref="F"/>를 거치고, 프리팹에 저장된 글자는 FrontendView.ApplyLanguage가 바꾼다.
    /// 개발용 문구(로그·제작기·연결 진단)는 번역하지 않는다.
    /// </summary>
    public static class Localization
    {
        /// <summary>
        /// 언어 하나의 정의(Code는 저장값). 글꼴 경로(Resources)를 비우면 기본 글꼴(테마)을 그대로 쓴다. 지정한 글꼴은 그 글자에 원래 글꼴에 없는 글자나
        /// 한자·가나가 있을 때만 쓴다(<see cref="FontFor"/>). WordSpaced가 거짓이면 띄어쓰기 없이 글자 단위로 줄을 바꾼다.
        /// </summary>
        public sealed class LanguageInfo
        {
            public readonly string Name, Code, TitleFont, TextFont, BoldFont;
            public readonly bool WordSpaced;
            public LanguageInfo(string name, string code, bool wordSpaced, string titleFont = null, string textFont = null, string boldFont = null)
            { Name = name; Code = code; WordSpaced = wordSpaced; TitleFont = titleFont; TextFont = textFont; BoldFont = boldFont; }
        }

        /// <summary>
        /// 언어 목록(옵션 순서 = 저장되는 번호, 번역표 칸 순서). 글꼴은 모두 SIL OFL(docs/licenses/ASSET_RIGHTS.md).
        /// 일본어 본문은 Paperlogy 그대로(일본어 글자를 M PLUS 2에서 가져와 모양이 같다), 제목 글꼴(HS집토끼체, 한글·영문만) 자리는 Mochiy Pop One.
        /// 중국어는 Paperlogy에 간체 글자가 많이 없어 본문은 Noto Sans SC, 제목은 ZCOOL KuaiLe.
        /// </summary>
        public static readonly LanguageInfo[] Languages =
        {
            new LanguageInfo("한국어", "ko", true),
            new LanguageInfo("English", "en", true),
            new LanguageInfo("日本語", "ja", false, titleFont: "UI/MochiyPopOne-Regular"),
            new LanguageInfo("简体中文", "zh-Hans", false, "UI/ZCOOLKuaiLe-Regular", "UI/NotoSansSC-Regular", "UI/NotoSansSC-Bold"),
        };

        public const int Korean = 0;

        /// <summary>지금 언어 번호(Languages 순서).</summary>
        public static int Language { get; private set; }

        public static LanguageInfo Current => Languages[Language];

        /// <summary>언어가 바뀌었다(화면이 저장된 글자·연습 과제 줄을 다시 그린다).</summary>
        public static event Action Changed;

        /// <summary>띄어쓰기 단위로 줄을 바꾸는 언어인지(거짓이면 글자 단위).</summary>
        public static bool WordSpaced => Current.WordSpaced;

        /// <summary>옵션에 보일 이름 목록.</summary>
        public static string[] Names() => Array.ConvertAll(Languages, l => l.Name);

        /// <summary>저장 코드 목록(PlayerPrefs에는 번호 대신 코드로 저장해 언어 순서가 바뀌어도 고른 언어가 유지된다).</summary>
        public static string[] Codes() => Array.ConvertAll(Languages, l => l.Code);

        public static void SetLanguage(int language)
        {
            language = Mathf.Clamp(language, 0, Languages.Length - 1);
            if (language == Language) return;
            Language = language;
            RefreshFonts();
            Changed?.Invoke();
        }

        /// <summary>한국어 원문의 지금 언어 문구(표에 없거나 칸이 비면 원문).</summary>
        public static string T(string korean)
        {
            if (Language == Korean || string.IsNullOrEmpty(korean)) return korean;
            return Table.TryGetValue(korean, out var row) && Language - 1 < row.Length && row[Language - 1] != null ? row[Language - 1] : korean;
        }

        /// <summary>
        /// 같은 한국어 원문이 자리마다 다른 뜻일 때(예: 옵션의 "준비 중" = 곧 나옴, 연습 대결의 "준비 중" = 준비하는 중).
        /// 한국어는 원문 그대로, 다른 언어는 "자리|원문" 칸을 찾고 없으면 원문 칸을 쓴다.
        /// </summary>
        public static string T(string korean, string context)
        {
            if (Language == Korean || string.IsNullOrEmpty(korean) || string.IsNullOrEmpty(context)) return T(korean);
            return Table.TryGetValue(context + "|" + korean, out var row) && Language - 1 < row.Length && row[Language - 1] != null ? row[Language - 1] : T(korean);
        }

        /// <summary>표에 있는 원문인지(프리팹 글자를 바꿀지 정할 때).</summary>
        public static bool Has(string korean) => korean != null && Table.ContainsKey(korean);

        /// <summary>자리표시({0}…)가 있는 원문을 번역한 뒤 채운다.</summary>
        public static string F(string korean, params object[] args) => string.Format(T(korean), args);

        static readonly Dictionary<string, Font> loadedFonts = new Dictionary<string, Font>();

        /// <summary>
        /// 이 글자를 그릴 글꼴. 기본 글꼴(original)이 테마의 제목·본문·굵은 글꼴이고 지금 언어가 그 자리 글꼴을 정했을 때,
        /// 글자에 기본 글꼴에 없는 글자나 한자·가나가 하나라도 있으면 언어 글꼴을, 아니면(영문 이름·숫자·부호·로고) 기본 글꼴을 쓴다.
        /// 한 글자 상자 안에서는 글꼴이 하나라 섞인 문구("[R] 対戦開始")는 통째로 언어 글꼴이다.
        /// </summary>
        public static Font FontFor(Font original, FrontendTheme theme, string text)
        {
            if (theme == null || original == null) return original;
            var info = Current;
            string path = original == theme.titleFont ? info.TitleFont : original == theme.boldFont ? info.BoldFont : original == theme.textFont ? info.TextFont : null;
            if (string.IsNullOrEmpty(path) || !NeedsLanguageFont(original, text)) return original;
            if (!loadedFonts.TryGetValue(path, out var font) || font == null) loadedFonts[path] = font = Resources.Load<Font>(path);
            return font != null ? font : original;
        }

        /// <summary>기본 글꼴로 그릴 수 없거나 언어 글꼴로 모양을 맞춰야 하는 글자(한자·가나 등 동아시아 문자, U+2E80~U+9FFF·U+F900~U+FAFF)가 있는지.</summary>
        static bool NeedsLanguageFont(Font original, string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool tag = false;
            foreach (char c in text)
            {
                if (c == '<') { tag = true; continue; }
                if (tag) { if (c == '>') tag = false; continue; }
                if (char.IsWhiteSpace(c) || char.IsControl(c)) continue;
                if ((c >= '\u2E80' && c <= '\u9FFF') || (c >= '\uF900' && c <= '\uFAFF')) return true;
                if (!original.HasCharacter(c)) return true;
            }
            return false;
        }

        /// <summary>
        /// 글자 상자의 글꼴을 글자 내용·언어에 맞게 자동으로 맞춘다(한 번 묶으면 글자가 바뀔 때마다). 처음 묶을 때의 글꼴·스타일이 기본이다.
        /// </summary>
        public static void BindFont(Text text, FrontendTheme theme)
        {
            if (text == null || theme == null) return;
            if (!fontBindings.TryGetValue(text, out var binding))
                fontBindings[text] = binding = new FontBinding(text, theme);
            binding.Refresh();
        }

        /// <summary>묶어 둔 모든 글자 상자의 글꼴을 다시 맞춘다(언어를 바꿀 때).</summary>
        public static void RefreshFonts()
        {
            var dead = new List<Text>();
            foreach (var pair in fontBindings)
                if (pair.Key == null) dead.Add(pair.Key); else pair.Value.Refresh();
            foreach (var d in dead) fontBindings.Remove(d);
        }

        static readonly Dictionary<Text, FontBinding> fontBindings = new Dictionary<Text, FontBinding>();

        sealed class FontBinding
        {
            readonly Text text;
            readonly FrontendTheme theme;
            readonly Font original;
            string lastText;
            int lastLanguage = -1;

            public FontBinding(Text text, FrontendTheme theme)
            {
                this.text = text; this.theme = theme; original = text.font;
                // 글자를 바꾸면 그림이 다시 그려질 때 알려 준다(색만 바뀌어도 오지만 글자·언어가 같으면 바로 끝난다).
                text.RegisterDirtyVerticesCallback(Refresh);
            }

            public void Refresh()
            {
                if (text == null) return;
                string value = text.text;
                if (ReferenceEquals(value, lastText) && lastLanguage == Language) return;
                lastText = value; lastLanguage = Language;
                var font = FontFor(original, theme, value);
                if (text.font != font) text.font = font;
            }
        }

        // 한국어 원문 → { Languages[1], Languages[2], … } 순서(새 언어는 줄 끝에 칸을 더한다)
        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            // 메인 메뉴·방
            ["게임 시작"] = new[] { "Start Game", "ゲームスタート", "开始游戏" },
            ["옵션"] = new[] { "Options", "オプション", "选项" },
            ["게임 종료"] = new[] { "Quit", "ゲーム終了", "退出游戏" },
            ["방 만들기"] = new[] { "Create Room", "ルーム作成", "创建房间" },
            ["코드로 참가"] = new[] { "Join with Code", "コードで参加", "输入代码加入" },
            ["연습"] = new[] { "Practice", "練習", "练习" },
            ["[Esc] 뒤로"] = new[] { "[Esc] Back", "[Esc] 戻る", "[Esc] 返回" },
            ["닉네임"] = new[] { "Nickname", "ニックネーム", "昵称" },
            ["방 코드"] = new[] { "Room Code", "ルームコード", "房间代码" },
            ["참가"] = new[] { "Join", "参加", "加入" },
            ["코드 복사"] = new[] { "Copy Code", "コードをコピー", "复制代码" },
            ["돌아가기"] = new[] { "Back", "戻る", "返回" },
            ["복사"] = new[] { "Copy", "コピー", "复制" },
            ["복사됨"] = new[] { "Copied", "コピーしました", "已复制" },
            ["나"] = new[] { "You", "あなた", "你" },
            ["{0} / 나"] = new[] { "{0} / You", "{0} / あなた", "{0} / 你" },
            ["상대를 기다리는 중"] = new[] { "Waiting for opponent", "対戦相手を待っています", "正在等待对手" },
            ["상대를 기다리는 중…"] = new[] { "Waiting for opponent…", "対戦相手を待っています…", "正在等待对手…" },
            ["상대와 연결하는 중…"] = new[] { "Connecting to opponent…", "対戦相手に接続中…", "正在连接对手…" },
            ["경기 종료"] = new[] { "Match Over", "試合終了", "比赛结束" },
            ["상대가 게임을 종료했습니다"] = new[] { "Your opponent left the game", "対戦相手がゲームを終了しました", "对手已退出游戏" },
            ["방장이 방을 닫았습니다"] = new[] { "The host closed the room", "ホストがルームを閉じました", "房主已关闭房间" },
            ["상대가 나갔습니다 / 같은 코드로 다시 들어올 수 있어요"] = new[] { "Your opponent left / They can rejoin with the same code", "対戦相手が退出しました / 同じコードで再参加できます", "对手已离开 / 可用相同代码重新加入" },
            ["연결이 끊겨 경기가 종료됐습니다"] = new[] { "Connection lost. The match has ended", "接続が切れたため試合が終了しました", "连接中断，比赛已结束" },
            ["서로 같은 버전의 게임으로 접속해주세요."] = new[] { "Both players need the same game version.", "同じバージョンのゲームで接続してください", "请使用相同版本的游戏连接" },
            ["경기 상태가 달라 진행을 멈췄습니다."] = new[] { "The match stopped because the game states didn't match.", "試合の状態が一致しないため中断しました", "比赛状态不一致，已停止" },
            ["연결이 종료되었습니다."] = new[] { "The connection has ended.", "接続が終了しました", "连接已结束" },
            ["상대가 나갔습니다 / 기권승"] = new[] { "Opponent left / You win by forfeit", "対戦相手が退出しました / 不戦勝", "对手已离开 / 弃权获胜" },
            ["{0} 항복"] = new[] { "{0} surrendered", "{0} 降参", "{0} 投降" },
            ["방을 다시 여는 중…"] = new[] { "Reopening the room…", "ルームを開き直しています…", "正在重新开启房间…" },
            ["방을 만드는 중…"] = new[] { "Creating a room…", "ルームを作成中…", "正在创建房间…" },
            ["방에 참가하는 중…"] = new[] { "Joining the room…", "ルームに参加中…", "正在加入房间…" },
            ["방을 다시 열지 못했습니다. 연결을 확인하고 다시 만들어주세요."] = new[] { "Couldn't reopen the room. Check your connection and create a new one.", "ルームを開き直せませんでした接続を確認して もう一度作成してください", "无法重新开启房间请检查网络后重新创建" },
            ["방을 만들지 못했습니다. 연결을 확인하고 다시 시도해주세요."] = new[] { "Couldn't create a room. Check your connection and try again.", "ルームを作成できませんでした接続を確認して もう一度お試しください", "无法创建房间请检查网络后重试" },
            ["참가하지 못했습니다. 방 코드와 연결을 확인해주세요."] = new[] { "Couldn't join. Check the room code and your connection.", "参加できませんでしたルームコードと接続を確認してください", "无法加入请检查房间代码和网络" },
            ["방 코드를 입력해주세요."] = new[] { "Enter a room code.", "ルームコードを入力してください", "请输入房间代码" },
            ["8자리 방 코드를 확인해주세요."] = new[] { "Check the 8-character room code.", "8文字のルームコードを確認してください", "请检查 8 位房间代码" },

            // Esc 메뉴
            ["계속 [Esc]"] = new[] { "Resume [Esc]", "続ける [Esc]", "继续 [Esc]" },
            ["항복"] = new[] { "Surrender", "降参", "投降" },
            ["메인으로 나가기"] = new[] { "Exit to Main Menu", "メインに戻る", "返回主菜单" },
            ["나가기"] = new[] { "Exit", "退出", "退出" },
            ["지금 나가면 기권패로 처리됩니다"] = new[] { "Leaving now counts as a forfeit loss", "今退出すると不戦敗になります", "现在退出将判为弃权负" },
            ["이 경기를 항복할까요?"] = new[] { "Surrender this match?", "この試合を降参しますか?", "要投降这场比赛吗？" },
            ["항복 확인"] = new[] { "Confirm Surrender", "降参する", "确认投降" },
            ["나가기 확인"] = new[] { "Confirm Exit", "退出する", "确认退出" },

            // 준비·결과
            ["[R] 준비"] = new[] { "[R] Ready", "[R] 準備", "[R] 准备" },
            ["준비 완료"] = new[] { "Ready", "準備完了", "已准备" },
            ["준비 전"] = new[] { "Not ready", "準備中", "未准备" },
            ["[R] 재대전"] = new[] { "[R] Rematch", "[R] 再戦", "[R] 再战" },
            ["[Esc] 나가기"] = new[] { "[Esc] Exit", "[Esc] 退出", "[Esc] 退出" },
            ["O  다시하기"] = new[] { "O  Rematch", "O  もう一度", "O  再来一局" },
            ["O  준비"] = new[] { "O  Ready", "O  準備", "O  准备" },
            ["X  나가기"] = new[] { "X  Exit", "X  退出", "X  退出" },
            ["P{0} 승리     세트 {1} : {2}"] = new[] { "P{0} Wins     Sets {1} : {2}", "P{0}の勝利     セット {1} : {2}", "P{0} 获胜     局数 {1} : {2}" },
            ["준비 완료 / 상대를 기다리는 중   (R, O 다시 누르면 취소)"] = new[] { "Ready / Waiting for opponent   (press R or O again to cancel)", "準備完了 / 対戦相手を待っています   (R/Oをもう一度押すとキャンセル)", "已准备 / 正在等待对手   （再按 R、O 取消）" },
            ["다시 시작합니다"] = new[] { "Restarting", "再開します", "即将重新开始" },
            ["R, O  다시하기 준비   /   둘 다 준비하면 새 경기"] = new[] { "R, O  Ready for rematch   /   New match when both are ready", "R/O  再戦の準備   /   両者準備で新しい試合", "R、O  准备再战   /   双方准备后开始新比赛" },
            ["R, O  다시하기"] = new[] { "R, O  Rematch", "R/O  もう一度", "R、O  再来一局" },
            ["친구에게 방 코드를 보내 주세요 / 기다리는 동안 자유롭게 움직일 수 있어요"] = new[] { "Send the room code to a friend / Move freely while you wait", "友達にルームコードを送ってください / 待っている間は自由に動けます", "把房间代码发给好友 / 等待时可以自由移动" },
            ["R, O  준비   /   둘 다 준비하면 경기 시작"] = new[] { "R, O  Ready   /   Match starts when both are ready", "R/O  準備   /   両者準備で試合開始", "R、O  准备   /   双方准备后开始比赛" },
            ["메인으로"] = new[] { "Main Menu", "メインへ", "主菜单" },
            ["P{0} 승리"] = new[] { "P{0} Wins", "P{0}の勝利", "P{0} 获胜" },
            ["다시하기?"] = new[] { "Play again?", "もう一度?", "再来一局？" },
            ["세트   {0} : {1}"] = new[] { "Sets   {0} : {1}", "セット   {0} : {1}", "局数   {0} : {1}" },

            // 카드
            ["카드"] = new[] { "Card", "カード", "卡牌" },
            ["카드 {0}"] = new[] { "Card {0}", "カード {0}", "卡牌 {0}" },
            ["한 방"] = new[] { "One Hit", "一撃", "一击" },
            ["맷집"] = new[] { "Toughness", "タフネス", "抗打" },
            ["멀리 던지기"] = new[] { "Long Throw", "遠投げ", "远掷" },
            // 파워업 카드 8종(2026-12-08, 임시 번역)
            ["파편 채굴"] = new[] { "Shard Miner", "破片採掘", "碎片采掘" },
            ["팽창 파편"] = new[] { "Swelling Shard", "膨張破片", "膨胀碎片" },
            ["싹쓸이 잡기"] = new[] { "Sweep Grab", "根こそぎつかみ", "横扫抓取" },
            ["유성화"] = new[] { "Meteorize", "流星化", "流星化" },
            ["관통 투척"] = new[] { "Piercing Throw", "貫通投げ", "贯穿投掷" },
            ["거대화"] = new[] { "Heavyweight", "巨大化", "巨大化" },
            ["투척 점멸"] = new[] { "Throw Blink", "投げワープ", "投掷闪现" },
            ["돌진 잡기"] = new[] { "Rush Grab", "突進つかみ", "突进抓取" },
            ["{0} 획득"] = new[] { "{0} acquired", "{0} 獲得", "获得 {0}" },
            ["{0} 선택 중"] = new[] { "{0} is choosing", "{0} 選択中", "{0} 正在选择" },

            // 연습
            ["[R] 대결 시작"] = new[] { "[R] Start Duel", "[R] 対戦開始", "[R] 开始对战" },
            ["[B] 봇 켜기"] = new[] { "[B] Bot On", "[B] ボットON", "[B] 开启机器人" },
            ["[B] 봇 끄기"] = new[] { "[B] Bot Off", "[B] ボットOFF", "[B] 关闭机器人" },
            ["더미"] = new[] { "Dummy", "ダミー", "假人" },
            ["봇"] = new[] { "Bot", "ボット", "机器人" },
            ["대결|준비 중"] = new[] { "Getting ready", "準備中", "准备中" },
            ["쉬움"] = new[] { "Easy", "やさしい", "简单" },
            ["보통"] = new[] { "Normal", "ふつう", "普通" },
            ["어려움"] = new[] { "Hard", "むずかしい", "困难" },
            ["[R] 시작   [T] 취소"] = new[] { "[R] Start   [T] Cancel", "[R] 開始   [T] キャンセル", "[R] 开始   [T] 取消" },
            ["맵 변경"] = new[] { "Change Map", "マップ変更", "更换地图" },
            ["기본 조작"] = new[] { "Basics", "基本操作", "基本操作" },
            ["이동"] = new[] { "Move", "移動", "移动" },
            ["{A} / {D}로 좌우 이동"] = new[] { "Move left and right with {A} / {D}", "{A} / {D}で左右に移動", "用 {A} / {D} 左右移动" },
            ["점프"] = new[] { "Jump", "ジャンプ", "跳跃" },
            ["{Space}로 점프"] = new[] { "Jump with {Space}", "{Space}でジャンプ", "按 {Space} 跳跃" },
            ["이단점프"] = new[] { "Double Jump", "二段ジャンプ", "二段跳" },
            ["{@점프} 중에 {Space} 한 번 더"] = new[] { "{Space} again during a {@Jump}", "{@ジャンプ}中にもう一度{Space}", "{@跳跃}时再按一次 {Space}" },
            ["벽타기"] = new[] { "Wall Climb", "壁のぼり", "爬墙" },
            ["벽에 붙어서 {A}+{W} 또는 {D}+{W}"] = new[] { "Against a wall, {A}+{W} or {D}+{W}", "壁に張り付いて{A}+{W}または{D}+{W}", "贴墙按 {A}+{W} 或 {D}+{W}" },
            ["박치기"] = new[] { "Headbutt", "頭突き", "头槌" },
            ["빠른 박치기"] = new[] { "Quick Headbutt", "クイック頭突き", "快速头槌" },
            ["{RMB} 짧게 누른 뒤 떼기"] = new[] { "Tap {RMB} and release", "{RMB}を短く押して離す", "短按 {RMB} 后松开" },
            ["강한 박치기"] = new[] { "Power Headbutt", "パワー頭突き", "强力头槌" },
            ["{RMB} 길게 누른 뒤 떼기"] = new[] { "Hold {RMB}, then release", "{RMB}を長押ししてから離す", "长按 {RMB} 后松开" },
            ["잡기 / 던지기"] = new[] { "Grab / Throw", "つかみ / 投げ", "抓取 / 投掷" },
            ["잡기 준비"] = new[] { "Grab Stance", "つかみ構え", "抓取架势" },
            ["{LMB} 길게 누르기"] = new[] { "Hold {LMB}", "{LMB}を長押し", "长按 {LMB}" },
            ["잡기"] = new[] { "Grab", "つかみ", "抓取" },
            ["주변에서 {LMB} 누르기, 또는 누른 채 다가가 떼기"] = new[] { "Press {LMB} when close, or hold it, move in and release", "近くで{LMB}を押す、または押したまま近づいて離す", "在附近按 {LMB}，或按住靠近后松开" },
            ["던지기"] = new[] { "Throw", "投げ", "投掷" },
            ["{@잡기} 후 {LMB} 다시 누르기"] = new[] { "Press {LMB} again after a {@Grab}", "{@つかみ}の後にもう一度{LMB}", "{@抓取}后再按一次 {LMB}" },
            ["지형 파괴 / 파편"] = new[] { "Terrain / Debris", "地形破壊 / 破片", "地形破坏 / 碎片" },
            ["벽 파괴"] = new[] { "Break a Wall", "壁破壊", "破坏墙壁" },
            ["벽에 상대를 {@던지기} 또는 {@강한 박치기}"] = new[] { "{@Throw} your opponent into a wall or use a {@Power Headbutt}", "壁に相手を{@投げ}るか{@パワー頭突き}", "把对手{@投掷}到墙上或使用{@强力头槌}" },
            ["파편 던지기"] = new[] { "Throw Debris", "破片投げ", "投掷碎片" },
            ["상대를 벽에 {@던지기}한 뒤, 떨어진 파편을 {@잡기} 후 {@던지기}"] = new[] { "{@Throw} your opponent into a wall, then {@Grab} a fallen piece and {@Throw} it", "相手を壁に{@投げ}た後、落ちた破片を{@つかみ} {@投げ}", "把对手{@投掷}到墙上，然后{@抓取}掉落的碎片并{@投掷}" },
            ["봇과 대결"] = new[] { "Bot Duel", "ボットと対戦", "与机器人对战" },
            ["봇 켜기"] = new[] { "Bot On", "ボットON", "开启机器人" },
            ["{B}로 연습 상대 봇 켜기 / 끄기"] = new[] { "Turn the practice bot on / off with {B}", "{B}で練習相手のボットをON / OFF", "用 {B} 开启 / 关闭练习机器人" },
            ["대결 시작"] = new[] { "Start a Duel", "対戦開始", "开始对战" },
            ["{R}로 난이도를 고른 뒤 {R}로 시작"] = new[] { "Pick a difficulty with {R}, then start with {R}", "{R}で難易度を選び、{R}で開始", "用 {R} 选择难度后按 {R} 开始" },
            ["튜토리얼 완료"] = new[] { "Tutorial Complete", "チュートリアル完了", "教程完成" },

            // 옵션
            ["화면"] = new[] { "Display", "画面", "画面" },
            ["소리"] = new[] { "Sound", "サウンド", "声音" },
            ["접근성"] = new[] { "Accessibility", "アクセシビリティ", "辅助功能" },
            ["조작"] = new[] { "Controls", "操作", "操作" },
            ["끄기"] = new[] { "Off", "オフ", "关" },
            ["하"] = new[] { "Low", "低", "低" },
            ["중"] = new[] { "Med", "中", "中" },
            ["상"] = new[] { "High", "高", "高" },
            ["기본값 복원"] = new[] { "Reset", "初期化", "恢复默认" },
            ["재생"] = new[] { "Play", "再生", "播放" },
            ["언어"] = new[] { "Language", "言語", "语言" },
            ["화면 모드"] = new[] { "Display Mode", "画面モード", "显示模式" },
            ["해상도"] = new[] { "Resolution", "解像度", "分辨率" },
            ["효과음"] = new[] { "Sound Effects", "効果音", "音效" },
            ["배경음"] = new[] { "Music", "BGM", "背景音乐" },
            ["화면 흔들림"] = new[] { "Screen Shake", "画面の揺れ", "画面震动" },
            ["번쩍임"] = new[] { "Flashes", "フラッシュ", "闪光" },
            ["키 변경"] = new[] { "Key Bindings", "キー設定", "按键设置" },
            ["준비 중"] = new[] { "Coming soon", "準備中", "即将推出" },
            ["새 화면 유지"] = new[] { "Keep display", "この設定を維持", "保留显示设置" },
            ["취소"] = new[] { "Cancel", "キャンセル", "取消" },
            ["적용"] = new[] { "Apply", "適用", "应用" },
            ["전체 화면"] = new[] { "Fullscreen", "フルスクリーン", "全屏" },
            ["테두리 없는 창"] = new[] { "Borderless", "ボーダーレス", "无边框窗口" },
            ["창 모드"] = new[] { "Windowed", "ウィンドウ", "窗口" },
            ["지금 {0}"] = new[] { "Now {0}", "現在 {0}", "当前 {0}" },
            ["/ {0}초 후 이전 화면"] = new[] { "/ Reverting in {0}s", "/ {0}秒後に元に戻ります", "/ {0} 秒后恢复" },
            ["이전 화면"] = new[] { "Revert", "元に戻す", "恢复" },
            ["유지"] = new[] { "Keep", "維持", "保留" },
            ["{0} 적용 전"] = new[] { "{0} (not applied)", "{0} 未適用", "{0}（未应用）" },
        };
    }
}
