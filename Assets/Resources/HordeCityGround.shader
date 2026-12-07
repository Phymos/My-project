// City ground, drawn as an old engraved map on parchment: distance-field masks (TerrainSdf) cut at 0.5 with a one-screen-pixel edge, so roads,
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
        _InkColor ("Ink", Color) = (0.24, 0.16, 0.10, 1)
        _InkAmount ("Ink strength", Range(0, 1)) = 0.85
        _WindowDim ("Darken outside the window", Range(0, 1)) = 1
        _PaperTex ("Paper grain (tiles)", 2D) = "white" {}
        _PaperScale ("Paper tiles per cell", Float) = 0.06
        _PaperAmount ("Paper grain strength", Range(0, 3)) = 1.6
        _StainTex ("Parchment stains (whole map)", 2D) = "white" {}
        _StainAmount ("Stain strength", Range(0, 1)) = 0.55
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
            half4 _InkColor;
            half _InkAmount;
            half _WindowDim;
            float4 _PaperTex_ST;
            float _PaperScale;
            half _PaperAmount;
            float4 _StainTex_ST;
            half _StainAmount;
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
            TEXTURE2D(_PaperTex); SAMPLER(sampler_PaperTex);
            TEXTURE2D(_StainTex); SAMPLER(sampler_StainTex);
            // fire trial night (FireTrial sets these globally; unset = 0 = daylight, no effect)
            float _HordeNight;
            float4 _HordeFireParams; // x = 1 / window size (cells)
            TEXTURE2D(_HordeFireTex); SAMPLER(sampler_HordeFireTex);
            half3 NightAndFire(half3 c, float3 positionWS)
            {
                if (_HordeNight <= 0) return c;
                half heat = SAMPLE_TEXTURE2D_LOD(_HordeFireTex, sampler_HordeFireTex, positionWS.xz * _HordeFireParams.x, 0).r;
                half3 night = c * lerp(half3(1, 1, 1), half3(0.2, 0.23, 0.38), _HordeNight);
                return night + c * heat * half3(1.7, 0.75, 0.28) * _HordeNight;
            }

            // the fog of war (WarTrial.Fog sets these globally; w = 0: off): the ground not seen now darker and greyer
            TEXTURE2D(_HordeFogTex); SAMPLER(sampler_HordeFogTex);
            float4 _HordeFogParams; // x = 1 / texture span (cells), yz = world to cell, w = strength
            half3 FogOfWar(half3 c, float3 positionWS)
            {
                if (_HordeFogParams.w <= 0) return c;
                float2 uv = (positionWS.xz + _HordeFogParams.yz) * _HordeFogParams.x;
                half seen = smoothstep(0.25, 0.75, SAMPLE_TEXTURE2D_LOD(_HordeFogTex, sampler_HordeFogTex, uv, 0).r); // a soft, round edge
                half grey = dot(c, half3(0.3, 0.59, 0.11));
                half3 hid = lerp(c, grey.xxx, 0.6) * 0.5;
                return lerp(c, hid, (1 - seen) * _HordeFogParams.w);
            }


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

            // an ink line of about `px` screen pixels drawn along the iso-line `iso` of a distance-field value
            half Ink(float v, float iso, float px)
            {
                float w = max(fwidth(v), 1e-4);
                return saturate(px - abs(v - iso) / w);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float4 m = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, input.uv);
                float2 cell = input.uv * _CellCount;
                // the paper: fibres, slow stains and darker, worn map edges
                // real paper (Resources/HordePaper, tiling) sampled twice at unrelated scales and angles so it
                // never visibly repeats; each divided by its own average (top mip) to keep only the variation
                float2 pa = cell * _PaperScale;
                float2 pb = float2(pa.x * 0.8 - pa.y * 0.6, pa.x * 0.6 + pa.y * 0.8) * 0.37 + 0.31;
                half3 paperAvg = SAMPLE_TEXTURE2D_LOD(_PaperTex, sampler_PaperTex, float2(0.5, 0.5), 12).rgb + 1e-3;
                half3 paperA = SAMPLE_TEXTURE2D(_PaperTex, sampler_PaperTex, pa).rgb / paperAvg;
                half3 paperB = SAMPLE_TEXTURE2D(_PaperTex, sampler_PaperTex, pb).rgb / paperAvg;
                half3 paper = 1 + ((paperA + paperB) * 0.5 - 1) * _PaperAmount;
                float grain = saturate(dot(paper, 0.333) * 2 - 1.5);
                // parchment stains (Resources/HordeParchment) stretched once over the whole map
                half3 stainAvg = SAMPLE_TEXTURE2D_LOD(_StainTex, sampler_StainTex, float2(0.5, 0.5), 12).rgb + 1e-3;
                half3 stainTex = SAMPLE_TEXTURE2D(_StainTex, sampler_StainTex, input.uv).rgb / stainAvg;
                half3 stainMul = lerp(half3(1, 1, 1), stainTex, _StainAmount);
                float stain = saturate(1.2 - dot(stainTex, 0.333));
                float2 e = min(input.uv, 1 - input.uv);
                float worn = 1 - smoothstep(0.0, 0.08, min(e.x, e.y));
                half3 c = _GroundColor.rgb;

                half green = Edge(m.r);
                // gardens and parks: a washed colour with stippled "trees"
                float dots = step(0.82, Noise(cell * 5.1));
                c = lerp(c, _GreenColor.rgb * (1 - dots * 0.18), green);
                half water = Edge(m.g);
                c = lerp(c, _WaterColor.rgb * (0.97 + grain * 0.05), water);
                // coast lines repeated into the water, the engraver's way of drawing a shore
                half coast = (Ink(m.g, 0.6, 0.9) * 0.55 + Ink(m.g, 0.72, 0.8) * 0.35 + Ink(m.g, 0.86, 0.7) * 0.2) * water;
                half road = Edge(m.b);
                c = lerp(c, _RoadColor.rgb, road);
                half bridge = Edge(m.a);
                c = lerp(c, _BridgeColor.rgb, bridge);

                half4 t = SAMPLE_TEXTURE2D(_TintTex, sampler_TintTex, input.uv);
                // the defended district: a blue wash with diagonal blue-ink hatching, the old way of marking a quarter
                half safe = t.r * (1 - water * (1 - bridge)); // water keeps its colour
                float hx = (cell.x + cell.y) * 0.7;
                float hw = max(fwidth(hx) * 2, 1e-3);
                half hatchSafe = saturate((0.18 - abs(frac(hx) - 0.5) * 2) / hw + 0.5);
                c = lerp(c, _SafeColor.rgb, _SafeAmount * safe);
                c = lerp(c, _SafeColor.rgb * 0.55, hatchSafe * safe * 0.45);

                // ink outlines: shore, road edges, bridges and parks, slightly broken like a pen line
                half pen = 0.75 + 0.25 * Noise(cell * 3.3);
                half ink = max(max(Ink(m.g, 0.5, 1.4), Ink(m.b, 0.5, 1.0) * (1 - bridge)), max(Ink(m.a, 0.5, 1.2), Ink(m.r, 0.5, 0.8) * 0.6));
                ink = max(ink * pen, coast * (1 - bridge));
                c = lerp(c, _InkColor.rgb, ink * _InkAmount);

                // the horde: a red ink spill (now) that dries into a faded wash (where it has been)
                float2 hd = SAMPLE_TEXTURE2D(_HordeTex, sampler_HordeTex, input.uv).rg;
                float n = Noise(cell * 0.9) * 0.65 + Noise(cell * 2.7) * 0.35 - 0.5;
                half land = 1 - water * (1 - bridge);
                half trail = smoothstep(0.08, 0.45, hd.y + n * 0.3) * land;
                c = lerp(c, c * _TrailColor.rgb, trail * _TrailAmount); // multiplied: the map shows through
                float massV = hd.x + n * 0.22;
                half mass = smoothstep(0.12, 0.42, massV);
                // pigment pools at the edge of a drying spill
                half rim = Ink(massV, 0.16, 1.6) * step(0.02, hd.x);
                c = lerp(c, _HordeColor.rgb * (0.9 + grain * 0.15), mass * _MassAmount);
                c = lerp(c, _HordeColor.rgb * 0.55, rim * 0.6);
                c *= lerp(1, t.g, _WindowDim); // outside the play window darker (not in the trials, which use the whole map)
                c *= paper * stainMul; // everything is printed on the same sheet, ink and horde included
                c *= 1 - worn * 0.35 * (0.6 + stain);

                half shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(input.positionWS));
                c *= lerp(half3(1, 1, 1) - _ShadowStrength * half3(0.75, 0.85, 1.0), half3(1, 1, 1), shadow); // sepia shadows
            #if defined(_SCREEN_SPACE_OCCLUSION)
                // soft darkening at the foot of the buildings (the renderer's SSAO)
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                c *= ao.indirectAmbientOcclusion;
            #endif
                c = NightAndFire(c, input.positionWS);
                c = FogOfWar(c, input.positionWS);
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
