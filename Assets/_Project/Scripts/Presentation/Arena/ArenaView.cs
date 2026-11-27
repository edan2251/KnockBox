using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 지형 그리기(08-visual-direction.md 1·4절). 시뮬레이션과 같은 상자 목록으로 그리므로 둘이 어긋날 수 없다.
    /// 지형은 테마의 고정 지형 색 단색(외곽선·윗면 띠·평면 그림자 없음). 그림자는 배경의 광원이 만든다(BackgroundView).
    /// 단방향 발판: 같은 색의 얇은 판. 튕김 패드: 지형 색 받침 + energySoft 반원 돌기 줄. 가시: hit 삼각형 반복.
    /// </summary>
    public sealed class ArenaView : MonoBehaviour
    {
        /// <summary>단방향 발판을 그리는 두께(시뮬레이션의 칸 위쪽 절반 0.5 중 윗부분). 그림자도 이 판으로 만든다.</summary>
        public const float OneWayThickness = 0.24f;
        const float BumpSpacing = 0.5f;
        const float BumpSize = 0.34f;
        const float SpikeWidth = 0.5f;

        ArenaDef current;
        [SerializeField] string currentTheme;
        [SerializeField] uint authoredGeometry;
        [SerializeField] bool currentCeiling;
        [SerializeField] Transform[] motionParts;
        [SerializeField] Vector3[] motionPositions;
        [SerializeField] Transform borderRoot;
        [System.Serializable] struct TerrainPose
        {
            public SpriteRenderer renderer;
            public Vector3 position,scale;
            public Quaternion rotation;
            public Vector2 size;
        }
        [SerializeField,HideInInspector] TerrainPose[] authoredTerrain;
        [System.Serializable] struct GroupPose
        {
            public Transform transform;
            public Vector3 position,scale;
            public Quaternion rotation;
        }
        [SerializeField,HideInInspector] GroupPose[] authoredGroups;
        Transform buildParent;
        public Transform BorderRoot => borderRoot;
        public int MotionGroupCount => motionParts == null ? 0 : motionParts.Length;
        public bool TransitionSettled { get; private set; } = true;

        public void Build(ArenaDef arena, ArenaTheme theme, PaletteAsset palette, ShapeLibrary shapes, bool drawCeiling = false)
        {
            if ((arena == current || (borderRoot != null && authoredGeometry == arena.ComputeGeometryChecksum())) && theme.name == currentTheme && drawCeiling == currentCeiling)
            {
                bool newRoundDefinition=arena!=current;
                current=arena;
                if(newRoundDefinition)RestoreDefinitionGroups();
                RestoreDefinitionVisuals();
                if(newRoundDefinition)PresentTransition(1,true);
                return;
            }
            current = arena;
            authoredGeometry=arena.ComputeGeometryChecksum();
            currentTheme = theme.name;
            currentCeiling = drawCeiling;
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                transform.GetChild(i).gameObject.SetActive(false);
                if(Application.isPlaying)Destroy(transform.GetChild(i).gameObject);
                else DestroyImmediate(transform.GetChild(i).gameObject);
            }

            boxGroups.Clear();
            boxParents.Clear();
            borderRoot = new GameObject("Connected_arena_boundary").transform;
            borderRoot.SetParent(transform, false);
            var groups = new System.Collections.Generic.List<Transform>();
            for (int i = 0; i < arena.BoxCount; i++)
            {
                var b = arena.GetBox(i);
                // 보로노이 칸 조각(2026-11-26)은 들어 있는 원래 상자를 기준으로 그린다(천장 여부·테두리 여부·전환 연출 묶음).
                int owner = arena.VisualOwnerBox(i);
                var ob = owner == i ? b : arena.GetBox(owner);
                // 경기장 맨 위 테두리 줄은 그리지 않는다: 화면 위에 띠나 액자가 없어야 하고(08 4·7절), 광원이 그 바깥에 있다.
                // 천장은 시뮬레이션에 그대로 있다(화면 위 끝에 부딪힌다). 짝 파일의 "ceiling": true면 그린다(CR-004).
                if (!drawCeiling && ob.MinY >= arena.HalfHeight - 1f - 1e-3f)
                    continue;
                bool boundary = ob.Kind == TerrainKind.Solid && (ob.MinX <= -arena.HalfWidth + .001f
                    || ob.MaxX >= arena.HalfWidth - .001f || ob.MinY <= -arena.HalfHeight + .001f || ob.MaxY >= arena.HalfHeight - .001f);
                if (owner != i)
                {
                    // 칸 조각: 원래 상자와 같은 묶음 아래에서 따로 보이고 숨는다(원래 상자를 숨겨도 조각은 보임).
                    if (!boxParents.TryGetValue(owner, out var ownerNode) || ownerNode == null)
                        continue;
                    buildParent = new GameObject("Terrain_part_" + i).transform;
                    buildParent.SetParent(ownerNode.parent, false);
                    boxParents[i] = buildParent;
                    if (boxGroups.TryGetValue(owner, out int ownerGroup)) boxGroups[i] = ownerGroup;
                }
                else if (arena.HasCells)
                {
                    // 칸 맵: 묶음(전환 연출로 움직임) 아래에 원래 상자 그림(보이고 숨음)과 그 안의 조각 그림을 둔다.
                    var group = new GameObject("Terrain_group_" + i).transform;
                    group.SetParent(boundary ? borderRoot : transform, false);
                    buildParent = new GameObject("Terrain_box_" + i + "_" + b.Kind).transform;
                    buildParent.SetParent(group, false);
                    boxParents[i] = buildParent;
                    if (!boundary) { boxGroups[i] = groups.Count; groups.Add(group); }
                }
                else
                {
                    buildParent = new GameObject("Terrain_box_" + i + "_" + b.Kind).transform;
                    buildParent.SetParent(boundary ? borderRoot : transform, false);
                    boxParents[i] = buildParent;
                    if (!boundary) { boxGroups[i] = groups.Count; groups.Add(buildParent); }
                }
                if(b.IsPolygon)
                {
                    var sr=ShapeLibrary.Create(buildParent,"Convex_Terrain",shapes.Square,SortingLayers.Terrain,0,theme.terrain);
                    sr.transform.localPosition=new Vector3((b.MinX+b.MaxX)*.5f,(b.MinY+b.MaxY)*.5f,0);
                    sr.transform.localScale=new Vector3(b.MaxX-b.MinX,b.MaxY-b.MinY,1);
                    sr.gameObject.AddComponent<ConvexTerrainSprite>().SetPolygon(b.Polygon);continue;
                }
                switch (b.Kind)
                {
                    case TerrainKind.Solid:
                        Rect(shapes, theme.terrain, SortingLayers.Terrain, 0, b.MinX, b.MinY, b.MaxX, b.MaxY);
                        break;
                    case TerrainKind.OneWay:
                        Rect(shapes, theme.terrain, SortingLayers.Terrain, 2, b.MinX, b.MaxY - OneWayThickness, b.MaxX, b.MaxY);
                        break;
                    case TerrainKind.Bounce:
                        Rect(shapes, theme.terrain, SortingLayers.Terrain, 2, b.MinX, b.MinY, b.MaxX, b.MaxY - BumpSize * 0.5f);
                        for (float x = b.MinX + BumpSpacing * 0.5f; x < b.MaxX; x += BumpSpacing)
                        {
                            var bump = ShapeLibrary.Create(buildParent, "Bump", shapes.Circle, SortingLayers.Terrain, 1, theme.Highlight(palette));
                            bump.transform.localPosition = new Vector3(x, b.MaxY - BumpSize * 0.5f, 0f);
                            ShapeLibrary.SetSize(bump, BumpSize, BumpSize);
                        }
                        break;
                    case TerrainKind.Spike:
                        for (float x = b.MinX; x < b.MaxX - 1e-3f; x += SpikeWidth)
                        {
                            var spike = ShapeLibrary.Create(buildParent, "Spike", shapes.Triangle, SortingLayers.Terrain, 2, palette.hit);
                            spike.transform.localPosition = new Vector3(x + SpikeWidth * 0.5f, (b.MinY + b.MaxY) * 0.5f, 0f);
                            ShapeLibrary.SetSize(spike, SpikeWidth, b.MaxY - b.MinY);
                        }
                        break;
                }
            }
            // 맵의 상자 정의 하나를 한 덩어리로 취급한다. 패드/가시 장식도 땅과 같이 이동한다.
            motionParts = groups.ToArray();
            motionPositions = new Vector3[motionParts.Length];
            for (int i = 0; i < motionParts.Length; i++)
                motionPositions[i] = motionParts[i].localPosition;
            TransitionSettled = true;
            CaptureDefinitionVisuals();
        }

        /// <summary>리워크 3단계: 없어진 파괴 칸(지형 상자 하나)을 숨기거나 다시 보인다. 테두리 상자는 대상이 아니다.</summary>
        public void SetBoxVisible(int box, bool visible)
        {
            // 2026-11-26: 테두리 상자도 부서지므로 연출 묶음이 아닌 상자 그림까지 찾는다.
            if (!boxParents.TryGetValue(box, out var parent) || parent == null)
                return;
            if (parent.gameObject.activeSelf != visible)
                parent.gameObject.SetActive(visible);
        }

        /// <summary>이 상자를 그린 그림이 있는지(맨 위 천장 줄처럼 그리지 않는 상자는 없다). 그림 없는 상자에는 금도 그리지 않는다.</summary>
        public bool HasBoxVisual(int box) => boxParents.TryGetValue(box, out var parent) && parent != null;

        // 상자 번호 → 그 상자의 그림 묶음(테두리 상자 포함). 지형을 새로 그릴 때 채운다.
        readonly System.Collections.Generic.Dictionary<int, Transform> boxParents = new System.Collections.Generic.Dictionary<int, Transform>();

        /// <summary>
        /// 리워크 3단계: 잘린 지형 조각(상자 하나)의 그림 모양을 바꾼다. 볼록 다각형이면 다각형 스프라이트로, 사각이면 원래 사각 그림으로 되돌린다.
        /// 상자의 정의 지형 그림 하나(첫 SpriteRenderer)만 바꾼다. 테두리 상자는 대상이 아니다.
        /// </summary>
        /// <summary>
        /// 전환 연출(PresentTransition·OffsetBox)이 이 상자에 준 화면 이동을 한 점에 적용한다. 상자에 붙어 그려지는 금 같은 표시가 함께 움직이게 한다.
        /// 안쪽 지형은 묶음 이동, 테두리 지형은 테두리 확대를 따른다.
        /// </summary>
        public Vector3 MoveWithBox(int box, Vector3 point)
        {
            if (motionParts != null && boxGroups.TryGetValue(box, out int group) && group < motionParts.Length && motionParts[group] != null)
                return point + (motionParts[group].localPosition - motionPositions[group]);
            if (borderRoot != null && boxParents.TryGetValue(box, out var parent) && parent != null && parent != borderRoot && parent.IsChildOf(borderRoot))
                return borderRoot.TransformPoint(transform.InverseTransformPoint(point));
            return point;
        }

        public void SetBoxShape(int box, in ArenaBox b)
        {
            if (!boxParents.TryGetValue(box, out var parent) || parent == null)
                return;
            var sr = parent.GetComponentInChildren<SpriteRenderer>(true);
            if (sr == null)
                return;
            var t = sr.transform;
            float w = b.MaxX - b.MinX, h = b.MaxY - b.MinY;
            t.localPosition = new Vector3((b.MinX + b.MaxX) * 0.5f, (b.MinY + b.MaxY) * 0.5f, 0f);
            t.localRotation = Quaternion.identity;
            var convex = sr.GetComponent<ConvexTerrainSprite>();
            if (b.IsPolygon)
            {
                if (convex == null)
                    convex = sr.gameObject.AddComponent<ConvexTerrainSprite>();
                t.localScale = new Vector3(w, h, 1f);
                convex.SetPolygon(b.Polygon);
            }
            else
            {
                if (convex != null)
                    convex.Clear();
                ShapeLibrary.SetSize(sr, w, h);
            }
        }

        // Main terrain is generated from MapDefinition. Accidental edits of its render-only
        // children must never become a second collision source. Use MapAuthoring to change geometry.
        public void CaptureDefinitionVisuals()
        {
            var groups=GetComponentsInChildren<Transform>(true);authoredGroups=new GroupPose[groups.Length];
            for(int i=0;i<groups.Length;i++)
            {
                var t=groups[i];authoredGroups[i]=new GroupPose{transform=t,position=t.localPosition,scale=t.localScale,rotation=t.localRotation};
            }
            var renderers=GetComponentsInChildren<SpriteRenderer>(true);authoredTerrain=new TerrainPose[renderers.Length];
            for(int i=0;i<renderers.Length;i++)
            {
                var r=renderers[i];authoredTerrain[i]=new TerrainPose{renderer=r,position=r.transform.localPosition,
                    scale=r.transform.localScale,rotation=r.transform.localRotation,size=r.size};
            }
        }
        void RestoreDefinitionGroups()
        {
            if(authoredGroups==null)return;
            foreach(var p in authoredGroups)
            {
                if(p.transform==null)continue;
                p.transform.localPosition=p.position;p.transform.localScale=p.scale;p.transform.localRotation=p.rotation;
            }
        }
        void RestoreDefinitionVisuals()
        {
            if(authoredTerrain==null)return;
            foreach(var p in authoredTerrain)
            {
                if(p.renderer==null)continue;
                p.renderer.transform.localPosition=p.position;p.renderer.transform.localScale=p.scale;
                p.renderer.transform.localRotation=p.rotation;p.renderer.size=p.size;
            }
        }

        /// <summary>연출용 위치만 이동한다. 1에서 모든 파트가 원래 지형 위치로 정확히 돌아온다.</summary>
        public void PresentTransition(float progress, bool entering)
        {
            if (motionParts == null) return;
            float frameT = Mathf.Clamp01((progress - (entering ? .18f : 0)) / .76f);
            float frameAway = entering ? Mathf.Pow(1 - frameT, 3) : frameT * frameT;
            // 네 벽을 한 좌표계에서 확대한다. 모서리는 항상 붙어 있고 판정은 원래 맵 그대로다.
            borderRoot.localScale = Vector3.one * (1 + frameAway * 1.35f);
            TransitionSettled = entering && frameAway == 0;
            for (int i = 0; i < motionParts.Length; i++)
            {
                float delay = (i % 5) * .035f + (entering ? .04f : .10f);
                float t = Mathf.Clamp01((progress - delay) / .70f);
                float eased = entering ? 1 - Mathf.Pow(1 - t, 3) : t * t;
                float away = entering ? 1 - eased : eased;
                Vector2 direction = entering ? Vector2.up : Vector2.down;
                motionParts[i].localPosition = motionPositions[i] + (Vector3)(direction * (current.Rows + 3) * away);
                TransitionSettled &= away == 0;
            }
        }

        // 맵 상자 번호 → 연출 묶음 번호(경계 상자는 없음). 같은 지형을 다시 그리지 않을 때도 유지된다.
        readonly System.Collections.Generic.Dictionary<int, int> boxGroups = new System.Collections.Generic.Dictionary<int, int>();

        /// <summary>
        /// 화면에서만 한 지형 상자를 위아래로 옮긴다(결과 공간의 시상대 상승 등). PresentTransition 뒤 같은 프레임에 부르며 판정 위치는 그대로다.
        /// 경계 상자나 없는 번호는 무시한다.
        /// </summary>
        public void OffsetBox(int boxIndex, float dy) => OffsetBox(boxIndex, 0f, dy);

        /// <summary>좌우 떨림까지 더한다(결과 공간 시상대가 모놀리스처럼 갈리며 솟을 때, 2026-11-20).</summary>
        public void OffsetBox(int boxIndex, float dx, float dy)
        {
            if (motionParts == null || !boxGroups.TryGetValue(boxIndex, out int group) || group >= motionParts.Length) return;
            motionParts[group].localPosition += new Vector3(dx, dy, 0f);
        }

        /// <summary>
        /// 한 지형 상자를 맵 재구성 연출(위에서 떨어져 들어옴)과 무관하게 제자리 + 오프셋에 둔다(결과 공간 시상대는 재구성 동안 땅속에 숨어 있다가
        /// 따로 솟는다. 재구성 오프셋에 더하면 하늘에서 내려왔다가 땅속으로 사라져 보였다, 2026-11-20).
        /// </summary>
        public void PlaceBox(int boxIndex, float dx, float dy)
        {
            if (motionParts == null || !boxGroups.TryGetValue(boxIndex, out int group) || group >= motionParts.Length) return;
            motionParts[group].localPosition = motionPositions[group] + new Vector3(dx, dy, 0f);
        }

        void Rect(ShapeLibrary shapes, Color color, string layer, int order, float minX, float minY, float maxX, float maxY)
        {
            var sr = ShapeLibrary.Create(buildParent, "Rect", shapes.Square, layer, order, color);
            sr.transform.localPosition = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, 0f);
            ShapeLibrary.SetSize(sr, maxX - minX, maxY - minY);
        }
    }
}
