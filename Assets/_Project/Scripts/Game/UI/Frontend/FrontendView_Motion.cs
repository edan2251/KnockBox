using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.UI;
using static Knockbox.Game.UI.FrontendWidgets;
using static Knockbox.Game.UI.FrontendMotion;

namespace Knockbox.Game.UI
{
    public sealed partial class FrontendView
    {
        MatchRunner motionRunner;
        MatchPresenter motionPresenter;
        [SerializeField] FrontendScoreView points;
        [SerializeField] Button resultReady;
        [SerializeField] Text startCue;
        [SerializeField] CanvasGroup lobbyAlpha, winAlpha, scoreAlpha, questionAlpha;
        [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("pickHintAlpha")] CanvasGroup podiumHintAlpha;
        [SerializeField] CanvasGroup[] plateAlpha = new CanvasGroup[2];
        [SerializeField] RectTransform[] menuEntries, roomEntries;
        [SerializeField] Vector2[] menuEntryPositions, roomEntryPositions;
        [SerializeField] CanvasGroup[] menuEntryAlpha, roomEntryAlpha;
        int resultWinner;
        bool resultReady0, resultReady1;
        float resultAge;
        bool vsImpactPlayed, vsActorsPlayed;
        bool MatchHudVisible => Screen == FrontendScreen.Hidden;
        public FrontendScoreView Points => points;
        public float DividerCenter => split.center;
        public bool RematchVisible => Screen == FrontendScreen.Result && motionRunner.World.State.Match.PhaseTick >= motionRunner.World.Config.Match.MatchEndMinTicks;
        public int IntroRevealTick => Mathf.Max(0, motionRunner.World.Config.Match.CountdownForRound(1) - motionRunner.World.Config.Match.CountdownTicks);

        void BuildMotionUI()
        {
            lobbyAlpha = lobby.gameObject.AddComponent<CanvasGroup>();
            lobbyAlpha.alpha = 0; menuAlpha.alpha = 0;
            winAlpha = resultTitle.gameObject.AddComponent<CanvasGroup>();
            scoreAlpha = resultScore.gameObject.AddComponent<CanvasGroup>();
            questionAlpha = resultHint.gameObject.AddComponent<CanvasGroup>();
            podiumHintAlpha = podiumHint.gameObject.AddComponent<CanvasGroup>();
            for (int p = 0; p < 2; p++) plateAlpha[p] = nameplates[p].AddComponent<CanvasGroup>();
            resultScore.fontSize = 78;
            resultHint.font = Theme.titleFont; resultHint.fontSize = 82;
            resultHint.rectTransform.anchoredPosition = new Vector2(510, -340);
            resultHint.rectTransform.sizeDelta = new Vector2(900, 160);
            resultReady = Button(duel, "Ready_for_rematch", new Rect(730, 530, 190, 170), "O", Theme, PaletteAsset.Transparent, Theme.white, () => Rematch?.Invoke(), 110);
            resultBack.GetComponentInChildren<Text>().text = "X";
            resultBack.GetComponentInChildren<Text>().fontSize = 110;
            resultBack.image.color = PaletteAsset.Transparent;
            resultBack.GetComponent<RectTransform>().anchoredPosition = new Vector2(1000, -530);
            resultBack.GetComponent<RectTransform>().sizeDelta = new Vector2(190, 170);
            var backLabel = resultBack.GetComponentInChildren<Text>().rectTransform;
            backLabel.sizeDelta = new Vector2(170, 162);
            resultReady.gameObject.SetActive(false);
            BuildRematchDim();
            points = new FrontendScoreView(stage, Theme, motionPresenter);
            // 경기 UI를 초상보다 위에 유지한다.
            inventory.SetAsLastSibling();
            points.Root.SetAsLastSibling();
            startCue = Text(stage, "Round_start_cue", new Rect(690, 430, 540, 150), "GO", Theme.titleFont, 112, Theme.white);
            ReadableOnDivider(startCue, 4);
            CaptureEntries(menuAlpha.transform, out menuEntries, out menuEntryPositions, out menuEntryAlpha);
            CaptureEntries(lobby, out roomEntries, out roomEntryPositions, out roomEntryAlpha);
        }

