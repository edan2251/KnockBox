using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Knockbox.Game.Maps;
using UnityEditor;
using UnityEngine;

namespace Knockbox.EditorTools
{
    /// <summary>Draws the Play Mode workbench. All map mutations go through the workbench session.</summary>
    public sealed partial class MapWorkbenchView
    {
        enum Tool { Select, Terrain, Box, Pillar, Connector, Rope, Cut, Light }
        enum Sheet { None, Tools, Properties, Theme }
        enum Dialog { None, Maps, Message, Rehearsal, DeleteMap, NewMap, MapSettings, Snap, Stage, Check, Bodies, Rope, DeleteSelection }

        static readonly string[] ToolNames = { "선택 · 이동", "사각 지형", "물리 상자", "긴 기둥", "연결 상자", "로프 연결", "두 점 절단", "조명 위치" };
        static readonly string[] UsageNames = { "경기", "모놀리스", "로비", "결과" };
        static readonly MapUsage[] LightPresets = { MapUsage.Lobby, MapUsage.Match, MapUsage.Reward, MapUsage.Results };
        const int AllWorkMaps = -1, ProtectedOriginals = -2;
        static readonly int[] LibraryTabs = { AllWorkMaps, (int)MapUsage.Match, (int)MapUsage.Lobby, (int)MapUsage.Reward, (int)MapUsage.Results, ProtectedOriginals };
        static readonly Color Background = Gray(23);
        static readonly Color Panel = Gray(30);
        static readonly Color Surface = Gray(45);
        static readonly Color Hover = Gray(57);
        static readonly Color Divider = Gray(63);
        static readonly Color PrimaryText = Gray(244);
        static readonly Color SecondaryText = Gray(211);
        static readonly Color MutedText = Gray(172);
        static readonly Color FocusRing = Gray(199);
        static readonly Color PrimaryAction = Gray(237);
        static readonly Color OnPrimaryAction = Gray(25);
        static readonly Color SelectedSurface = Gray(62);
        static readonly Color TextSelection = Gray(79);
        static readonly Color ModalScrim = new Color32(0, 0, 0, 166);
        static Color32 Gray(byte value) => new Color32(value, value, value, 255);
        const float Top = 52, MobileTop = 88, Bottom = 32;

        readonly Vector2? previewSize;
        // The PlayMode input test clicks the actual painted controls, including inside scroll views.
        internal event Action<string, Vector2> ControlPainted;
        Vector2 guiOrigin;
        void ReportControl(string name, Rect rect)
        {
            if (GUI.enabled && Event.current.type == EventType.Repaint)
                ControlPainted?.Invoke(name, GUIUtility.GUIToScreenPoint(rect.center) - guiOrigin);
        }
        Tool tool;
        Sheet sheet;
        Dialog dialog;
        GUIStyle heading, text, small, wrappedSmall, strong, button, primaryButton, field;
        string query = "", localMessage = "", previousTrialError, statusAtError;
        readonly string[] values = new string[5];
        Transform inspected;
        Vector2 observedPosition, observedSize, toolScroll, propertyScroll, libraryScroll, messageScroll;
        float observedMass;
        bool pendingFields, showLightPresets;
        List<MapDefinition> maps;
        MapDefinition deleteCandidate;
        string deletePath, deleteGuid, deleteReason, libraryNotice;
        MapDefinition lightingMap;
        readonly HashSet<MapDefinition> scoreTemplates = new HashSet<MapDefinition>();
        readonly HashSet<MapDefinition> protectedMaps = new HashSet<MapDefinition>();
        readonly HashSet<MapDefinition> libraryRegistered = new HashSet<MapDefinition>();
        readonly HashSet<string> sceneReferences = new HashSet<string>(StringComparer.Ordinal);
        MapDefinition rehearsalLobby, rehearsalArena;
        Vector2 lobbyScroll, arenaScroll;
        int selectedUsage = AllWorkMaps, suppressedFrame = -1;
        bool showRegistered = true;

        public MapWorkbenchView(Vector2? previewSize = null) { this.previewSize = previewSize; }

        float Width => previewSize?.x ?? Screen.width;
        float Height => previewSize?.y ?? Screen.height;
        bool Compact => Width < 800;
        bool Mobile => Width < 680;
        bool WrapActions => Width < 480;
        float TopHeight => WrapActions ? MobileTop + 36 : Compact ? MobileTop : Top;
        float FooterHeight => Mathf.Min(Bottom, Mathf.Max(0, Height - TopHeight));
        float BodyHeight => Mathf.Max(0, Height - TopHeight - FooterHeight);
        float LeftWidth => Mathf.Min(184, Width * .2f);
        float RightWidth => Mathf.Clamp(Width * .21f, 204, 268);

        public Rect CanvasRect => RewardPreviewing ? new Rect(0, Mobile ? 88 : 52, Width, Mathf.Max(1, Height - (Mobile ? 88 : 52))) : Compact
            ? new Rect(0, TopHeight, Width, BodyHeight)
            : new Rect(LeftWidth, TopHeight, Width - LeftWidth - RightWidth, BodyHeight);

        public Vector2 PlacementSize => tool switch
        {
            Tool.Terrain => new Vector2(2, 1),
            Tool.Box => MapPhysicalBoxTools.PresetSize(MapPhysicalBoxPreset.Box),
            Tool.Pillar => MapPhysicalBoxTools.PresetSize(MapPhysicalBoxPreset.TallPillar),
            Tool.Connector => MapPhysicalBoxTools.PresetSize(MapPhysicalBoxPreset.Connector),
            _ => Vector2.zero
        };

        Rect CompactSheet => new Rect(sheet == Sheet.Properties || sheet == Sheet.Theme ? Mathf.Max(0, Width - 248) : 0,
            TopHeight, Mathf.Min(248, Width), BodyHeight);

        public bool CanInteract(Vector2 gui) => !RewardPreviewing && dialog == Dialog.None && suppressedFrame != Time.frameCount
            && CanvasRect.Contains(gui) && (!HasToolBar || !ToolBar.Contains(gui)) && (!Compact || sheet == Sheet.None || !CompactSheet.Contains(gui));

        public bool Escape()
        {
            if (dialog == Dialog.DeleteMap || dialog == Dialog.NewMap)
            {
                dialog = Dialog.Maps;
                deleteCandidate = null;
                maps = null;
            }
            else if (dialog != Dialog.None) dialog = Dialog.None;
            else if (sheet != Sheet.None) sheet = Sheet.None;
            else if (tool != Tool.Select) ClearTool();
            else return false;
            suppressedFrame = Time.frameCount;
            return true;
        }

        public bool PlaceAt(MapWorkbenchSession session, Vector2 world, float tolerance = .35f)
        {
            if (tool == Tool.Select) return false;
            switch (tool)
            {
                case Tool.Light: session.PlaceLight(world); break;
                case Tool.Rope: ChooseRopePoint(session, world, tolerance); return true;
                case Tool.Cut: ChooseCutPoint(session, world, tolerance); return true;
                case Tool.Terrain: session.AddTerrain(world); break;
                case Tool.Box: session.AddPhysical(world, MapPhysicalBoxPreset.Box); break;
                case Tool.Pillar: session.AddPhysical(world, MapPhysicalBoxPreset.TallPillar); break;
                case Tool.Connector: session.AddPhysical(world, MapPhysicalBoxPreset.Connector); break;
            }
            localMessage = "";
            tool = Tool.Select;
            return true;
        }

