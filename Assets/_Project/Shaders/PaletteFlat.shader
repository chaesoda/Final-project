// 고양이 깨우지 마 — 팔레트 틴트 + 플랫 셰이딩 셰이더 (URP 17, Forward+ 대응)
//
// 목표
//  1) 로우폴리 + 플랫 셰이딩: 화면 공간 미분(ddx/ddy)으로 삼각형마다 하나의 법선을 만든다.
//     → 메시의 법선과 상관없이 각진 면이 보인다 (AI 모델도 같은 스타일로 맞춰진다).
//  2) 팔레트 틴트: 색(색상·채도)은 항상 _BaseColor(팔레트 색)에서 가져오고,
//     텍스처는 '명암'만 _TextureInfluence 만큼 반영한다.
//     → AI가 만든 제각각의 텍스처 색이 팔레트 밖으로 나가지 않는다.
//     (팔레트 맞춤 모드) 여러 색이 섞인 AI 텍스처는 텍셀마다 가장 가까운 팔레트 색으로 끌어당긴다.
//     → 흰 상판 + 나무 다리처럼 두 가지 색인 모델도 각 부분이 팔레트 색이 된다.
//  3) 따뜻한 그림자: 그림자(간접광) 쪽 색을 검정 대신 팔레트 색(#8E6F7A)으로 물들인다.
//     빨간 경고색이나 흐림 효과는 쓰지 않는다.
//
// 패스: ForwardLit / ShadowCaster / DepthOnly / DepthNormals(SSAO용)
Shader "Cat/PaletteFlat"
{
    Properties
    {
        [MainColor] _BaseColor("팔레트 색", Color) = (0.718, 0.678, 0.627, 1)
        [MainTexture] _BaseMap("텍스처 (AI 모델용, 선택)", 2D) = "white" {}
        _TextureInfluence("텍스처 명암 반영", Range(0, 1)) = 0
        _TextureContrast("텍스처 명암 대비", Range(0.5, 3)) = 1.4

        [Header(Palette Snap)]
        [Toggle(_PALETTE_SNAP)] _UsePaletteSnap("팔레트 맞춤 (여러 색 텍스처용)", Float) = 0
        _PaletteSnap("팔레트 맞춤 세기", Range(0, 1)) = 0.85
        _SnapSoftness("팔레트 경계 부드러움", Range(0.02, 0.4)) = 0.12

        [Header(Lighting)]
        _LightWrap("빛 감싸기 (부드러운 명암)", Range(0, 1)) = 0.35
        [IntRange] _Bands("명암 단계 (0 = 부드럽게)", Range(0, 6)) = 0
        _ShadowTint("그림자 색", Color) = (0.557, 0.435, 0.478, 1)
        _ShadowTintStrength("그림자 색 세기", Range(0, 1)) = 0.45
        _RimStrength("가장자리 빛", Range(0, 1)) = 0.08

        [Header(Style)]
        [Toggle(_FLAT_SHADING)] _FlatShading("플랫 셰이딩", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl" // LinearToSRGB / SRGBToLinear

        // SRP Batcher: 모든 패스가 같은 머티리얼 상수 버퍼를 써야 한다
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _ShadowTint;
            half _TextureInfluence;
            half _TextureContrast;
            half _LightWrap;
            half _Bands;
            half _ShadowTintStrength;
            half _RimStrength;
            half _PaletteSnap;
            half _SnapSoftness;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        // 삼각형 하나의 면 법선. 보간된 정점 법선과 같은 쪽을 보도록 부호를 맞춘다
        // (플랫폼마다 ddy 방향이 달라도 안전).
        float3 FlatNormal(float3 positionWS, float3 vertexNormalWS)
        {
            float3 n = normalize(cross(ddy(positionWS), ddx(positionWS)));
            return dot(n, vertexNormalWS) < 0 ? -n : n;
        }

        // 환경용 팔레트 7색 (sRGB). 고양이 주황 #F2B26B과 강조 노랑 #F4D35E은 고양이·강조 전용이라 뺀다
        static const float3 PALETTE_SRGB[7] =
        {
            float3(0.965, 0.937, 0.894), // #F6EFE4 크림
            float3(0.890, 0.788, 0.647), // #E3C9A5 모래
            float3(0.612, 0.478, 0.357), // #9C7A5B 나무
            float3(0.663, 0.812, 0.776), // #A9CFC6 민트
            float3(0.910, 0.706, 0.722), // #E8B4B8 분홍
            float3(0.557, 0.435, 0.478), // #8E6F7A 자두
            float3(0.718, 0.678, 0.627)  // #B7ADA0 회갈
        };

        // 색 하나를 팔레트로 끌어당긴다. 가장 가까운 색 하나로 딱 자르면 나뭇결처럼 경계에 걸친 텍스처가
        // 얼룩덜룩해지므로, 거리에 따른 가중 평균(softmax)으로 부드럽게 섞는다.
        float3 SnapToPalette(float3 linearColor, float softness)
        {
            float3 c = LinearToSRGB(saturate(linearColor));
            float3 w3 = float3(0.9, 1.0, 0.8); // 사람 눈이 초록 차이에 더 민감
            float d2[7];
            float minD = 1e5;
            [unroll] for (int i = 0; i < 7; i++)
            {
                float3 d = (c - PALETTE_SRGB[i]) * w3;
                d2[i] = dot(d, d);
                minD = min(minD, d2[i]);
            }
            float3 sum = 0;
            float wsum = 0;
            float inv = 1.0 / (softness * softness);
            [unroll] for (int j = 0; j < 7; j++)
            {
                float w = exp(-(d2[j] - minD) * inv); // 가장 가까운 색의 가중치 = 1
                sum += PALETTE_SRGB[j] * w;
                wsum += w;
            }
            return SRGBToLinear(sum / wsum);
        }

        float3 SurfaceNormal(float3 positionWS, float3 vertexNormalWS)
        {
            #if defined(_FLAT_SHADING)
                return FlatNormal(positionWS, vertexNormalWS);
            #else
                return normalize(vertexNormalWS);
            #endif
        }
        ENDHLSL

        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma shader_feature_local _FLAT_SHADING
            #pragma shader_feature_local _PALETTE_SNAP

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            // 빛 하나의 확산광: 감싸기(wrap)로 명암 경계를 부드럽게, 원하면 단계(band)로 끊는다
            half3 Diffuse(Light light, float3 N)
            {
                half ndl = dot(N, light.direction);
                half wrapped = saturate((ndl + _LightWrap) / (1.0h + _LightWrap));
                if (_Bands >= 1.0h)
                    wrapped = floor(wrapped * _Bands + 0.5h) / _Bands;
                return light.color * (wrapped * light.distanceAttenuation * light.shadowAttenuation);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 N = SurfaceNormal(input.positionWS, input.normalWS);
                half3 V = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // ---- 팔레트 틴트: 색은 팔레트, 명암만 텍스처에서 ----
                half3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half lum = dot(tex, half3(0.299h, 0.587h, 0.114h));
                half detail = saturate((lum - 0.5h) * _TextureContrast + 0.5h) * 2.0h; // 0~2, 평균 1
                #if defined(_PALETTE_SNAP)
                    // 텍스처 색을 팔레트로 맞추고, 원래 밝기 차이는 _TextureInfluence 만큼 남긴다
                    float3 snapped = SnapToPalette(tex, _SnapSoftness);
                    half snapLum = max(dot(snapped, half3(0.299h, 0.587h, 0.114h)), 0.001h);
                    snapped *= lerp(1.0h, clamp(lum / snapLum, 0.6h, 1.4h), _TextureInfluence);
                    half3 albedo = lerp(tex, snapped, _PaletteSnap) * _BaseColor.rgb;
                #else
                    half3 albedo = _BaseColor.rgb * lerp(1.0h, detail, _TextureInfluence);
                #endif

                // ---- URP 조명 입력 ----
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                half4 shadowMask = inputData.shadowMask;

                // ---- 직접광 ----
                Light mainLight = GetMainLight(inputData, shadowMask, ao);
                half3 direct = Diffuse(mainLight, N);

                #if defined(_ADDITIONAL_LIGHTS)
                    uint pixelLightCount = GetAdditionalLightsCount();
                    #if USE_CLUSTER_LIGHT_LOOP
                    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                    {
                        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                        Light dirLight = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                        direct += Diffuse(dirLight, N);
                    }
                    #endif
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                        direct += Diffuse(light, N);
                    LIGHT_LOOP_END
                #endif

                // ---- 간접광(그림자 쪽): 밝기는 그대로 두고 색만 팔레트 그림자 색으로 ----
                half3 ambient = SampleSH(N) * ao.indirectAmbientOcclusion;
                half tintLum = max(dot(_ShadowTint.rgb, half3(0.299h, 0.587h, 0.114h)), 0.01h);
                half3 tintHue = _ShadowTint.rgb / tintLum;
                ambient *= lerp(half3(1, 1, 1), tintHue, _ShadowTintStrength);

                // ---- 가장자리 빛: 실루엣을 살짝 띄운다 ----
                half rim = pow(1.0h - saturate(dot(N, V)), 4.0h) * _RimStrength;

                half3 color = albedo * (direct + ambient) + rim * mainLight.color * albedo;
                color = MixFog(color, input.fogFactor);
                return half4(color, 1);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // URP가 그림자를 그릴 때 채워 주는 값 (ShadowCasterPass.hlsl과 같은 이름이어야 한다)
            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 ShadowVert(Attributes input) : SV_POSITION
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
                return ApplyShadowClamping(positionCS);
            }

            half4 ShadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 DepthVert(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return TransformObjectToHClip(input.positionOS.xyz);
            }

            half DepthFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // SSAO가 이 물체를 인식하도록 깊이 + 법선(플랫)을 쓴다
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DNVert
            #pragma fragment DNFrag
            #pragma shader_feature_local _FLAT_SHADING
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DNVert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            void DNFrag(Varyings input
                , out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 N = SurfaceNormal(input.positionWS, input.normalWS);
                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 oct = PackNormalOctQuadEncode(N);
                    outNormalWS = half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
                #else
                    outNormalWS = half4(N, 0.0);
                #endif
                #ifdef _WRITE_RENDERING_LAYERS
                    outRenderingLayers = EncodeMeshRenderingLayer();
                #endif
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
