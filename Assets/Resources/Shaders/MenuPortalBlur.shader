// Soft multi-tap Gaussian blur + seamless dual-stream crossfade shader for the
// Main Menu portal background video. Lives in Resources/Shaders so it is always
// included in builds and loaded cleanly at runtime without scene wiring.
Shader "ForgottenKing/MenuPortalBlur"
{
    Properties
    {
        [PerRendererData] _MainTex ("Video Stream A", 2D) = "black" {}
        _SecondTex ("Video Stream B", 2D) = "black" {}
        _Blend ("Crossfade A to B", Range(0, 1)) = 0
        _BlurRadius ("Blur Radius (UV)", Range(0, 0.05)) = 0.014
        _Tint ("Color Tint", Color) = (0.76, 0.76, 0.84, 1)
        _Vignette ("Vignette Strength", Range(0, 1)) = 0.45

        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float4 color       : COLOR;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_SecondTex);
            SAMPLER(sampler_SecondTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _MainTex_TexelSize;
                float4 _Tint;
                float  _Blend;
                float  _BlurRadius;
                float  _Vignette;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color = IN.color;
                return OUT;
            }

            // 25-tap dual-ring circular Gaussian blur (1 center + 8 inner + 16 outer)
            half3 BlurSampleA(float2 uv, float2 radius)
            {
                half3 acc = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb * 0.14h;

                // Inner ring (8 taps, radius 0.45)
                const float2 innerDirs[8] = {
                    float2( 1.0000,  0.0000), float2( 0.7071,  0.7071),
                    float2( 0.0000,  1.0000), float2(-0.7071,  0.7071),
                    float2(-1.0000,  0.0000), float2(-0.7071, -0.7071),
                    float2( 0.0000, -1.0000), float2( 0.7071, -0.7071)
                };
                float2 rInner = radius * 0.48;
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float2 suv = clamp(uv + innerDirs[i] * rInner, 0.002, 0.998);
                    acc += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, suv).rgb * 0.055h;
                }

                // Outer ring (16 taps, radius 1.0)
                const float2 outerDirs[16] = {
                    float2( 1.0000,  0.0000), float2( 0.9239,  0.3827),
                    float2( 0.7071,  0.7071), float2( 0.3827,  0.9239),
                    float2( 0.0000,  1.0000), float2(-0.3827,  0.9239),
                    float2(-0.7071,  0.7071), float2(-0.9239,  0.3827),
                    float2(-1.0000,  0.0000), float2(-0.9239, -0.3827),
                    float2(-0.7071, -0.7071), float2(-0.3827, -0.9239),
                    float2( 0.0000, -1.0000), float2( 0.3827, -0.9239),
                    float2( 0.7071, -0.7071), float2( 0.9239, -0.3827)
                };
                [unroll]
                for (int j = 0; j < 16; j++)
                {
                    float2 suv = clamp(uv + outerDirs[j] * radius, 0.002, 0.998);
                    acc += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, suv).rgb * 0.02625h;
                }

                return acc;
            }

            half3 BlurSampleB(float2 uv, float2 radius)
            {
                half3 acc = SAMPLE_TEXTURE2D(_SecondTex, sampler_SecondTex, uv).rgb * 0.14h;

                const float2 innerDirs[8] = {
                    float2( 1.0000,  0.0000), float2( 0.7071,  0.7071),
                    float2( 0.0000,  1.0000), float2(-0.7071,  0.7071),
                    float2(-1.0000,  0.0000), float2(-0.7071, -0.7071),
                    float2( 0.0000, -1.0000), float2( 0.7071, -0.7071)
                };
                float2 rInner = radius * 0.48;
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float2 suv = clamp(uv + innerDirs[i] * rInner, 0.002, 0.998);
                    acc += SAMPLE_TEXTURE2D(_SecondTex, sampler_SecondTex, suv).rgb * 0.055h;
                }

                const float2 outerDirs[16] = {
                    float2( 1.0000,  0.0000), float2( 0.9239,  0.3827),
                    float2( 0.7071,  0.7071), float2( 0.3827,  0.9239),
                    float2( 0.0000,  1.0000), float2(-0.3827,  0.9239),
                    float2(-0.7071,  0.7071), float2(-0.9239,  0.3827),
                    float2(-1.0000,  0.0000), float2(-0.9239, -0.3827),
                    float2(-0.7071, -0.7071), float2(-0.3827, -0.9239),
                    float2( 0.0000, -1.0000), float2( 0.3827, -0.9239),
                    float2( 0.7071, -0.7071), float2( 0.9239, -0.3827)
                };
                [unroll]
                for (int j = 0; j < 16; j++)
                {
                    float2 suv = clamp(uv + outerDirs[j] * radius, 0.002, 0.998);
                    acc += SAMPLE_TEXTURE2D(_SecondTex, sampler_SecondTex, suv).rgb * 0.02625h;
                }

                return acc;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Keep the blur kernel circular regardless of video aspect ratio (16:9 -> 0.5625x on X)
                float aspect = (_MainTex_TexelSize.z > 0.0 && _MainTex_TexelSize.w > 0.0)
                    ? (_MainTex_TexelSize.w / _MainTex_TexelSize.z)
                    : 0.5625;
                float2 radius = float2(_BlurRadius * aspect, _BlurRadius);

                half3 rgb;
                if (_Blend <= 0.001)
                {
                    rgb = BlurSampleA(IN.uv, radius);
                }
                else if (_Blend >= 0.999)
                {
                    rgb = BlurSampleB(IN.uv, radius);
                }
                else
                {
                    half3 colA = BlurSampleA(IN.uv, radius);
                    half3 colB = BlurSampleB(IN.uv, radius);
                    rgb = lerp(colA, colB, (half)_Blend);
                }

                // Soft atmospheric vignette so UI typography pops clearly
                float2 centered = (IN.uv - 0.5) * 2.0;
                float vig = saturate(1.0 - dot(centered, centered) * _Vignette * 0.45);
                rgb *= _Tint.rgb * (half)vig;

                return half4(rgb, IN.color.a * _Tint.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
