using System;
using System.Collections.Generic;

using UnityEngine;

namespace Swole.Rendering
{

    /// <summary>
    /// A tileable pattern (albedo + optional normal) that can be applied to masked material regions.
    /// </summary>
    [Serializable]
    public class PatternTexture : ISelectableAsset
    {
        public string id;
        public string displayName;
        [TextArea]
        public string description;
        public Sprite icon;

        [Tooltip("Tileable pattern albedo. Alpha controls how strongly the pattern covers the region color.")]
        public Texture2D albedo;
        [Tooltip("Optional tileable tangent-space normal map.")]
        public Texture2D normal;

        [Tooltip("Default tiling used when this pattern is applied.")]
        public Vector2 defaultScale = Vector2.one;
        [Range(0f, 2f)]
        public float defaultNormalStrength = 1f;

        public List<string> tags = new List<string>();
        public string[] attributes;

        [Tooltip("If true, only listed in selection windows when running in the editor.")]
        public bool editorOnly;

        public string Name => string.IsNullOrWhiteSpace(displayName) ? id : displayName;
        public string ID => id;
        public string Description => description;
        public bool EditorOnly => editorOnly;

        public int AttributeCount => attributes == null ? 0 : attributes.Length;
        public string GetAttribute(int index) => attributes == null || index < 0 || index >= attributes.Length ? string.Empty : attributes[index];
        public bool HasAttribute(string attribute) => attributes != null && Array.IndexOf(attributes, attribute) >= 0;
        public bool HasPrefixAttribute(string attributePrefix)
        {
            if (attributes == null || attributePrefix == null) return false;
            foreach (var attr in attributes) if (attr != null && attr.StartsWith(attributePrefix)) return true;
            return false;
        }

        public int TagCount => tags == null ? 0 : tags.Count;
        public string GetTag(int index) => tags == null || index < 0 || index >= tags.Count ? string.Empty : tags[index];
        public bool HasTag(string tag) => Tags.Contains(tags, tag);
    }

    [CreateAssetMenu(fileName = "PatternLibrary", menuName = "Swole/Rendering/Pattern Library")]
    public class PatternLibrary : ScriptableObject, ISelectableAssetCollection
    {

        public List<PatternTexture> patterns = new List<PatternTexture>();

        public int Count => patterns == null ? 0 : patterns.Count;
        public PatternTexture this[int index] => GetPattern(index);
        ISelectableAsset ISelectableAssetCollection.this[int index] => GetPattern(index);

        public PatternTexture GetPattern(int index) => patterns == null || index < 0 || index >= patterns.Count ? null : patterns[index];
        public ISelectableAsset GetAsset(int index) => GetPattern(index);

        public int IndexOf(string assetId)
        {
            if (patterns == null || string.IsNullOrWhiteSpace(assetId)) return -1;
            for (int i = 0; i < patterns.Count; i++) if (patterns[i] != null && Tags.Equals(patterns[i].id, assetId)) return i;
            return -1;
        }

        public PatternTexture FindPattern(string assetId) => GetPattern(IndexOf(assetId));
        public ISelectableAsset Find(string assetId) => FindPattern(assetId);

        public bool TryGetPattern(string assetId, out PatternTexture pattern)
        {
            pattern = FindPattern(assetId);
            return pattern != null;
        }
        public bool TryGetAsset(string assetId, out ISelectableAsset asset)
        {
            asset = FindPattern(assetId);
            return asset != null;
        }

        /// <summary>
        /// Returns every pattern matching the query (passing required/excluded tags, and matching ids/preferred tags if the query has any).
        /// </summary>
        public List<PatternTexture> Query(TagQuery query, List<PatternTexture> outList = null)
        {
            if (outList == null) outList = new List<PatternTexture>();
            if (patterns == null) return outList;

            foreach (var pattern in patterns)
            {
                if (pattern == null) continue;
                if (query == null || query.IsEmpty) { outList.Add(pattern); continue; }

                var result = query.Evaluate(pattern, pattern.id);
                if (result.passed && (!result.hasPositiveCriteria || result.IsMatch)) outList.Add(pattern);
            }
            return outList;
        }

