using System;
using System.Linq;
using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Serialization;
using UnityEngine.UI;
using static Knockbox.Game.UI.FrontendWidgets;

namespace Knockbox.Game.UI
{
    /// <summary>Podium은 결과 공간(경기 뒤 자유 조작) 위의 작은 결과 표시다. 월드가 보이며 매트로 가리지 않는다.
    /// 카드 선택은 경기 화면(Hidden) 위의 모놀리스 무대가 맡는다(2026-12-05 기존 카드 패널 삭제).</summary>
    public enum FrontendScreen { Hidden, Main, Join, Waiting, Versus, Result, Podium, Lobby, Options, Ended }

    /// <summary>승인된 R5 구도. 화면만 그리며 경기 상태는 쓰지 않는다.</summary>
    [DefaultExecutionOrder(200)]
    public sealed partial class FrontendView : MonoBehaviour
    {
        internal void PlayButtonSound(Sfx cue, float gain)
        {
            // Removing the cover can give a stationary pointer its first hover.
            if (StartupSplashActive || (cue == Sfx.UiFocus && Time.frameCount <= startupMenuOpenedFrame + 1)) return;
            motionPresenter?.SfxPlayer?.Play(cue, gain);
        }

        internal void BindButtonSounds()
        {
            foreach (var button in GetComponentsInChildren<Button>(true))
                if (!button.TryGetComponent<FrontendButtonAudio>(out _))
                    FrontendButtonAudio.Bind(button, Sfx.UiConfirm);
            FrontendButtonAudio.Bind(lobbyBack, Sfx.UiBack);
            FrontendButtonAudio.Bind(join, Sfx.Count); // 성공과 입력 오류를 구분하는 참가 동작이 재생한다.
            FrontendButtonAudio.Bind(resultBack, Sfx.UiBack);
            FrontendButtonAudio.Bind(escBack, Sfx.UiBack);
            FrontendButtonAudio.Bind(resultReady, Sfx.Count);
        }
        public event Action CreateRoom, OpenJoin, JoinRoom, Practice, Back, CopyCode;
        public event Action Rematch;
        public FrontendScreen Screen { get; private set; }
        [field: SerializeField] public InputField CodeInput { get; private set; }
        [field: SerializeField] public Text Status { get; private set; }
        [field: SerializeField] public Canvas Canvas { get; private set; }
        [field: SerializeField] public FrontendTheme Theme { get; private set; }
        public RectTransform Stage => stage;
        public RectTransform Portrait(int slot) => portraits[slot];

        [SerializeField] RectTransform stage, menu, lobby, duel, inventory;
        [SerializeField] Vector2[] portraitPositions = new Vector2[2];
        /// <summary>선수당 보유 카드 칸(경기 시작 1장 + 세트 패배 보상 최대 4장, 2026-12-05 4 → 5칸).</summary>
        public const int OwnedSlots = AugmentState.Capacity;
        readonly Text[,] ownedCards = new Text[2,OwnedSlots];
        [SerializeField] RectTransform[] portraits = new RectTransform[2];
        [SerializeField] CanvasGroup[] portraitAlpha = new CanvasGroup[2];
        [SerializeField] Text[] nameTexts = new Text[2];
        [SerializeField] GameObject[] nameplates = new GameObject[2];
        [SerializeField] FrontendButtonMotion[] menuButtons = new FrontendButtonMotion[3];
        readonly Color[] playerColors = new Color[2];
        [SerializeField] FrontendGraphic split;
        /// <summary>결과 공간(Podium)의 준비 안내 한 줄. 예전 카드 패널의 안내 글자를 이어 쓴다.</summary>
        [SerializeField, FormerlySerializedAs("pickHint")] Text podiumHint;
        [SerializeField] Text logo, lobbyTitle, roomCode, vsText, resultTitle, resultScore, resultHint, setScore;
        [SerializeField] Button create, copy, join, practice, lobbyBack, resultBack, joinMenu;
        [SerializeField] Image veil, matte;
        [SerializeField] CanvasGroup menuAlpha;
        /// <summary>보유 칸 글자. 앞 8개는 4칸 시절 순서(P1 0~3, P2 0~3) 그대로, 9·10번째가 P1·P2의 다섯째 칸이다(<see cref="OwnedReference"/>).</summary>
        [SerializeField] Text[] ownedCardReferences = new Text[OwnedSlots*2];
        [SerializeField] bool authored;
        [SerializeField, HideInInspector] FrontendLayout layout = new FrontendLayout();
        public bool IsAuthored => authored;
        int localSlot;
        float enteredAt;
        Color ink;

