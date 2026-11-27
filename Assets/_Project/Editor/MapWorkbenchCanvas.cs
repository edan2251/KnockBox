using System.Collections.Generic;
using Knockbox.Game.Maps;
using Knockbox.Presentation;
using UnityEditor;
using UnityEngine;

namespace Knockbox.EditorTools
{
    /// <summary>The Game view camera shows the real placement sprites. Draw only the editing guides above them.</summary>
    public sealed class MapWorkbenchCanvas
    {
        readonly Camera camera;
        readonly List<MapRopeHandle> ropes = new List<MapRopeHandle>();
        readonly List<MapPhysicalBoxHandle> bodies = new List<MapPhysicalBoxHandle>();
        readonly Transform[] markers = new Transform[4];
        readonly Rect[] labels = new Rect[4];
        readonly Vector2[] ropePoints = new Vector2[RopePath.Segments + 1];
        static readonly Color CanvasBackground = new Color32(32, 32, 32, 255);
        static readonly Color Grid = new Color32(255, 255, 255, 13);
        static readonly Color Border = new Color32(255, 255, 255, 58);
        static readonly Color Selection = new Color32(246, 246, 246, 255);
        static readonly Color HandleInk = new Color32(28, 28, 28, 255);
        static readonly Color RopeColor = new Color32(170, 170, 170, 255);
        static readonly Color MarkerFill = new Color32(220, 220, 220, 255);
        static readonly Color LightMarker = new Color32(253, 213, 104, 255);
        Vector2 lightPin;
        string lightLabel;
        GUIStyle marker;
        float zoom = 1;
        Vector2 center, down;
        bool dragging, resizing, panning, linkingDrag;
        MapDefinition map;
        int columns = 36, rows = 20;
        Rect viewport;
        float UnitsPerPixel => camera.orthographicSize * 2 / Mathf.Max(1, viewport.height);

        public MapWorkbenchCanvas(Camera camera)
        {
            this.camera = camera;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = CanvasBackground;
        }

        public void Frame(MapDefinition definition, Rect rect)
        {
            map = definition;
            SetBounds(map != null ? map.Columns : 36, map != null ? map.Rows : 20);
            center = Vector2.zero;
            zoom = 1;
            Layout(rect);
        }
        public void SetBounds(int width, int height) { columns = width; rows = height; }
        public void Focus(Vector2 position) { center = position; zoom = Mathf.Max(1.5f, zoom); }

        public void Layout(Rect rect)
        {
            viewport = rect;
            if (rect.width < 1 || rect.height < 1) return;
            float ratio = rect.width / rect.height;
            float fit = Mathf.Max(1f, Mathf.Max(rows * .5f, columns * .5f / ratio));
            camera.orthographicSize = fit * 1.13f / zoom;
            camera.rect = new Rect(rect.x / Screen.width, 1f - rect.yMax / Screen.height, rect.width / Screen.width, rect.height / Screen.height);
            camera.transform.position = new Vector3(center.x, center.y, camera.transform.position.z);
        }

        Vector2 World(Vector2 screen)
        {
            var d = (screen - viewport.center) * UnitsPerPixel;
            return center + new Vector2(d.x, -d.y);
        }

        Vector2 Pixel(Vector2 world)
        {
            var d = (world - center) / UnitsPerPixel;
            return viewport.size * .5f + new Vector2(d.x, -d.y);
        }