        static void CaptureEntries(Transform parent, out RectTransform[] entries, out Vector2[] positions, out CanvasGroup[] groups)
        {
            int count = parent.childCount;
            entries = new RectTransform[count]; positions = new Vector2[count]; groups = new CanvasGroup[count];
            for (int i = 0; i < count; i++)
            {
                entries[i] = parent.GetChild(i) as RectTransform;
                positions[i] = entries[i].anchoredPosition;
                groups[i] = entries[i].GetComponent<CanvasGroup>();
                if (groups[i] == null) groups[i] = entries[i].gameObject.AddComponent<CanvasGroup>();
            }
        }

        void BeginScreenMotion(FrontendScreen screen)
        {
            ShowRematchDim(screen == FrontendScreen.Result);
            resultReady.gameObject.SetActive(false);
            startCue.gameObject.SetActive(false);
            points.Root.gameObject.SetActive(MatchHudVisible);
            matte.color = Theme.background;
            if (screen == FrontendScreen.Main || screen == FrontendScreen.Join || screen == FrontendScreen.Waiting || screen == FrontendScreen.Ended)
            {
                // 메인↔로비는 같은 배경 위에서 서로 다른 방향으로 지나간다.
                menuAlpha.gameObject.SetActive(screen != FrontendScreen.Ended); lobby.gameObject.SetActive(true);
            }
            vsImpactPlayed = vsActorsPlayed = false;
            winAlpha.alpha = scoreAlpha.alpha = 1; questionAlpha.alpha = 0;
        }

        void AnimateScreen()
        {
            float age = Time.unscaledTime - enteredAt;
            veil.color = PaletteAsset.Transparent;
            ApplyMenuBackdrop(false);
            if (Screen == FrontendScreen.Main || Screen == FrontendScreen.Join || Screen == FrontendScreen.Waiting || Screen == FrontendScreen.Options || Screen == FrontendScreen.Ended)
            {
                bool main = Screen == FrontendScreen.Main, ended = Screen == FrontendScreen.Ended;
                bool room = Screen == FrontendScreen.Join || Screen == FrontendScreen.Waiting || ended;
                float speed = 1 - Mathf.Exp(-16 * Time.unscaledDeltaTime);
                // 연습으로 나가는 동안(2026-11-21)은 메뉴도 함께 사라져 연습 경기의 재구성으로 이어진다.
                menuAlpha.alpha = Mathf.Lerp(menuAlpha.alpha, main && spaceExit != SpaceExit.Practice ? 1 : 0, speed);
                lobbyAlpha.alpha = Mathf.Lerp(lobbyAlpha.alpha, room && !HideRoomPanel ? 1 : 0, speed);
                // 연습으로 나가는 동안은 메뉴를 누를 수 없다(공간이 닫힌 뒤 연습이 시작된다).
                menuAlpha.interactable = menuAlpha.blocksRaycasts = main && !StartupSplashActive && spaceExit != SpaceExit.Practice;
                lobbyAlpha.interactable = lobbyAlpha.blocksRaycasts = room && !HideRoomPanel;
                AnimateMenuColumn(main, age);
                if (Screen == FrontendScreen.Options) AnimateOptions(age);
                if (ended)
                {
                    ArrangeEndedRoom();
                    foreach (var group in roomEntryAlpha) group.alpha = Out(age / .24f);
                }
                else
                {
                    lobby.anchoredPosition = new Vector2(900 + 100 * (1 - lobbyAlpha.alpha), -230);
                    if (!main) AnimateEntries(roomEntries, roomEntryPositions, roomEntryAlpha, age);
                }
                // 메인 화면 공간(2026-11-21)이 열려 있으면 단색 배경을 장면이 보이는 만큼 걷어 월드(로비 공간)가 보이게 한다.
                ApplyMenuBackdrop(true);
                return;
            }
            if (Screen == FrontendScreen.Hidden) return;
            if (Screen == FrontendScreen.Podium || Screen == FrontendScreen.Lobby) { AnimatePodium(); return; }
            float entry = Out(age / .42f);
            float exit = 0;
            if (Screen == FrontendScreen.Versus)
            {
                float tick = motionRunner.World.State.Match.PhaseTick + motionRunner.RenderAlpha;
                if (IntroRevealTick >= CardCollectionRules.IntroVsTicks)
                {
                    AnimateImpactVersus(tick);
                    return;
                }
                entry = Out(Range(tick, 9, 33));
                exit = Smooth(Range(tick, IntroRevealTick - 22, IntroRevealTick));
                float actorExit = Smooth(Range(tick, IntroRevealTick - 18, IntroRevealTick));
                float plateEntry = Out(Range(tick, 18, 42));
                float plateExit = Smooth(Range(tick, IntroRevealTick - 12, IntroRevealTick));
                split.SetCenter(.5f); split.SetOpening(Mathf.Max(1 - Out(tick / 18), exit));
                matte.color = PaletteAsset.WithAlpha(Theme.background, 1 - exit);
                vsText.rectTransform.localScale = Vector3.one * Pop(Range(tick, 18, 42)) * (1 + plateExit * .25f);
                vsText.color = PaletteAsset.WithAlpha(Theme.white, Range(tick, 18, 27) * (1 - plateExit));
                for (int p = 0; p < 2; p++)
                {
                    float direction = p == 0 ? -1 : 1;
                    portraits[p].anchoredPosition = portraitPositions[p] + Vector2.right * direction * ((1 - entry) * 220 + actorExit * 1000);
                    portraitAlpha[p].alpha = Range(tick, 9, 20) * (1 - actorExit);
                    Plate(p, direction * ((1 - plateEntry) * 320 + plateExit * 900), 1, plateEntry * (1 - plateExit));
                }
                return;
            }
            split.SetOpening(0);
            if (Screen == FrontendScreen.Result) AnimateResult();
        }