        public void Draw(MapWorkbenchSession session, Action requestTest, Action frameAll, string trialError,
            Action<MapDefinition, MapDefinition> requestRehearsal = null)
        {
            if (session == null || Width <= 0 || Height <= 0) return;
            if (ControlPainted != null) guiOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            EnsureStyles();
            if (RewardPreviewing) { DrawCardPreview(session); return; }
            if (toolMap != null && session.Authoring.definition != toolMap) ClearTool();
            if (!session.LightSelected) showLightPresets = false;
            SyncFields(session);
            var evt = Event.current;
            if (evt.type == EventType.KeyDown && evt.keyCode == KeyCode.Escape)
            {
                if (session.CancelLightDrag()) { GUIUtility.hotControl = 0; evt.Use(); }
                else if (dialog == Dialog.None && session.LightSelected && (tool == Tool.Light || sheet == Sheet.None))
                { lightingMap = null; session.Select(null); ClearTool(); evt.Use(); }
                else if (Escape()) evt.Use();
            }
            HandleShortcut(session, evt);
            if (evt.type == EventType.MouseDown && evt.button == 0 && CanInteract(evt.mousePosition))
            {
                // Commit typed coordinates before another selection or drag changes their target.
                if (!ApplyFields(session)) evt.Use();
                else GUI.FocusControl(null);
            }
            bool enabledBefore = GUI.enabled;
            GUI.enabled = enabledBefore && dialog == Dialog.None;
            DrawBar(session, requestTest, requestRehearsal != null);
            if (!Compact || sheet == Sheet.Tools)
                DrawTools(session, Compact ? CompactSheet : new Rect(0, TopHeight, LeftWidth, BodyHeight), frameAll);
            if (Cutting || Connecting || tool == Tool.Terrain) lightingMap = null;
            else if (session.LightSelected) lightingMap = session.Authoring.definition;
            else if (lightingMap != session.Authoring.definition || (session.Selected == null
                ? tool != Tool.Box && tool != Tool.Pillar && tool != Tool.Connector
                : session.Selected.GetComponent<MapPhysicalBoxHandle>() == null)) lightingMap = null;
            session.ShowThemeBackground(sheet == Sheet.Theme || lightingMap != null, lightingMap != null, sheet == Sheet.Theme);
            if (sheet == Sheet.Theme)
                DrawThemePanel(session, Compact ? CompactSheet : new Rect(Width - RightWidth, TopHeight, RightWidth, BodyHeight));
            else if (!Compact || sheet == Sheet.Properties)
                DrawProperties(session, Compact ? CompactSheet : new Rect(Width - RightWidth, TopHeight, RightWidth, BodyHeight));
            if (trialError != previousTrialError)
            {
                previousTrialError = trialError;
                statusAtError = session.Status;
            }
            string message = !string.IsNullOrEmpty(localMessage) ? localMessage
                : !string.IsNullOrEmpty(trialError) && session.Status == statusAtError ? trialError : session.Status;
            DrawToolActions(session);
            DrawFooter(session, message);
            GUI.enabled = enabledBefore;
            if (dialog != Dialog.None) DrawDialog(session, message, frameAll, requestRehearsal);
        }

        void HandleShortcut(MapWorkbenchSession session, Event evt)
        {
            if (dialog != Dialog.None || evt.type != EventType.KeyDown || evt.alt || EditingNumber() || GUI.GetNameOfFocusedControl() == "workbench-hex"
                || GUI.GetNameOfFocusedControl() == "workbench-search") return;
            if (evt.control || evt.command)
            {
                switch (evt.keyCode)
                {
                    case KeyCode.S when !evt.shift:
                        if (session.Dirty || pendingFields) Save(session);
                        break;
                    case KeyCode.Z when !evt.shift: Undo(session); break;
                    case KeyCode.Z:
                    case KeyCode.Y when !evt.shift: Redo(session); break;
                    default: return;
                }
            }
            else if (evt.keyCode == KeyCode.Delete && session.CanDelete) Delete(session);
            else return;
            evt.Use();
        }

        void Save(MapWorkbenchSession session)
        {
            string protection = MapAuthoringOperations.ProtectedReason(session.Authoring.definition);
            if (protection != null) { localMessage = protection; return; }
            if (!ApplyFields(session)) return;
            localMessage = "";
            if (!session.Save()) ShowSaveError(session);
        }

        void Undo(MapWorkbenchSession session)
        {
            if (Cutting || Connecting) ClearTool();
            localMessage = "";
            if (pendingFields)
            {
                pendingFields = false;
                inspected = null;
                SyncFields(session);
            }
            else if (session.CanUndo) session.UndoEdit();
        }

        void Redo(MapWorkbenchSession session)
        {
            if (Cutting || Connecting) ClearTool();
            if (pendingFields || !session.CanRedo) return;
            localMessage = "";
            session.RedoEdit();
        }

        public void DrawTrial(string name, string status, Action exit)
        {
            if (ControlPainted != null) guiOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            if (tool == Tool.Rope || tool == Tool.Cut) ClearTool();
            EnsureStyles();
            float width = Mathf.Min(Width, 424);
            Rect bar = new Rect(Mathf.Max(0, (Width - width) * .5f), 8, width, 40);
            Fill(bar, Background);
            Fill(new Rect(bar.x, bar.y, 3, bar.height), FocusRing);
            float backWidth = Mathf.Min(100, width * .34f);
            Label(new Rect(bar.x + 12, bar.y, width - backWidth - 28, 40),
                (string.IsNullOrWhiteSpace(status) ? "시험 중   " : "") + name, strong);
            if (Button(new Rect(bar.xMax - backWidth - 4, bar.y + 4, backWidth, 32), "편집 복귀", primary: true))
                exit?.Invoke();
            if (string.IsNullOrWhiteSpace(status)) return;
            Rect info = new Rect(bar.x, bar.yMax + 2, width, 32);
            Fill(info, Panel);
            Label(Inset(info, 8, 0), status, small);
        }

