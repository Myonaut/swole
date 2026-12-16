#ifndef SWOLE_REGION_PATTERNS
#define SWOLE_REGION_PATTERNS

#include "ClothingDecals.hlsl"

// Region mask + pattern custom functions for Shader Graph.
// A 4-channel mask texture defines up to four regions (R, G, B, A). Each region can be recolored and given its own
// tileable pattern (albedo + normal). All sampling is gated by the _REGION_PATTERNS keyword; when the keyword is off
// every function is a passthrough, so materials that don't need regions pay nothing.
//
// Suggested graph usage:
//   SampleRegionMask -> ApplyRegionPattern (region 0) -> ApplyRegionPattern (region 1) -> ... (region 3)
// Feed the albedo/normal outputs of each node into the next one. Region index selects the mask channel.
//
// Matching material properties (set by Swole.Rendering.RegionPatternMaterials):
//   _RegionMask, _RegionColor0-3, _PatternAlbedo0-3, _PatternNormal0-3, _PatternTint0-3, _PatternST0-3, _PatternParams0-3
//   _PatternST     = (scale.x, scale.y, offset.x, offset.y)
//   _PatternParams = (rotation radians, albedo strength, normal strength, hue shift radians)
//   _RegionBlendModes = per region (x..w) pattern blend mode onto albedo: 0 = lerp, 1 = hard light

float2 RegionPatternUV(float2 uv, float4 st, float rotation)
{
    float s, c;
    sincos(rotation, s, c);
    uv = uv - 0.5;
    uv = float2(uv.x * c - uv.y * s, uv.x * s + uv.y * c) + 0.5;
    return uv * st.xy + st.zw;
}

// Hard light blend, matching Swole's Blend_HardLight subgraph. A mid gray blend color leaves the base unchanged.
float3 RegionHardLight(float3 base, float3 blend)
{
    float3 lo = 2.0 * base * blend;
    float3 hi = 1.0 - 2.0 * (1.0 - base) * (1.0 - blend);
    return lerp(lo, hi, step(0.5, blend));
}

// Hard light blends a color onto the base, using the color's alpha as the blend amount (0 = no change).
float3 RegionHardLightColor(float3 base, float4 color)
{
    return lerp(base, RegionHardLight(base, color.rgb), saturate(color.a));
}

// Rotates hue around the gray axis. shift is in radians (0 = no change).
float3 RegionHueShift(float3 color, float shift)
{
    [branch]
    if (abs(shift) < 0.0001) return color;
    const float3 k = float3(0.57735, 0.57735, 0.57735);
    float s, c;
    sincos(shift, s, c);
    return saturate(color * c + cross(k, color) * s + k * dot(k, color) * (1.0 - c));
}

// Scales saturation around luminance. saturation: 1 = no change, 0 = grayscale.
float3 RegionSaturate(float3 color, float saturation)
{
    [branch]
    if (abs(saturation - 1.0) < 0.0001) return color;
    float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
    return max(lerp(luma.xxx, color, saturation), 0.0);
}

// Decodes RegionPatternMaterials.PackHueSaturation: hue radians + 8 * saturation change percent.
void RegionUnpackHueSaturation(float packed, out float hue, out float saturation)
{
    float idx = round(packed / 8.0);
    hue = packed - idx * 8.0;
    saturation = 1.0 + idx * 0.01;
}

float3 RegionHueSaturation(float3 color, float packed)
{
    float hue, saturation;
    RegionUnpackHueSaturation(packed, hue, saturation);
    return RegionSaturate(RegionHueShift(color, hue), saturation);
}

// Decodes RegionPatternMaterials.PackMainFlagAndAdjustment: flag + 2 * (hue degrees + 360 * zigzag(saturation percent)).
void RegionUnpackMainFlag(float packed, out bool replaceTexture, out float hue, out float saturation)
{
    float p = floor(packed * 0.5 + 0.0001);
    replaceTexture = packed - p * 2.0 > 0.5;
    float z = floor(p / 360.0 + 0.0001);
    hue = (p - z * 360.0) * 0.01745329;
    float sat = fmod(z, 2.0) > 0.5 ? -(z + 1.0) * 0.5 : z * 0.5;
    saturation = 1.0 + sat * 0.01;
}

// Reoriented normal mapping blend (tangent space)
float3 RegionPatternBlendNormals(float3 baseNormal, float3 detailNormal)
{
    float3 t = baseNormal + float3(0, 0, 1);
    float3 u = detailNormal * float3(-1, -1, 1);
    return normalize(t * dot(t, u) / t.z - u);
}

