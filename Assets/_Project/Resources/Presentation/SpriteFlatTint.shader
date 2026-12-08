// 스프라이트의 모양(알파)만 쓰고 색은 스프라이트 렌더러 색 그대로 칠한다(2026-12-09 비석 움직이는 아이콘).
// 카드 아이콘 아트는 검은 실루엣이라 기본 스프라이트 재질(텍스처 × 색)로는 밝게 칠할 수 없어서,
// 비석의 도형 아이콘과 같은 색(꺼진 회색 → 실루엣 → 등급색 위 진한 색)으로 그리려고 쓴다.
// URP 2D Sprite-Unlit-Default와 같은 구조(정점 색 × 재질 색 × 렌더러 색)이고 마지막 색만 다르다.
Shader "Knockbox/SpriteFlatTint"
{
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        [HideInInspector] _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
    }

    SubShader
    {
        Tags {"Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            #pragma vertex FlatVertex
            #pragma fragment FlatFragment

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                COMMON_2D_OUTPUTS
                half4 color : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"

            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY SKINNED_SPRITE

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END

            Varyings FlatVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);

                Varyings o = CommonUnlitVertex(input);
                o.color = input.color * _Color * unity_SpriteColor;
                return o;
            }

            half4 FlatFragment(Varyings input) : SV_Target
            {
                // 텍스처의 알파만 받는다(흰색 × 텍스처 = 텍스처). 색은 렌더러 색.
                half4 shape = CommonUnlitFragment(input, half4(1, 1, 1, input.color.a));
                return half4(input.color.rgb, shape.a);
            }
            ENDHLSL
        }
    }
}