        void DrawBar(MapWorkbenchSession session, Action requestTest, bool allowRehearsal)
        {
            Fill(new Rect(0, 0, Width, TopHeight), Background);
            Fill(new Rect(0, TopHeight - 1, Width, 1), Divider);
            var map = session.Authoring.definition;
            ReadMaps(session);
            bool protectedMap = map != null && MapAuthoringOperations.ProtectedReason(map) != null;
            bool registered = session.IsRegistered(map);
            bool needsSave = session.Dirty || pendingFields;
            float margin = Width < 360 ? 4 : 8;
            int count = allowRehearsal ? 6 : 5;
            int columns = WrapActions ? 3 : count;
            float gaps = (columns - 1) * 4;
            float w = Compact ? (Width - margin * 2 - gaps) / columns : 84;
            float actionsLeft = Compact ? margin : Width - margin - count * w - gaps;
            int index = 0;
            Rect NextAction()
            {
                int slot = index++;
                return new Rect(actionsLeft + slot % columns * (w + 4), (Compact ? 48 : 10) + slot / columns * 36, w, 32);
            }
            float titleLeft = 16;
            if (Compact)
            {
                if (Button(new Rect(margin, 8, 60, 32), "도구", selected: sheet == Sheet.Tools))
                    ToggleSheet(Sheet.Tools);
                if (Button(new Rect(margin + 64, 8, 60, 32), "속성", selected: sheet == Sheet.Properties))
                    ToggleSheet(Sheet.Properties);
                titleLeft = margin + 136;
            }
            float titleWidth = (Compact ? Width - margin : actionsLeft - 12) - titleLeft;
            if (titleWidth > 30)
            {
                Label(new Rect(titleLeft, 3, titleWidth, 25), map != null ? (string.IsNullOrWhiteSpace(session.Title) ? map.name : session.Title) : "맵 작업실", heading);
                string state = session.SaveFailed ? "저장 실패 · 아래 안내 확인" : session.Dirty || pendingFields ? "저장 전" : session.SavedLabel;
                if (protectedMap) state = "보호 원본  ·  " + state;
                string usage = map != null ? UsageNames[(int)session.Usage] + "  /  " : "";
                Label(new Rect(titleLeft, 27, titleWidth, 18), map != null ? usage + state : "맵을 여세요", small);
            }
            if (Button(NextAction(), "맵 열기")) OpenLibrary(AllWorkMaps);
            var registrationRect = NextAction();
            if (registered || (map != null && session.Usage == MapUsage.Match && !scoreTemplates.Contains(map)))
            {
                if (Button(registrationRect, RegistrationLabel(registered, needsSave, protectedMap)))
                    localMessage = ChangeRegistration(session, map, !registered);
            }
            else if (Button(registrationRect, "경기 목록")) OpenLibrary((int)MapUsage.Match);
            if (Button(NextAction(), "사본 저장", active: map != null) && ApplyFields(session))
            {
                localMessage = "";
                if (session.SaveAs()) maps = null;
                else if (session.SaveFailed) ShowSaveError(session);
            }
            bool canSave = map != null && needsSave && !protectedMap;
            if (Button(NextAction(), "저장", active: canSave)) Save(session);
            if (allowRehearsal && Button(NextAction(), "리허설", active: map != null)) OpenRehearsal(session);
            string testLabel = !needsSave ? "시험" : protectedMap ? "사본으로 시험" : "저장 후 시험";
            if (needsSave && w < 76) testLabel = protectedMap ? "사본·시험" : "저장·시험";
            if (Button(NextAction(), testLabel, active: map != null, primary: true) && PrepareTrial(session)) requestTest?.Invoke();
        }

        static string RegistrationLabel(bool registered, bool needsSave, bool protectedMap) =>
            registered ? "등록 해제" : !needsSave ? "맵 등록" : protectedMap ? "사본 등록" : "저장 후 등록";

        string ChangeRegistration(MapWorkbenchSession session, MapDefinition map, bool register)
        {
            localMessage = "";
            if (register && map == session.Authoring.definition)
            {
                if (session.Usage != MapUsage.Match) return "경기장 용도로 저장한 맵을 등록할 수 있습니다.";
                if (!ApplyFields(session)) return string.IsNullOrEmpty(localMessage) ? session.Status : localMessage;
                if (session.Dirty)
                {
                    bool saved = MapAuthoringOperations.ProtectedReason(map) == null ? session.Save() : session.SaveAs();
                    if (!saved) return session.Status;
                    map = session.Authoring.definition;
                }
            }
            session.SetRegistration(map, register);
            maps = null;
            return session.Status;
        }

        void OpenLibrary(int tab)
        {
            dialog = Dialog.Maps;
            selectedUsage = tab;
            showRegistered = true;
            query = libraryNotice = "";
            libraryScroll = Vector2.zero;
            maps = null;
            GUI.FocusControl(null);
        }

        bool PrepareTrial(MapWorkbenchSession session)
        {
            if (!ApplyFields(session)) return false;
            localMessage = "";
            if (session.Dirty)
            {
                bool protectedMap = MapAuthoringOperations.ProtectedReason(session.Authoring.definition) != null;
                if (!(protectedMap ? session.SaveAs() : session.Save())) { if (session.SaveFailed) ShowSaveError(session); return false; }
            }
            previousTrialError = null;
            return true;
        }

        void ToggleSheet(Sheet value)
        {
            sheet = sheet == value ? Sheet.None : value;
            suppressedFrame = Time.frameCount;
        }

        void DrawTools(MapWorkbenchSession session, Rect panel, Action frameAll)
        {
            Fill(panel, Panel);
            Fill(new Rect(panel.xMax - 1, panel.y, 1, panel.height), Divider);
            if (panel.height < 1) return;
            float w = panel.width - 32;
            float dividerY = 54 + ToolNames.Length * 36;
            bool stage = session.Usage == MapUsage.Reward || session.Usage == MapUsage.Results;
            toolScroll = GUI.BeginScrollView(panel, toolScroll, new Rect(0, 0, panel.width - 16, dividerY + (stage ? 276 : 240)));
            Label(new Rect(12, 8, w, 28), "배치 도구", heading);
            var map = session.Authoring.definition;
            bool physical = map != null && session.Usage == MapUsage.Match;
            for (int i = 0; i < ToolNames.Length; i++)
            {
                var item = (Tool)i;
                var rect = new Rect(12, 44 + i * 36, w, 32);
                if (!ToolRow(rect, item, item == Tool.Select || (item == Tool.Terrain || item == Tool.Cut || item == Tool.Light ? map != null : physical))) continue;
                if ((item == Tool.Light || session.LightSelected) && !ApplyFields(session)) continue;
                if (item != Tool.Light && session.LightSelected) session.Select(null);
                ChooseTool(item, session);
                if (item == Tool.Light)
                {
                    session.Select(session.LightHandle);
                    if (!Compact) sheet = Sheet.None;
                }
                if (Compact) ToggleSheet(Sheet.Tools);
            }
            Fill(new Rect(12, dividerY, w, 1), Divider);
            float settingsWidth = (w - 4) * .5f;
            if (Button(new Rect(12, dividerY + 6, settingsWidth, 30), "맵 설정", active: map != null)) OpenForm(Dialog.MapSettings, session);
            if (Button(new Rect(16 + settingsWidth, dividerY + 6, settingsWidth, 30), "정밀 배치")) OpenForm(Dialog.Snap, session);
            if (Button(new Rect(12, dividerY + 42, w, 32), "화면에 맞춤")) frameAll?.Invoke();
            if (Button(new Rect(12, dividerY + 78, w, 28), session.Authoring.gridSnap ? "격자 스냅 켜짐" : "격자 스냅 꺼짐"))
                session.Authoring.gridSnap = !session.Authoring.gridSnap;
            float half = (w - 4) * .5f;
            if (Button(new Rect(12, dividerY + 118, half, 32), "실행 취소", active: session.CanUndo || pendingFields)) Undo(session);
            if (Button(new Rect(16 + half, dividerY + 118, half, 32), "다시 실행", active: session.CanRedo && !pendingFields)) Redo(session);
            if (Button(new Rect(12, dividerY + 158, w, 32), "배경 · 맵 색상", active: map != null, selected: sheet == Sheet.Theme) && ApplyFields(session))
                ToggleSheet(Sheet.Theme);
            if (Button(new Rect(12, dividerY + 196, w, 30), "배치 검사", active: map != null)) OpenForm(Dialog.Check, session);
            if (stage && Button(new Rect(12, dividerY + 232, w, 30), "장면 연출")) OpenForm(Dialog.Stage, session);
            GUI.EndScrollView();
        }