        static void AnimateEntries(RectTransform[] items, Vector2[] home, CanvasGroup[] groups, float age)
        {
            for (int i = 0; i < items.Length; i++)
            {
                float t = Range(age, i * .045f, .32f + i * .045f);
                items[i].anchoredPosition = home[i] + Vector2.right * 85 * (1 - Out(t));
                groups[i].alpha = Out(t);
            }
        }

        void ArrangeEndedRoom()
        {
            var title = lobbyTitle.rectTransform;
            var message = Status.rectTransform;
            var back = (RectTransform)lobbyBack.transform;
            const float gap = 24;
            float height = title.rect.height + message.rect.height + back.rect.height + gap * 2;
            float width = lobby.rect.width;
            lobby.anchoredPosition = new Vector2((menu.rect.width - width) * .5f, -(menu.rect.height - height) * .5f);
            title.anchoredPosition = new Vector2((width - title.rect.width) * .5f, 0);
            message.anchoredPosition = new Vector2((width - message.rect.width) * .5f, -title.rect.height - gap);
            back.anchoredPosition = new Vector2((width - back.rect.width) * .5f, -title.rect.height - message.rect.height - gap * 2);
        }

        void AnimateImpactVersus(float tick)
        {
            if (tick >= 36 && !vsImpactPlayed) { vsImpactPlayed = true; motionPresenter.SfxPlayer.Play(Sfx.Clash, .55f, .85f); }
            if (tick >= 42 && !vsActorsPlayed) { vsActorsPlayed = true; motionPresenter.SfxPlayer.Play(Sfx.Dash, .35f, 1.2f); }
            // 느린 출발→가속 충돌. 캐릭터/명판은 배경이 닫힌 뒤 진입하고, 정착 후 2초간 유지한다.
            float close = In(Range(tick, 0, 36));
            float impact = Mathf.Sin(Range(tick, 36, 42) * Mathf.PI) * .012f;
            float exit = In(Range(tick, IntroRevealTick - 30, IntroRevealTick));
            split.SetCenter(.5f); split.SetOpening(Mathf.Max(1 - close + impact, exit));
            matte.color = PaletteAsset.WithAlpha(Theme.background, 1 - exit);
            float actor = Pop(Range(tick, 42, 66));
            float plate = Out(Range(tick, 48, 70));
            float actorExit = In(Range(tick, IntroRevealTick - 28, IntroRevealTick));
            for (int p = 0; p < 2; p++)
            {
                float side = p == 0 ? -1 : 1;
                portraits[p].anchoredPosition = portraitPositions[p] + Vector2.right * side * (1100 * (1 - actor) + 1350 * actorExit);
                portraitAlpha[p].alpha = tick < 42 ? 0 : 1;
                Plate(p, side * (650 * (1 - plate) + 1100 * actorExit), 1, tick < 48 ? 0 : 1);
            }
            float title = Pop(Range(tick, 51, 70));
            vsText.rectTransform.localScale = Vector3.one * title * (1 + exit * .2f);
            vsText.color = PaletteAsset.WithAlpha(Theme.white, Out(Range(tick, 51, 57)) * (1 - exit));
        }