void SampleRegionMask_float(UnityTexture2D regionMask, UnitySamplerState samplerState, float2 uv, out float4 mask)
{
#if defined(_REGION_PATTERNS) && !defined(SHADERGRAPH_PREVIEW)
    mask = SAMPLE_TEXTURE2D(regionMask.tex, samplerState.samplerstate, uv);
#else
    mask = float4(0, 0, 0, 0);
#endif
}

void SampleRegionMask_half(UnityTexture2D regionMask, UnitySamplerState samplerState, float2 uv, out half4 mask)
{
    float4 m;
    SampleRegionMask_float(regionMask, samplerState, uv, m);
    mask = (half4)m;
}

/// regionIndex: 0-3, selects the mask channel.
/// regionColor: hard light blended onto the albedo, a = blend amount.
/// patternTint: hard light blended onto the pattern albedo, a = blend amount.
void ApplyRegionPattern_float(
    float4 mask, float regionIndex, float2 uv,
    float3 inAlbedo, float3 inNormalTS,
    float4 regionColor,
    UnityTexture2D patternAlbedo, UnityTexture2D patternNormal, UnitySamplerState patternSampler,
    float4 patternTint, float4 patternST, float4 patternParams, float blendMode,
    out float3 outAlbedo, out float3 outNormalTS)
{
    outAlbedo = inAlbedo;
    outNormalTS = inNormalTS;

#if defined(_REGION_PATTERNS) && !defined(SHADERGRAPH_PREVIEW)
    int idx = (int)round(regionIndex);
    float weight = idx == 0 ? mask.r : (idx == 1 ? mask.g : (idx == 2 ? mask.b : mask.a));

    // Pattern UVs and their derivatives are computed outside the branches so the pattern samples can be skipped safely.
    float2 puv = RegionPatternUV(uv, patternST, patternParams.x);
    float2 puvDx = ddx(puv);
    float2 puvDy = ddy(puv);

    [branch]
    if (weight > 0.0001)
    {
        // Recolor
        float3 albedo = RegionHardLightColor(inAlbedo, regionColor);

        // Pattern albedo
        [branch]
        if (patternParams.y > 0.0001)
        {
            float4 pattern = SAMPLE_TEXTURE2D_GRAD(patternAlbedo.tex, patternSampler.samplerstate, puv, puvDx, puvDy);
            pattern.rgb = RegionHardLightColor(RegionHueSaturation(pattern.rgb, patternParams.w), patternTint);
            float coverage = saturate(pattern.a * patternParams.y);
            float3 blended = blendMode > 0.5 ? RegionHardLight(albedo, pattern.rgb) : pattern.rgb;
            albedo = lerp(albedo, blended, coverage);
        }

        outAlbedo = lerp(inAlbedo, albedo, weight);

        // Pattern normal
        [branch]
        if (patternParams.z > 0.0001)
        {
            float3 pn = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(patternNormal.tex, patternSampler.samplerstate, puv, puvDx, puvDy), patternParams.z * weight);
            outNormalTS = RegionPatternBlendNormals(normalize(inNormalTS), pn);
        }
    }
#endif
}

void ApplyRegionPattern_half(
    half4 mask, half regionIndex, float2 uv,
    half3 inAlbedo, half3 inNormalTS,
    half4 regionColor,
    UnityTexture2D patternAlbedo, UnityTexture2D patternNormal, UnitySamplerState patternSampler,
    half4 patternTint, float4 patternST, half4 patternParams, half blendMode,
    out half3 outAlbedo, out half3 outNormalTS)
{
    float3 a, n;
    ApplyRegionPattern_float(mask, regionIndex, uv, inAlbedo, inNormalTS, regionColor, patternAlbedo, patternNormal, patternSampler, patternTint, patternST, patternParams, blendMode, a, n);
    outAlbedo = (half3)a;
    outNormalTS = (half3)n;
}

