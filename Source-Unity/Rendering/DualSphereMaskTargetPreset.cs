using System;
using System.Collections.Generic;
using UnityEngine;

namespace Swole.Rendering
{
    [CreateAssetMenu(fileName = "NewDualSphereMaskTargetPreset", menuName = "Swole/Rendering/Dual Sphere Mask Target Preset")]
    public class DualSphereMaskTargetPreset : ScriptableObject
    {

        [Tooltip("Optional whitelist of Masker IDs (e.g., 'Hat', 'Collar') allowed to affect this target. Leave empty to accept any masker.")]
        public List<string> acceptedMaskerIds = new List<string>();

        [Tooltip("Descriptive tags used for fallback scoring when no explicit Masking ID matches (e.g., 'Long', 'SideVolume', 'Bangs').")]
        public List<string> tags = new List<string>();

        public bool AcceptsMasker(string maskerId)
        {
            if (acceptedMaskerIds == null || acceptedMaskerIds.Count == 0)
                return true;

            if (string.IsNullOrWhiteSpace(maskerId))
                return false;

            string trimmed = maskerId.Trim();
            for (int i = 0; i < acceptedMaskerIds.Count; i++)
            {
                if (string.Equals(acceptedMaskerIds[i]?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool HasTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag) || tags == null) return false;
            string trimmed = tag.Trim();
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i]?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

    }
}
