using Knockbox.Simulation;
using System.Collections.Generic;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>움직이는 구조물의 현재 형상과 공통 광원으로 고정 지형과 같은 선명한 그림자를 투영한다.</summary>
    // Preview scenes can allocate the same transient mesh in Edit Mode. Receive OnDestroy there as well.
    [ExecuteAlways, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class PropShadowView : MonoBehaviour
    {
        ProjectedShadowMesh projection;
        ProjectedShadowMesh pillarFaces;
        Material surfaceBackground;
        ArenaDef arena;
        Vector2 lightPoint;
        public int VisibleQuads => projection?.Count ?? 0;
        readonly Vector2[] piecePoints = new Vector2[ConvexPolygon.MaxVertices];
        // 숫자 발판은 몸 하나가 조각 여러 개라 투영 칸을 넉넉히 둔다(숫자 2 × 최대 5조각 + 콜론 2 + 다른 구조물).
        public void Setup(PaletteAsset palette, Material material) => projection = new ProjectedShadowMesh(gameObject, PropState.Capacity * 2, material, 1);
        public void SetMaterial(Material material) => projection.SetMaterial(material);
        public void SetMaterials(Material shadow, Material background)
        {
            SetMaterial(shadow);
            surfaceBackground = background;
            pillarFaces?.SetMaterial(background);
        }
        public void SetLight(Vector2 value) => lightPoint = value;
        public void SetArena(ArenaDef value, Vector2 lightPosition)
        {
            arena = value;
            lightPoint = lightPosition;
            int quads = 0;
            if (arena != null)
            {
                for (int b = 0; b < arena.DynamicPropCount; b++)
                {
                    ref readonly var body = ref arena.GetProp(arena.DynamicProp(b));
                    quads += QuadCapacity(body);
                }
            }
            if (arena != null) quads += arena.BoxShadowParts;
            if (projection != null && quads > projection.Capacity)
            {
                var material = GetComponent<MeshRenderer>().sharedMaterial;
                projection.Dispose();
                projection = new ProjectedShadowMesh(gameObject, quads, material, 1);
            }
            Clear();
        }
        static bool TranslucentBox(in PropDef body) => body.PlayerPassThrough || body.IsConnector;
        static int QuadCapacity(in PropDef body) => body.HasShape ? body.Shape.Length : TranslucentBox(body) ? ProjectedShadowMesh.MaxExteriorBoxQuads : 1;
        void BeginFrame() { projection.Begin(); pillarFaces?.Begin(); }
        void CommitFrame() { projection.Commit(); pillarFaces?.Commit(); }
        public void Clear() { if(projection==null)return;BeginFrame();CommitFrame(); }
        public void Render(PropView view, in PropState state)
        {
            if(projection==null || arena==null)return;
            BeginFrame();
            int count=Mathf.Min(arena.DynamicPropCount,state.Count);
            float reach=(arena.Columns+arena.Rows+lightPoint.magnitude)*4;
            for(int b=0;b<count;b++)
            {
                if(state.IsDestroyed(b))continue;
                ref readonly var p=ref arena.GetProp(arena.DynamicProp(b));
                var tr=view.BodyTransform(b);
                if(!p.HasShape && view.BodyHidden(b))continue;
                ProjectBody(p, tr.localPosition, tr.localEulerAngles.z * Mathf.Deg2Rad, reach, arena.HalfHeight);
            }
            CommitFrame();
        }

#if UNITY_EDITOR
        /// <summary>게임 오브젝트나 시뮬레이션 몸을 복제하지 않고 작업실의 배치 좌표로 같은 그림자 메시를 갱신한다.</summary>
        public void RenderPlacement(IReadOnlyList<PropDef> bodies, int columns, int rows, Vector2 light, Material shadow, Material background = null)
        {
            int capacity = 0;
            for (int i = 0; i < bodies.Count; i++) capacity += QuadCapacity(bodies[i]);
            if (projection == null || capacity > projection.Capacity)
            {
                projection?.Dispose();
                projection = new ProjectedShadowMesh(gameObject, Mathf.Max(1, capacity), shadow, 1);
            }
            SetMaterials(shadow, background);
            lightPoint = light;
            float reach = (columns + rows + light.magnitude) * 4;
            BeginFrame();
            for (int i = 0; i < bodies.Count; i++)
            {
                var body = bodies[i];
                ProjectBody(body, new Vector2(body.Center.X, body.Center.Y), 0, reach, rows * .5f);
            }
            CommitFrame();
        }
#endif

        void ProjectBody(in PropDef body, Vector2 at, float angle, float reach, float halfHeight)
        {
            if (!body.HasShape)
            {
                var half = new Vector2(body.HalfSize.X, body.HalfSize.Y);
                projection.Box(at, half, angle, lightPoint, reach, excludeInterior: TranslucentBox(body));
                if (body.PlayerPassThrough && !body.IsConnector && surfaceBackground != null)
                {
                    if (pillarFaces == null)
                    {
                        var owner = new GameObject("Pillar_Background");
                        owner.transform.SetParent(transform, false);
                        // Terrain, body and fighter projections are orders 0–1. Motes are order 3.
                        pillarFaces = new ProjectedShadowMesh(owner, PropState.Capacity, surfaceBackground, 2);
                    }
                    pillarFaces.BoxFace(at, half, angle);
                }
                return;
            }
            // 결과 글자는 투명한 몸 상자 대신 실제 조각마다 투영하고, 화면 위에서 내려오며 진해진다.
            float strength = EntryStrength(at.y, body.HalfSize.Y, halfHeight);
            if (strength <= 0) return;
            float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            foreach (var piece in body.Shape)
            {
                int n = Mathf.Min(piece.Count, piecePoints.Length);
                for (int k = 0; k < n; k++)
                {
                    var q = piece.Point(k);
                    piecePoints[k] = at + new Vector2(c * q.X - s * q.Y, s * q.X + c * q.Y);
                }
                if (projection.Points(piecePoints, n, lightPoint, reach)) projection.SetLastStrength(strength);
            }
        }
        /// <summary>
        /// 모양 있는 몸(결과 공간 숫자 발판) 그림자의 진하기: 몸 전체가 화면 위끝보다 위면 0, 화면 안으로 EntryFadeDistance만큼 내려오면 1(부드러운 곡선).
        /// 쉬는 자리(숫자 가운데 y 1.2)에 오기 전에 다 진해진다. 그림만 바꾸며 판정과 무관하다.
        /// </summary>
        static float EntryStrength(float centerY,float halfY,float halfHeight)
        {
            float enter=halfHeight+halfY;
            float t=Mathf.Clamp01((enter-centerY)/EntryFadeDistance);
            return t*t*(3f-2f*t);
        }
        const float EntryFadeDistance=7f;

        void OnDestroy()
        {
            projection?.Dispose();
            pillarFaces?.Dispose();
        }
    }
}
