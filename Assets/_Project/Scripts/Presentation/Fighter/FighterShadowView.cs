using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>두 파이터의 현재 몸에서 공통 광원의 선명한 그림자를 투영한다. 그림자가 겹쳐도 명암은 누적하지 않는다.</summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class FighterShadowView : MonoBehaviour
    {
        ProjectedShadowMesh projection;
        Vector2 lightPoint;
        bool active;
        readonly Vector2[] outline = new Vector2[FighterView.ShadowOutlineCapacity];
        public void Setup(PaletteAsset palette, Material material) => projection = new ProjectedShadowMesh(gameObject, 2, material, 1);
        public void SetMaterial(Material material) => projection.SetMaterial(material);
        public void SetLight(Vector2 lightPosition, float strength) { lightPoint=lightPosition;active=strength>0; }

        /// <summary>
        /// 실제로 그린 몸 윤곽(슬라임 외곽선·몸 외곽선 둥근 상자)에서 그림자를 드리운다(2026-11-28). 화면에서만 옮기거나 늘린 선수 그림도 그대로 따른다.
        /// cast가 거짓인 선수(등장 전이라 그림이 숨은 선수, 2026-11-21)는 그림자를 드리우지 않는다.
        /// </summary>
        public void Render(FighterView fighter0,FighterView fighter1,bool cast0=true,bool cast1=true)
        {
            if(projection==null)return;
            projection.Begin();
            if(active)
            {
                if(cast0)Cast(fighter0);
                if(cast1)Cast(fighter1);
            }
            projection.Commit();
        }

        void Cast(FighterView fighter)
        {
            if(fighter==null)return;
            int count=fighter.ShadowOutline(outline);
            if(count<3)return;
            for(int i=0;i<count;i++)outline[i]=transform.InverseTransformPoint(outline[i]);
            projection.Points(outline,count,lightPoint,(lightPoint.magnitude+100)*4);
        }
        void OnDestroy() => projection?.Dispose();
    }
}
