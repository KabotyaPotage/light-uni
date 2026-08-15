Shader "Custom/NormalBiasShader"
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
            Name "CustomShadowReceiver"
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
            TEXTURE2D_SHADOW(_CustomShadowMap);
            SAMPLER_CMP(sampler_CustomShadowMap);

            float4x4 _CustomWorldToShadow;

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

            half4 frag(Varyings IN) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;

                // Offset the receiver along its world-space surface normal.
                float3 biasedPositionWS = IN.positionWS + normalize(IN.normalWS) * _NormalBias;

                // Transform the biased receiver position into the custom shadow texture space.
                float4 shadowPosition = mul(_CustomWorldToShadow, float4(biasedPositionWS, 1.0));
                float3 shadowCoord = shadowPosition.xyz / shadowPosition.w;

                // Move the receiver depth toward the light for the active depth convention.
                #if UNITY_REVERSED_Z
                    shadowCoord.z += _DepthBias;
                #else
                    shadowCoord.z -= _DepthBias;
                #endif

                // Positions outside the shadow map are treated as fully lit.
                half shadowAttenuation = 1.0h;
                if (all(shadowCoord >= 0.0) && all(shadowCoord <= 1.0))
                {
                    shadowAttenuation = SAMPLE_TEXTURE2D_SHADOW(
                        _CustomShadowMap,
                        sampler_CustomShadowMap,
                        shadowCoord);
                }

                color.rgb *= lerp(1.0h - _ShadowStrength, 1.0h, shadowAttenuation);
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

                // The custom shadow pass supplies the light view and projection matrices.
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 ShadowFragment() : SV_Target
            {
                // Color output is disabled; only the depth value is written.
                return 0.0h;
            }
            ENDHLSL
        }
    }
}