        public static PatternTexture FindInLibraries(IEnumerable<PatternLibrary> libraries, string patternId)
        {
            if (libraries == null || string.IsNullOrWhiteSpace(patternId)) return null;
            foreach (var library in libraries) if (library != null && library.TryGetPattern(patternId, out var pattern)) return pattern;
            return null;
        }

    }

    public enum PatternBlendMode
    {
        /// <summary>The pattern replaces the albedo (lerp by coverage and region mask).</summary>
        Lerp = 0,
        /// <summary>The pattern is hard light blended onto the albedo.</summary>
        HardLight = 1
    }

    /// <summary>
    /// Per-region color/pattern settings for materials that use a 4-channel region mask (one region per RGBA channel).
    /// </summary>
    [Serializable]
    public struct RegionPatternSettings
    {
        [Tooltip("Region color, hard light blended onto the base albedo. Alpha is the blend amount (0 = no change). HDR, so intensity above 1 brightens past the base.")]
        [ColorUsage(true, true)]
        public Color color;

        [Tooltip("Pattern id resolved from the pattern libraries. Leave empty for no pattern.")]
        public string patternId;
        [Tooltip("Hard light blended onto the pattern albedo. Alpha is the blend amount (0 = no change). HDR, so intensity above 1 brightens past the pattern.")]
        [ColorUsage(true, true)]
        public Color patternTint;
        public Vector2 patternScale;
        public Vector2 patternOffset;
        [Tooltip("Pattern rotation in degrees.")]
        public float patternRotation;
        [Range(0f, 1f)]
        public float patternStrength;
        [Range(0f, 2f)]
        public float patternNormalStrength;
        [Tooltip("Hue shift in degrees, applied to the pattern before its tint.")]
        [Range(-180f, 180f)]
        public float patternHueShift;
        [Tooltip("Saturation change applied to the pattern before its tint. 0 = no change, -1 = grayscale, 1 = double saturation.")]
        [Range(-1f, 1f)]
        public float patternSaturation;
        [Tooltip("Hue shift in degrees applied to the material's main albedo (main settings only).")]
        [Range(-180f, 180f)]
        public float albedoHueShift;
        [Tooltip("Saturation change applied to the material's main albedo (main settings only). 0 = no change, -1 = grayscale, 1 = double saturation.")]
        [Range(-1f, 1f)]
        public float albedoSaturation;
        [Tooltip("How the pattern is blended onto the albedo. Meant to be authored (e.g. on a clothing region's defaults), not player edited. Not used by whole-material (main) patterns.")]
        public PatternBlendMode patternBlendMode;

        /// <summary>Mid gray with zero alpha: hard light blending with it changes nothing.</summary>
        public static readonly Color NeutralColor = new Color(0.5f, 0.5f, 0.5f, 0f);

        public static RegionPatternSettings Default => new RegionPatternSettings()
        {
            color = NeutralColor,
            patternTint = NeutralColor,
            patternScale = Vector2.one,
            patternStrength = 1f,
            patternNormalStrength = 1f
        };

        public bool HasPattern => !string.IsNullOrWhiteSpace(patternId);
        public bool IsActive => color.a > 0f || HasPattern;
    }

    /// <summary>
    /// Pushes region pattern settings to materials. Matches the ApplyRegionPatterns custom function in RegionPatterns.hlsl.
    /// </summary>
    public static class RegionPatternMaterials
    {
        public const int MaxRegions = 4;

        /// <summary>Shader keyword gating all region mask/pattern sampling.</summary>
        public const string Keyword = "_REGION_PATTERNS";