        public void HandleInput(MapWorkbenchSession session, MapWorkbenchView view, int id)
        {
            var e = Event.current;
            if (e.rawType == EventType.MouseUp && GUIUtility.hotControl == id)
            {
                if (linkingDrag && view.Connecting && (e.mousePosition - down).sqrMagnitude >= 36 && view.CanInteract(e.mousePosition))
                    view.PlaceAt(session, World(e.mousePosition), 14 * UnitsPerPixel);
                session.EndDrag();
                GUIUtility.hotControl = 0;
                dragging = resizing = panning = linkingDrag = false;
                e.Use();
                return;
            }
            if (e.type == EventType.MouseDrag && GUIUtility.hotControl == id)
            {
                if (panning) center += new Vector2(-e.delta.x, e.delta.y) * UnitsPerPixel;
                else if ((e.mousePosition - down).sqrMagnitude >= 4)
                {
                    if (resizing) session.Resize(World(e.mousePosition));
                    else if (dragging) session.Drag(World(e.mousePosition));
                }
                e.Use();
                return;
            }
            if (session.Authoring.definition == null || !view.CanInteract(e.mousePosition)) return;
            if (e.type == EventType.ScrollWheel)
            {
                var focus = World(e.mousePosition);
                zoom = Mathf.Clamp(zoom * Mathf.Pow(1.12f, -e.delta.y), .3f, 8);
                Layout(viewport);
                center += focus - World(e.mousePosition);
                e.Use();
            }
            if (e.type != EventType.MouseDown || GUIUtility.hotControl != 0) return;
            panning = e.button == 2 || (e.button == 0 && e.alt);
            if (e.button != 0 && !panning) return;
            GUI.FocusControl(null);
            down = e.mousePosition;
            if (!panning)
            {
                var position = World(down);
                bool startingRope = view.Connecting && !view.RopeStart.HasValue;
                if (view.PlaceAt(session, position, 14 * UnitsPerPixel))
                {
                    // A click keeps the first point. Drag-release may place the second in the same gesture.
                    if (startingRope && view.RopeStart.HasValue && !view.HasRopeChoice)
                    {
                        linkingDrag = true;
                        GUIUtility.hotControl = id;
                    }
                    e.Use();
                    return;
                }
                var line = session.RopeAt(position, 5 * UnitsPerPixel);
                var badge = MarkerAt(session, down);
                var picked = badge ?? (line != null ? line.transform : session.Pick(position, 10 * UnitsPerPixel));
                if (e.shift)
                {
                    session.ToggleMirrorSelection(picked);
                    e.Use();
                    return;
                }
                if (session.Selection.Count == 1 && session.BeginRopeDrag(position, 10 * UnitsPerPixel)) dragging = true;
                else if (TryResizeHandle(session, position, out var fixedCorner))
                {
                    session.BeginResize(fixedCorner);
                    resizing = true;
                }
                else
                {
                    // Rope guides are painted over bodies. The visible line must be pickable there too.
                    if (session.Selection.Count <= 1 || !session.IsSelected(picked)) session.Select(picked);
                    bool pinnedLight = badge != null && session.LightSelected && lightLabel != "조명";
                    if (session.Selection.Count > 1 || !session.BeginRopeDrag(position, 10 * UnitsPerPixel)) session.BeginDrag(pinnedLight ? session.LightPosition : position);
                    dragging = session.Selected != null;
                }
            }
            GUIUtility.hotControl = id;
            e.Use();
        }

