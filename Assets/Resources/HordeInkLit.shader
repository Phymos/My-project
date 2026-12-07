// Engraving look for everything solid (buildings, walls, units): flat paper-coloured roofs, sunlit
// walls in the base colour, and the shaded side drawn with diagonal ink hatching that gets denser
// the darker it is (cast shadows included). Screen-space lines so they stay one pen width at any zoom.
// MaterialFactory.Lit uses it when it loads (Resources.Load("HordeInkLit")), else URP/Lit.
Shader "HordeSimulator/InkLit"
{
    Properties
    {
        _BaseColor ("Colour", Color) = (0.9, 0.8, 0.64, 1)
        _InkColor ("Ink", Color) = (0.24, 0.16, 0.10, 1)
        _HatchSpacing ("Hatch spacing (px)", Float) = 6
        _Smoothness ("Unused (URP/Lit compatibility)", Range(0, 1)) = 0.1
        _UseVertexColor ("Multiply by vertex colour", Range(0, 1)) = 0
        _EdgeAmount ("Ink outline strength", Range(0, 1)) = 0.85
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _InkColor;
            float _HatchSpacing;
            half _Smoothness;
            half _UseVertexColor;
            half _EdgeAmount;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "InkForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            // ink outline from the depth/normals prepass (the renderer's SSAO already makes both): a line where a
            // neighbour pixel is much farther away (roof edge against the street below) or faces another way
            // (where the roof meets a wall, wall meets wall). About two screen pixels wide at any zoom.
            half InkEdge(float4 positionCS, float3 n)
            {
                float2 uv = GetNormalizedScreenSpaceUV(positionCS);
                float2 texel = 1.0 / _ScreenParams.xy;
                float dC = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                half edge = 0;
                const float2 dirs[4] = { float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1) };
                [unroll] for (int i = 0; i < 4; i++)
                {
                    [unroll] for (int r = 1; r <= 2; r++)
                    {
                        float2 uv2 = uv + dirs[i] * texel * r;
                        float dN = LinearEyeDepth(SampleSceneDepth(uv2), _ZBufferParams);
                        edge = max(edge, step(dC * 0.012 + 0.12, dN - dC));
                        float3 nN = SampleSceneNormals(uv2);
                        edge = max(edge, step(dot(nN, n), 0.5) * step(abs(dN - dC), dC * 0.02 + 0.3) * step(r, 1.5));
                    }
                }
                return edge;
            }

            // the same paper as the ground (GroundOverlayView sets it globally); unset = no grain
            TEXTURE2D(_HordePaperGlobal); SAMPLER(sampler_HordePaperGlobal);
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


            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                half4 color : COLOR;
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.color = input.color;
                return o;
            }

            // anti-aliased line of `width` (0..1 of the period) in a repeating coordinate
            half Lines(float x, float width)
            {
                float d = abs(frac(x) - 0.5) * 2;           // 0 on the line centre, 1 between lines
                float w = max(fwidth(x) * 2, 1e-3);
                return saturate((width - d) / w + 0.5);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half lambert = saturate(dot(n, sun.direction));
                half shade = lambert * lerp(0.25, 1, sun.shadowAttenuation);
                half roof = smoothstep(0.6, 0.9, n.y);

                // roofs in the base colour (blocks read darker than the blank streets, like a Nolli plan);
                // walls darker, more so away from the sun
                // soldiers' meshes carry their colours (cloth, steel, wood, skin) per vertex
                half3 baseCol = _BaseColor.rgb * lerp(half3(1, 1, 1), input.color.rgb, _UseVertexColor);
                half3 c = lerp(baseCol * (0.62 + 0.25 * shade), baseCol * (0.88 + 0.12 * sun.shadowAttenuation), roof);

                // hatching: one set of diagonals in shade, a crossing set in deep shade
                float2 px = input.positionCS.xy / _HatchSpacing;
                half dark = 1 - shade;
                half h1 = Lines(px.x + px.y, 0.22) * smoothstep(0.35, 0.6, dark);
                half h2 = Lines(px.x - px.y, 0.2) * smoothstep(0.75, 0.95, dark);
                half hatch = max(h1, h2) * (roof > 0.5 ? (1 - sun.shadowAttenuation) : 1);
                c = lerp(c, _InkColor.rgb, hatch * 0.7);
                c = lerp(c, _InkColor.rgb, InkEdge(input.positionCS, n) * _EdgeAmount);

                // printed on paper: roofs take the grain in plan, walls on their own face
                float3 wp = input.positionWS * 0.06;
                float2 puv = roof > 0.5 ? wp.xz : (abs(n.x) > abs(n.z) ? wp.zy : wp.xy);
                half3 avg = SAMPLE_TEXTURE2D_LOD(_HordePaperGlobal, sampler_HordePaperGlobal, float2(0.5, 0.5), 12).rgb;
                half3 grain = SAMPLE_TEXTURE2D(_HordePaperGlobal, sampler_HordePaperGlobal, puv).rgb / (avg + 1e-3);
                c *= lerp(half3(1, 1, 1), 1 + (grain - 1) * 1.6, step(0.02, dot(avg, 0.333)));
            #if defined(_SCREEN_SPACE_OCCLUSION)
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
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 vert(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return positionCS;
            }

            half4 frag() : SV_Target { return 0; }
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
            #pragma multi_compile_instancing

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 vert(Attributes input) : SV_POSITION { UNITY_SETUP_INSTANCE_ID(input); return TransformObjectToHClip(input.positionOS.xyz); }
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
            #pragma multi_compile_instancing

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 frag(Varyings input) : SV_Target { return half4(normalize(input.normalWS), 0); }
            ENDHLSL
        }
    }
}
