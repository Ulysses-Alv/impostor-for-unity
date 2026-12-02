#ifndef IMPOSTOR_ALGO_INCLUDED
#define IMPOSTOR_ALGO_INCLUDED

#include "ImpostorMath.hlsl"
#include "ImpostorStructs.hlsl"

float4 ProjectIntoFrame(float2 tile, ImpostorConfig cfg, float3 planePosition, float3 ray, float parallax)
{
    float3 direction = GridToVector(tile * (2.0 / (cfg.frames - 1.0)) - 1.0);
    float3 right, up;
    FrameBasis(direction, right, up);

    float invDiameter = 0.5 / cfg.size;
    float2 uv = float2(dot(planePosition, right), dot(planePosition, up)) * invDiameter + 0.5;
#if defined(_IMPOSTOR_NO_PARALLAX)
    return float4(uv, 0.0, 0.0);
#else
    float2 correction = float2(dot(ray, right), dot(ray, up)) * (parallax / max(dot(ray, direction), 0.35));
    // Start at the candidate frame plane; its depth is relative to the same bake center.
    uv -= dot(planePosition, direction) * invDiameter * correction;
    return float4(uv, correction);
#endif
}

void ImpostorVertex(inout ImpostorData imp, ImpostorConfig cfg, inout float3 positionOS,
    out float3 normalOS, out float4 tangentOS, out float4 viewPosVS)
{
    bool ortho = abs(UNITY_MATRIX_P[3][3]) > 0.5;
    float3 worldCamera = _WorldSpaceCameraPos;
    float3 orthoDirection = UNITY_MATRIX_I_V._m02_m12_m22;
    #if defined(UNITY_PASS_SHADOWCASTER)
        #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
            worldCamera = _LightPosition;
        #else
            orthoDirection = _LightDirection;
            ortho = true;
        #endif
    #endif

    float3 centerToCamera = TransformWorldToObject(worldCamera) - cfg.offset;
    float3 direction = ortho
        ? normalize(TransformWorldToObjectDir(orthoDirection, false))
        : normalize(centerToCamera + float3(0, 0, 1e-8));

    float3 right, up;
    FrameBasis(direction, right, up);
    float2 vertexInPlane = (imp.uv * 2.0 - 1.0) * cfg.size;
    float3 planePosition = right * vertexInPlane.x + up * vertexInPlane.y;
    positionOS = planePosition + cfg.offset;
    normalOS = direction;
    tangentOS = float4(right, 1);
    float3 positionWS = TransformObjectToWorld(positionOS);
    viewPosVS = float4(TransformWorldToView(positionWS), length(TransformObjectToWorldDir(direction, false)));

    imp.grid = saturate((VectorToGrid(direction) + 1.0) * 0.5) * (cfg.frames - 1.0);
    float2 tile0, tile1, tile2;
    float3 weights;
    FrameTriangle(imp.grid, cfg.frames, tile0, tile1, tile2, weights);

#if defined(_IMPOSTOR_NO_PARALLAX)
    float3 ray = 0;
    float parallax = 0;
#else
    float3 ray = ortho ? direction : normalize(centerToCamera - planePosition + direction * 1e-8);
    float distanceFade = ortho ? 1.0 : saturate(length(centerToCamera) / cfg.size - 1.0);
    float parallax = -cfg.parallax * 0.5 * distanceFade;
#endif
    imp.frame0 = ProjectIntoFrame(tile0, cfg, planePosition, ray, parallax);
    imp.frame1 = ProjectIntoFrame(tile1, cfg, planePosition, ray, parallax);
    imp.frame2 = ProjectIntoFrame(tile2, cfg, planePosition, ray, parallax);
}

float2 AtlasUV(float2 cell, float2 cellUV, ImpostorConfig cfg)
{
    float2 tileSize = floor(cfg.albedoTexelSize.zw / cfg.frames);
    // No mips: clamping to texel centers prevents bilinear reads across the tile boundary.
    float2 texel = cell * tileSize + clamp(cellUV * tileSize, 0.5, tileSize - 0.5);
    return texel * cfg.albedoTexelSize.xy;
}

