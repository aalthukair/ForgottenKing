// Fullscreen pass for the time warp: a ring of refraction races outward from the knight,
// draining colour behind it. Reversed on the way out.
//
// Written by hand rather than as a Fullscreen Shader Graph so it can be created and wired
// from script, and so the maths is readable.
Shader "ForgottenKing/TimeShockwave"
{
    // Declared as real material properties, not bare globals: under the SRP Batcher a
    // uniform outside UnityPerMaterial never receives Shader.SetGlobal* values, which is
    // why driving this as globals silently did nothing.
    Properties
    {
        _ShockCenter  ("Centre (UV)", Vector) = (0.5, 0.5, 0, 0)
        _ShockRadius  ("Radius", Float) = -1
        _ShockWidth   ("Ring Width", Float) = 0.16
        _ShockDistort ("Distortion", Float) = 0
        _ShockGray    ("Sweep Desaturation", Float) = 0
        _ShockHold    ("Held Desaturation", Float) = 0
        _ShockAspect  ("Aspect", Float) = 1.777
        _ShockRim     ("Rim", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        Cull Off

        Pass
        {
            Name "TimeShockwave"
            ZTest Always

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Blit.hlsl"

            // Driven per-frame by ShockwaveFX writing onto the material.
            CBUFFER_START(UnityPerMaterial)
                float4 _ShockCenter;      // screen UV the wave radiates from (xy)
                float  _ShockRadius;      // current ring radius, in UV units
                float  _ShockWidth;       // thickness of the ring
                float  _ShockDistort;     // how hard the ring bends the image
                float  _ShockGray;        // desaturation carried behind the ring
                float  _ShockHold;        // sustained desaturation while time stays slowed
                float  _ShockAspect;      // width / height, so the ring stays circular
                float  _ShockRim;         // brightness of the leading edge
            CBUFFER_END

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord;

                // Work in aspect-corrected space or the ring renders as an ellipse.
                float2 d = uv - _ShockCenter.xy;
                d.x *= _ShockAspect;
                float dist = length(d);

                // Ring falloff: 1 on the wavefront, 0 away from it.
                float ring = 1.0 - saturate(abs(dist - _ShockRadius) / max(_ShockWidth, 1e-4));
                ring = ring * ring;

                // Push pixels along the radius at the wavefront for the refraction look.
                float2 dir = dist > 1e-4 ? d / dist : float2(0.0, 0.0);
                dir.x /= max(_ShockAspect, 1e-4);
                float2 sampleUV = uv - dir * ring * _ShockDistort;

                half4 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUV);

                // Everything the wave has already passed over loses its colour.
                float swept = saturate((_ShockRadius - dist) / max(_ShockWidth, 1e-4));
                float desat = max(swept * _ShockGray, _ShockHold);

                float gray = dot(col.rgb, float3(0.299, 0.587, 0.114));
                col.rgb = lerp(col.rgb, gray.xxx, saturate(desat));

                // A cold rim on the wavefront itself.
                col.rgb += ring * _ShockRim * float3(0.45, 0.72, 1.0);

                return col;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
