using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 경계 연출(2026-11-26 개편, 08-visual-direction.md 5절·CR-002). 긴 빨간 경고선·물결을 없애고 단색·기하 도형으로만 알린다.
    /// - 평소: 경계 바깥을 배경 바탕색으로 어둡게 덮는다(비네트). 경계 쪽 가장자리는 세 겹의 옅은 띠로 부드럽게 넘어간다. 지형보다 뒤라 지형은 그대로 보이고,
    ///   부서진 테두리 틈이나 경기장 끝 너머만 어둡게 보인다.
    /// - 가까이 갈 때: 그 선수 앞 경계선 위에만 짧은 막대(선수 색, 가까울수록 진하고 길게).
    /// - 닿을 때: 닿은 점에 짧은 막대가 번쩍였다 사라진다(긴 물결 없음). 고리·찌그러짐·흔들림은 MatchPresenter·FighterView가 함께 낸다.
    /// </summary>
    public sealed class BoundaryView : MonoBehaviour
    {
        public const float WarningDistance = 2f;
        public const float WarningMaxAlpha = 0.6f;
        const float WarningWidth = 0.08f;
        const float VignetteAlpha = 0.72f;
        const float VignetteReach = 40f;
        const float BandWidth = 0.22f;
        const int FlashCount = 4;
        const float FlashLife = 0.28f;

        // 비네트: 바깥 네 판 + 가장자리 띠 세 겹 × 네 변.
        readonly SpriteRenderer[] vignette = new SpriteRenderer[4 + 12];
        readonly SpriteRenderer[] markers = new SpriteRenderer[8];
        readonly SpriteRenderer[] flashes = new SpriteRenderer[FlashCount];
        readonly float[] flashAge = new float[FlashCount];
        readonly bool[] flashAlongX = new bool[FlashCount];
        PaletteAsset palette;
        ArenaDef arena;
        ArenaDef vignetteArena;
        int nextFlash;

        public void Setup(PaletteAsset paletteAsset, ShapeLibrary shapes)
        {
            palette = paletteAsset;
            for (int i = 0; i < vignette.Length; i++)
            {
                if (vignette[i] == null)
                    vignette[i] = ShapeLibrary.Create(transform, "Boundary_Vignette", shapes.Square, SortingLayers.Background, 50, palette.bgBase);
                vignette[i].enabled = false;
            }
            for (int i = 0; i < markers.Length; i++)
            {
                if (markers[i] == null)
                    markers[i] = ShapeLibrary.Create(transform, "Boundary_Marker", shapes.Square, SortingLayers.Fx, 0, palette.flash);
                markers[i].enabled = false;
            }
            for (int i = 0; i < FlashCount; i++)
            {
                if (flashes[i] == null)
                    flashes[i] = ShapeLibrary.Create(transform, "Boundary_Flash", shapes.Square, SortingLayers.Fx, 1, palette.flash);
                flashes[i].enabled = false;
                flashAge[i] = FlashLife;
            }
        }

        public void SetArena(ArenaDef value)
        {
            arena = value;
            Clear();
        }

        public void Clear()
        {
            foreach (var m in markers)
                if (m != null) m.enabled = false;
            for (int i = 0; i < FlashCount; i++)
            {
                if (flashes[i] != null) flashes[i].enabled = false;
                flashAge[i] = FlashLife;
            }
            vignetteArena = null;
            foreach (var v in vignette)
                if (v != null) v.enabled = false;
        }

        /// <summary>현재 보이는 접근 표시의 가장 진한 불투명도(테스트·캡처 확인용).</summary>
        public float StrongestWarning { get; private set; }

        /// <summary>두 캐릭터 몸 가운데 위치로 비네트·접근 표시를 갱신한다.</summary>
        public void Render(Vector2 body0, Vector2 body1, float half)
        {
            StrongestWarning = 0f;
            if (arena == null || !arena.HasBoundary)
            {
                foreach (var m in markers) m.enabled = false;
                foreach (var v in vignette) v.enabled = false;
                vignetteArena = null;
                return;
            }
            if (vignetteArena != arena)
                PlaceVignette();
            float bx = arena.BoundaryHalfWidth, by = arena.BoundaryHalfHeight;
            for (int k = 0; k < 2; k++)
            {
                var p = k == 0 ? body0 : body1;
                var color = palette.FighterBody(k);
                Mark(k * 4 + 0, bx - half - p.x, new Vector2(bx, p.y), false, color);
                Mark(k * 4 + 1, bx - half + p.x, new Vector2(-bx, p.y), false, color);
                Mark(k * 4 + 2, by - half - p.y, new Vector2(p.x, by), true, color);
                Mark(k * 4 + 3, by - half + p.y, new Vector2(p.x, -by), true, color);
            }
        }

        void PlaceVignette()
        {
            vignetteArena = arena;
            float bx = arena.BoundaryHalfWidth, by = arena.BoundaryHalfHeight;
            var dark = PaletteAsset.WithAlpha(palette.bgBase, VignetteAlpha);
            // 바깥 판: 위·아래는 전체 폭, 좌·우는 그 사이.
            Panel(0, -bx - VignetteReach, by + BandWidth * 3f, bx + VignetteReach, by + VignetteReach, dark);
            Panel(1, -bx - VignetteReach, -by - VignetteReach, bx + VignetteReach, -by - BandWidth * 3f, dark);
            Panel(2, -bx - VignetteReach, -by - BandWidth * 3f, -bx - BandWidth * 3f, by + BandWidth * 3f, dark);
            Panel(3, bx + BandWidth * 3f, -by - BandWidth * 3f, bx + VignetteReach, by + BandWidth * 3f, dark);
            // 가장자리 띠: 경계선에서 바깥으로 옅게 → 진하게(부드러운 경계).
            for (int band = 0; band < 3; band++)
            {
                float inner = band * BandWidth, outer = (band + 1) * BandWidth;
                var c = PaletteAsset.WithAlpha(palette.bgBase, VignetteAlpha * (band + 1) / 4f);
                int at = 4 + band * 4;
                Panel(at + 0, -bx - outer, by + inner, bx + outer, by + outer, c);
                Panel(at + 1, -bx - outer, -by - outer, bx + outer, -by - inner, c);
                Panel(at + 2, -bx - outer, -by - inner, -bx - inner, by + inner, c);
                Panel(at + 3, bx + inner, -by - inner, bx + outer, by + inner, c);
            }
        }

        void Panel(int index, float minX, float minY, float maxX, float maxY, Color color)
        {
            var sr = vignette[index];
            sr.enabled = true;
            sr.color = color;
            sr.transform.localPosition = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, 0f);
            ShapeLibrary.SetSize(sr, maxX - minX, maxY - minY);
        }

        void Mark(int index, float distance, Vector2 at, bool alongX, Color color)
        {
            var sr = markers[index];
            if (distance >= WarningDistance)
            {
                sr.enabled = false;
                return;
            }
            float near = Mathf.Clamp01(1f - distance / WarningDistance);
            float alpha = WarningMaxAlpha * near;
            StrongestWarning = Mathf.Max(StrongestWarning, alpha);
            sr.enabled = true;
            sr.color = PaletteAsset.WithAlpha(color, alpha);
            sr.transform.localPosition = at;
            float length = Mathf.Lerp(0.6f, 1.3f, near);
            ShapeLibrary.SetSize(sr, alongX ? length : WarningWidth, alongX ? WarningWidth : length);
        }

        /// <summary>경계에 닿은 순간: 닿은 점에 짧은 막대가 번쩍였다 사라진다(그 선수 색).</summary>
        public void Hit(Vector2 point, Vector2 normal) => Hit(point, normal, palette.flash);

        public void Hit(Vector2 point, Vector2 normal, Color color)
        {
            int i = nextFlash;
            nextFlash = (nextFlash + 1) % FlashCount;
            flashAge[i] = 0f;
            flashAlongX[i] = Mathf.Abs(normal.y) > Mathf.Abs(normal.x);
            flashes[i].enabled = true;
            flashes[i].color = color;
            flashes[i].transform.localPosition = point;
            Tick(0f);
        }

        public void Tick(float dt)
        {
            for (int i = 0; i < FlashCount; i++)
            {
                if (flashAge[i] >= FlashLife)
                    continue;
                flashAge[i] += dt;
                float t = Mathf.Clamp01(flashAge[i] / FlashLife);
                if (t >= 1f)
                {
                    flashes[i].enabled = false;
                    continue;
                }
                float length = Mathf.Lerp(0.8f, 1.8f, 1f - (1f - t) * (1f - t));
                float width = Mathf.Lerp(0.2f, 0.06f, t);
                var c = flashes[i].color;
                c.a = 0.9f * (1f - t);
                flashes[i].color = c;
                ShapeLibrary.SetSize(flashes[i], flashAlongX[i] ? length : width, flashAlongX[i] ? width : length);
            }
        }
    }
}