        bool ToolRow(Rect rect, Tool item, bool active)
        {
            ReportControl(ToolNames[(int)item], rect);
            int id = GUIUtility.GetControlID(ToolNames[(int)item].GetHashCode(), FocusType.Keyboard, rect);
            bool enabled = active && GUI.enabled;
            bool selected = item == tool;
            bool focused = GUIUtility.keyboardControl == id && enabled;
            if (focused) Fill(rect, FocusRing);
            var inside = focused ? Inset(rect, 1, 1) : rect;
            Fill(inside, selected ? SelectedSurface : enabled && rect.Contains(Event.current.mousePosition) ? Surface : Panel);
            if (selected) Fill(new Rect(inside.x, inside.y + 3, 3, inside.height - 6), PrimaryText);
            var icon = new Rect(rect.x + 12, rect.center.y - 8, 16, 16);
            DrawToolIcon(icon, item, selected ? PrimaryText : enabled ? SecondaryText : MutedText);
            Label(new Rect(icon.xMax + 10, rect.y, rect.width - 42, rect.height), ToolNames[(int)item],
                selected ? strong : enabled ? text : small);
            return Press(id, rect, enabled);
        }

        static void DrawToolIcon(Rect r, Tool item, Color color)
        {
            float x = r.x, y = r.y;
            switch (item)
            {
                case Tool.Select:
                    Stroke(new Vector2(x + 2, y + 1), new Vector2(x + 13, y + 8), color);
                    Stroke(new Vector2(x + 13, y + 8), new Vector2(x + 7, y + 9), color);
                    Stroke(new Vector2(x + 7, y + 9), new Vector2(x + 3, y + 14), color);
                    Stroke(new Vector2(x + 3, y + 14), new Vector2(x + 2, y + 1), color);
                    break;
                case Tool.Terrain:
                    Outline(new Rect(x, y + 5, 16, 7), color);
                    Fill(new Rect(x + 2, y + 7, 12, 1), color);
                    break;
                case Tool.Box:
                    Outline(new Rect(x + 1, y + 2, 14, 13), color);
                    Stroke(new Vector2(x + 4, y + 5), new Vector2(x + 12, y + 12), color);
                    break;
                case Tool.Pillar:
                    Outline(new Rect(x + 5, y, 7, 16), color);
                    Fill(new Rect(x + 7, y + 3, 1, 10), color);
                    break;
                case Tool.Connector:
                    Outline(new Rect(x, y + 8, 8, 8), color);
                    Outline(new Rect(x + 8, y, 8, 8), color);
                    Stroke(new Vector2(x + 5, y + 11), new Vector2(x + 11, y + 5), color);
                    break;
                case Tool.Rope:
                    Outline(new Rect(x, y + 9, 5, 5), color);
                    Outline(new Rect(x + 11, y + 1, 5, 5), color);
                    Stroke(new Vector2(x + 4, y + 11), new Vector2(x + 12, y + 4), color);
                    break;
                case Tool.Cut:
                    Outline(new Rect(x + 1, y + 2, 14, 12), color);
                    Stroke(new Vector2(x + 3, y + 14), new Vector2(x + 12, y + 2), color);
                    break;
                case Tool.Light:
                    Outline(new Rect(x + 5, y + 5, 6, 6), color);
                    Stroke(new Vector2(x + 8, y), new Vector2(x + 8, y + 3), color);
                    Stroke(new Vector2(x + 8, y + 13), new Vector2(x + 8, y + 16), color);
                    Stroke(new Vector2(x, y + 8), new Vector2(x + 3, y + 8), color);
                    Stroke(new Vector2(x + 13, y + 8), new Vector2(x + 16, y + 8), color);
                    break;
            }
        }

        static void Outline(Rect r, Color color)
        {
            Fill(new Rect(r.x, r.y, r.width, 1), color);
            Fill(new Rect(r.x, r.yMax - 1, r.width, 1), color);
            Fill(new Rect(r.x, r.y, 1, r.height), color);
            Fill(new Rect(r.xMax - 1, r.y, 1, r.height), color);
        }

