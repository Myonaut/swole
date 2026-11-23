using System.Collections.Generic;
using UnityEngine;

namespace Swole.Rendering
{
    [ExecuteAlways]
    public class DualSphereMaskController : MonoBehaviour
    {

        [Tooltip("Optional override for the preset's Masker ID. Leave blank to use the preset's Masker ID.")]
        public string maskerIdOverride;

        public string EffectiveMaskerId => !string.IsNullOrWhiteSpace(maskerIdOverride)
            ? maskerIdOverride
            : (preset != null ? preset.maskerId : string.Empty);


        [Tooltip("Reusable preset defining mask shapes, target IDs, and tag rules.")]
        public DualSphereMaskPreset preset;

        [Tooltip("Root transform of the character used to discover DualSphereMaskTarget components. Defaults to transform.parent if unassigned.")]
        public Transform characterRoot;

        [Tooltip("Transform where runtime DualSpherePointMask components will be placed. Defaults to this GameObject if unassigned.")]
        public Transform maskAnchor;

        [Tooltip("Priority passed to spawned DualSpherePointMask components.")]
        public int priority = 0;

        private readonly Dictionary<DualSphereMaskPreset.MaskRule, DualSpherePointMask> activeRuleMasks =
            new Dictionary<DualSphereMaskPreset.MaskRule, DualSpherePointMask>();

        private readonly List<DualSphereMaskTarget> foundTargets = new List<DualSphereMaskTarget>();
        private readonly List<DualSphereMaskPreset.MaskRule> scratchMatchedRules = new List<DualSphereMaskPreset.MaskRule>();

        public Transform EffectiveRoot => characterRoot != null ? characterRoot : transform.parent;
        public Transform EffectiveAnchor => maskAnchor != null ? maskAnchor : transform;

        protected virtual void OnEnable()
        {
            RefreshMasks();
        }

        protected virtual void OnDisable()
        {
            CleanupSpawnedMasks();
        }

        protected virtual void OnValidate()
        {
            if (isActiveAndEnabled)
            {
                RefreshMasks();
            }
        }

        private void HandleTargetChanged(DualSphereMaskTarget target)
        {
            if (!isActiveAndEnabled || target == null) return;

            Transform root = EffectiveRoot;
            if (root != null && target.transform.IsChildOf(root))
            {
                RefreshMasks();
            }
        }

        [ContextMenu("Refresh Masks")]
        public void RefreshMasks()
        {
            CleanupSpawnedMasks();

            if (preset == null || !isActiveAndEnabled) return;

            Transform root = EffectiveRoot;
            if (root == null) return;

            root.GetComponentsInChildren(includeInactive: false, foundTargets);
            if (foundTargets.Count == 0) return;

            string activeMaskerId = EffectiveMaskerId;

            for (int t = 0; t < foundTargets.Count; t++)
            {
                var target = foundTargets[t];
                if (target == null || !target.isActiveAndEnabled) continue;
#if UNITY_EDITOR
                Debug.Log("Evaluating DualSphereMaskTarget: " + target.name + " for maskerId: " + activeMaskerId);
#endif
                if (!target.AcceptsMasker(activeMaskerId))
                {
#if UNITY_EDITOR
                    Debug.Log("Skipping target: " + target.name + " because it does not accept maskerId: " + activeMaskerId);
#endif
                    continue;
                }

                var targetRenderers = target.Renderers;
                if (targetRenderers == null || targetRenderers.Count == 0) continue;

                preset.EvaluateTarget(target, scratchMatchedRules);
                if (scratchMatchedRules.Count == 0)
                {
#if UNITY_EDITOR
                    Debug.Log("No matching rules found for target: " + target.name + " with maskerId: " + activeMaskerId);
#endif
                    continue;
                }

                for (int r = 0; r < scratchMatchedRules.Count; r++)
                {
                    var rule = scratchMatchedRules[r];
                    var maskComp = GetOrCreateMaskComponentForRule(rule);

                    for (int rendIdx = 0; rendIdx < targetRenderers.Count; rendIdx++)
                    {
                        if (targetRenderers[rendIdx] != null)
                        {
                            maskComp.AddTemporaryRenderer(targetRenderers[rendIdx], target, updateImmediately: false);
                        }
                    }
                }
            }

            DualSpherePointMask.FlushAllBatches(force: true);
        }

        private DualSpherePointMask GetOrCreateMaskComponentForRule(DualSphereMaskPreset.MaskRule rule)
        {
            if (activeRuleMasks.TryGetValue(rule, out var existing) && existing != null)
                return existing;

            Transform anchor = EffectiveAnchor;
            var maskComp = anchor.gameObject.AddComponent<DualSpherePointMask>();
            maskComp.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            maskComp.priority = priority;
            maskComp.autoUpdateRendering = true;

            // Clone MaskData entries so runtime changes never dirty the ScriptableObject asset
            maskComp.masks = new List<DualSpherePointMask.MaskData>(rule.masks.Count);
            for (int i = 0; i < rule.masks.Count; i++)
            {
                string json = JsonUtility.ToJson(rule.masks[i]);
                maskComp.masks.Add(JsonUtility.FromJson<DualSpherePointMask.MaskData>(json));
            }

            activeRuleMasks[rule] = maskComp;
            return maskComp;
        }

        private void CleanupSpawnedMasks()
        {
            foreach (var kvp in activeRuleMasks)
            {
                if (kvp.Value != null)
                {
                    if (Application.isPlaying)
                        Destroy(kvp.Value);
                    else
                        DestroyImmediate(kvp.Value);
                }
            }
            activeRuleMasks.Clear();
        }
    }

}
