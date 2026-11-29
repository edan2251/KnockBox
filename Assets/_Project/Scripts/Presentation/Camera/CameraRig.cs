using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 카메라 프레이밍과 화면 흔들림(05-presentation.md 1·4절).
    /// 프레이밍: 직교 카메라에 맵을 담고, 경계가 있는 맵은 바깥 어둠에 필요한 여백을 잡는다.
    /// 남는 부분은 카메라 배경색(bgBase)으로 레터박스가 된다.
    /// 흔들림: 트라우마 방식. 오프셋 = 최대 진폭 0.35 × 트라우마² × 노이즈, 트라우마는 시간에 따라 줄어든다.
    /// 흔들림 줄이기(F7)를 켜면 30%로 줄인다.
    /// 확대(Punch): 강한 명중·벽꽝 순간 직교 크기를 잠깐 줄여(예: 1.5%, 6프레임) 화면을 당긴다.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class CameraRig : MonoBehaviour
    {
        /// <summary>좌우 테두리 벽(1유닛)은 이만큼만 보여도 된다(08 4절: 테두리는 일부가 화면 밖으로 나가도 된다).</summary>
        public const float SideWallShown = 0.5f;
        public const float MaxShake = 0.35f;
        public const float ReducedShakeScale = 0.3f;
        const float TraumaDecay = 1.6f;
        const float NoiseFrequency = 22f;

        Camera cam;
        Vector3 basePosition;
        float trauma;
        float noiseTime;
        float zoomAmount;
        float zoomLeft;
        Vector2 kick;
        float kickLeft, kickDuration, kickZoom;
        float lightPosition, lightVelocity;
        float lightAge = LightDuration;
        const float LightImpulse = 350f;
        const float LightReturnRate = 10f;
        const float LightMaxVelocity = 140f;
        const float LightFadeStart = .2f;
        public const float LightDuration = .55f;
        const float LightArcLength = 14f;

        /// <summary>흔들림 줄이기(F7). 켜면 흔들림 30%, 화면 전체 번쩍임과 색 반전 끔(CP4).</summary>
        public bool ReduceMotion { get; set; }

        /// <summary>
        /// 옵션의 화면 흔들림 단계(2026-11-30: 끄기 0 · 하 0.3 · 중 0.6 · 상 1). 흔들림·반동·확대 반동·광원 흔들림에 곱한다.
        /// F7(ReduceMotion)과 따로 두며, 둘 다 켜지면 작은 쪽이 남는다.
        /// </summary>
        public float ShakeScale { get; set; } = 1f;
        float MotionScale => Mathf.Clamp01(ShakeScale) * (ReduceMotion ? ReducedShakeScale : 1f);

        /// <summary>
        /// 그릴 대상(null이면 화면). 옵션 미리보기(2026-11-30)는 실제 창을 바꾸지 않고 고른 비율 크기의 텍스처에 그린다.
        /// 구도 계산은 cam.aspect를 쓰므로 텍스처의 비율이 곧 미리보는 화면 비율이다.
        /// (카메라 화면 영역 rect를 줄이는 방식은 URP 후처리에서 위치가 무시되어 화면 왼쪽 아래에 그려졌다.)
        /// </summary>
        public void SetRenderTarget(RenderTexture target)
        {
            EnsureInitialized();
            if (cam.targetTexture == target) return;
            cam.targetTexture = target;
            Frame();
        }

        /// <summary>화면에 맞추는 경기장 반폭·반높이. 맵이 바뀌면 FitArena로 바꾼다.</summary>
        public float ArenaHalfWidth { get; private set; } = ArenaDef.ClassicColumns * 0.5f;
        public float ArenaHalfHeight { get; private set; } = ArenaDef.ClassicRows * 0.5f;
        Vector2 outerBandStart;

        // 화면 전용 근접 구도(2026-11-21 메인 화면 공간): weight 0이면 경기장 전체, 1이면 closeCenter·closeSize. 판정과 무관하다.
        Vector2 closeCenter;
        float closeSize = 1f, closeWeight, closeTravel;

        /// <summary>메인 화면에서 선수를 크게 보이게 하는 구도. weight는 0~1(0이면 원래 구도).</summary>
        public void SetCloseFraming(Vector2 center, float size, float weight)
        {
            closeCenter = center;
            closeSize = Mathf.Max(.1f, size);
            closeWeight = Mathf.Clamp01(weight);
        }

        /// <summary>지금 화면 크기 ÷ 경기장 전체 구도 크기(근접 구도면 1보다 작다). 머리 위 글자 크기를 맞추는 데 쓴다.</summary>
        public float FramingScale { get; private set; } = 1f;
        public Vector2 ViewportHalfSize => cam != null
            ? new Vector2(cam.aspect, 1f) * cam.orthographicSize : Vector2.zero;
        public Vector2Int ViewportPixels => cam != null ? new Vector2Int(cam.pixelWidth, cam.pixelHeight) : Vector2Int.zero;

        /// <summary>지금 근접 구도가 섞인 정도(0~1).</summary>
        public float CloseWeight => closeWeight;

        public void FitArena(ArenaDef arena)
        {
            ArenaHalfWidth = arena.HalfWidth;
            ArenaHalfHeight = arena.HalfHeight;
            outerBandStart = arena.HasBoundary ? BoundaryView.InnerHalfSize(arena) + Vector2.one * BoundaryView.InnerBandsDepth : Vector2.zero;
            if (cam != null)
                Frame();
        }
        public float Trauma => trauma;
        public Vector2 ShakeOffset { get; private set; }
        /// <summary>타격에 한 번 밀렸다 바로 복귀하는 광원. 판정 위치나 카메라 구도에는 쓰지 않는다.</summary>
        public Vector2 LightOffset { get; private set; }
        public const float MaxLightSwing = 7f;
        public static float DamageTrauma(float damage) => Mathf.Clamp01(.2f + Mathf.Max(0, damage) * .016f);

        void Awake() => EnsureInitialized();

        void EnsureInitialized()
        {
            if (cam != null) return;
            cam = GetComponent<Camera>();
            basePosition = transform.localPosition;
        }

        public void AddTrauma(float amount, float horizontalDirection = 0)
        {
            trauma = Mathf.Clamp01(trauma + amount);
            float impact = Mathf.Clamp01(amount);
            if (impact <= 0) return;
            // 새 타격도 현재 위치와 속도부터 이어 간다. 종료 페이드 중 재타격 시 원래 진폭으로 튀지 않게 한다.
            LightEnvelope(lightAge, out float envelope, out float slope);
            lightVelocity = lightVelocity * envelope + lightPosition * slope;
            lightPosition *= envelope;
            float direction = Mathf.Abs(horizontalDirection) > .01f ? Mathf.Sign(horizontalDirection)
                : Mathf.Abs(lightVelocity) > .01f ? Mathf.Sign(lightVelocity) : 1f;
            lightVelocity = Mathf.Clamp(lightVelocity + direction * LightImpulse * impact * impact, -LightMaxVelocity, LightMaxVelocity);
            lightAge = 0;
        }

        /// <summary>duration초 동안 화면을 amount 비율만큼 확대한다. 겹치면 큰 쪽.</summary>
        public void Punch(float amount, float duration)
        {
            zoomAmount = zoomLeft > 0f ? Mathf.Max(zoomAmount, amount) : amount;
            zoomLeft = Mathf.Max(zoomLeft, duration);
        }

        /// <summary>타격 방향으로 한 번 밀렸다 곡선적으로 복귀하는 표시 전용 반동.</summary>
        public void Kick(Vector2 direction, float distance, float zoom, float duration)
        {
            float envelope = KickEnvelope;
            kick = Vector2.ClampMagnitude(kick * envelope + direction.normalized * Mathf.Max(0, distance), .22f);
            kickZoom = Mathf.Max(kickZoom * envelope, Mathf.Clamp(zoom, 0, .04f));
            kickLeft = kickDuration = Mathf.Max(.01f, duration);
        }

        float KickEnvelope
        {
            get { float t = kickDuration > 0 ? Mathf.Clamp01(kickLeft / kickDuration) : 0; return t*t*t; }
        }
        public Vector2 KickOffset => kick * KickEnvelope * MotionScale;
        public float Zoom => (zoomLeft > 0f ? zoomAmount : 0f)
            + kickZoom * KickEnvelope * MotionScale;

        /// <summary>흔들림과 확대를 멈춘다(라운드·시나리오 시작).</summary>
        public void ResetEffects()
        {
            // MatchPresenter.Awake가 이 컴포넌트의 Awake보다 먼저 시작될 수 있다.
            EnsureInitialized();
            trauma = 0f;
            zoomLeft = 0f;
            kick = Vector2.zero;
            kickLeft = kickDuration = kickZoom = 0;
            // 흔들림 노이즈도 처음부터: 캡처가 앞서 재생한 시나리오에 따라 달라지지 않게.
            noiseTime = 0f;
            lightPosition = lightVelocity = 0;
            lightAge = LightDuration;
            ShakeOffset = LightOffset = Vector2.zero;
            transform.localPosition = basePosition;
        }

        /// <summary>연출 시간으로 진행한다(멈추면 흔들림도 멈춘다).</summary>
        public void Tick(float dt)
        {
            EnsureInitialized();
            Frame();
            zoomLeft = Mathf.Max(0f, zoomLeft - dt);
            noiseTime += dt;
            trauma = Mathf.Max(0f, trauma - TraumaDecay * dt);
            float amount = MaxShake * trauma * trauma * MotionScale;
            float nx = Mathf.PerlinNoise(noiseTime * NoiseFrequency, 0.37f) * 2f - 1f;
            float ny = Mathf.PerlinNoise(0.71f, noiseTime * NoiseFrequency) * 2f - 1f;
            ShakeOffset = new Vector2(nx, ny) * amount + KickOffset;
            // 위치는 화면 크기가 변한 만큼만 옮긴다(크기와 같은 진행, 2026-11-30). 로그 크기 혼합과 위치의 직선 혼합이 어긋나
            // "이동한 뒤 확대"처럼 보이던 것을, 한 점을 기준으로 한 번에 다가가고 물러나는 움직임으로 맞춘다.
            var framed = closeWeight > 0f ? Vector3.Lerp(basePosition, new Vector3(closeCenter.x, closeCenter.y, basePosition.z), closeTravel) : basePosition;
            transform.localPosition = framed + (Vector3)ShakeOffset;
            TickLight(dt);
            kickLeft = Mathf.Max(0, kickLeft - dt);
        }

        void TickLight(float dt)
        {
            if (dt > 0 && lightAge < LightDuration)
            {
                float h = Mathf.Min(dt, LightDuration - lightAge);
                // 임계 감쇠: 한쪽으로 밀렸다 돌아오며 반대편으로 반복 왕복하지 않는다.
                float c = lightVelocity + LightReturnRate * lightPosition;
                float decay = Mathf.Exp(-LightReturnRate * h);
                lightPosition = (lightPosition + c * h) * decay;
                lightVelocity = (lightVelocity - LightReturnRate * c * h) * decay;
                lightAge += h;
                if (lightAge >= LightDuration) lightPosition = lightVelocity = 0;
            }
            LightEnvelope(lightAge, out float envelope, out _);
            float x = SoftLimit(lightPosition * envelope, MaxLightSwing);
            float rise = x * x / (2 * LightArcLength);
            LightOffset = new Vector2(x, SoftLimit(rise, 1.5f)) * MotionScale;
        }

        static float SoftLimit(float value, float limit) => limit * value / Mathf.Sqrt(limit * limit + value * value);

        static void LightEnvelope(float age, out float value, out float slope)
        {
            float u = Mathf.Clamp01((age - LightFadeStart) / (LightDuration - LightFadeStart));
            value = 1 - u * u * (3 - 2 * u);
            slope = -6 * u * (1 - u) / (LightDuration - LightFadeStart);
        }

        void Frame()
        {
            float aspect = cam.aspect;
            // 세로는 경기장 전체, 가로는 좌우 벽이 SideWallShown만큼 보이도록 맞춘다.
            float sizeForWidth = (ArenaHalfWidth - 1f + SideWallShown) / Mathf.Max(aspect, 0.01f);
            float size = Mathf.Max(ArenaHalfHeight, sizeForWidth);
            var pixels = ViewportPixels;
            const float border = 2f * BoundaryView.OuterDarknessPixels;
            if (outerBandStart != Vector2.zero && pixels.x > border && pixels.y > border)
            {
                // 화면의 양 끝에 바깥 어둠을 둘 수 있는 만큼만 직교 구도를 넓힌다.
                float width = outerBandStart.x / (aspect * (1f - border / pixels.x));
                float height = outerBandStart.y / (1f - border / pixels.y);
                size = Mathf.Max(size, Mathf.Max(width, height));
            }
            float full = size;
            // 근접 구도는 크기 비율(로그)로 섞어 확대 속도가 처음과 끝에서 같게 느껴진다.
            if (closeWeight > 0f) size = Mathf.Exp(Mathf.Lerp(Mathf.Log(size), Mathf.Log(closeSize), closeWeight));
            closeTravel = closeWeight <= 0f ? 0f : Mathf.Abs(closeSize - full) < 1e-4f ? closeWeight : Mathf.Clamp01((size - full) / (closeSize - full));
            FramingScale = size / Mathf.Max(.01f, full);
            cam.orthographicSize = size * (1f - Zoom);
        }
    }
}
