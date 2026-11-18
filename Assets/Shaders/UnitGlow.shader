Shader "HordeSimulator/UnitGlow"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.8, 1.0, 1.0)
        _GlowIntensity ("Glow Intensity", Range(0.1, 5.0)) = 1.5
        _Size ("Point Size", Range(0.01, 1.0)) = 0.15
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "UnitGlow"
            Tags { "LightMode" = "UniversalForward" }

            Blend One One // Additive blending
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/UnityInstancing.hlsl"

            UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_INSTANCING_BUFFER_END(Props)

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _GlowIntensity;
                float _Size;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv - 0.5; // Center UVs for radial falloff
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                // Radial distance from center
                float dist = length(input.uv);

                // Soft circular falloff — creates glow effect
                // Clamps at 0.5 so the quad edges are invisible
                float glow = saturate(1.0 - dist * 2.0);

                // Smooth falloff for softer appearance
                glow = glow * glow;

                // Intensity cap to prevent white-out in dense areas
                // This is the "soft additive" approach
                float cappedGlow = min(glow * _GlowIntensity, 2.0);

                half4 col = half4(_Color.rgb * cappedGlow, 1.0);
                return col;
            }
            ENDHLSL
        }
    }
}
