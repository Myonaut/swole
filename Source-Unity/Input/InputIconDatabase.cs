using System;
using System.Collections.Generic;
using UnityEngine;

namespace Swole.Unity
{

    [CreateAssetMenu(fileName = "InputIconDatabase", menuName = "Swole/Input/Icon Database")]
    public class InputIconDatabase : ScriptableObject
    {
        [Serializable]
        public struct DeviceIconSet
        {
            [Tooltip("e.g., \"Keyboard\", \"Mouse\", \"XInputController\", \"DualShockGamepad\"")]
            public string deviceLayoutName;
            [Tooltip("Other device layout names that use this same icon set (e.g., \"DualSenseGamepadHID\" for a \"DualShockGamepad\" set).")]
            public List<string> variantDeviceLayoutNames;
            public List<ControlSpritePair> icons;

            public bool Matches(string deviceLayout) => Matches(deviceLayout, false, out _);

            /// <summary>
            /// Strict match: the layout contains the main name or a variant name.
            /// If <paramref name="aggressive"/> is true and there is no strict match, the layout's name is compared to the main and variant names piece by piece (camelCase words, digits, separators) and the best score is returned.
            /// </summary>
            public bool Matches(string deviceLayout, bool aggressive, out float score)
            {
                score = 0f;
                if (string.IsNullOrEmpty(deviceLayout)) return false;
                if (!string.IsNullOrEmpty(deviceLayoutName) && deviceLayout.IndexOf(deviceLayoutName, StringComparison.OrdinalIgnoreCase) >= 0) { score = 1f; return true; }
                if (variantDeviceLayoutNames != null)
                {
                    for (int i = 0; i < variantDeviceLayoutNames.Count; i++)
                    {
                        string variant = variantDeviceLayoutNames[i];
                        if (!string.IsNullOrEmpty(variant) && deviceLayout.IndexOf(variant, StringComparison.OrdinalIgnoreCase) >= 0) { score = 1f; return true; }
                    }
                }

                if (!aggressive) return false;

                var layoutTokens = Tokenize(deviceLayout);
                score = ScoreTokens(layoutTokens, deviceLayoutName);
                if (variantDeviceLayoutNames != null)
                {
                    for (int i = 0; i < variantDeviceLayoutNames.Count; i++) score = Mathf.Max(score, ScoreTokens(layoutTokens, variantDeviceLayoutNames[i]));
                }
                return score >= MinAggressiveScore;
            }

            public Sprite FindSprite(string cleanControlPath)
            {
                if (icons == null) return null;
                foreach (var pair in icons)
                {
                    if (pair.sprite != null && string.Equals(pair.controlPath, cleanControlPath, StringComparison.OrdinalIgnoreCase)) return pair.sprite;
                }
                return null;
            }
        }

        [Serializable]
        public struct ControlSpritePair
        {
            [Tooltip("e.g., \"e\", \"space\", \"buttonSouth\", \"leftTrigger\"")]
            public string controlPath;
            public Sprite sprite;
        }

        public Sprite fallbackSprite;
        public List<DeviceIconSet> deviceSets = new List<DeviceIconSet>();

        /// <summary>Minimum score (0-1) a piece by piece name comparison needs to count as a match.</summary>
        public const float MinAggressiveScore = 0.2f;

        // words that say little about which device a layout is
        private static readonly HashSet<string> genericTokens = new HashSet<string> { "gamepad", "controller", "hid", "device", "pad", "input", "joystick" };

        private static List<string> Tokenize(string name)
        {
            var tokens = new List<string>();
            if (string.IsNullOrEmpty(name)) return tokens;

            var sb = new System.Text.StringBuilder();
            void Flush()
            {
                if (sb.Length > 0) { tokens.Add(sb.ToString().ToLowerInvariant()); sb.Clear(); }
            }

            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (!char.IsLetterOrDigit(c)) { Flush(); continue; }
                if (sb.Length > 0)
                {
                    char prev = name[i - 1];
                    bool boundary = (char.IsDigit(c) != char.IsDigit(prev))
                        || (char.IsUpper(c) && char.IsLower(prev))
                        || (char.IsUpper(c) && char.IsUpper(prev) && i + 1 < name.Length && char.IsLower(name[i + 1]));
                    if (boundary) Flush();
                }
                sb.Append(c);
            }
            Flush();
            return tokens;
        }

        private static float TokenWeight(string token) => genericTokens.Contains(token) ? 0.25f : 1f;

        /// <summary>Weighted fraction (0-1) of the pieces of both names that line up. Pieces match when equal, or when one starts with the other (3+ characters).</summary>
        private static float ScoreTokens(List<string> layoutTokens, string candidateName)
        {
            if (layoutTokens.Count == 0 || string.IsNullOrEmpty(candidateName)) return 0f;
            var candidateTokens = Tokenize(candidateName);
            if (candidateTokens.Count == 0) return 0f;

            float total = 0f;
            foreach (var t in layoutTokens) total += TokenWeight(t);
            foreach (var t in candidateTokens) total += TokenWeight(t);

            var used = new bool[candidateTokens.Count];
            float matched = 0f;
            foreach (var a in layoutTokens)
            {
                int best = -1;
                float bestQuality = 0f;
                for (int j = 0; j < candidateTokens.Count; j++)
                {
                    if (used[j]) continue;
                    var b = candidateTokens[j];
                    float quality = 0f;
                    if (a == b) quality = 1f;
                    else if (a.Length >= 3 && b.Length >= 3 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal))) quality = (float)Math.Min(a.Length, b.Length) / Math.Max(a.Length, b.Length);
                    if (quality > bestQuality) { bestQuality = quality; best = j; }
                }
                if (best >= 0)
                {
                    used[best] = true;
                    matched += bestQuality * (TokenWeight(a) + TokenWeight(candidateTokens[best]));
                }
            }

            return total > 0f ? matched / total : 0f;
        }

        public Sprite GetSprite(string deviceLayout, string controlPath)
        {
            if (string.IsNullOrEmpty(deviceLayout) || string.IsNullOrEmpty(controlPath))
                return fallbackSprite;

            // Clean up the control path (e.g., remove modifiers or extra slashes if needed)
            string cleanPath = controlPath.ToLowerInvariant();

            foreach (var set in deviceSets)
            {
                if (set.Matches(deviceLayout))
                {
                    foreach (var pair in set.icons)
                    {
                        if (string.Equals(pair.controlPath, cleanPath, StringComparison.OrdinalIgnoreCase))
                        {
                            return pair.sprite;
                        }
                    }
                }
            }

            // last resort: the icon set whose name best resembles the device layout and that has an icon for the control
            Sprite bestSprite = null;
            float bestScore = 0f;
            foreach (var set in deviceSets)
            {
                if (!set.Matches(deviceLayout, true, out float score) || score <= bestScore) continue;

                var sprite = set.FindSprite(cleanPath);
                if (sprite == null) continue;

                bestScore = score;
                bestSprite = sprite;
            }
            if (bestSprite != null) return bestSprite;

            return fallbackSprite;
        }
    }

}