        static void Stroke(Vector2 a, Vector2 b, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            var matrix = GUI.matrix;
            var d = b - a;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y, d.magnitude, 1.5f), color);
            GUI.matrix = matrix;
        }

        void DrawProperties(MapWorkbenchSession session, Rect panel)
        {
            Fill(panel, Panel);
            Fill(new Rect(panel.x, panel.y, 1, panel.height), Divider);
            if (panel.height < 1) return;
            float w = panel.width - 40;
            var selection = session.Selected;
            propertyScroll = GUI.BeginScrollView(panel, propertyScroll, new Rect(0, 0, panel.width - 16, selection == null ? 104 : session.Selection.Count > 1 ? 322 : 608));
            Label(new Rect(16, 8, w, 28), "선택 속성", heading);
            if (selection == null)
                Label(new Rect(16, 46, w, 40), "맵에서 대상을 선택하세요.", text);
            else if (session.Selection.Count > 1)
            {
                Label(new Rect(16, 46, w, 26), session.Selection.Count + "개 선택됨", strong);
                DrawMirrorAction(session, 86, w);
                DrawBodyActions(session, 190, w);
                if (Button(new Rect(16, 270, w, 30), "묶음 삭제")) Delete(session);
            }
            else if (selection.TryGetComponent<MapRopeHandle>(out var rope))
            {
                DrawRopeProperties(session, rope, w);
                if (Button(new Rect(16, 334, w, 30), "연결점 편집")) OpenForm(Dialog.Rope, session);
                if (session.CanMirror) DrawMirrorAction(session, 372, w);
            }
            else
            {
                Label(new Rect(16, 46, w, 22), session.LightSelected ? "조명 위치" : SelectionName(session, selection), strong);
                string detail = session.LightSelected
                    ? (session.Usage == MapUsage.Reward ? "P1 기준 · P2 선택 시 좌우 반전" : "맵 좌표 · 배경 및 지형 그림자")
                    : selection.name;
                Label(new Rect(16, 70, w, 18), detail, small);
                Fill(new Rect(16, 100, w, 1), Divider);
                Label(new Rect(16, 112, w, 22), "위치", strong);
                Pair("X", "Y", 0, 140, w);
                float next = 182;
                if (session.CanResize)
                {
                    Label(new Rect(16, next, w, 22), "크기", strong);
                    Pair("폭", "높이", 2, next + 28, w);
                    next += 70;
                }
                if (session.CanEditMass)
                {
                    Label(new Rect(16, next, 48, 30), "질량", strong);
                    Input(new Rect(66, next, w - 50, 30), 4);
                    next += 42;
                }
                if (Button(new Rect(16, next, w, 32), "변경 적용", active: pendingFields)) ApplyFields(session);
                if (session.LightSelected)
                    DrawLightActions(session, next + 40, w);
                else
                {
                    if (Button(new Rect(16, next + 40, w, 28), "선택 삭제", active: session.CanDelete)) Delete(session);
                    if (session.CanEditMass && Button(new Rect(16, next + 76, w, 28), lightingMap != null ? "그림자 미리보기 끄기" : "그림자 미리보기 켜기"))
                        lightingMap = lightingMap != null ? null : session.Authoring.definition;
                    if (session.CanMirror) DrawMirrorAction(session, next + (session.CanEditMass ? 112 : 76), w);
                    if (session.CanEditMass) DrawBodyActions(session, next + 214, w);
                    if (session.Usage == MapUsage.Results && selection.parent == session.Authoring.terrainRoot)
                    {
                        var ground = selection.GetComponent<MapBoxHandle>();
                        bool podium = ground.Id == session.Podium;
                        if (Button(new Rect(16, next + 178, w, 30), podium ? "시상대 지정 해제" : "시상대로 지정") && ApplyFields(session))
                            session.SetPodium(podium ? null : ground);
                    }
                }
                var evt = Event.current;
                if (pendingFields && evt.type == EventType.KeyDown && (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                    && EditingNumber())
                { evt.Use(); ApplyFields(session); }
            }
            GUI.EndScrollView();
        }

        void DrawLightActions(MapWorkbenchSession session, float y, float w)
        {
            var current = session.Usage;
            Label(new Rect(16, y, w, 22), "현재 맵 기준 · " + MapWorkbenchLightDefaults.Label(current), small);
            y += 24;
            const float chooseWidth = 64;
            if (Button(new Rect(16, y, w - chooseWidth - 4, 30), "기본 위치로")) ApplyLightPreset(session, current);
            if (Button(new Rect(16 + w - chooseWidth, y, chooseWidth, 30), "장면 선택", selected: showLightPresets))
                showLightPresets = !showLightPresets;
            y += 36;
            if (showLightPresets)
            {
                float half = (w - 4) * .5f;
                for (int i = 0; i < LightPresets.Length; i++)
                {
                    var preset = LightPresets[i];
                    var rect = new Rect(16 + (i % 2) * (half + 4), y + (i / 2) * 32, half, 28);
                    if (Button(rect, MapWorkbenchLightDefaults.Label(preset))) ApplyLightPreset(session, preset);
                }
                y += 64;
            }
            if (Button(new Rect(16, y + 4, w, 28), "조명 편집 마침") && ApplyFields(session))
            { lightingMap = null; session.Select(null); ClearTool(); }
        }

        void ApplyLightPreset(MapWorkbenchSession session, MapUsage usage)
        {
            localMessage = "";
            if (!session.ApplyDefaultLight(usage)) return;
            pendingFields = false;
            inspected = null;
            GUI.FocusControl(null);
            ClearTool();
        }

        void DrawMirrorAction(MapWorkbenchSession session, float y, float w)
        {
            if (Button(new Rect(16, y, w, 30), "좌우 대칭 복사") && ApplyFields(session))
            {
                ClearTool();
                session.MirrorSelection();
            }
            if (Button(new Rect(16, y + 36, w, 30), "위로 복제") && ApplyFields(session)) { ClearTool(); session.CopyUp(); }
            Label(new Rect(16, y + 70, w, 22), "Shift + 클릭으로 여러 개 선택", small);
        }

        static bool EditingNumber() => (GUI.GetNameOfFocusedControl() ?? "").StartsWith("workbench-number-", StringComparison.Ordinal);

        void Delete(MapWorkbenchSession session)
        {
            if (!ApplyFields(session)) return;
            localMessage = "";
            if (session.Selection.Count > 1 || session.AttachedRopeCount > 0) OpenForm(Dialog.DeleteSelection, session);
            else session.DeleteSelected();
        }

        static string SelectionName(MapWorkbenchSession session, Transform selection)
        {
            var authoring = session.Authoring;
            if (selection == authoring.spawn0 || selection == authoring.spawn1)
                return MapDefinition.SpotLabel(session.Usage, selection == authoring.spawn0 ? 0 : 1);
            if (selection == authoring.rewardStand) return "패자 자리";
            if (selection.TryGetComponent<MapBoxHandle>(out var terrain)) return terrain.IsRewardStele ? "모놀리스 비석" : "지형";
            if (selection.TryGetComponent<MapPhysicalBoxHandle>(out var box))
                return box.Connector ? "연결 상자" : box.PlayerPassThrough ? "긴 기둥 · 플레이어 통과" : "물리 상자";
            return "로프";
        }

        void Pair(string left, string right, int index, float y, float width)
        {
            float cell = (width - 8) * .5f;
            Label(new Rect(16, y, 26, 30), left, small);
            Input(new Rect(42, y, cell - 26, 30), index);
            Label(new Rect(24 + cell, y, 26, 30), right, small);
            Input(new Rect(50 + cell, y, cell - 26, 30), index + 1);
        }

        void Input(Rect r, int index)
        {
            string name = "workbench-number-" + index;
            string value = TextField(r, name, values[index], 24);
            if (value == values[index]) return;
            values[index] = value;
            pendingFields = true;
        }

        string TextField(Rect r, string name, string value, int maxLength)
        {
            ReportControl(name, r);
            Fill(r, GUI.GetNameOfFocusedControl() == name ? FocusRing : Divider);
            Fill(Inset(r, 1, 1), Background);
            GUI.SetNextControlName(name);
            var settings = GUI.skin.settings;
            var oldCursor = settings.cursorColor;
            var oldSelection = settings.selectionColor;
            try
            {
                settings.cursorColor = PrimaryText;
                settings.selectionColor = TextSelection;
                return GUI.TextField(r, value, maxLength, field);
            }
            finally
            {
                settings.cursorColor = oldCursor;
                settings.selectionColor = oldSelection;
            }
        }

        void SyncFields(MapWorkbenchSession session)
        {
            Transform selection = session.Selected;
            if (selection == null) { inspected = null; pendingFields = false; return; }
            Vector2 position = selection.position, size = selection.localScale;
            float mass = selection.TryGetComponent<MapPhysicalBoxHandle>(out var box) ? box.Mass
                : selection.TryGetComponent<MapRopeHandle>(out var rope) ? rope.Length : 0;
            if (selection == inspected && (pendingFields || (position == observedPosition && size == observedSize && mass == observedMass))) return;
            inspected = selection;
            observedPosition = position;
            observedSize = size;
            observedMass = mass;
            float[] numbers = { position.x, position.y, size.x, size.y, mass };
            for (int i = 0; i < numbers.Length; i++) values[i] = numbers[i].ToString("R", CultureInfo.InvariantCulture);
            pendingFields = false;
        }

        bool ApplyFields(MapWorkbenchSession session)
        {
            if (!pendingFields || inspected == null) return true;
            if (inspected.TryGetComponent<MapRopeHandle>(out var rope))
            {
                if (!float.TryParse(values[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var length))
                { localMessage = "로프 길이를 숫자로 입력하세요."; return false; }
                localMessage = "";
                if (!session.SetLength(rope, length)) return false;
                pendingFields = false;
                inspected = null;
                GUI.FocusControl(null);
                return true;
            }
            var numbers = new float[5];
            for (int i = 0; i < numbers.Length; i++)
            {
                if (float.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])
                    && MapDefinition.Finite(numbers[i]) && (!(i == 2 || i == 3) || !session.CanResize || numbers[i] > 0)
                    && (i != 4 || !session.CanEditMass || numbers[i] > 0)) continue;
                localMessage = "위치는 유한한 숫자로, 크기와 질량은 0보다 큰 숫자로 입력하세요.";
                return false;
            }
            localMessage = "";
            session.SetProperties(new Vector2(numbers[0], numbers[1]), new Vector2(numbers[2], numbers[3]), numbers[4]);
            pendingFields = false;
            inspected = null;
            GUI.FocusControl(null);
            return true;
        }

        void DrawFooter(MapWorkbenchSession session, string message)
        {
            var bar = new Rect(0, Height - FooterHeight, Width, FooterHeight);
            Fill(bar, Background);
            Fill(new Rect(0, bar.y, Width, 1), Divider);
            string hint = ToolHint ?? (tool != Tool.Select ? ToolNames[(int)tool] + "  ·  놓을 위치 클릭  ·  Esc 취소"
                : session.Selected == null ? "편집할 오브젝트를 클릭하세요."
                : session.CanResize ? "드래그로 이동  ·  모서리로 크기 조절"
                : session.Selected.GetComponent<MapRopeHandle>() != null ? "양끝 손잡이를 끌어 연결점을 움직이세요." : "드래그로 위치 이동");
            string value = string.IsNullOrWhiteSpace(message) ? hint : message;
            string firstLine = value.Split('\n')[0].TrimEnd('\r');
            float hintWidth = !Compact ? 248 : 0;
            float messageWidth = Mathf.Max(0, Width - hintWidth - 24);
            bool more = !string.IsNullOrWhiteSpace(message) && (value.Length != firstLine.Length
                || small.CalcSize(new GUIContent(firstLine)).x > messageWidth);
            Label(new Rect(12, bar.y, Mathf.Max(0, messageWidth - (more ? 64 : 0)), bar.height), firstLine, small);
            if (hintWidth > 0)
                Label(new Rect(Width - hintWidth, bar.y, hintWidth - 8, bar.height), "휠 확대/축소  ·  가운데 드래그 화면 이동", small);
            if (more && Button(new Rect(Width - hintWidth - 64, bar.y + 3, 56, bar.height - 6), "자세히"))
            { dialog = Dialog.Message; messageScroll = Vector2.zero; }
        }

        void DrawDialog(MapWorkbenchSession session, string message, Action frameAll, Action<MapDefinition,MapDefinition> requestRehearsal)
        {
            Rect screen = new Rect(0, 0, Width, Height);
            Fill(screen, ModalScrim);
            float w = Mathf.Min(dialog == Dialog.Rehearsal ? 610 : 504, Width - 16);
            float h = Mathf.Min(dialog == Dialog.DeleteMap ? 250 : dialog == Dialog.Message ? 240 : 458, Height - 16);
            var panel = new Rect((Width - w) * .5f, (Height - h) * .5f, w, h);
            if (Event.current.type == EventType.MouseDown && !panel.Contains(Event.current.mousePosition))
            { Escape(); Event.current.Use(); return; }
            GUI.BeginGroup(panel);
            Fill(new Rect(0, 0, w, h), Divider);
            Fill(new Rect(1, 1, w - 2, h - 2), Panel);
            string title = dialog switch
            {
                Dialog.Maps => "맵 열기",
                Dialog.DeleteMap => deleteReason == null ? "맵 삭제" : "맵 사용 정보",
                Dialog.Rehearsal => "로비부터 리허설",
                Dialog.NewMap => "새 맵 만들기",
                Dialog.MapSettings => "맵 설정",
                Dialog.Stage => session.Usage == MapUsage.Reward ? "모놀리스 연출" : "결과 연출",
                Dialog.Check => "배치 검사",
                Dialog.Bodies => "물리 상자 속성",
                Dialog.Rope => "로프 연결점",
                Dialog.Snap => "정밀 배치",
                Dialog.DeleteSelection => "선택한 배치 삭제",
                _ => "작업 메시지"
            };
            Label(new Rect(16, 8, w - 104, 32), title, heading);
            if (dialog != Dialog.DeleteMap && Button(new Rect(w - 72, 8, 56, 30), "닫기")) Escape();
            else if (dialog == Dialog.Maps) DrawLibrary(session, w, h, frameAll);
            else if (dialog == Dialog.DeleteMap) DrawMapDeletion(session, w, h);
            else if (dialog == Dialog.Rehearsal) DrawRehearsal(session, w, h, requestRehearsal);
            else if ((int)dialog >= (int)Dialog.NewMap) DrawForm(session, w, h, frameAll);
            else
            {
                var body = new Rect(16, 48, w - 32, Mathf.Max(1, h - 60));
                var wrapped = new GUIStyle(text) { wordWrap = true, alignment = TextAnchor.UpperLeft };
                var inside = new Rect(0, 0, body.width - 20, wrapped.CalcHeight(new GUIContent(message), body.width - 20));
                messageScroll = GUI.BeginScrollView(body, messageScroll, inside);
                Label(inside, message, wrapped);
                GUI.EndScrollView();
            }
            GUI.EndGroup();
        }

        void ReadMaps(MapWorkbenchSession session)
        {
            if (maps != null) return;
            ReadRegistrations(session);
            maps = AssetDatabase.FindAssets("t:MapDefinition", new[] { "Assets" })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<MapDefinition>(AssetDatabase.GUIDToAssetPath(guid)))
                    .Where(map => map != null)
                    .OrderByDescending(map => libraryRegistered.Contains(map))
                    .ThenBy(DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
            scoreTemplates.Clear();
            protectedMaps.Clear();
            foreach (var map in maps)
            {
                if (map.ResultGlyphs != null) scoreTemplates.Add(map.ResultGlyphs);
                if (MapAuthoringOperations.ProtectedReason(map) != null) protectedMaps.Add(map);
            }
            sceneReferences.Clear();
            sceneReferences.UnionWith(AssetDatabase.GetDependencies(new[] { MapAuthoringOperations.MainPath, MapAuthoringOperations.ScenePath }, false));
        }

        bool IsStage(MapDefinition map, MapUsage usage) => map != null && map.Usage == usage && !scoreTemplates.Contains(map);

        void ReadRegistrations(MapWorkbenchSession session)
        {
            libraryRegistered.Clear();
            if (session.Authoring.catalog != null) libraryRegistered.UnionWith(session.Authoring.catalog.Maps);
        }

        bool InLibraryTab(MapDefinition map)
        {
            if (map == null) return false;
            bool original = protectedMaps.Contains(map);
            if (selectedUsage == ProtectedOriginals) return original;
            if (selectedUsage == AllWorkMaps) return !original;
            if (selectedUsage == (int)MapUsage.Match && showRegistered) return libraryRegistered.Contains(map);
            if (!IsStage(map, (MapUsage)selectedUsage)) return false;
            return !original && (selectedUsage != (int)MapUsage.Match || !libraryRegistered.Contains(map));
        }

        void OpenRehearsal(MapWorkbenchSession session)
        {
            maps = null;
            ReadMaps(session);
            var currentMap = session.Authoring.definition;
            if (currentMap.Usage == MapUsage.Lobby) rehearsalLobby = currentMap;
            else if (rehearsalLobby == null) rehearsalLobby = maps.FirstOrDefault(map => map.Usage == MapUsage.Lobby);
            if (IsStage(currentMap, MapUsage.Match)) rehearsalArena = currentMap;
            else if (!IsStage(rehearsalArena, MapUsage.Match)) rehearsalArena = maps.FirstOrDefault(map => IsStage(map, MapUsage.Match));
            lobbyScroll = arenaScroll = Vector2.zero;
            dialog = Dialog.Rehearsal;
            GUI.FocusControl(null);
        }

        void DrawRehearsal(MapWorkbenchSession session, float w, float h, Action<MapDefinition,MapDefinition> run)
        {
            float column = (w - 40) * .5f;
            float y = Mathf.Max(86, h - 58);
            Label(new Rect(16, 48, column, 28), "준비 로비", strong);
            Label(new Rect(24 + column, 48, column, 28), "경기장", strong);
            float listHeight = Mathf.Max(1, y - 84);
            RehearsalList(new Rect(16, 76, column, listHeight), MapUsage.Lobby, ref rehearsalLobby, ref lobbyScroll);
            RehearsalList(new Rect(24 + column, 76, column, listHeight), MapUsage.Match, ref rehearsalArena, ref arenaScroll);
            bool dirty = session.Dirty || pendingFields;
            string label = !dirty ? "리허설 시작" : MapAuthoringOperations.ProtectedReason(session.Authoring.definition) == null ? "저장 후 리허설" : "사본으로 리허설";
            float buttonWidth = Mathf.Min(140, w - 32);
            if (w - buttonWidth > 208) Label(new Rect(16, y, w - buttonWidth - 48, 38), "P2는 자동 준비 · P1은 R로 준비", small);
            if (!Button(new Rect(w - buttonWidth - 16, y, buttonWidth, 38), label, active: rehearsalLobby != null && rehearsalArena != null, primary: true)) return;
            var source = session.Authoring.definition;
            Escape();
            if (!PrepareTrial(session)) return;
            if (rehearsalLobby == source) rehearsalLobby = session.Authoring.definition;
            if (rehearsalArena == source) rehearsalArena = session.Authoring.definition;
            run?.Invoke(rehearsalLobby, rehearsalArena);
        }

        void RehearsalList(Rect area, MapUsage usage, ref MapDefinition selection, ref Vector2 scroll)
        {
            int count = maps.Count(map => IsStage(map, usage));
            float inside = area.width - 17;
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, inside, Mathf.Max(1, count * 36)));
            int row = 0;
            foreach (var map in maps)
            {
                if (!IsStage(map, usage)) continue;
                if (Button(new Rect(0, row++ * 36, inside, 32), DisplayName(map), selected: selection == map)) selection = map;
            }
            GUI.EndScrollView();
        }

        void DrawLibrary(MapWorkbenchSession session, float w, float h, Action frameAll)
        {
            ReadMaps(session);
            ReadRegistrations(session);
            if (Button(new Rect(w - 154, 8, 76, 30), "새 맵")) { OpenForm(Dialog.NewMap, session); return; }
            var search = new Rect(68, 52, w - 84, 30);
            Label(new Rect(16, 52, 48, 30), "이름 검색", small);
            string next = TextField(search, "workbench-search", query, 64);
            if (next != query) { query = next; libraryScroll = Vector2.zero; }
            int columns = w < 420 ? 3 : LibraryTabs.Length;
            float tabWidth = (w - 32 - (columns - 1) * 4) / columns;
            for (int i = 0; i < LibraryTabs.Length; i++)
            {
                int usage = LibraryTabs[i];
                string tab = usage == ProtectedOriginals ? "보호 원본" : usage == AllWorkMaps ? "작업 맵" : UsageNames[usage];
                if (Button(new Rect(16 + i % columns * (tabWidth + 4), 94 + i / columns * 32, tabWidth, 28), tab, selected: selectedUsage == usage))
                { selectedUsage = usage; libraryScroll = Vector2.zero; libraryNotice = ""; }
            }
            float listTop = 98 + (LibraryTabs.Length / columns) * 32;
            if (selectedUsage == (int)MapUsage.Match)
            {
                float filterWidth = Mathf.Min(90, (w - 44) * .3f);
                if (Button(new Rect(16, listTop, filterWidth, 28), "등록됨", selected: showRegistered))
                { showRegistered = true; libraryScroll = Vector2.zero; libraryNotice = ""; }
                if (Button(new Rect(20 + filterWidth, listTop, filterWidth, 28), "미등록", selected: !showRegistered))
                { showRegistered = false; libraryScroll = Vector2.zero; libraryNotice = ""; }
                float countX = 32 + filterWidth * 2;
                Label(new Rect(countX, listTop, w - countX - 16, 28),
                    "등록 " + (session.Authoring.catalog?.Maps.Count ?? 0) + "개", small);
                listTop += 36;
            }
            else if (selectedUsage == ProtectedOriginals)
            {
                const string help = "기본 경기장과 검사용 맵의 원본입니다. 편집한 배치는 사본 저장으로 보관하세요.";
                float height = Mathf.Max(26, wrappedSmall.CalcHeight(new GUIContent(help), w - 32));
                Label(new Rect(16, listTop, w - 32, height), help, wrappedSmall);
                listTop += height + 4;
            }
            var visible = maps.Where(map => InLibraryTab(map)
                && (DisplayName(map).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || map.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            float noticeHeight = string.IsNullOrEmpty(libraryNotice) ? 0
                : Mathf.Clamp(wrappedSmall.CalcHeight(new GUIContent(libraryNotice), w - 32) + 8, 30, 64);
            var area = new Rect(16, listTop, w - 32, Mathf.Max(1, h - listTop - noticeHeight - 12));
            float rowWidth = area.width - 18;
            libraryScroll = GUI.BeginScrollView(area, libraryScroll, new Rect(0, 0, rowWidth, Mathf.Max(32, visible.Count * 40)));
            if (visible.Count == 0) Label(new Rect(4, 0, rowWidth, 32), "일치하는 맵이 없습니다.", text);
            int first = Mathf.Max(0, Mathf.FloorToInt(libraryScroll.y / 40));
            int end = Mathf.Min(visible.Count, first + Mathf.CeilToInt(area.height / 40) + 1);
            for (int i = first; i < end; i++)
            {
                var map = visible[i];
                string path = AssetDatabase.GetAssetPath(map);
                string title = scoreTemplates.Contains(map) ? DisplayName(map) + " · 점수 글자 틀" : DisplayName(map);
                bool original = protectedMaps.Contains(map);
                bool registered = libraryRegistered.Contains(map);
                float right = rowWidth;
                Rect RightAction(float width)
                {
                    var rect = new Rect(right - width, i * 40, width, 36);
                    right = rect.x - 4;
                    return rect;
                }
                if (original || !registered)
                {
                    string action = original ? "보호 이유" : sceneReferences.Contains(path) || scoreTemplates.Contains(map) ? "사용처" : "삭제";
                    if (Button(RightAction(58), action, controlName: "workbench-delete-" + path))
                    {
                        deleteCandidate = map;
                        deletePath = path;
                        deleteGuid = AssetDatabase.AssetPathToGUID(path);
                        deleteReason = session.MapDeletionBlockReason(map);
                        dialog = Dialog.DeleteMap;
                        messageScroll = Vector2.zero;
                        GUI.FocusControl(null);
                        break;
                    }
                }
                if (registered || IsStage(map, MapUsage.Match))
                {
                    bool needsSave = map == session.Authoring.definition && (session.Dirty || pendingFields);
                    string control = (registered ? "workbench-unregister-" : "workbench-register-") + path;
                    if (Button(RightAction(78), RegistrationLabel(registered, needsSave, original), controlName: control))
                    {
                        libraryNotice = ChangeRegistration(session, map, !registered);
                        break;
                    }
                }
                var row = new Rect(0, i * 40, right, 36);
                if (!Button(row, title, selected: map == session.Authoring.definition)) continue;
                if (ApplyFields(session) && session.Load(map))
                {
                    Escape();
                    tool = Tool.Select;
                    sheet = Sheet.None;
                    localMessage = "";
                    frameAll?.Invoke();
                }
                else { dialog = Dialog.Message; messageScroll = Vector2.zero; }
                break;
            }
            GUI.EndScrollView();
            if (noticeHeight > 0) Label(new Rect(16, h - noticeHeight - 8, w - 32, noticeHeight), libraryNotice, wrappedSmall);
        }

        void DrawMapDeletion(MapWorkbenchSession session, float w, float h)
        {
            bool current = deleteCandidate != null && deleteCandidate == session.Authoring.definition;
            string name = deleteCandidate != null ? DisplayName(deleteCandidate) : System.IO.Path.GetFileNameWithoutExtension(deletePath);
            string prompt = deleteReason ?? (current && (session.Dirty || pendingFields)
                ? "휴지통으로 옮기면 이 맵이 닫히고 저장 전 변경도 사라집니다."
                : current ? "이 맵을 닫고 파일을 휴지통으로 옮길까요?" : "이 맵 파일을 휴지통으로 옮길까요?");
            var area = new Rect(16, 48, w - 32, Mathf.Max(1, h - 112));
            float inside = Mathf.Max(1, area.width - 18);
            var wrapped = new GUIStyle(text) { wordWrap = true, alignment = TextAnchor.UpperLeft };
            var detail = new GUIStyle(small) { wordWrap = true, alignment = TextAnchor.UpperLeft };
            float nameHeight = wrapped.CalcHeight(new GUIContent(name), inside);
            float pathHeight = detail.CalcHeight(new GUIContent(deletePath), inside);
            float promptY = nameHeight + pathHeight + 18;
            float promptHeight = wrapped.CalcHeight(new GUIContent(prompt), inside);
            messageScroll = GUI.BeginScrollView(area, messageScroll, new Rect(0, 0, inside, promptY + promptHeight));
            Label(new Rect(0, 0, inside, nameHeight), name, wrapped);
            Label(new Rect(0, nameHeight + 4, inside, pathHeight), deletePath, detail);
            Label(new Rect(0, promptY, inside, promptHeight), prompt, wrapped);
            GUI.EndScrollView();
            float half = (w - 40) * .5f;
            if (Button(new Rect(16, h - 52, half, 36), deleteReason == null ? "취소" : "목록으로"))
            { Escape(); return; }
            if (deleteReason != null || !Button(new Rect(24 + half, h - 52, half, 36), "휴지통으로 이동")) return;
            if (!session.TrashMap(deleteGuid, deletePath))
            { deleteReason = session.Status; messageScroll = Vector2.zero; return; }
            if (current)
            {
                pendingFields = false;
                inspected = null;
                lightingMap = null;
                sheet = Sheet.None;
                ClearTool();
            }
            libraryNotice = session.Status;
            localMessage = "";
            Escape();
        }

        void EnsureStyles()
        {
            if (heading != null) return;
            Font regular = Resources.Load<Font>("UI/Paperlogy_4Regular");
            if (regular == null) regular = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR" }, 15);
            Font bold = Resources.Load<Font>("UI/Paperlogy_7Bold");
            if (bold == null) bold = regular;
            heading = Style(bold, 17, PrimaryText);
            strong = Style(bold, 14, PrimaryText);
            text = Style(regular, 14, SecondaryText);
            small = Style(regular, 12, MutedText);
            wrappedSmall = new GUIStyle(small) { wordWrap = true };
            button = Style(bold, 13, PrimaryText, TextAnchor.MiddleCenter);
            primaryButton = Style(bold, 13, OnPrimaryAction, TextAnchor.MiddleCenter);
            field = Style(regular, 14, PrimaryText);
            field.padding = new RectOffset(6, 6, 0, 0);
        }

        static GUIStyle Style(Font font, int size, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var style = new GUIStyle { font = font, fontSize = size, alignment = alignment, clipping = TextClipping.Clip };
            style.normal.textColor = style.focused.textColor = style.hover.textColor = style.active.textColor = color;
            return style;
        }

        bool Button(Rect rect, string title, bool active = true, bool selected = false, bool primary = false, string controlName = null)
        {
            string name = controlName ?? title;
            ReportControl(name, rect);
            int id = GUIUtility.GetControlID(name.GetHashCode(), FocusType.Keyboard, rect);
            bool enabled = GUI.enabled && active;
            bool inside = rect.Contains(Event.current.mousePosition);
            bool focused = GUIUtility.keyboardControl == id;
            Color fill = !enabled ? Panel : primary ? (inside ? Color.white : PrimaryAction)
                : selected ? SelectedSurface : inside ? Hover : Surface;
            var face = rect;
            if (focused && enabled)
            {
                Fill(rect, FocusRing);
                Fill(Inset(rect, 1, 1), Background);
                face = Inset(rect, 2, 2);
            }
            Fill(face, fill);
            if (enabled && selected && !primary) Fill(new Rect(face.x + 4, face.yMax - 2, face.width - 8, 2), FocusRing);
            Label(rect, title, !enabled ? smallCentered : primary ? primaryButton : button);
            return Press(id, rect, enabled);
        }

        static bool Press(int id, Rect rect, bool enabled)
        {
            if (!enabled) return false;
            var evt = Event.current;
            bool inside = rect.Contains(evt.mousePosition);
            switch (evt.GetTypeForControl(id))
            {
                case EventType.MouseDown when evt.button == 0 && inside:
                    GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                    evt.Use();
                    break;
                case EventType.MouseUp when evt.button == 0 && GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    evt.Use();
                    return inside;
                case EventType.KeyDown when GUIUtility.keyboardControl == id && (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter || evt.keyCode == KeyCode.Space):
                    evt.Use();
                    return true;
            }
            return false;
        }

        GUIStyle disabledButton;
        GUIStyle smallCentered => disabledButton ??= new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
        static string DisplayName(MapDefinition map) => string.IsNullOrWhiteSpace(map.DisplayName) ? map.name : map.DisplayName;
        static void Label(Rect rect, string value, GUIStyle style) => GUI.Label(rect, value ?? "", style);
        static Rect Inset(Rect rect, float x, float y) => new Rect(rect.x + x, rect.y + y, Mathf.Max(0, rect.width - 2 * x), Mathf.Max(0, rect.height - 2 * y));
        static void Fill(Rect rect, Color color) => EditorGUI.DrawRect(rect, color);
    }
}