        void Plate(int slot, float shift, float brightness, float opacity = 1)
        {
            plateAlpha[slot].alpha = opacity;
            var rect = (RectTransform)nameplates[slot].transform;
            rect.anchoredPosition = new Vector2((slot == 0 ? -38 : 1458) + shift, -162);
            rect.GetComponent<FrontendGraphic>().color = Color.Lerp(Theme.background, playerColors[slot], brightness);
            rect.GetComponent<FrontendGraphic>().SetVerticesDirty();
            nameTexts[slot].color = Color.Lerp(Theme.background, ink, brightness);
            // 같은 색으로 진입하는 글자도 페이드/재활성화 중 메시를 갱신한다.
            nameTexts[slot].SetVerticesDirty();
        }

        void AnimateResult()
        {
            resultAge = motionRunner.World.State.Match.PhaseTick / 60f;
            float expand = Smooth(Range(resultAge, 0, .42f));
            float center = Smooth(Range(resultAge, 2.65f, 3.12f));
            float actorEntry = Out(Range(resultAge, .16f, .64f));
            float plateEntry = Out(Range(resultAge, .28f, .72f));
            float actorsReturn = Out(Range(resultAge, 2.85f, 3.40f));
            float platesReturn = Out(Range(resultAge, 2.98f, 3.48f));
            split.SetCenter(Mathf.Lerp(Mathf.Lerp(.5f, resultWinner == 0 ? .88f : .12f, expand), .5f, center));
            split.SetOpening(1 - Out(Range(resultAge, 0, .42f)));
            for (int p = 0; p < 2; p++)
            {
                bool winner = p == resultWinner;
                float appear = winner ? actorEntry : actorsReturn;
                float plateAppear = winner ? plateEntry : platesReturn;
                float direction = p == 0 ? -1 : 1;
                portraits[p].gameObject.SetActive(winner || actorsReturn > 0);
                nameplates[p].SetActive(winner || platesReturn > 0);
                portraitAlpha[p].alpha = appear;
                // 승리 강조 때도 자기 쪽 가장자리 구도. 상대는 재대결 질문이 열릴 때 돌아온다.
                portraits[p].anchoredPosition = portraitPositions[p] + Vector2.right * direction * 200 * (1 - appear);
                Plate(p, direction * 260 * (1 - plateAppear), 1, plateAppear);
            }
            // 완성된 배경·초상·명판 위를 같은 검은 오버레이로 덮는다.
            // 캐릭터 알파를 낮춰 얼굴/눈이 배경에 비쳐 사라지는 현상을 피한다.
            split.SetSides(Theme.selectedLeft, Theme.selectedRight);
            float leftDim = Mathf.Lerp(resultWinner == 0 ? 0 : .88f, resultReady0 ? 0 : RematchDimOpacity, center);
            float rightDim = Mathf.Lerp(resultWinner == 1 ? 0 : .88f, resultReady1 ? 0 : RematchDimOpacity, center);
            SetRematchDim(split.center, split.Opening, leftDim, rightDim);
            float x = resultWinner == 0 ? 170 : 1050;
            resultTitle.rectTransform.sizeDelta = new Vector2(700, 170);
            float textExit = Smooth(Range(resultAge, 2.80f, 3.18f));
            resultTitle.rectTransform.anchoredPosition = new Vector2(x, -350 + (1 - Out(Range(resultAge, .34f, .72f))) * 140 + textExit * 300);
            resultScore.rectTransform.anchoredPosition = new Vector2(x - 10, -510 + (1 - Out(Range(resultAge, .42f, .78f))) * 90 + textExit * 250);

            winAlpha.alpha = Out(Range(resultAge, .34f, .55f)) * (1 - textExit);
            scoreAlpha.alpha = Out(Range(resultAge, .42f, .65f)) * (1 - textExit);
            float question = Out(Range(resultAge, 3.12f, 3.5f));
            questionAlpha.alpha = question;
            resultHint.rectTransform.anchoredPosition = new Vector2(510, -340 - (1 - question) * 90);
            resultReady.gameObject.SetActive(question > 0);resultBack.gameObject.SetActive(question > 0);
            resultReady.interactable = RematchVisible && !(localSlot == 0 ? resultReady0 : resultReady1);
            resultBack.interactable = RematchVisible;
            resultReady.image.color = PaletteAsset.Transparent;
            resultReady.GetComponentInChildren<Text>().color = PaletteAsset.WithAlpha(Theme.white, question);
            resultBack.GetComponentInChildren<Text>().color = PaletteAsset.WithAlpha(Theme.white, question);
            ((RectTransform)resultReady.transform).anchoredPosition = new Vector2(730, -530 - (1 - question) * 120);
            ((RectTransform)resultBack.transform).anchoredPosition = new Vector2(1000, -530 - (1 - question) * 120);
        }