        public void DrawMarkers(MapWorkbenchSession session, MapWorkbenchView view)
        {
            if (Event.current.type != EventType.Repaint || viewport.width < 1 || viewport.height < 1) return;
            if (session.Authoring.definition == null)
            {
                EditorGUI.DrawRect(viewport, CanvasBackground);
                return;
            }
            var pointer = Event.current.mousePosition;
            bool ghost = view.PlacementSize != Vector2.zero && view.CanInteract(pointer);
            Vector2 placement = World(pointer);
            var a = session.Authoring;
            bool overCanvas = view.CanInteract(pointer);
            GUI.BeginGroup(viewport);
            if (view.RewardPreviewing)
            {
                var foot = (Vector2)a.rewardStand.position;
                var light = session.LightPosition;
                if (a.rewardPreviewMirror) { foot.x = -foot.x; light.x = -light.x; }
                var lamp = Pixel(light);
                lamp = new Vector2(Mathf.Clamp(lamp.x, 5, viewport.width - 5), Mathf.Clamp(lamp.y, 5, viewport.height - 5));
                if (view.PreviewLampOn) EditorGUI.DrawRect(new Rect(lamp.x - 4, lamp.y - 4, 8, 8), LightMarker);
                if (view.PreviewFootHeight.HasValue)
                {
                    foot.y += view.PreviewFootHeight.Value;
                    var point = Pixel(foot);
                    Box(Pixel(foot + new Vector2(-.36f, .72f)), Pixel(foot + Vector2.right * .36f), LightMarker);
                    var label = new Rect(point.x - 30, point.y + 2, 60, 20);
                    EditorGUI.DrawRect(label, MarkerFill);
                    GUI.Label(label, a.rewardPreviewMirror ? "P2 선택" : "P1 선택", MarkerStyle());
                }
                GUI.EndGroup();
                return;
            }
            DrawGrid(a.gridSnap ? Mathf.Max(.001f, a.gridStep) : 0);
            if (map != null)
                Box(Pixel(new Vector2(-columns, rows) * .5f), Pixel(new Vector2(columns, -rows) * .5f), Border);
            // Pass-through bodies use a nearly transparent dark material in play. Add only an editing guide.
            if (a.physicsRoot != null)
            {
                a.physicsRoot.GetComponentsInChildren(false, bodies);
                foreach (var body in bodies)
                {
                    if (!body.PlayerPassThrough) continue;
                    var b = body.Read().Bounds;
                    Box(Pixel(new Vector2(b.minX, b.maxY)), Pixel(new Vector2(b.maxX, b.minY)), RopeColor);
                }
            }
            if (a.ropeRoot != null)
            {
                a.ropeRoot.GetComponentsInChildren(false, ropes);
                foreach (var rope in ropes)
                {
                    RopePath.Fill(rope.Anchor, rope.Connection, rope.Length, ropePoints);
                    var color = session.IsSelected(rope.transform) ? Selection : RopeColor;
                    for (int i = 1; i < ropePoints.Length; i++)
                        Stroke(Pixel(ropePoints[i - 1]), Pixel(ropePoints[i]), 1.5f, color);
                    if (rope.transform == session.Selected && session.Selection.Count == 1)
                    {
                        MapWorkbenchSession.RopeHandlePositions(rope, 10 * UnitsPerPixel, out var start, out var end);
                        Stroke(Pixel(rope.Anchor), Pixel(start), 1, Selection);
                        Stroke(Pixel(rope.Connection), Pixel(end), 1, Selection);
                        Point(start);
                        Point(end);
                    }
                    else
                    {
                        var pivot = Pixel(rope.Anchor);
                        var joint = Pixel(rope.Connection);
                        EditorGUI.DrawRect(new Rect(pivot.x - 2, pivot.y - 2, 4, 4), color);
                        EditorGUI.DrawRect(new Rect(joint.x - 2, joint.y - 2, 4, 4), color);
                    }
                }
            }
            LayoutMarkers(session);
            Mark(0, session.Usage == MapUsage.Results ? "승자" : "P1", MarkerFill);
            Mark(1, session.Usage == MapUsage.Results ? "패자" : "P2", MarkerFill);
            if (session.Usage == MapUsage.Results && !string.IsNullOrEmpty(session.Podium))
                foreach (var ground in a.terrainRoot.GetComponentsInChildren<MapBoxHandle>())
                {
                    if (ground.Id != session.Podium) continue;
                    var box = ground.Read();
                    var p = Pixel(new Vector2((box.minX + box.maxX) * .5f, box.minY));
                    var label = new Rect(p.x - 24, p.y, 48, 18);
                    EditorGUI.DrawRect(label, MarkerFill); GUI.Label(label, "시상대", MarkerStyle());
                    break;
                }
            Mark(2, "선택", Selection);
            Mark(3, lightLabel, LightMarker);
            foreach (var selected in session.Selection) if (selected != null) DrawSelection(selected, session.CanResize);
            if (view.Connecting)
            {
                if (view.RopeStart.HasValue) Point(view.RopeStart.Value);
                if (overCanvas || view.HasRopeChoice)
                {
                    var body = view.PreviewRopePoint(session, placement, 14 * UnitsPerPixel, out var end, out var label);
                    if (body != null)
                    {
                        var b = body.Read().Bounds;
                        Box(Pixel(new Vector2(b.minX, b.maxY)), Pixel(new Vector2(b.maxX, b.minY)), Selection, 2);
                    }
                    if (view.RopeStart.HasValue) Stroke(Pixel(view.RopeStart.Value), Pixel(end), 2, Selection);
                    Point(end);
                    var p = Pixel(end);
                    var w = Mathf.Min(144, viewport.width);
                    var rect = new Rect(Mathf.Clamp(p.x + 10, 0, viewport.width - w), Mathf.Clamp(p.y + 10, 0, Mathf.Max(0, viewport.height - 22)), w, 22);
                    EditorGUI.DrawRect(rect, MarkerFill);
                    GUI.Label(rect, label, MarkerStyle());
                }
            }
            if (view.Cutting && view.CutTarget != null)
            {
                OutlineCut(MapTerrainCut.Boundary(view.CutTarget.Read()), Selection);
                Vector2? candidate = null;
                if (!view.CutSecond.HasValue && overCanvas && view.TryBoundaryPoint(a, placement, 14 * UnitsPerPixel, out var next)) candidate = next;
                if (view.Removed != null) Hatch(view.Removed);
                if (view.Kept != null) OutlineCut(view.Kept, Selection);
                if (view.CutFirst.HasValue)
                {
                    Point(view.CutFirst.Value);
                    var nextPoint = view.CutSecond ?? candidate;
                    if (nextPoint.HasValue) { Stroke(Pixel(view.CutFirst.Value), Pixel(nextPoint.Value), 2, Selection); Point(nextPoint.Value); }
                }
                if (candidate.HasValue) Point(candidate.Value);
            }
            if (!view.Connecting && !ghost && overCanvas && session.BodyAt(placement) is MapPhysicalBoxHandle hovered && hovered.PlayerPassThrough)
            {
                var pos = Pixel(placement);
                var rect = new Rect(Mathf.Max(0, Mathf.Min(pos.x + 12, viewport.width - 150)), Mathf.Max(0, pos.y - 30), 146, 22);
                EditorGUI.DrawRect(rect, MarkerFill);
                GUI.Label(rect, "긴 기둥 · 플레이어 통과", MarkerStyle());
            }
            if (ghost)
            {
                if (a.gridSnap) placement = MapPlacementSnap.SnapPosition(placement, a.gridStep);
                var extent = view.PlacementSize * .5f;
                var tl = Pixel(placement + new Vector2(-extent.x, extent.y));
                var br = Pixel(placement + new Vector2(extent.x, -extent.y));
                EditorGUI.DrawRect(Rect.MinMaxRect(tl.x, tl.y, br.x, br.y), new Color32(255, 255, 255, 36));
                Box(tl, br, Selection);
            }
            GUI.EndGroup();
        }

