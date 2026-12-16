#ifndef SWOLE_CLOTHING_DECALS
#define SWOLE_CLOTHING_DECALS

// Clothing decal custom function for Shader Graph.
// Decals are baked at runtime into a single UV-space color texture (rgb = color, a = coverage, straight alpha), the same way
// tattoos are baked for skin. There is no normal map. All sampling is gated by the _CLOTHING_DECALS keyword; when the keyword
// is off the function is a passthrough, so materials that don't use decals pay nothing.
//
// Suggested graph usage: run after the region pattern nodes so decals sit on top of region colors and patterns.
//
// Matching material property (set by SandboxOutfit):
//   _ClothingDecalMap

void ApplyClothingDecals_float(
    UnityTexture2D decalMap, UnitySamplerState samplerState, float2 uv,
    float3 inAlbedo, float strength,
    out float3 outAlbedo, out float outCoverage)
{
    outAlbedo = inAlbedo;
    outCoverage = 0;

#if defined(_CLOTHING_DECALS) && !defined(SHADERGRAPH_PREVIEW)
    float4 decal = SAMPLE_TEXTURE2D(decalMap.tex, samplerState.samplerstate, uv);
    outCoverage = saturate(decal.a * strength);
    outAlbedo = lerp(inAlbedo, decal.rgb, outCoverage);
#endif
}

void ApplyClothingDecals_half(
    UnityTexture2D decalMap, UnitySamplerState samplerState, float2 uv,
    half3 inAlbedo, half strength,
    out half3 outAlbedo, out half outCoverage)
{
    float3 a;
    float c;
    ApplyClothingDecals_float(decalMap, samplerState, uv, inAlbedo, strength, a, c);
    outAlbedo = (half3)a;
    outCoverage = (half)c;
}

#endif
