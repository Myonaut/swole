#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Swole.Rendering
{
    [CustomEditor(typeof(DualSphereMaskPreset))]
    public class DualSphereMaskPresetEditor : Editor
    {
        private DualSpherePointMask sourceSceneMask;
        private int selectedRuleIndex = 0;

        public override void OnInspectorGUI()
        {
            var preset = (DualSphereMaskPreset)target;

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Scene Authoring Bridge", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Drag a DualSpherePointMask from your scene here to copy its masks into a rule, or load a rule into the scene to tweak it with Scene View handles.",
                MessageType.None);

            sourceSceneMask = (DualSpherePointMask)EditorGUILayout.ObjectField(
                "Scene Mask Component",
                sourceSceneMask,
                typeof(DualSpherePointMask),
                allowSceneObjects: true);

            if (preset.rules != null && preset.rules.Count > 0)
            {
                string[] ruleNames = new string[preset.rules.Count];
                for (int i = 0; i < preset.rules.Count; i++)
                {
                    string label = string.IsNullOrWhiteSpace(preset.rules[i].ruleName) ? $"Rule {i}" : preset.rules[i].ruleName;
                    ruleNames[i] = $"{i}: {label} ({preset.rules[i].masks?.Count ?? 0} masks)";
                }

                selectedRuleIndex = Mathf.Clamp(selectedRuleIndex, 0, preset.rules.Count - 1);
                selectedRuleIndex = EditorGUILayout.Popup("Target Rule", selectedRuleIndex, ruleNames);

                EditorGUI.BeginDisabledGroup(sourceSceneMask == null);
                EditorGUILayout.BeginHorizontal();

                if (GUILayout.Button("Import From Scene -> Rule"))
                {
                    ImportFromScene(preset, preset.rules[selectedRuleIndex], sourceSceneMask);
                }

                if (GUILayout.Button("Load Rule -> Scene"))
                {
                    ExportToScene(preset.rules[selectedRuleIndex], sourceSceneMask);
                }

                EditorGUILayout.EndHorizontal();
                EditorGUI.EndDisabledGroup();
            }
            else
            {
                EditorGUILayout.LabelField("Add at least one Rule below to import/export masks.", EditorStyles.miniLabel);
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(6);

            DrawDefaultInspector();
        }

        private static void ImportFromScene(DualSphereMaskPreset preset, DualSphereMaskPreset.MaskRule rule, DualSpherePointMask source)
        {
            if (source == null || source.masks == null) return;

            Undo.RecordObject(preset, "Import Dual Sphere Masks Into Preset");

            rule.masks = new List<DualSpherePointMask.MaskData>(source.masks.Count);
            for (int i = 0; i < source.masks.Count; i++)
            {
                string json = JsonUtility.ToJson(source.masks[i]);
                rule.masks.Add(JsonUtility.FromJson<DualSpherePointMask.MaskData>(json));
            }

            EditorUtility.SetDirty(preset);
            AssetDatabase.SaveAssets();
        }

        private static void ExportToScene(DualSphereMaskPreset.MaskRule rule, DualSpherePointMask destination)
        {
            if (destination == null || rule.masks == null) return;

            Undo.RecordObject(destination, "Load Preset Rule Into Scene Mask");

            destination.masks = new List<DualSpherePointMask.MaskData>(rule.masks.Count);
            for (int i = 0; i < rule.masks.Count; i++)
            {
                string json = JsonUtility.ToJson(rule.masks[i]);
                destination.masks.Add(JsonUtility.FromJson<DualSpherePointMask.MaskData>(json));
            }

            destination.MarkAllMasksDirty();
            destination.UpdateRendering();
            EditorUtility.SetDirty(destination);
            Selection.activeGameObject = destination.gameObject;
        }
    }

}

#endif