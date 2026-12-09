using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Knockbox.Game
{
    /// <summary>
    /// CR-004: 내 선수의 몸 중심에서 마우스 커서 쪽으로 점선 조준선을 그린다. 입력과 같은 64방향 양자화를 쓴다.
    /// 실험 경기에서만, 마우스가 있을 때만 보인다.
    /// 박치기 충전 단계(2026-12-09 QA 반영, 표시 전용): 충전 중이면 지금 떼었을 때의 돌진 거리까지 점을 늘린다.
    /// 1단 전(떼면 취소)은 평소 길이를 흐리게, 1·2·3단에 닿는 순간 끝을 StageReach로 한 번에 바꾼다(점 간격 ChargeSpacing, 끝으로 갈수록 흐림).
    /// 길이는 카드 배율·중력·벽을 반영하지 않은 계산값이다(지면 수평·충돌 없음: 돌진 이동 + 몸 반지름, 반올림).
    /// </summary>
    public sealed class AimLineView : MonoBehaviour
    {
        const int Dots = 6;
        const float Start = 0.75f;
        const float Spacing = 0.32f;
        const float DotSize = 0.11f;
        const int SortingOrder = 40;
        /// <summary>충전 단계별 점선 끝(몸 중심에서, 1·2·3단). 계산값: 돌진 이동 4.23·5.75·7.25 + 몸 반지름 0.36.</summary>
        public static readonly float[] StageReach = { 4.5f, 6f, 7.5f };
        public const float ChargeSpacing = 0.45f;
        /// <summary>1단 전(떼면 취소) 점선의 흐림 배율.</summary>
        public const float UnreadyAlpha = 0.4f;
        /// <summary>가장 긴 단계에 필요한 점 수(0.75 ~ 7.5, 0.45 간격).</summary>
        public static readonly int MaxDots = Mathf.Max(Dots, DotCount(7.5f, ChargeSpacing));

        [SerializeField] SpriteRenderer[] dots = new SpriteRenderer[Dots];
        PaletteAsset palette;
        ShapeLibrary shapes;

        /// <summary>Start에서 end까지 spacing 간격으로 놓이는 점 수.</summary>
        public static int DotCount(float end, float spacing) => Mathf.FloorToInt((end - Start) / spacing + 1e-4f) + 1;

        /// <summary>박치기 충전 중이면 그 단계의 점선 끝(0단이면 평소 길이), 아니면 음수.</summary>
        public static float ChargeReach(in FighterState f, SimConfig config)
        {
            if (!config.Combat.Grip.Enabled || f.Action != ActionState.Charge) return -1f;
            int stage = FighterCombat.LungeStage(f, config);
            return stage <= 0 ? Start + Spacing * (Dots - 1) : StageReach[Mathf.Min(stage, StageReach.Length) - 1];
        }

        public void Setup(PaletteAsset palette, ShapeLibrary shapes)
        {
            this.palette = palette;
            this.shapes = shapes;
            if (dots == null || dots.Length < MaxDots) System.Array.Resize(ref dots, MaxDots);
            // 평소 점(Dots개)만 미리 만든다. 충전 단계 점선의 나머지는 처음 필요할 때 만든다(2026-12-09 0.3.0 QA 반영).
            for (int i = 0; i < dots.Length; i++)
            {
                if (dots[i] == null && i >= Dots) continue;
                Create(i);
                dots[i].enabled = true;
            }
        }

        void Create(int i)
        {
            if (dots[i] == null)
            {
                var color = palette.p1Body;
                color.a = Mathf.Lerp(0.9f, 0.35f, Mathf.Min(i, Dots - 1) / (Dots - 1f));
                dots[i] = ShapeLibrary.Create(transform, $"AimDot{i}", shapes.Circle, SortingLayers.UI, SortingOrder, color);
            }
            dots[i].transform.localScale = new Vector3(DotSize, DotSize, 1f);
        }

        /// <summary>보간된 내 선수 위치(연출과 같은 비율)에서 커서 방향으로 점을 놓고 슬롯 색상을 적용한다.</summary>
        public void Render(MatchRunner runner, float alpha)
        {
            var cam = Camera.main;
            var mouse = Mouse.current;
            bool show = runner.BrawlExperiment && cam != null && mouse != null && runner.World != null;
            gameObject.SetActive(show);
            if (!show)
                return;

            int slot = runner.LocalPlayerSlot;
            var a = runner.PreviousState.GetFighter(slot).Position;
            var me = runner.World.State.GetFighter(slot);
            var b = me.Position;
            var center = Vector2.Lerp(new Vector2(a.X, a.Y), new Vector2(b.X, b.Y), alpha);
            byte aim = AimInput.FromScreen(cam, mouse.position.ReadValue(), center);
            var dir = Vector2.right;
            if (AimDirections.TryGet(aim, out var d))
                dir = new Vector2(d.X, d.Y);
            var config = runner.World.Config;
            float reach = ChargeReach(me, config);
            bool staged = reach >= 0f && FighterCombat.LungeStage(me, config) > 0;
            float spacing = staged ? ChargeSpacing : Spacing;
            int count = staged ? Mathf.Min(dots.Length, DotCount(reach, ChargeSpacing)) : Dots;
            float fade = reach >= 0f && !staged ? UnreadyAlpha : 1f;
            for (int i = 0; i < dots.Length; i++)
            {
                if (dots[i] == null)
                {
                    if (i >= count || shapes == null) continue;
                    Create(i);
                }
                bool on = i < count;
                dots[i].enabled = on;
                if (!on) continue;
                dots[i].transform.localPosition = center + dir * (Start + spacing * i);
                float t = count > 1 ? i / (count - 1f) : 0f;
                dots[i].color = PaletteAsset.WithAlpha(palette.FighterBody(slot), fade * Mathf.Lerp(0.9f, staged ? 0.2f : 0.35f, t));
            }
        }
    }
}
