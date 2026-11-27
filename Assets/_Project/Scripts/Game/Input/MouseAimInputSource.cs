using System;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Knockbox.Game
{
    /// <summary>
    /// CR-004 실험 조작: WASD, Space 점프, 좌클릭 탭 주먹/무기·홀드 박치기. Shift는 비워 둔다.
    /// 리워크 2단계 조작(설정의 Combat.Grip)이 켜져 있으면 좌클릭 = 잡기 자세·잡기·던지기, 우클릭 = 차징 박치기.
    /// 우클릭 = 잡기(단계 C). 조준은 파이터 몸 중심에서 커서까지의 방향을 64방향으로 양자화해 입력에 담는다.
    /// </summary>
    public sealed class MouseAimInputSource : IInputSource
    {
        readonly KeyboardInputSource keyboard = new KeyboardInputSource(KeyboardLayout.Left);
        readonly Func<SimWorld> world;
        readonly int fighter;
        GripChord chord;

        public MouseAimInputSource(Func<SimWorld> world, int fighter)
        {
            this.world = world;
            this.fighter = fighter;
        }

        public InputFrame Poll(int tick)
        {
            var frame = keyboard.Poll(tick);
            var buttons = frame.Buttons;
            // 현재 Brawl은 좌클릭으로 탭/홀드를 구분한다. 공용 키보드의 Shift 대시는 전달하지 않는다.
            buttons &= ~(InputButtons.Dash | InputButtons.Charge);
            var mouse = Mouse.current;
            if (mouse == null)
                return new InputFrame(frame.MoveX, frame.MoveY, buttons, frame.Aim);
            bool overUi = UnityEngine.EventSystems.EventSystem.current != null
                && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
            var w = world();
            // 리워크 2단계 조작(Combat.Grip): 좌클릭 = 잡기 자세·잡기·던지기(Grab), 우클릭 = 차징 박치기(Charge). 주먹은 없다.
            bool grip = w != null && w.Config.Combat.Grip.Enabled;
            // 키보드의 F(Attack)는 리워크 조작에서 뜻이 없으므로 보내지 않는다.
            if (grip)
                buttons &= ~InputButtons.Attack;
            if (mouse.leftButton.isPressed && !overUi)
                buttons |= grip ? InputButtons.Grab : InputButtons.Attack;
            if (mouse.rightButton.isPressed && !overUi)
                buttons |= grip ? InputButtons.Charge : InputButtons.Grab;
            // 정사각 슬라임 조작: 잡기 자세 중 우클릭 = 그 자리 앞잡기(좌클릭을 뗀 것으로 보냄), 이어서 좌클릭을 떼도 다시 잡지 않는다.
            if (grip && w.Config.Combat.Grip.SlimeHandling)
                buttons = chord.Apply(buttons, w.State.GetFighter(fighter).Action == ActionState.GripReady);
            byte aim = 0;
            var cam = Camera.main;
            if (w != null && cam != null)
            {
                var p = w.State.GetFighter(fighter).Position;
                aim = AimInput.FromScreen(cam, mouse.position.ReadValue(), new Vector2(p.X, p.Y));
            }
            return new InputFrame(frame.MoveX, frame.MoveY, buttons, aim);
        }
    }

    /// <summary>
    /// 정사각 슬라임 조작의 마우스 두 버튼 조합(2026-11-26, 연습 빌드 참고본의 포인터 규칙을 리워크 조작 비트에 맞춤).
    /// 좌클릭(Grab 비트)을 누른 채 잡기 자세(GripReady)인 동안 우클릭(Charge 비트)을 새로 누르면, 그 틱에 Grab 비트를 떼어 보내
    /// 시뮬레이션이 조준 쪽 잡기를 한 번 시도하게 한다. 그 뒤 좌클릭을 실제로 뗄 때까지 Grab 비트를, 우클릭을 뗄 때까지 Charge 비트를 보내지 않아
    /// 떼는 순간 다시 잡거나 박치기로 이어지지 않는다. 자세가 아닐 때의 우클릭은 그대로 차징 박치기다.
    /// 입력 비트의 뜻(Grab = 잡기 자세·잡기, Charge = 차징)은 바꾸지 않으므로 온라인·기록은 같은 비트를 주고받는다.
    /// </summary>
    public struct GripChord
    {
        bool rightWas, holdLeft, holdRight;

        /// <param name="ready">이 선수가 지금 잡기 자세인지(예측 상태 기준).</param>
        public InputButtons Apply(InputButtons buttons, bool ready)
        {
            bool left = (buttons & InputButtons.Grab) != 0;
            bool right = (buttons & InputButtons.Charge) != 0;
            if (right && !rightWas && left && ready && !holdLeft)
                holdLeft = holdRight = true;
            if (!left) holdLeft = false;
            if (!right) holdRight = false;
            rightWas = right;
            if (holdLeft) buttons &= ~InputButtons.Grab;
            if (holdRight) buttons &= ~InputButtons.Charge;
            return buttons;
        }
    }

    /// <summary>Game 계층의 조준 양자화(시뮬레이션은 번호만 받는다).</summary>
    public static class AimInput
    {
        /// <summary>방향 → 조준 값(1~64). 길이가 거의 0이면 0(없음).</summary>
        public static byte Quantize(Vector2 delta)
        {
            if (delta.sqrMagnitude < 1e-6f)
                return 0;
            float step = 2f * Mathf.PI / AimDirections.Count;
            int index = Mathf.RoundToInt(Mathf.Atan2(delta.y, delta.x) / step);
            return AimDirections.Encode(index);
        }

        /// <summary>화면 좌표의 커서 → 월드 원점(origin)에서 본 조준 값.</summary>
        public static byte FromScreen(Camera cam, Vector2 screen, Vector2 origin)
        {
            var world = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, -cam.transform.position.z));
            return Quantize((Vector2)world - origin);
        }
    }
}