        /// <summary>
        /// 라운드 조명 밝기(0~1). KO 퇴장 중 조명을 내리고, 다음 맵이 자리 잡는 동안 올린다.
        /// 첫 카운트다운 숫자가 나오기 전에 조명 밝기가 안정된다.
        /// </summary>
        public static float RoundLight(MatchPhase phase, bool countIn, float rebuild, float exit)
        {
            if (!countIn) return 1f;
            switch (phase)
            {
                case MatchPhase.Countdown: return Smooth(Range(rebuild, 0f, .90f));
                case MatchPhase.KO: return 1 - Smooth(Range(exit, 0, .55f));
                case MatchPhase.RoundEnd:
                case MatchPhase.RoundTransition:
                case MatchPhase.SetPick: return 0;
                default: return 1;
            }
        }

        /// <summary>연습 자유 공간에 들어오거나 맵을 바꾼 뒤 맵이 올라와 자리 잡는 틱 수(화면 전용, 그동안도 조작할 수 있다).</summary>
        const float PracticeBuildTicks = 40;

        /// <summary>
        /// 연습 자유 공간(2026-11-30): 카운트다운 없이 맵이 경기 시작처럼 한 번 올라와 자리 잡고, 그 뒤는 싸움 중과 같은 무대다.
        /// 점수판·체력 막대는 숨긴다(위쪽 가운데는 연습 이름 줄, 머리 위는 연습 표식).
        /// </summary>
        void PresentPracticeSpace(SimWorld w)
        {
            float tick = w.State.Match.PhaseTick + motionRunner.RenderAlpha;
            float build = Range(tick, 0, PracticeBuildTicks);
            float spawn = Pop(Range(build, .38f, .84f));
            bool settled = build >= 1;
            float roundLight = RoundLight(settled ? MatchPhase.Fighting : MatchPhase.Countdown, CardCollectionRules.HasCountIn(w.Config.Match), build, 0);
            points.Root.gameObject.SetActive(false);
            startCue.gameObject.SetActive(false);
            // 대결 시작 연출(2026-12-02): 맵이 다 올라온 뒤에만 시작되므로 재구성 진행과 겹치지 않는다.
            var session = practiceState.Free ? practiceState.Session : null;
            if (session != null && session.Evolving)
            {
                PresentPracticeEvolution(w, session);
                return;
            }
            EndPracticeEvolution();
            motionPresenter.LobbyMarkerFade = 1f;
            // 체력 막대·작은 이름표는 숨긴다(결과 공간·로비처럼 머리 위 표식이 이름을 맡는다).
            motionPresenter.PresentFrontendStage(build, true, Out(build), spawn, spawn, (1 - Out(Range(build, .38f, .84f))) * 2.2f, settled, roundLight,
                false, false);
            motionPresenter.Background.SetRoundLightPulse(-1);
            // 난이도 고르기 전의 진화(2026-12-07): 제자리 점프·번쩍임.
            PresentPracticeMorph(w, session);
        }