void ImpostorSampler(inout ImpostorOutput o, ImpostorData imp, ImpostorConfig cfg,
    TEXTURE2D_PARAM(albedoTex, albedoSampler), TEXTURE2D_PARAM(normalTex, normalSampler),
    out float4 positionCS, out float3 positionWS, float4 viewPosVS)
{
    float2 tile0, tile1, tile2;
    float3 weights;
    FrameTriangle(imp.grid, cfg.frames, tile0, tile1, tile2, weights);
#if defined(_IMPOSTOR_NO_PARALLAX)
    float2 uv0 = AtlasUV(tile0, imp.frame0.xy, cfg);
    float2 uv1 = AtlasUV(tile1, imp.frame1.xy, cfg);
    float2 uv2 = AtlasUV(tile2, imp.frame2.xy, cfg);
#else
    float d0 = SAMPLE_TEXTURE2D_LOD(normalTex, normalSampler, AtlasUV(tile0, imp.frame0.xy, cfg), 0.0).a;
    float d1 = SAMPLE_TEXTURE2D_LOD(normalTex, normalSampler, AtlasUV(tile1, imp.frame1.xy, cfg), 0.0).a;
    float d2 = SAMPLE_TEXTURE2D_LOD(normalTex, normalSampler, AtlasUV(tile2, imp.frame2.xy, cfg), 0.0).a;

    float2 uv0 = AtlasUV(tile0, imp.frame0.xy + (d0 - 0.5) * imp.frame0.zw, cfg);
    float2 uv1 = AtlasUV(tile1, imp.frame1.xy + (d1 - 0.5) * imp.frame1.zw, cfg);
    float2 uv2 = AtlasUV(tile2, imp.frame2.xy + (d2 - 0.5) * imp.frame2.zw, cfg);
#endif
    float4 c0 = SAMPLE_TEXTURE2D_LOD(albedoTex, albedoSampler, uv0, 0.0);
    float4 c1 = SAMPLE_TEXTURE2D_LOD(albedoTex, albedoSampler, uv1, 0.0);
    float4 c2 = SAMPLE_TEXTURE2D_LOD(albedoTex, albedoSampler, uv2, 0.0);

    float3 visibleWeights = weights * float3(c0.a, c1.a, c2.a);
    // Forward coverage is independent of the lighting mask.
    #if !defined(UNITY_PASS_SHADOWCASTER)
        o.Alpha = dot(visibleWeights, float3(1, 1, 1));
        clip(o.Alpha - cfg.alphaClip);
    #endif
    #if defined(_IMPOSTOR_MIXED_LIGHTING) && (defined(IMPOSTOR_FORWARD_COLOR) || defined(UNITY_PASS_SHADOWCASTER))
        float3 unlitMask = float3(
            SAMPLE_TEXTURE2D_LOD(_ImpostorLightingMask, sampler_ImpostorLightingMask, uv0, 0.0).r,
            SAMPLE_TEXTURE2D_LOD(_ImpostorLightingMask, sampler_ImpostorLightingMask, uv1, 0.0).r,
            SAMPLE_TEXTURE2D_LOD(_ImpostorLightingMask, sampler_ImpostorLightingMask, uv2, 0.0).r
        );
    #endif

    #if defined(UNITY_PASS_SHADOWCASTER)
        #if defined(_IMPOSTOR_UNLIT)
            clip(-1.0);
        #elif defined(_IMPOSTOR_MIXED_LIGHTING)
            // Exclude Unlit before choosing the coverage and the shadow depth.
            visibleWeights *= 1.0 - unlitMask;
            clip(dot(visibleWeights, float3(1, 1, 1)) - 0.00001);
        #endif
    #endif

    #if defined(UNITY_PASS_SHADOWCASTER)
        o.Alpha = dot(visibleWeights, float3(1, 1, 1));
        clip(o.Alpha - cfg.alphaClip);
    #endif
    visibleWeights /= max(0.00001, o.Alpha);

    float4 n0 = SAMPLE_TEXTURE2D_LOD(normalTex, normalSampler, uv0, 0.0);
    float4 n1 = SAMPLE_TEXTURE2D_LOD(normalTex, normalSampler, uv1, 0.0);
    float4 n2 = SAMPLE_TEXTURE2D_LOD(normalTex, normalSampler, uv2, 0.0);
    float4 n = n0 * visibleWeights.x + n1 * visibleWeights.y + n2 * visibleWeights.z;
    o.Albedo = c0.rgb * visibleWeights.x + c1.rgb * visibleWeights.y + c2.rgb * visibleWeights.z;
    o.Normal = n.rgb;
    o.WorldNormal = TransformObjectToWorldNormal(SafeNormalize(n.rgb * 2.0 - 1.0));
    #if defined(_IMPOSTOR_MIXED_LIGHTING) && defined(IMPOSTOR_FORWARD_COLOR)
        // Reproject both classes at the same UVs, but never relight Unlit color.
        float3 unlitWeights = visibleWeights * unlitMask;
        float3 litWeights = visibleWeights * (1.0 - unlitMask);
        float unlitFraction = dot(unlitWeights, float3(1, 1, 1));
        float litFraction = dot(litWeights, float3(1, 1, 1));
        o.UnlitFraction = saturate(unlitFraction);
        unlitWeights /= max(0.00001, unlitFraction);
        o.UnlitAlbedo = c0.rgb * unlitWeights.x + c1.rgb * unlitWeights.y + c2.rgb * unlitWeights.z;
        if (litFraction > 0.00001)
        {
            litWeights /= litFraction;
            o.Albedo = c0.rgb * litWeights.x + c1.rgb * litWeights.y + c2.rgb * litWeights.z;
            float3 litNormal = n0.rgb * litWeights.x + n1.rgb * litWeights.y + n2.rgb * litWeights.z;
            o.WorldNormal = TransformObjectToWorldNormal(SafeNormalize(litNormal * 2.0 - 1.0));
        }
    #endif
    o.Smoothness = cfg.smoothness;
    o.Metallic = cfg.metallic;
    o.Occlusion = 1;
    o.Emission = 0;

    float depth = (n.a - 0.5) * cfg.depthSize;
    #if defined(UNITY_PASS_SHADOWCASTER)
        depth = depth * cfg.shadowView - cfg.shadowBias * cfg.size;
    #else
        depth += cfg.forwardBias * cfg.size;
    #endif

    // Move along the viewing ray to keep the reconstructed point on the same screen pixel.
    float3 viewRay = abs(UNITY_MATRIX_P[3][3]) > 0.5 ? float3(0, 0, 1) : -SafeNormalize(viewPosVS.xyz);
    positionWS = mul(UNITY_MATRIX_I_V, float4(viewPosVS.xyz + viewRay * depth * viewPosVS.w, 1)).xyz;
    #if defined(UNITY_PASS_SHADOWCASTER)
        #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
            float3 lightDirection = normalize(_LightPosition - positionWS);
        #else
            float3 lightDirection = _LightDirection;
        #endif
        positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, o.WorldNormal, lightDirection)));
    #else
        positionCS = TransformWorldToHClip(positionWS);
    #endif
    positionCS.xyz /= positionCS.w;
    #if !UNITY_REVERSED_Z
        positionCS.z = (positionCS.z - UNITY_NEAR_CLIP_VALUE) / (1.0 - UNITY_NEAR_CLIP_VALUE);
    #endif
}

#endif
