Shader "Custom/CascadeShadow"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        [MainTexture] _BaseMap("Base Map", 2D) = "gray" {}
        _ShadowStrength("Shadow Strength", Range(0, 1)) = 0.5
        _DepthBias("Depth Bias", Range(0, 0.01)) = 0.001
        _NormalBias("Normal Bias", Range(0, 0.1)) = 0.01
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "CascadeShadowReceiver"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM

            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D_SHADOW(_CascadeShadowMap);
            SAMPLER_CMP(sampler_CascadeShadowMap);

            float4x4 _CascadeWorldToShadow[4];
            float4 _CascadeSplitSphere0;
            float4 _CascadeSplitSphere1;
            float4 _CascadeSplitSphere2;
            float4 _CascadeSplitSphere3;
            float4 _CascadeSplitSphereRadii;
            float4 _CascadeShadowMapSize;

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BaseMap_ST;
                half _ShadowStrength;
                float _DepthBias;
                float _NormalBias;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            int SelectCascade(float3 positionWS)
            {
                // Test near-to-far spheres so overlapping regions choose higher resolution.
                float3 offset0 = positionWS - _CascadeSplitSphere0.xyz;
                if (dot(offset0, offset0) <= _CascadeSplitSphereRadii.x)
                    return 0;

                float3 offset1 = positionWS - _CascadeSplitSphere1.xyz;
                if (dot(offset1, offset1) <= _CascadeSplitSphereRadii.y)
                    return 1;

                float3 offset2 = positionWS - _CascadeSplitSphere2.xyz;
                if (dot(offset2, offset2) <= _CascadeSplitSphereRadii.z)
                    return 2;

                float3 offset3 = positionWS - _CascadeSplitSphere3.xyz;
                if (dot(offset3, offset3) <= _CascadeSplitSphereRadii.w)
                    return 3;

                return -1;
            }

            void GetAtlasBounds(int cascadeIndex, out float2 tileMinimum, out float2 tileMaximum)
            {
                float2 tileOffset;
                if (cascadeIndex == 0)
                    tileOffset = float2(0.0, 0.0);
                else if (cascadeIndex == 1)
                    tileOffset = float2(0.5, 0.0);
                else if (cascadeIndex == 2)
                    tileOffset = float2(0.0, 0.5);
                else
                    tileOffset = float2(0.5, 0.5);

                // Keep comparison samples away from adjacent atlas tiles.
                float2 halfTexel = _CascadeShadowMapSize.xy * 0.5;
                tileMinimum = tileOffset + halfTexel;
                tileMaximum = tileOffset + 0.5 - halfTexel;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;
                int cascadeIndex = SelectCascade(IN.positionWS);

                // Fragments outside the configured shadow distance remain fully lit.
                if (cascadeIndex < 0)
                    return color;

                // Select the cascade before applying bias to keep its boundary stable.
                float3 biasedPositionWS =
                    IN.positionWS + normalize(IN.normalWS) * _NormalBias;
                float4 shadowPosition = mul(
                    _CascadeWorldToShadow[cascadeIndex],
                    float4(biasedPositionWS, 1.0));
                float3 shadowCoord = shadowPosition.xyz / shadowPosition.w;

                // Apply one fixed receiver depth bias to every cascade.
                #if UNITY_REVERSED_Z
                    shadowCoord.z += _DepthBias;
                #else
                    shadowCoord.z -= _DepthBias;
                #endif

                float2 tileMinimum;
                float2 tileMaximum;
                GetAtlasBounds(cascadeIndex, tileMinimum, tileMaximum);

                bool insideTile =
                    all(shadowCoord.xy >= tileMinimum) &&
                    all(shadowCoord.xy <= tileMaximum);
                bool insideDepth = shadowCoord.z >= 0.0 && shadowCoord.z <= 1.0;

                half shadowAttenuation = 1.0h;
                if (insideTile && insideDepth)
                {
                    shadowAttenuation = SAMPLE_TEXTURE2D_SHADOW(
                        _CascadeShadowMap,
                        sampler_CascadeShadowMap,
                        shadowCoord);
                }

                color.rgb *= lerp(
                    1.0h - _ShadowStrength,
                    1.0h,
                    shadowAttenuation);
                return color;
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
            Cull Back

            HLSLPROGRAM

            #pragma target 3.5
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
            };

            struct ShadowVaryings
            {
                float4 positionHCS : SV_POSITION;
            };

            ShadowVaryings ShadowVertex(ShadowAttributes IN)
            {
                ShadowVaryings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);

                // Clamp casters to the light-space near plane for shadow pancaking.
                #if UNITY_REVERSED_Z
                    OUT.positionHCS.z = min(
                        OUT.positionHCS.z,
                        OUT.positionHCS.w * UNITY_NEAR_CLIP_VALUE);
                #else
                    OUT.positionHCS.z = max(
                        OUT.positionHCS.z,
                        OUT.positionHCS.w * UNITY_NEAR_CLIP_VALUE);
                #endif

                return OUT;
            }

            half4 ShadowFragment() : SV_Target
            {
                // The pass writes depth only; color output is disabled.
                return 0.0h;
            }
            ENDHLSL
        }
    }
}