        void DrawGrid(float gridStep)
        {
            float step = (gridStep > 0 ? gridStep : 1) / UnitsPerPixel;
            float minimum = gridStep > 0 ? 8 : 23;
            while (step < minimum) step *= 2;
            if (gridStep == 0) while (step > 70) step *= .5f;
            var origin = Pixel(Vector2.zero);
            for (float x = Mathf.Repeat(origin.x, step); x < viewport.width; x += step)
                EditorGUI.DrawRect(new Rect(Mathf.Round(x), 0, 1, viewport.height), Grid);
            for (float y = Mathf.Repeat(origin.y, step); y < viewport.height; y += step)
                EditorGUI.DrawRect(new Rect(0, Mathf.Round(y), viewport.width, 1), Grid);
        }

        void Point(Vector2 world)
        {
            var p = Pixel(world);
            EditorGUI.DrawRect(new Rect(p.x - 4, p.y - 4, 8, 8), Selection);
            EditorGUI.DrawRect(new Rect(p.x - 2, p.y - 2, 4, 4), HandleInk);
        }

        void OutlineCut(Vector2[] ring, Color color)
        {
            for (int i = 0; i < ring.Length; i++)
                Stroke(Pixel(ring[i]), Pixel(ring[(i + 1) % ring.Length]), 2, color);
        }

