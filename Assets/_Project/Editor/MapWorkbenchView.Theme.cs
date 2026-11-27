using System.Globalization;
using Knockbox.Game.Maps;
using Knockbox.Presentation;
using UnityEngine;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchView
    {
        static readonly string[] Presets = { "깊은 청록", "보랏빛 밤", "은은한 노을", "고요한 숲" };
        static readonly string[] ColorNames = { "배경 위", "배경 아래", "지형", "물리 상자", "강조", "반짝임" };
        static readonly string[] PaletteNames = { "톤온톤", "유사색", "보색", "분할 보색", "삼각 배색" };
        Vector2 themeScroll;
        int colorSlot, observedSlot = -2;
        bool manualColors;
        MapDefinition observedThemeMap;
        Color basis, observedColor, suggestedBasis;
        readonly MapThemeSettings[] suggestions = new MapThemeSettings[PaletteNames.Length];
        string hex;
        float hue, saturation, brightness;

        void DrawThemePanel(MapWorkbenchSession session, Rect panel)
        {
            Fill(panel, Panel);
            if (panel.height < 1) return;
            float w = panel.width - 36;
            themeScroll = GUI.BeginScrollView(panel, themeScroll, new Rect(0, 0, panel.width - 18, manualColors ? 572 : 516));
            Label(new Rect(12, 6, w - 55, 30), "배경 · 맵 색상", heading);
            if (Button(new Rect(12 + w - 48, 8, 48, 26), "닫기")) ToggleSheet(Sheet.Theme);
            var palette = session.Authoring.palette;
            var map = session.Authoring.definition;
            if (map != null && palette != null)
            {
                var theme = session.PreviewPalette;
                if (observedThemeMap != map)
                {
                    observedThemeMap = map;
                    observedSlot = -2;
                    basis = theme.terrain;
                }
                float half = (w - 4) * .5f;
                if (Button(new Rect(12, 43, half, 28), "배색 추천", selected: !manualColors)) manualColors = false;
                if (Button(new Rect(16 + half, 43, half, 28), "직접 편집", selected: manualColors)) manualColors = true;
                if (manualColors) DrawManualColors(session, theme, palette, w);
                else DrawPalettes(session, theme, palette, w);
            }
            GUI.EndScrollView();
        }

        void DrawPalettes(MapWorkbenchSession session, ArenaTheme theme, PaletteAsset palette, float w)
        {
            Label(new Rect(12, 79, w, 24), "기준색", strong);
            DrawPicker(session, -1, basis, w, 107);
            Label(new Rect(12, 220, w, 20), "현재 맵에서 기준색 가져오기", small);
            float chipWidth = (w - 15) / ColorNames.Length;
            string detail = null;
            for (int i = 0; i < ColorNames.Length; i++)
            {
                var chip = new Rect(12 + i * (chipWidth + 3), 243, chipWidth, 23);
                string title = ColorNames[i] + "색 가져오기";
                int id = GUIUtility.GetControlID(title.GetHashCode(), FocusType.Keyboard, chip);
                bool hovered = chip.Contains(Event.current.mousePosition);
                var color = Channel(theme, palette, i);
                ReportControl(title, chip);
                Fill(chip, hovered || GUIUtility.keyboardControl == id ? FocusRing : Divider);
                Fill(Inset(chip, 2, 2), color);
                if (hovered || GUIUtility.keyboardControl == id) detail = ColorNames[i] + "  #" + ColorUtility.ToHtmlStringRGB(color);
                if (Press(id, chip, GUI.enabled)) basis = color;
            }
            if (suggestions[0] == null || !suggestedBasis.Equals(basis))
            {
                suggestedBasis = basis;
                for (int i = 0; i < suggestions.Length; i++) suggestions[i] = SuggestPalette(basis, i);
            }
            Label(new Rect(12, 278, w, 24), "추천 배색", strong);
            string caption = "선택하면 여섯 색이 함께 적용됩니다.";
            for (int i = 0; i < suggestions.Length; i++)
            {
                var candidate = suggestions[i];
                var row = new Rect(12, 305 + i * 33, w, 29);
                string title = PaletteNames[i];
                ReportControl(title, row);
                int id = GUIUtility.GetControlID(title.GetHashCode(), FocusType.Keyboard, row);
                bool hovered = row.Contains(Event.current.mousePosition);
                bool selected = session.ThemeMode == MapThemeMode.Custom && theme.separateMote
                    && candidate.gradientTop.Equals(theme.gradientTop) && candidate.gradientBottom.Equals(theme.gradientBottom)
                    && candidate.terrain.Equals(theme.terrain) && candidate.prop.Equals(theme.prop)
                    && candidate.highlight.Equals(theme.highlight) && candidate.mote.Equals(theme.mote);
                Fill(row, selected || GUIUtility.keyboardControl == id ? FocusRing : hovered ? Hover : Divider);
                Fill(Inset(row, 1, 1), hovered ? Hover : Surface);
                Label(new Rect(row.x + 6, row.y, 54, row.height), title, small);
                float stripX = row.x + 61;
                float width = (row.xMax - stripX - 4) / ColorNames.Length;
                for (int j = 0; j < ColorNames.Length; j++)
                {
                    var chip = new Rect(stripX + j * width, row.y + 5, width, row.height - 10);
                    var tint = j switch { 0 => candidate.gradientTop, 1 => candidate.gradientBottom, 2 => candidate.terrain,
                        3 => candidate.prop, 4 => candidate.highlight, _ => candidate.mote };
                    Fill(chip, tint);
                    if (chip.Contains(Event.current.mousePosition)) detail = ColorNames[j] + "  #" + ColorUtility.ToHtmlStringRGB(tint);
                }
                if (Press(id, row, GUI.enabled))
                {
                    var settings = candidate.Copy();
                    settings.gradientCurve = theme.backgroundGradient ? theme.gradientCurve : 1f;
                    settings.preset = session.ThemePreset;
                    session.SetTheme(settings);
                }
            }
            Label(new Rect(12, 472, w, 20), detail ?? caption, small);
            Label(new Rect(12, 493, w, 19), "위 · 아래 · 지형 · 상자 · 강조 · 반짝임", small);
        }

        void DrawManualColors(MapWorkbenchSession session, ArenaTheme theme, PaletteAsset palette, float w)
        {
            float half = (w - 4) * .5f;
            Label(new Rect(12, 79, w, 24), "색상 프리셋", strong);
            if (Button(new Rect(12, 106, w, 26), "맵 기본색", selected: session.ThemeMode == MapThemeMode.Legacy))
            {
                var settings = session.CopyTheme();
                settings.mode = MapThemeMode.Legacy;
                session.SetTheme(settings);
            }
            for (int i = 0; i < Presets.Length; i++)
            {
                var preset = (MapThemePreset)i;
                if (!Button(new Rect(12 + (i % 2) * (half + 4), 136 + (i / 2) * 29, half, 26), Presets[i],
                    selected: session.ThemeMode == MapThemeMode.Preset && session.ThemePreset == preset)) continue;
                var settings = session.CopyTheme();
                settings.mode = MapThemeMode.Preset;
                settings.preset = preset;
                session.SetTheme(settings);
            }
            Label(new Rect(12, 202, w, 23), "바꿀 색상", strong);
            for (int i = 0; i < ColorNames.Length; i++)
            {
                var row = new Rect(12 + (i % 2) * (half + 4), 230 + i / 2 * 31, half, 28);
                if (Button(row, ColorNames[i], selected: colorSlot == i)) colorSlot = i;
                Fill(new Rect(row.x + 3, row.y + 5, 4, row.height - 10), Channel(theme, palette, i));
            }
            DrawPicker(session, colorSlot, Channel(theme, palette, colorSlot), w, 331);
            Label(new Rect(12, 454, w, 22), "배경 그라데이션 곡선", strong);
            float curve = theme.backgroundGradient ? theme.gradientCurve : 1f;
            bool less = Button(new Rect(12, 480, 42, 28), "−", active: curve > .25f);
            bool more = Button(new Rect(12 + w - 42, 480, 42, 28), "+", active: curve < 3f);
            Label(new Rect(54, 480, w - 84, 28), curve.ToString("0.00", CultureInfo.InvariantCulture), smallCentered);
            if (less || more)
            {
                var settings = CustomTheme(session);
                settings.gradientCurve = Mathf.Clamp(Mathf.Round((curve + (more ? .1f : -.1f)) * 100) / 100, .25f, 3f);
                session.SetTheme(settings);
            }
            if (Event.current.type == EventType.Repaint)
                for (int i = 0; i < 28; i++)
                    Fill(new Rect(12 + w * i / 28, 517, w / 28 + 1, 14), theme.BackgroundAt(i / 27f));
        }

        void DrawPicker(MapWorkbenchSession session, int slot, Color color, float w, float y)
        {
            if (observedSlot != slot || !observedColor.Equals(color))
            {
                observedSlot = slot;
                observedColor = color;
                hex = ColorUtility.ToHtmlStringRGB(color);
                Color.RGBToHSV(color, out float h, out saturation, out brightness);
                if (saturation > 0 && brightness > 0) hue = h;
            }
            void Apply(Color value)
            {
                value.a = color.a;
                if (slot < 0) basis = value;
                else ChangeColor(session, value);
            }
            Fill(new Rect(12, y, 24, 24), color);
            Label(new Rect(42, y, 45, 24), "HEX #", small);
            var entry = new Rect(86, y, w - 74, 24);
            var input = TextField(entry, "workbench-hex", hex, 7);
            if (input != hex)
            {
                hex = input;
                var code = hex.TrimStart('#');
                if (code.Length == 6 && ColorUtility.TryParseHtmlString("#" + code, out var typed)) Apply(typed);
            }
            bool choose = DrawColorPad(new Rect(12, y + 31, w, 56), false);
            choose |= DrawColorPad(new Rect(12, y + 93, w, 15), true);
            if (choose) Apply(Color.HSVToRGB(hue, saturation, brightness));
        }

        // The seed occupies the role closest to its brightness. The other five roles keep their
        // lightness hierarchy even for a very dark blue, a bright yellow, or an achromatic seed.
        public static MapThemeSettings SuggestPalette(Color seed, int index)
        {
            if ((uint)index >= PaletteNames.Length) throw new System.ArgumentOutOfRangeException(nameof(index));
            Color.RGBToHSV(seed, out float h, out float s, out float v);
            if (s < .035f || v < .035f) h = .58f;
            float light = seed.grayscale;
            int anchor = light < .115f ? 1 : light < .30f ? 0 : light < .54f ? 3 : light < .83f ? 2 : 4;
            var (ground, accent, sky) = index switch
            {
                0 => (0f, 0f, 0f),
                1 => (.09f, -.09f, -.035f),
                2 => (.5f, 0f, .015f),
                3 => (5f / 12, -5f / 12, .035f),
                _ => (1f / 3, -1f / 3, -.045f)
            };
            float offset = anchor switch { 0 => sky, 1 => sky, 2 => ground, 4 => accent, _ => 0f };
            float familyHue = h - offset;
            float chroma = index == 0 ? s : Mathf.Lerp(.32f, .96f, s);
            Color Role(int slot, float shift, float saturationFactor, float target)
            {
                if (slot == anchor) return new Color(seed.r, seed.g, seed.b);
                var tint = Color.HSVToRGB(Mathf.Repeat(familyHue + shift, 1), chroma * saturationFactor, 1);
                float gray = tint.grayscale;
                return gray >= target ? Color.Lerp(Color.black, tint, target / gray)
                    : Color.Lerp(tint, Color.white, (target - gray) / (1 - gray));
            }
            return new MapThemeSettings
            {
                mode = MapThemeMode.Custom,
                gradientTop = Role(0, sky, .92f, .16f + .09f * light),
                gradientBottom = Role(1, sky, .78f, .045f + .04f * light),
                terrain = Role(2, ground, .78f, .65f + .10f * light),
                prop = Role(3, 0, .96f, .365f + .08f * light),
                highlight = Role(4, accent, .56f, .87f + .06f * light),
                separateMote = true,
                mote = Role(5, (accent + sky) * .5f, .66f, .68f + .10f * light)
            };
        }

        // The picker records one undo step on release, including when the pointer finishes outside the pad.
        bool DrawColorPad(Rect r, bool hueBar)
        {
            var e = Event.current;
            int id = GUIUtility.GetControlID(hueBar ? 94612 : 94613, FocusType.Passive, r);
            if (e.type == EventType.Repaint)
            {
                const int columns = 24;
                int rows = hueBar ? 1 : 12;
                for (int x = 0; x < columns; x++)
                    for (int y = 0; y < rows; y++)
                    {
                        float u = x / (columns - 1f);
                        var tint = hueBar ? Color.HSVToRGB(u, 1, 1) : Color.HSVToRGB(hue, u, 1 - y / (rows - 1f));
                        Fill(new Rect(r.x + r.width * x / columns, r.y + r.height * y / rows,
                            r.width / columns + 1, r.height / rows + 1), tint);
                    }
                var marker = new Rect(Mathf.Lerp(r.x + 2, r.xMax - 8, hueBar ? hue : saturation),
                    hueBar ? r.y + 2 : Mathf.Lerp(r.yMax - 8, r.y + 2, brightness), 6, hueBar ? r.height - 4 : 6);
                Outline(marker, Color.black);
                Outline(Inset(marker, 1, 1), Color.white);
            }
            if (!GUI.enabled) return false;
            var type = e.GetTypeForControl(id);
            if (type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);
                GUIUtility.hotControl = id;
            }
            if (GUIUtility.hotControl != id || (type != EventType.MouseDown && type != EventType.MouseDrag && type != EventType.MouseUp)) return false;
            float factor = Mathf.InverseLerp(r.x, r.xMax, e.mousePosition.x);
            if (hueBar) hue = factor;
            else
            {
                saturation = factor;
                brightness = 1 - Mathf.InverseLerp(r.y, r.yMax, e.mousePosition.y);
            }
            bool released = type == EventType.MouseUp;
            if (released) GUIUtility.hotControl = 0;
            e.Use();
            return released;
        }

        static Color Channel(ArenaTheme theme, PaletteAsset palette, int slot) => slot switch
        {
            0 => theme.BackgroundAt(1),
            1 => theme.BackgroundAt(0),
            2 => theme.terrain,
            3 => theme.prop,
            4 => theme.Highlight(palette),
            _ => theme.Mote(palette)
        };

        static MapThemeSettings CustomTheme(MapWorkbenchSession session)
        {
            var settings = session.CopyTheme();
            if (settings.mode == MapThemeMode.Custom) return settings;
            var theme = session.PreviewPalette;
            settings.mode = MapThemeMode.Custom;
            settings.gradientTop = theme.BackgroundAt(1);
            settings.gradientBottom = theme.BackgroundAt(0);
            settings.terrain = theme.terrain;
            settings.prop = theme.prop;
            settings.highlight = theme.Highlight(session.Authoring.palette);
            settings.mote = theme.Mote(session.Authoring.palette);
            settings.separateMote = !settings.mote.Equals(settings.highlight);
            settings.gradientCurve = theme.backgroundGradient ? theme.gradientCurve : 1;
            return settings;
        }

        void ChangeColor(MapWorkbenchSession session, Color color)
        {
            var settings = CustomTheme(session);
            switch (colorSlot)
            {
                case 0: settings.gradientTop = color; break;
                case 1: settings.gradientBottom = color; break;
                case 2: settings.terrain = color; break;
                case 3: settings.prop = color; break;
                case 4:
                    // Capture the visible mote before editing a map whose two roles were linked.
                    if (!settings.separateMote) { settings.mote = settings.highlight; settings.separateMote = true; }
                    settings.highlight = color;
                    break;
                default: settings.separateMote = true; settings.mote = color; break;
            }
            session.SetTheme(settings);
        }
    }
}