        /// <summary>MatchPresenter가 IK 렌더링 뒤 호출한다. 두 선수의 재등장에는 같은 진행도를 쓴다.</summary>
        public void PresentMatchFrame()
        {
            if (motionRunner == null || points == null) return;
            var w = motionRunner.World;var m = w.State.Match;
            // 메인 화면 공간의 근접 구도(2026-11-21)는 그 공간에서만 쓴다.
            if (!(MenuSpaceActive && w.InLobby && MenuScreen)) ResetCloseFraming(w.InLobby);
            // 결과 글자는 결과 공간(발표가 켜진 설정)에서만 보이고, 새 경기·로비로 나가면 사라진다.
            if (!ResultsCeremony(w)) HideResultSign();
            if (w.Config.Match.IntroCountdownTicks <= 0)
            {
                motionPresenter.PresentFrontendStage(1, true, 1, 1, 1, 0, true);
                motionPresenter.Background.SetRoundLightPulse(-1);
                points.Root.gameObject.SetActive(false); return;
            }
            if (w.InFreeSpace || w.InLobbyExit)
            {
                PresentResultsSpace(w);
                return;
            }
            if (w.InPractice)
            {
                PresentPracticeSpace(w);
                return;
            }
            bool countdown = m.Phase == MatchPhase.Countdown, ko = m.Phase == MatchPhase.KO;
            bool fighting = m.Phase == MatchPhase.Fighting;
            float tick = m.PhaseTick + motionRunner.RenderAlpha;
            bool countIn = CardCollectionRules.HasCountIn(w.Config.Match);
            float t = ko ? (m.Forfeited ? Range(tick, 72, SimWorld.ForfeitKoTicks) : Range(tick, countIn ? 84 : 0, w.Config.Match.KoTicks)) : 0;
            int buildStart = m.Round == 1 ? IntroRevealTick : 0;
            int buildEnd = countIn ? buildStart + CardCollectionRules.RebuildTicks : w.Config.Match.CountdownForRound(m.Round) - 5;
            float build = countdown ? Range(tick, buildStart, buildEnd) : 1;
            float spawn = countdown ? Pop(Range(build, .38f, .84f)) : fighting || ko ? 1 : 0;
            float shrink = m.Forfeited ? 1 : 1 - Out(Range(t, .18f, .38f));
            float exit = ko ? Range(t, .48f, 1) : fighting || countdown ? 0 : 1;
            float roundLight = RoundLight(m.Phase, countIn, build, exit);
            float opacity = countdown ? Out(build) : 1 - Smooth(exit);
            Vector2 origin = Vector2.zero;
            if (ko && m.RoundWinner >= 0 && Camera.main != null)
            {
                var screen = Camera.main.WorldToScreenPoint(motionPresenter.Fighter(m.RoundWinner).BodyCenter);
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(stage, screen, null, out var local))
                    origin = local + new Vector2(960, -540);
            }
            points.Render(motionRunner.FrontendWorld.State, w.Config, MatchHudVisible, origin, motionRunner.RenderAlpha);
            float s0 = ko && m.RoundWinner == 0 ? shrink : spawn;
            float s1 = ko && m.RoundWinner == 1 ? shrink : spawn;
            motionPresenter.PresentFrontendStage(countdown ? build : exit, countdown, opacity, s0, s1,
                countdown ? (1 - Out(Range(build, .38f, .84f))) * 2.2f : 0, fighting, roundLight, false);
            motionPresenter.Background.SetRoundLightPulse(-1);
            bool cue = countdown && (countIn ? tick >= buildEnd : build >= .86f) && Screen == FrontendScreen.Hidden;
            startCue.gameObject.SetActive(cue);
            if (cue)
            {
                int beat = countIn ? Mathf.Min(3, (int)(tick - buildEnd) / CardCollectionRules.CountBeatTicks) : 3;
                float beatTime = countIn ? (tick - buildEnd - beat * CardCollectionRules.CountBeatTicks) / 24f : Range(build, .86f, 1);
                startCue.text = beat == 3 ? "GO" : (3 - beat).ToString();
                startCue.rectTransform.localScale = Vector3.one * (1.28f - .28f * Out(beatTime));
                startCue.rectTransform.anchoredPosition = new Vector2(690, -430 - 60 * (1 - Out(beatTime)));
            }
        }
    }
}