// Single node entry point used by the garment graph. Reads the material properties declared on the graph's blackboard directly
// (_RegionMask, _RegionColor0-3, _PatternAlbedo0-3, _PatternNormal0-3, _PatternTint0-3, _PatternST0-3, _PatternParams0-3, _ClothingDecalMap),
// so the graph only needs UV, albedo and normal connections. Patterns share one repeat sampler and the mask and decal map share one
// clamp sampler, to stay within the per-stage sampler limit. Region sampling is gated by _REGION_PATTERNS and decal sampling by _CLOTHING_DECALS.
void ApplyClothingRegionsAndDecals_float(float2 uv, float3 inAlbedo, float3 inNormalTS, out float3 outAlbedo, out float3 outNormalTS)
{
    outAlbedo = inAlbedo;
    outNormalTS = inNormalTS;

#if !defined(SHADERGRAPH_PREVIEW)
    // Main pattern: replaces the material's main texture (still multiplied by _BaseColor) and optionally its normal.
    // _MainPatternParams = (rotation radians, packed albedo replace flag + main albedo hue/saturation, normal replace strength (0 = keep the material normal), packed pattern hue/saturation)
    bool replaceAlbedo;
    float albedoHue, albedoSaturation;
    RegionUnpackMainFlag(_MainPatternParams.y, replaceAlbedo, albedoHue, albedoSaturation);

    float2 muv = RegionPatternUV(uv, _MainPatternST, _MainPatternParams.x);
    float2 muvDx = ddx(muv);
    float2 muvDy = ddy(muv);
    [branch]
    if (replaceAlbedo || _MainPatternParams.z > 0.0001)
    {
        UnitySamplerState mainSampler = UnityBuildSamplerStateStruct(sampler_LinearRepeat);
        [branch]
        if (replaceAlbedo)
        {
            float4 pattern = SAMPLE_TEXTURE2D_GRAD(_MainPattern, mainSampler.samplerstate, muv, muvDx, muvDy);
            outAlbedo = RegionHardLightColor(RegionHueSaturation(pattern.rgb, _MainPatternParams.w), _MainPatternTint) * _BaseColor.rgb;
        }
        [branch]
        if (_MainPatternParams.z > 0.0001)
        {
            outNormalTS = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_MainPatternNormal, mainSampler.samplerstate, muv, muvDx, muvDy), _MainPatternParams.z);
        }
    }

    // Main albedo hue/saturation, applied to the base texture or the main pattern that replaced it.
    outAlbedo = RegionSaturate(RegionHueShift(outAlbedo, albedoHue), albedoSaturation);

    // Secondary main color
    outAlbedo = RegionHardLightColor(outAlbedo, _MainColorOverride);

#if defined(_REGION_PATTERNS)
    UnitySamplerState patternSampler = UnityBuildSamplerStateStruct(sampler_LinearRepeat);

    float4 mask;
    SampleRegionMask_float(UnityBuildTexture2DStructNoScale(_RegionMask), UnityBuildSamplerStateStruct(sampler_LinearClamp), uv, mask);

    float3 a;
    float3 n;
    ApplyRegionPattern_float(mask, 0, uv, outAlbedo, outNormalTS, _RegionColor0,
        UnityBuildTexture2DStructNoScale(_PatternAlbedo0), UnityBuildTexture2DStructNoScale(_PatternNormal0), patternSampler,
        _PatternTint0, _PatternST0, _PatternParams0, _RegionBlendModes.x, a, n);
    outAlbedo = a;
    outNormalTS = n;
    ApplyRegionPattern_float(mask, 1, uv, outAlbedo, outNormalTS, _RegionColor1,
        UnityBuildTexture2DStructNoScale(_PatternAlbedo1), UnityBuildTexture2DStructNoScale(_PatternNormal1), patternSampler,
        _PatternTint1, _PatternST1, _PatternParams1, _RegionBlendModes.y, a, n);
    outAlbedo = a;
    outNormalTS = n;
    ApplyRegionPattern_float(mask, 2, uv, outAlbedo, outNormalTS, _RegionColor2,
        UnityBuildTexture2DStructNoScale(_PatternAlbedo2), UnityBuildTexture2DStructNoScale(_PatternNormal2), patternSampler,
        _PatternTint2, _PatternST2, _PatternParams2, _RegionBlendModes.z, a, n);
    outAlbedo = a;
    outNormalTS = n;
    ApplyRegionPattern_float(mask, 3, uv, outAlbedo, outNormalTS, _RegionColor3,
        UnityBuildTexture2DStructNoScale(_PatternAlbedo3), UnityBuildTexture2DStructNoScale(_PatternNormal3), patternSampler,
        _PatternTint3, _PatternST3, _PatternParams3, _RegionBlendModes.w, a, n);
    outAlbedo = a;
    outNormalTS = n;
#endif
#if defined(_CLOTHING_DECALS)
    float3 decalAlbedo;
    float decalCoverage;
    ApplyClothingDecals_float(UnityBuildTexture2DStructNoScale(_ClothingDecalMap), UnityBuildSamplerStateStruct(sampler_LinearClamp), uv, outAlbedo, 1.0, decalAlbedo, decalCoverage);
    outAlbedo = decalAlbedo;
#endif
#endif
}

void ApplyClothingRegionsAndDecals_half(float2 uv, half3 inAlbedo, half3 inNormalTS, out half3 outAlbedo, out half3 outNormalTS)
{
    float3 a;
    float3 n;
    ApplyClothingRegionsAndDecals_float(uv, inAlbedo, inNormalTS, a, n);
    outAlbedo = (half3)a;
    outNormalTS = (half3)n;
}

#endif
