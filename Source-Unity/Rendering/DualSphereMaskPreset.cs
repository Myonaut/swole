using System;
using System.Collections.Generic;

using UnityEngine;

namespace Swole.Rendering
{
    [CreateAssetMenu(fileName = "NewDualSphereMaskPreset", menuName = "Swole/Rendering/Dual Sphere Mask Preset")]
    public class DualSphereMaskPreset : ScriptableObject
    {

        [Tooltip("Category/ID of this masker (e.g., 'Hat', 'Helmet', 'Collar'). Checked against DualSphereMaskTarget.acceptedMaskerIds.")]
        public string maskerId = "Hat";

        [Serializable]
        public class MaskRule
        {
            [Tooltip("Label for organizing rules in the Inspector (e.g., 'Twin Buns', 'Default Fit').")]
            public string ruleName = "Rule";

            [Header("Matching Criteria")]
            [Tooltip("Exact Masking IDs that immediately trigger this rule (highest priority).")]
            public List<string> targetIds = new List<string>();

            [Tooltip("All of these tags must be present on the target for this rule to qualify.")]
            public List<string> requiredTags = new List<string>();

            [Tooltip("If any of these tags are present on the target, this rule is disqualified.")]
            public List<string> excludedTags = new List<string>();

            [Tooltip("Each matching tag adds +1 to this rule's score. Highest scoring rule wins if no ID matches.")]
            public List<string> preferredTags = new List<string>();

            [Tooltip("If true, this rule stacks ON TOP of the winning primary rule whenever its ID or tags match.")]
            public bool isAdditive = false;

            [Tooltip("Used as a fallback if no rule matched by ID or preferred tags.")]
            public bool isDefaultFallback = false;

            [Header("Masks To Apply")]
            public List<DualSpherePointMask.MaskData> masks = new List<DualSpherePointMask.MaskData>();
        }

        public List<MaskRule> rules = new List<MaskRule>();

        /// <summary>
        /// Evaluates all rules against a target and populates outMatchedRules with the winning primary rule plus any qualifying additive rules.
        /// </summary>
        public void EvaluateTarget(DualSphereMaskTarget target, List<MaskRule> outMatchedRules)
        {
            outMatchedRules.Clear();
            if (target == null || rules == null || rules.Count == 0) return;

            MaskRule bestPrimaryRule = null;
            bool matchedById = false;
            int bestTagScore = 0;
            MaskRule fallbackRule = null;

            for (int i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                if (rule == null || rule.masks == null || rule.masks.Count == 0) continue;

                if (rule.isDefaultFallback && fallbackRule == null)
                {
                    fallbackRule = rule;
                }

                // 1. Check Excluded Tags
                bool isExcluded = false;
                if (rule.excludedTags != null)
                {
                    for (int e = 0; e < rule.excludedTags.Count; e++)
                    {
                        if (target.HasTag(rule.excludedTags[e]))
                        {
                            isExcluded = true;
                            break;
                        }
                    }
                }
                if (isExcluded) continue;

                // 2. Check Required Tags
                bool missingRequired = false;
                if (rule.requiredTags != null)
                {
                    for (int r = 0; r < rule.requiredTags.Count; r++)
                    {
                        if (!target.HasTag(rule.requiredTags[r]))
                        {
                            missingRequired = true;
                            break;
                        }
                    }
                }
                if (missingRequired) continue;

                // 3. Check Exact ID Match
                bool idMatch = false;
                if (rule.targetIds != null)
                {
                    for (int idIdx = 0; idIdx < rule.targetIds.Count; idIdx++)
                    {
                        if (target.HasId(rule.targetIds[idIdx]))
                        {
                            idMatch = true;
                            break;
                        }
                    }
                }

                // 4. Score Preferred Tags
                int tagScore = 0;
                if (rule.preferredTags != null)
                {
                    for (int p = 0; p < rule.preferredTags.Count; p++)
                    {
                        if (target.HasTag(rule.preferredTags[p]))
                            tagScore++;
                    }
                }

                // Handle Additive Rules separately
                if (rule.isAdditive)
                {
                    bool hasPositiveCriteria = (rule.targetIds != null && rule.targetIds.Count > 0) ||
                                               (rule.requiredTags != null && rule.requiredTags.Count > 0) ||
                                               (rule.preferredTags != null && rule.preferredTags.Count > 0);

                    if (hasPositiveCriteria && (idMatch || tagScore > 0 || (rule.requiredTags != null && rule.requiredTags.Count > 0)))
                    {
                        outMatchedRules.Add(rule);
                    }
                    continue;
                }

                // Handle Primary (Exclusive) Rule Selection
                if (idMatch)
                {
                    if (!matchedById || tagScore > bestTagScore)
                    {
                        bestPrimaryRule = rule;
                        matchedById = true;
                        bestTagScore = tagScore;
                    }
                }
                else if (!matchedById && tagScore > bestTagScore)
                {
                    bestPrimaryRule = rule;
                    bestTagScore = tagScore;
                }
            }

            if (bestPrimaryRule != null)
            {
                outMatchedRules.Insert(0, bestPrimaryRule);
            }
            else if (fallbackRule != null)
            {
                outMatchedRules.Insert(0, fallbackRule);
            }
        }
    }

}
