using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 글자 둘레 8방향 외곽선(2026-11-30, 상단 이름 글자 깨짐 수정). Unity 기본 Outline은 대각선 4방향 복사뿐이라
    /// 두께가 2~3px이면 굵은 글자의 가로·세로 변 가운데가 얇아지고 모서리가 계단처럼 보인다. 같은 방식(복사본을 밀어 그림)으로
    /// 가로·세로·대각선 8방향을 같은 거리에 그려 둘레가 고르게 둥글다. 화면 전용이며 글자 색·크기는 바꾸지 않는다.
    /// </summary>
    [AddComponentMenu("UI/Effects/Text Ring Outline")]
    public sealed class TextRingOutline : Shadow
    {
        static readonly Vector2[] Directions =
        {
            new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1),
            new Vector2(.7071f, .7071f), new Vector2(-.7071f, .7071f), new Vector2(.7071f, -.7071f), new Vector2(-.7071f, -.7071f),
        };
        readonly List<UIVertex> verts = new List<UIVertex>();

        /// <summary>외곽선 두께(캔버스 단위). effectDistance.x를 쓴다.</summary>
        public float Width
        {
            get => effectDistance.x;
            set => effectDistance = new Vector2(value, value);
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive()) return;
            verts.Clear();
            vh.GetUIVertexStream(verts);
            int needed = verts.Count * (Directions.Length + 1);
            if (verts.Capacity < needed) verts.Capacity = needed;
            float width = effectDistance.x;
            // 매번 지금 원본 묶음을 외곽선으로 바꾸고 원본을 뒤에 다시 붙인다(맨 마지막 원본이 맨 위에 그려진다).
            int start = 0, end = verts.Count;
            foreach (var d in Directions)
            {
                ApplyShadowZeroAlloc(verts, effectColor, start, end, d.x * width, d.y * width);
                start = end;
                end = verts.Count;
            }
            vh.Clear();
            vh.AddUIVertexTriangleStream(verts);
        }
    }
}