        public void Build(MatchRunner runner, MatchPresenter presenter)
        {
            motionRunner = runner; motionPresenter = presenter;
            Theme = FrontendTheme.Load();
            ink = Theme.ink;
            playerColors[0] = presenter.Palette.FighterBody(0);
            playerColors[1] = presenter.Palette.FighterBody(1);
            var canvasObject = new GameObject("KNOCKBOX_UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            Canvas = canvasObject.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder = 100;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920,1080);
            scaler.matchWidthOrHeight = .5f;
            matte=Image(Canvas.transform,"Screen_background",new Rect(0,0,1920,1080),Theme.background);
            matte.rectTransform.anchorMin=Vector2.zero;matte.rectTransform.anchorMax=Vector2.one;
            matte.rectTransform.offsetMin=matte.rectTransform.offsetMax=Vector2.zero;
            if (EventSystem.current == null)
            {
                var events = new GameObject("KNOCKBOX_UI_input", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.transform.SetParent(transform,false);
                events.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }
            stage = Rect(Canvas.transform,"1920_x_1080_stage",0,0,1920,1080);
            stage.anchorMin=stage.anchorMax=stage.pivot=new Vector2(.5f,.5f);
            stage.anchoredPosition=Vector2.zero;
            var source = new FighterPortraitSource(transform,runner,presenter);

            menu=Rect(stage,"Main_and_lobby",0,0,1920,1080);
            Image(menu,"Background",new Rect(0,0,1920,1080),Theme.background);
            var mainContent=Rect(menu,"Menu",845,205,960,700);
            logo=Text(mainContent,"Logo",new Rect(0,0,960,150),Theme.logo,Theme.titleFont,128,Theme.white);
            create=Button(mainContent,"Create_room",new Rect(120,240,720,94),Theme.createRoom,Theme,PaletteAsset.Transparent,Theme.white,()=>CreateRoom?.Invoke(),40);
            joinMenu=Button(mainContent,"Join_room",new Rect(120,354,720,94),Theme.joinRoom,Theme,PaletteAsset.Transparent,Theme.white,()=>OpenJoin?.Invoke(),40);
            practice=Button(mainContent,"Practice",new Rect(120,468,720,94),Theme.practice,Theme,PaletteAsset.Transparent,Theme.white,()=>Practice?.Invoke(),40);
            BuildMenuPages(mainContent);
            menuButtons=new[]{create,joinMenu,practice,startGame,optionsButton,quitButton}
                .Select(b=>b.GetComponent<FrontendButtonMotion>()).ToArray();
            menuAlpha=mainContent.gameObject.AddComponent<CanvasGroup>();

            lobby=Rect(menu,"Room",900,230,820,720);
            lobbyTitle=Text(lobby,"Title",new Rect(0,0,820,110),"방 만들기",Theme.titleFont,68,Theme.white);
            roomCode=Text(lobby,"Room_code",new Rect(0,160,820,110),"",Theme.boldFont,90,playerColors[0]);
            var field=Image(lobby,"Join_code",new Rect(30,155,550,100),Theme.input);
            field.raycastTarget=true;
            CodeInput=field.gameObject.AddComponent<InputField>();
            CodeInput.textComponent=Text(field.transform,"Value",new Rect(18,8,514,84),"",Theme.textFont,46,Theme.white);
            CodeInput.placeholder=Text(field.transform,"Placeholder",new Rect(18,8,514,84),"방 코드",Theme.textFont,40,Theme.placeholder);
            CodeInput.characterLimit=12;
            CodeInput.lineType=InputField.LineType.SingleLine;
            CodeInput.contentType=InputField.ContentType.Alphanumeric;
            join=Button(lobby,"Join",new Rect(600,155,190,100),"참가",Theme,playerColors[1],ink,()=>JoinRoom?.Invoke(),34);
            copy=Button(lobby,"Copy_code",new Rect(250,280,320,70),"코드 복사",Theme,Theme.button,Theme.white,()=>CopyCode?.Invoke(),28);
            Status=Text(lobby,"Status",new Rect(0,390,820,140),"",Theme.textFont,30,Theme.status);
            lobbyBack=Button(lobby,"Back",new Rect(250,560,320,75),"돌아가기",Theme,PaletteAsset.Transparent,Theme.back,()=>Back?.Invoke(),28);
            BuildOptions(menu);

            duel=Rect(stage,"Shared_VS_and_cards",0,0,1920,1080);
            split=Rect(duel,"White_divider",0,0,1920,1080).gameObject.AddComponent<FrontendGraphic>();
            split.raycastTarget=false;
            var portraitClip=Rect(duel,"Shared_portrait_framing",0,0,1920,1080);
            portraitClip.gameObject.AddComponent<RectMask2D>();
            for(int slot=0;slot<2;slot++)
            {
                float x=slot==0?Theme.portraitOffset.x:1920-Theme.portraitOffset.x-Theme.portraitSize.x;
                portraits[slot]=source.Create(portraitClip,slot,new Rect(x,Theme.portraitOffset.y,Theme.portraitSize.x,Theme.portraitSize.y),true,slot==0?-Theme.portraitAngle:Theme.portraitAngle);
                portraitPositions[slot]=portraits[slot].anchoredPosition;
                portraitAlpha[slot]=portraits[slot].gameObject.AddComponent<CanvasGroup>();
                var plate=Rect(duel,"P"+(slot+1)+" name",slot==0?-38:1458,162,500,140);
                var graphic=plate.gameObject.AddComponent<FrontendGraphic>();
                graphic.shape=slot==0?FrontendGraphic.Shape.NameLeft:FrontendGraphic.Shape.NameRight;
                graphic.color=playerColors[slot];graphic.raycastTarget=false;
                nameplates[slot]=plate.gameObject;
                nameTexts[slot]=Text(plate,"Player",new Rect(80,10,340,120),"P"+(slot+1),Theme.boldFont,64,ink,slot==0?TextAnchor.MiddleLeft:TextAnchor.MiddleRight);
            }
            vsText=Text(duel,"VS",new Rect(790,365,340,210),"VS",Theme.titleFont,180,Theme.white);
            ReadableOnDivider(vsText,6);
            podiumHint=Text(duel,"Podium_hint",new Rect(450,226,1020,40),"",Theme.textFont,21,Theme.hint);
            ReadableOnDivider(podiumHint,2);
            resultTitle=Text(duel,"Winner",new Rect(470,65,980,190),"",Theme.titleFont,100,Theme.white);
            resultScore=Text(duel,"Set_score",new Rect(600,320,720,160),"",Theme.boldFont,110,Theme.white);
            resultHint=Text(duel,"Rematch",new Rect(420,820,1080,140),"",Theme.textFont,32,Theme.white);
            ReadableOnDivider(resultTitle,4);ReadableOnDivider(resultScore,4);ReadableOnDivider(resultHint,2);
            resultBack=Button(duel,"Return_to_menu",new Rect(755,980,410,65),"메인으로",Theme,Theme.background,Theme.white,()=>Back?.Invoke(),26);
            setScore=Text(stage,"Current_set_score",new Rect(740,62,440,52),"",Theme.boldFont,28,Theme.white);
            inventory=Rect(stage,"Acquired_cards",0,0,1920,1080);
            for(int slot=0;slot<2;slot++) for(int i=0;i<OwnedSlots;i++)
            {
                float x=slot==0?35+i*150:1885-(i+1)*150;
                var tile=Image(inventory,"P"+(slot+1)+"_acquired_"+i,new Rect(x,1010,140,48),Theme.inventory);
                ownedCards[slot,i]=Text(tile.transform,"Card_name",new Rect(4,2,132,44),"",Theme.boldFont,22,playerColors[slot]);
            }
            veil=Image(stage,"Transition",new Rect(0,0,1920,1080),PaletteAsset.Transparent);
            BuildMotionUI();
            BuildLobbyHud();
            BuildPracticeHud();
            BuildMenuSpaceUi();
            Show(FrontendScreen.Main);
            SetLocalSlot(0);
            for (int p=0;p<2;p++) for(int i=0;i<OwnedSlots;i++) ownedCardReferences[OwnedReference(p,i)]=ownedCards[p,i];
        }

        /// <summary>보유 칸 → ownedCardReferences 번호. 4칸 시절 저장 순서를 바꾸지 않으려고 다섯째 칸은 끝에 붙였다.</summary>
        public static int OwnedReference(int player,int index) => index<4 ? player*4+index : 8+player*(OwnedSlots-4)+(index-4);

        public void SetLocalSlot(int slot)
        {
            localSlot=slot;
            for(int i=0;i<2;i++)nameTexts[i].text="P"+(i+1)+(i==slot?"  "+Localization.T("나"):"");
            foreach(var button in menuButtons)button.UsePointerHighlight(playerColors[slot],ink,Theme.white);
            join.image.color=playerColors[1];
            roomCode.color=playerColors[slot];
        }

        public void Show(FrontendScreen screen)
        {
            if(Screen==screen && enteredAt>0) return;
            // 코드 입력·방 화면에서 돌아오면 게임 시작 하위 메뉴를 유지하고, 경기·결과에서 돌아오면 첫 메뉴로.
            if(screen==FrontendScreen.Main && Screen!=FrontendScreen.Join && Screen!=FrontendScreen.Waiting) StartMenuOpen=false;
            Screen=screen;enteredAt=pageChangedAt=Time.unscaledTime;
            if(screen!=FrontendScreen.Main)CancelNameEdit();
            ApplyMenuPage();
            bool main=screen==FrontendScreen.Main;
            bool room=screen==FrontendScreen.Join||screen==FrontendScreen.Waiting||screen==FrontendScreen.Ended;
            bool vs=screen==FrontendScreen.Versus, result=screen==FrontendScreen.Result;
            bool podium=screen==FrontendScreen.Podium, lobbyScreen=screen==FrontendScreen.Lobby;
            bool free=podium||lobbyScreen;
            bool options=screen==FrontendScreen.Options;
            // 로비는 기존 방 패널을 쓰지 않는다(2026-11-19: 좌측 상단 코드 줄과 상단 두 자리, FrontendView_Lobby).
            menu.gameObject.SetActive(main||room||lobbyScreen||options);menuAlpha.gameObject.SetActive(main);lobby.gameObject.SetActive(room);
            ShowOptions(options);
            duel.gameObject.SetActive(vs||result||free);
            matte.gameObject.SetActive(screen!=FrontendScreen.Hidden&&!free);
            inventory.gameObject.SetActive(screen==FrontendScreen.Hidden);
            foreach(var n in nameplates)n.SetActive(vs||result);
            vsText.gameObject.SetActive(vs);podiumHint.gameObject.SetActive(false);
            resultTitle.gameObject.SetActive(result);resultScore.gameObject.SetActive(result);resultHint.gameObject.SetActive(result);
            resultBack.gameObject.SetActive(false);
            setScore.gameObject.SetActive(false);
            for(int i=0;i<2;i++)
            {
                portraits[i].gameObject.SetActive(!free);
                portraitAlpha[i].alpha=1;
            }
            ShowFreeSpace(screen);
            CodeInput.gameObject.SetActive(screen==FrontendScreen.Join);join.gameObject.SetActive(screen==FrontendScreen.Join);
            roomCode.gameObject.SetActive(screen==FrontendScreen.Waiting);copy.gameObject.SetActive(screen==FrontendScreen.Waiting);
            split.SetSides(Theme.duelLeft,Theme.duelRight);
            split.SetSingleSide(-1);
            split.SetDividerSlant(.10f);
            split.SetCenter(.5f);split.SetOpening(0);
            BeginScreenMotion(screen);
            if(screen==FrontendScreen.Join) {lobbyTitle.text=Localization.T(Theme.joinRoom);CodeInput.Select();CodeInput.ActivateInputField();}
        }

        public void Room(string title, string code, string message, bool busy, bool canCopy)
        {
            lobbyTitle.text=title;roomCode.text=code;Status.text=message;
            join.interactable=!busy;CodeInput.interactable=!busy;copy.gameObject.SetActive(canCopy);
        }

        /// <summary>실제 방 패널의 제목·안내·뒤로 버튼만 재사용한다. 종료 화면에는 참가 코드를 남기지 않는다.</summary>
        public void MatchEnded(string message)
        {
            lobbyTitle.text=Localization.T("경기 종료");Status.text=message;roomCode.text="";
            lobbyBack.interactable=true;
            HideRoomPanel=false;
        }

        public void Result(int winner,int score0,int score1,bool online,bool ready0,bool ready1)
        {
            resultWinner=winner;resultReady0=ready0;resultReady1=ready1;
            resultTitle.text=Localization.F("P{0} 승리",winner+1);
            resultTitle.color=playerColors[winner];resultScore.text=score0+" : "+score1;
            resultHint.text=Localization.T("다시하기?");
        }

        public void Inventory(in AugmentState p1,in AugmentState p2)
        {
            var config=motionRunner!=null && motionRunner.World!=null ? motionRunner.World.Config : null;
            for(int slot=0;slot<2;slot++) for(int i=0;i<OwnedSlots;i++)
            {
                var owned=slot==0?p1:p2;
                var text=ownedCards[slot,i];
                if(text==null) continue;
                int id=i<owned.Count?owned.Get(i):-1;
                bool shown=CardCollectionRules.IsCard(id);
                text.transform.parent.gameObject.SetActive(shown);
                if(shown) text.text=Localization.T(config!=null && Augments.TryGet(config,id,out var card)?card.Name:"카드");
            }
        }

        public void Score(int p1,int p2) => setScore.text=Localization.F("세트   {0} : {1}",p1,p2);

        void ReadableOnDivider(Text text,float width)
        {
            var outline=text.gameObject.AddComponent<Outline>();
            outline.effectColor=Theme.background;outline.effectDistance=new Vector2(width,-width);
        }

        void Update()
        {
            if(stage==null)return;
            if (authored) layout.BeforeAnimation();
            var area=((RectTransform)Canvas.transform).rect.size;
            stage.localScale=Vector3.one*Mathf.Min(area.x/1920f,area.y/1080f);
            AnimateScreen();
            UpdateOptionsViewport();
            UpdateMenuCursor();
            AnimatePracticeHud();

        }

        void LateUpdate() { if (authored) layout.AfterAnimation(); PlaceNameEditor(); PresentEscapeMenu(); }
    }
}