        void Hatch(Vector2[] ring)
        {
            // Clip the parallel strokes to the convex discarded region, including on zoomed views.
            var points = System.Array.ConvertAll(ring, Pixel);
            for (float line = 0; line < viewport.width + viewport.height; line += 9)
            {
                Vector2? start = null;
                for (int i = 0; i < points.Length; i++)
                {
                    var a = points[i]; var b = points[(i + 1) % points.Length];
                    float da = a.x + a.y - line, db = b.x + b.y - line;
                    if ((da >= 0) == (db >= 0)) continue;
                    var intersection = Vector2.Lerp(a, b, da / (da - db));
                    if (start.HasValue) { Stroke(start.Value, intersection, 1, MarkerFill); break; }
                    start = intersection;
                }
            }
        }

        GUIStyle MarkerStyle()
        {
            marker ??= new GUIStyle { font = Resources.Load<Font>("UI/Paperlogy_7Bold"), fontSize = 12, alignment = TextAnchor.MiddleCenter };
            marker.normal.textColor = HandleInk;
            return marker;
        }

        void LayoutMarkers(MapWorkbenchSession session)
        {
            var authoring = session.Authoring;
            markers[0] = authoring.spawn0;
            markers[1] = authoring.spawn1;
            markers[2] = authoring.LoadedReward ? authoring.rewardStand : null;
            for (int i = 0; i < 3; i++)
                labels[i] = markers[i] != null && markers[i].gameObject.activeInHierarchy
                    ? FreeMarkerLabel(Pixel(markers[i].position), viewport.size, labels, i) : default;
            markers[3] = session.LightHandle;
            labels[3] = default;
            if (markers[3] == null) return;
            var point = Pixel(session.LightPosition);
            lightPin = new Vector2(Mathf.Clamp(point.x, 1, Mathf.Max(1, viewport.width - 1)),
                Mathf.Clamp(point.y, 1, Mathf.Max(1, viewport.height - 1)));
            lightLabel = point.y < 0 ? "조명↑" : point.y >= viewport.height ? "조명↓"
                : point.x < 0 ? "조명←" : point.x >= viewport.width ? "조명→" : "조명";
            labels[3] = FreeMarkerLabel(lightPin, viewport.size, labels, 3);
        }

        // The default reward stand and P1 spawn share the same feet. Each badge gets its own hit region.
        public static Rect FreeMarkerLabel(Vector2 anchor, Vector2 frame, Rect[] previous, int count)
        {
            if (!new Rect(Vector2.zero, frame).Contains(anchor)) return default;
            float maxX = Mathf.Max(0, frame.x - 38), maxY = Mathf.Max(0, frame.y - 21);
            for (int row = 0; row < 3; row++)
            {
                float y = Mathf.Clamp(anchor.y - 29 + row * 25, 0, maxY);
                for (int slot = 0; slot < 5; slot++)
                {
                    int offset = (slot + 1) / 2 * (slot % 2 == 1 ? 1 : -1);
                    var r = new Rect(Mathf.Clamp(anchor.x - 19 + 42 * offset, 0, maxX), y, 38, 21);
                    bool free = true;
                    for (int j = 0; j < count; j++) if (r.Overlaps(previous[j])) { free = false; break; }
                    if (free) return r;
                }
            }
            return default;
        }