        /// <summary>Region mask texture (RGBA = regions 0-3). Assigned on the material; not set at runtime.</summary>
        public static readonly int RegionMask = Shader.PropertyToID("_RegionMask");
        /// <summary>Per-region <see cref="PatternBlendMode"/> packed in x..w.</summary>
        public static readonly int RegionBlendModes = Shader.PropertyToID("_RegionBlendModes");

        public static readonly int[] RegionColor = new int[MaxRegions];
        public static readonly int[] PatternAlbedo = new int[MaxRegions];
        public static readonly int[] PatternNormal = new int[MaxRegions];
        public static readonly int[] PatternTint = new int[MaxRegions];
        public static readonly int[] PatternST = new int[MaxRegions];
        public static readonly int[] PatternParams = new int[MaxRegions];

        static RegionPatternMaterials()
        {
            for (int i = 0; i < MaxRegions; i++)
            {
                RegionColor[i] = Shader.PropertyToID($"_RegionColor{i}");
                PatternAlbedo[i] = Shader.PropertyToID($"_PatternAlbedo{i}");
                PatternNormal[i] = Shader.PropertyToID($"_PatternNormal{i}");
                PatternTint[i] = Shader.PropertyToID($"_PatternTint{i}");
                PatternST[i] = Shader.PropertyToID($"_PatternST{i}");
                PatternParams[i] = Shader.PropertyToID($"_PatternParams{i}");
            }
        }

        /// <summary>
        /// Packs a hue shift (degrees) and saturation change (-1..1) into one float: hue radians + 8 * round(saturation * 100). Zero means no change. Decoded by RegionUnpackHueSaturation.
        /// </summary>
        public static float PackHueSaturation(float hueDegrees, float saturation)
        {
            float hue = Mathf.DeltaAngle(0f, hueDegrees) * Mathf.Deg2Rad;
            return hue + 8f * Mathf.Round(Mathf.Clamp(saturation, -1f, 1f) * 100f);
        }

        /// <summary>
        /// Packs the main albedo adjustment and the main pattern flag into one float: flag (0/1) + 2 * (hue degrees 0-359 + 360 * zigzag(saturation percent)). Zero means no pattern and no change.
        /// </summary>
        public static float PackMainFlagAndAdjustment(bool replaceTexture, float hueDegrees, float saturation)
        {
            int hue = Mathf.RoundToInt(Mathf.Repeat(hueDegrees, 360f)) % 360;
            int sat = Mathf.RoundToInt(Mathf.Clamp(saturation, -1f, 1f) * 100f);
            int zigzag = sat >= 0 ? sat * 2 : -sat * 2 - 1;
            return (replaceTexture ? 1f : 0f) + 2f * (hue + 360 * zigzag);
        }

        public static void Apply(Material material, IReadOnlyList<RegionPatternSettings> regions, IEnumerable<PatternLibrary> libraries)
        {
            if (material == null) return;

            bool anyActive = false;
            Vector4 blendModes = Vector4.zero;
            for (int i = 0; i < MaxRegions; i++)
            {
                var region = regions != null && i < regions.Count ? regions[i] : RegionPatternSettings.Default;
                anyActive |= region.IsActive;

                var pattern = region.HasPattern ? PatternLibrary.FindInLibraries(libraries, region.patternId) : null;
                bool hasPattern = pattern != null && pattern.albedo != null;
                bool hasNormal = pattern != null && pattern.normal != null;

                Vector2 scale = region.patternScale;
                if (pattern != null) scale = Vector2.Scale(scale, pattern.defaultScale);

                if (material.HasProperty(RegionColor[i])) material.SetColor(RegionColor[i], region.color);
                if (material.HasProperty(PatternAlbedo[i])) material.SetTexture(PatternAlbedo[i], hasPattern ? pattern.albedo : Texture2D.whiteTexture);
                if (material.HasProperty(PatternNormal[i])) material.SetTexture(PatternNormal[i], hasNormal ? pattern.normal : Texture2D.normalTexture);
                if (material.HasProperty(PatternTint[i])) material.SetColor(PatternTint[i], region.patternTint);
                if (material.HasProperty(PatternST[i])) material.SetVector(PatternST[i], new Vector4(scale.x, scale.y, region.patternOffset.x, region.patternOffset.y));
                if (material.HasProperty(PatternParams[i]))
                {
                    material.SetVector(PatternParams[i], new Vector4(
                        region.patternRotation * Mathf.Deg2Rad,
                        hasPattern ? region.patternStrength : 0f,
                        hasNormal ? region.patternNormalStrength * (pattern != null ? pattern.defaultNormalStrength : 1f) : 0f,
                        PackHueSaturation(region.patternHueShift, region.patternSaturation)));
                }
                blendModes[i] = (float)region.patternBlendMode;
            }

            if (material.HasProperty(RegionBlendModes)) material.SetVector(RegionBlendModes, blendModes);

            if (anyActive) material.EnableKeyword(Keyword); else material.DisableKeyword(Keyword);
        }

