Shader "IMP/ImpostorBaker"
{
    Properties
    {
        [HideInInspector] _MainTex("Blit input", 2D) = "black" {}
        [HideInInspector] _CoverageMap("Coverage", 2D) = "black" {}
        [HideInInspector] _UnlitCoverageMap("Visible Unlit coverage", 2D) = "black" {}
        [HideInInspector] _DepthMap("Depth", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        HLSLINCLUDE
        #pragma target 4.5
        #pragma shader_feature_local_fragment _IMPOSTOR_BAKE_MIXED
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_MainTex);
        TEXTURE2D(_CoverageMap);
        TEXTURE2D(_UnlitCoverageMap);
        TEXTURE2D_FLOAT(_DepthMap);
        float4 _MainTex_TexelSize;

        struct Attributes
        {
            float4 positionOS : POSITION;
            float2 uv : TEXCOORD0;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        Varyings Vert(Attributes input)
        {
            Varyings output;
            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            output.uv = input.uv;
            return output;
        }

        float UnlitCoverage(float2 uv)
        {
            return SAMPLE_TEXTURE2D_LOD(_UnlitCoverageMap, sampler_PointClamp, uv, 0).a;
        }

        float Coverage(float2 uv)
        {
            // Both GBuffer groups write 1 to target 3 alpha after the alpha test.
            float coverage = SAMPLE_TEXTURE2D_LOD(_CoverageMap, sampler_PointClamp, uv, 0).a;
            #if defined(_IMPOSTOR_BAKE_MIXED)
                coverage = max(coverage, UnlitCoverage(uv));
            #endif
            return coverage;
        }

        float2 DilationUV(float2 uv, float coverage)
        {
            if (coverage > 0.5)
                return uv;

            // Extend RGB/depth around a silhouette, but never extend the coverage itself.
            float2 texel = abs(_MainTex_TexelSize.xy);
            [unroll] for (int radius = 1; radius <= 2; radius++)
            {
                [unroll] for (int y = -1; y <= 1; y++)
                {
                    [unroll] for (int x = -1; x <= 1; x++)
                    {
                        float2 candidate = uv + float2(x, y) * texel * radius;
                        if (Coverage(candidate) > 0.5)
                            return candidate;
                    }
                }
            }
            return uv;
        }
        ENDHLSL

        Pass
        {
            Name "PackAlbedoCoverage"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings input) : SV_Target
            {
                float alpha = Coverage(input.uv);
                float2 uv = DilationUV(input.uv, alpha);
                return float4(SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_PointClamp, uv, 0).rgb, alpha);
            }
            ENDHLSL
        }

        Pass
        {
            Name "PackNormalDepth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings input) : SV_Target
            {
                float coverage = Coverage(input.uv);
                float2 uv = DilationUV(input.uv, coverage);
                if (coverage < 0.5 && all(uv == input.uv))
                    return float4(0.5, 0.5, 0.5, 0.5);
                float3 normal = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_PointClamp, uv, 0).rgb;
                float depth = SAMPLE_TEXTURE2D_LOD(_DepthMap, sampler_PointClamp, uv, 0).r;
                #if !UNITY_REVERSED_Z
                    depth = 1.0 - depth;
                #endif
                return float4(normal * 0.5 + 0.5, depth);
            }
            ENDHLSL
        }

        Pass
        {
            Name "PackLightingMask"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float Frag(Varyings input) : SV_Target
            {
                return UnlitCoverage(DilationUV(input.uv, Coverage(input.uv)));
            }
            ENDHLSL
        }
    }
}
