// City ground: distance-field masks (TerrainSdf) cut at 0.5 with a one-screen-pixel edge, so roads,
// water and parks stay sharp at any zoom. Buildings' shadows fall on it (it is otherwise unlit, like
// the old texture). Loaded with Resources.Load("HordeCityGround") by GroundOverlayView.
Shader "HordeSimulator/CityGround"
{
    Properties
    {
        _MaskTex ("Masks (R green, G water, B road, A bridge)", 2D) = "black" {}
        _TintTex ("Tint (R safe district, G brightness)", 2D) = "white" {}
        _GroundColor ("Ground", Color) = (0.12, 0.2, 0.29, 1)
        _GreenColor ("Green", Color) = (0.19, 0.41, 0.33, 1)
        _WaterColor ("Water", Color) = (0.08, 0.25, 0.51, 1)
        _RoadColor ("Road", Color) = (0.18, 0.29, 0.4, 1)
        _BridgeColor ("Bridge", Color) = (0.31, 0.36, 0.42, 1)
        _SafeColor ("Safe district", Color) = (0.27, 0.51, 0.73, 1)
        _SafeAmount ("Safe district tint", Range(0, 1)) = 0.35
        _ShadowStrength ("Shadow strength", Range(0, 1)) = 0.45
        _HordeTex ("Horde (R live mass, G trail)", 2D) = "black" {}
        _HordeColor ("Horde mass", Color) = (0.06, 0.22, 0.02, 1)
        _TrailColor ("Horde trail", Color) = (0.03, 0.07, 0.02, 1)
        _TrailAmount ("Trail strength", Range(0, 1)) = 0.6
        _MassAmount ("Mass strength", Range(0, 1)) = 0.85
        _CellCount ("Map size in cells", Float) = 320
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _MaskTex_ST;
            float4 _TintTex_ST;
            half4 _GroundColor;
            half4 _GreenColor;
            half4 _WaterColor;
            half4 _RoadColor;
            half4 _BridgeColor;
            half4 _SafeColor;
            half _SafeAmount;
            half _ShadowStrength;
            float4 _HordeTex_ST;
            half4 _HordeColor;
            half4 _TrailColor;
            half _TrailAmount;
            half _MassAmount;
            float _CellCount;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "CityGround"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MaskTex); SAMPLER(sampler_MaskTex);
            TEXTURE2D(_TintTex); SAMPLER(sampler_TintTex);
            TEXTURE2D(_HordeTex); SAMPLER(sampler_HordeTex);

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            // smooth value noise, two octaves: breaks the one-cell blocks of the horde texture into organic edges
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3 - 2 * f);
                float a = Hash(i), b = Hash(i + float2(1, 0)), c = Hash(i + float2(0, 1)), d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.uv = input.uv;
                return o;
            }

            // 0 outside, 1 inside, one screen pixel of anti-aliasing on the 0.5 contour
            half Edge(float v)
            {
                float w = max(fwidth(v), 1e-4);
                return saturate((v - 0.5) / w + 0.5);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float4 m = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, input.uv);
                half3 c = _GroundColor.rgb;
                c = lerp(c, _GreenColor.rgb, Edge(m.r));
                half water = Edge(m.g);
                c = lerp(c, _WaterColor.rgb, water);
                c = lerp(c, _RoadColor.rgb, Edge(m.b));
                half bridge = Edge(m.a);
                c = lerp(c, _BridgeColor.rgb, bridge);

                half4 t = SAMPLE_TEXTURE2D(_TintTex, sampler_TintTex, input.uv);
                c = lerp(c, _SafeColor.rgb, _SafeAmount * t.r * (1 - water * (1 - bridge))); // water keeps its colour
                // the horde: where it has been (trail, stays) and where it is now (a living carpet under the units)
                float2 hd = SAMPLE_TEXTURE2D(_HordeTex, sampler_HordeTex, input.uv).rg;
                float2 cell = input.uv * _CellCount;
                float n = Noise(cell * 0.9) * 0.65 + Noise(cell * 2.7) * 0.35 - 0.5;
                half land = 1 - water * (1 - bridge);
                half trail = smoothstep(0.08, 0.45, hd.y + n * 0.3) * land;
                c = lerp(c, _TrailColor.rgb, trail * _TrailAmount);
                half mass = smoothstep(0.12, 0.42, hd.x + n * 0.22);
                c = lerp(c, _HordeColor.rgb, mass * _MassAmount);
                c *= t.g;

                half shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(input.positionWS));
                c *= lerp(1 - _ShadowStrength, 1, shadow);
            #if defined(_SCREEN_SPACE_OCCLUSION)
                // soft darkening at the foot of the buildings (the renderer's SSAO)
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                c *= ao.indirectAmbientOcclusion;
            #endif
                return half4(c, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4 vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings vert(float4 positionOS : POSITION, float3 normalOS : NORMAL)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(normalOS);
                return o;
            }

            half4 frag(Varyings input) : SV_Target { return half4(normalize(input.normalWS), 0); }
            ENDHLSL
        }
    }
}