        public static readonly int MainPattern = Shader.PropertyToID("_MainPattern");
        public static readonly int MainPatternNormal = Shader.PropertyToID("_MainPatternNormal");
        public static readonly int MainPatternTint = Shader.PropertyToID("_MainPatternTint");
        public static readonly int MainPatternST = Shader.PropertyToID("_MainPatternST");
        public static readonly int MainPatternParams = Shader.PropertyToID("_MainPatternParams");
        public static readonly int MainColorOverride = Shader.PropertyToID("_MainColorOverride");

        public static bool SupportsMainOverride(Material material) => material != null && material.HasProperty(MainPatternParams);

        /// <summary>
        /// Applies the whole-material overrides: settings.color is hard light blended over the main color (the material's main color property is not modified),
        /// a pattern replaces the main texture when replaceTexture is set, and the pattern normal replaces the material normal when replaceNormal is set and the pattern has one.
        /// </summary>
        public static void ApplyMain(Material material, RegionPatternSettings settings, IEnumerable<PatternLibrary> libraries, bool allowColor, bool replaceTexture, bool replaceNormal)
        {
            if (!SupportsMainOverride(material)) return;

            var pattern = (replaceTexture || replaceNormal) && settings.HasPattern ? PatternLibrary.FindInLibraries(libraries, settings.patternId) : null;
            bool hasAlbedo = replaceTexture && pattern != null && pattern.albedo != null;
            bool hasNormal = replaceNormal && pattern != null && pattern.normal != null;

            Vector2 scale = settings.patternScale;
            if (pattern != null) scale = Vector2.Scale(scale, pattern.defaultScale);

            material.SetColor(MainColorOverride, allowColor ? settings.color : RegionPatternSettings.NeutralColor);
            if (material.HasProperty(MainPattern)) material.SetTexture(MainPattern, hasAlbedo ? pattern.albedo : Texture2D.whiteTexture);
            if (material.HasProperty(MainPatternNormal)) material.SetTexture(MainPatternNormal, hasNormal ? pattern.normal : Texture2D.normalTexture);
            if (material.HasProperty(MainPatternTint)) material.SetColor(MainPatternTint, settings.patternTint);
            if (material.HasProperty(MainPatternST)) material.SetVector(MainPatternST, new Vector4(scale.x, scale.y, settings.patternOffset.x, settings.patternOffset.y));
            material.SetVector(MainPatternParams, new Vector4(
                settings.patternRotation * Mathf.Deg2Rad,
                PackMainFlagAndAdjustment(hasAlbedo, allowColor ? settings.albedoHueShift : 0f, allowColor ? settings.albedoSaturation : 0f),
                hasNormal ? Mathf.Max(0.0001f, settings.patternNormalStrength * pattern.defaultNormalStrength) : 0f,
                PackHueSaturation(settings.patternHueShift, settings.patternSaturation)));
        }
    }

}