        Transform MarkerAt(MapWorkbenchSession session, Vector2 screen)
        {
            LayoutMarkers(session);
            for (int i = 0; i < markers.Length; i++)
                if (labels[i].Contains(screen - viewport.position)) return markers[i];
            return null;
        }

        void Mark(int index, string title, Color color)
        {
            var label = labels[index];
            if (label.width == 0) return;
            Vector2 point = index == 3 ? lightPin : Pixel(markers[index].position);
            Stroke(new Vector2(label.center.x, label.yMax), point, 1.5f, color);
            if (index == 3) EditorGUI.DrawRect(new Rect(point.x - 2, point.y - 2, 4, 4), color);
            EditorGUI.DrawRect(label, color);
            GUI.Label(label, title, MarkerStyle());
        }

        void DrawSelection(Transform selected, bool canResize)
        {
            if (selected.GetComponent<MapRopeHandle>() != null) return;
            Vector2 p = Pixel(selected.position);
            bool isTerrain = selected.TryGetComponent<MapBoxHandle>(out var terrain);
            Vector2 size = isTerrain || selected.GetComponent<MapPhysicalBoxHandle>() != null
                ? (Vector2)selected.localScale / UnitsPerPixel : Vector2.one * 13;
            if (isTerrain)
            {
                var b = terrain.Read();
                if (b.IsPolygon)
                    for (int i = 0; i < b.vertices.Length; i++)
                        Stroke(Pixel(b.vertices[i]), Pixel(b.vertices[(i + 1) % b.vertices.Length]), 2, Selection);
            }
            var tl = p - size * .5f;
            var br = p + size * .5f;
            // Keep the white frame readable against pale terrain too.
            Box(tl - Vector2.one, br + Vector2.one, HandleInk);
            Box(tl, br, Selection, 2);
            if (canResize)
                for (int i = 0; i < 4; i++)
                {
                    var h = Pixel(Corner(selected, i));
                    EditorGUI.DrawRect(new Rect(h.x - 4, h.y - 4, 8, 8), Selection);
                    EditorGUI.DrawRect(new Rect(h.x - 2, h.y - 2, 4, 4), HandleInk);
                }
        }

        bool TryResizeHandle(MapWorkbenchSession session, Vector2 pointer, out Vector2 opposite)
        {
            opposite = default;
            if (!session.CanResize) return false;
            float radius = 7 * UnitsPerPixel;
            for (int i = 0; i < 4; i++)
                if ((Corner(session.Selected, i) - pointer).sqrMagnitude <= radius * radius)
                {
                    opposite = Corner(session.Selected, 3 - i);
                    return true;
                }
            return false;
        }

        static Vector2 Corner(Transform target, int i)
        {
            var size = target.localScale;
            return (Vector2)target.position + new Vector2((i % 2 == 0 ? -.5f : .5f) * size.x,
                (i < 2 ? -.5f : .5f) * size.y);
        }

        static void Box(Vector2 tl, Vector2 br, Color color, float thickness = 1)
        {
            float w = br.x - tl.x, h = br.y - tl.y;
            EditorGUI.DrawRect(new Rect(tl.x, tl.y, w, thickness), color);
            EditorGUI.DrawRect(new Rect(tl.x, br.y - thickness, w, thickness), color);
            EditorGUI.DrawRect(new Rect(tl.x, tl.y, thickness, h), color);
            EditorGUI.DrawRect(new Rect(br.x - thickness, tl.y, thickness, h), color);
        }

        static void Stroke(Vector2 a, Vector2 b, float width, Color color)
        {
            var delta = b - a;
            if (delta.sqrMagnitude < .01f) return;
            var previous = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
            EditorGUI.DrawRect(new Rect(a.x, a.y - width * .5f, delta.magnitude, width), color);
            GUI.matrix = previous;
        }
    }
}
