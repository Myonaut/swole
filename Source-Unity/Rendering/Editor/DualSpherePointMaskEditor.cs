#if UNITY_EDITOR

using UnityEditor;
using UnityEngine;

namespace Swole.Rendering
{

    [CustomEditor(typeof(DualSpherePointMask))]
    public class DualSpherePointMaskEditor : Editor
    {
        private bool editPositions = true;
        private bool editClipRadii = true;
        private bool editPullRadii = false;

        public override void OnInspectorGUI()
        {
            var comp = (DualSpherePointMask)target;

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Scene Handle Edit Modes", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            editPositions = GUILayout.Toggle(editPositions, "Positions", EditorStyles.miniButtonLeft);
            editClipRadii = GUILayout.Toggle(editClipRadii, "Clip Radii (Min/Max)", EditorStyles.miniButtonMid);
            editPullRadii = GUILayout.Toggle(editPullRadii, "Pull Radii (Min/Max)", EditorStyles.miniButtonRight);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4);

            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            bool inspectorChanged = EditorGUI.EndChangeCheck();

            if (SanitizeValues(comp) || inspectorChanged)
            {
                comp.MarkAllMasksDirty();
                comp.UpdateRendering();
                EditorUtility.SetDirty(comp);
            }
        }

        private bool SanitizeValues(DualSpherePointMask comp)
        {
            if (comp.masks == null) return false;

            bool modified = false;
            for (int i = 0; i < comp.masks.Count; i++)
            {
                var m = comp.masks[i];
                if (m == null) continue;

                if (m.clipRadiusMinA <= 0f) { m.clipRadiusMinA = 1f; modified = true; }
                if (m.clipRadiusMaxA <= 0f) { m.clipRadiusMaxA = 1f; modified = true; }
                if (m.clipExponentA <= 0f) { m.clipExponentA = 1f; modified = true; }

                if (m.pullRadiusMinA <= 0f) { m.pullRadiusMinA = 1f; modified = true; }
                if (m.pullRadiusMaxA <= 0f) { m.pullRadiusMaxA = 1f; modified = true; }
                if (m.pullExponentA <= 0f) { m.pullExponentA = 1f; modified = true; }

                if (m.clipRadiusMinB <= 0f) { m.clipRadiusMinB = 1f; modified = true; }
                if (m.clipRadiusMaxB <= 0f) { m.clipRadiusMaxB = 1f; modified = true; }
                if (m.clipExponentB <= 0f) { m.clipExponentB = 1f; modified = true; }

                if (m.pullRadiusMinB <= 0f) { m.pullRadiusMinB = 1f; modified = true; }
                if (m.pullRadiusMaxB <= 0f) { m.pullRadiusMaxB = 1f; modified = true; }
                if (m.pullExponentB <= 0f) { m.pullExponentB = 1f; modified = true; }
            }

            return modified;
        }

        private void OnSceneGUI()
        {
            var comp = (DualSpherePointMask)target;
            if (comp.masks == null) return;

            Transform t = comp.transform;

            int count = Mathf.Min(comp.masks.Count, DualSpherePointMask.MaxMasks);
            for (int i = 0; i < count; i++)
            {
                var m = comp.masks[i];
                if (m.blend <= 0.001f) continue;

                bool isExclude = m.mode == DualSpherePointMask.MaskMode.Exclude;

                Transform refT = (m.isParentRelative && t.parent != null) ? t.parent : t;
                Quaternion rot = Tools.pivotRotation == PivotRotation.Local ? refT.rotation : Quaternion.identity;

                Vector3 wA = refT.TransformPoint(m.pointA);
                Vector3 wB = refT.TransformPoint(m.pointB);
                Vector3 wPullA = refT.TransformPoint(m.pointA + m.pullOriginA);
                Vector3 wPullB = refT.TransformPoint(m.pointB + m.pullOriginB);

                EditorGUI.BeginChangeCheck();

                Vector3 newWA = wA;
                Vector3 newWB = wB;
                Vector3 newWPullA = wPullA;
                Vector3 newWPullB = wPullB;

                if (editPositions)
                {
                    newWA = Handles.PositionHandle(wA, rot);
                    newWB = Handles.PositionHandle(wB, rot);

                    if (!isExclude)
                    {
                        newWPullA = Handles.PositionHandle(wPullA, rot);
                        newWPullB = Handles.PositionHandle(wPullB, rot);
                    }
                }

                float newClipMinA = m.clipRadiusMinA;
                float newClipMaxA = m.clipRadiusMaxA;
                float newClipMinB = m.clipRadiusMinB;
                float newClipMaxB = m.clipRadiusMaxB;

                if (editClipRadii)
                {
                    Color coreCol = isExclude ? new Color(0.2f, 0.95f, 0.35f, 0.85f) : new Color(1f, 0.2f, 0.2f, 0.85f);
                    Color falloffCol = isExclude ? new Color(0.6f, 1f, 0.3f, 0.45f) : new Color(1f, 0.55f, 0.2f, 0.45f);

                    Handles.color = coreCol;
                    newClipMinA = Handles.RadiusHandle(Quaternion.identity, newWA, m.clipRadiusMinA);
                    newClipMinB = Handles.RadiusHandle(Quaternion.identity, newWB, m.clipRadiusMinB);

                    Handles.color = falloffCol;
                    newClipMaxA = Handles.RadiusHandle(Quaternion.identity, newWA, m.clipRadiusMaxA);
                    newClipMaxB = Handles.RadiusHandle(Quaternion.identity, newWB, m.clipRadiusMaxB);
                }

                float newPullMinA = m.pullRadiusMinA;
                float newPullMaxA = m.pullRadiusMaxA;
                float newPullMinB = m.pullRadiusMinB;
                float newPullMaxB = m.pullRadiusMaxB;

                if (editPullRadii)
                {
                    Color coreCol = isExclude ? new Color(0.15f, 0.85f, 0.75f, 0.85f) : new Color(0.2f, 0.55f, 1f, 0.85f);
                    Color falloffCol = isExclude ? new Color(0.45f, 0.95f, 0.9f, 0.45f) : new Color(0.35f, 0.8f, 1f, 0.45f);

                    Handles.color = coreCol;
                    newPullMinA = Handles.RadiusHandle(Quaternion.identity, newWA, m.pullRadiusMinA);
                    newPullMinB = Handles.RadiusHandle(Quaternion.identity, newWB, m.pullRadiusMinB);

                    Handles.color = falloffCol;
                    newPullMaxA = Handles.RadiusHandle(Quaternion.identity, newWA, m.pullRadiusMaxA);
                    newPullMaxB = Handles.RadiusHandle(Quaternion.identity, newWB, m.pullRadiusMaxB);
                }

                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(comp, "Edit Dual Sphere Point Mask");

                    if (editPositions)
                    {
                        m.pointA = refT.InverseTransformPoint(newWA);
                        m.pointB = refT.InverseTransformPoint(newWB);

                        if (!isExclude)
                        {
                            m.pullOriginA = refT.InverseTransformPoint(newWPullA) - m.pointA;
                            m.pullOriginB = refT.InverseTransformPoint(newWPullB) - m.pointB;
                        }
                    }

                    if (editClipRadii)
                    {
                        m.clipRadiusMinA = newClipMinA <= 0f ? 1f : newClipMinA;
                        m.clipRadiusMaxA = Mathf.Max(m.clipRadiusMinA, newClipMaxA <= 0f ? 1f : newClipMaxA);

                        m.clipRadiusMinB = newClipMinB <= 0f ? 1f : newClipMinB;
                        m.clipRadiusMaxB = Mathf.Max(m.clipRadiusMinB, newClipMaxB <= 0f ? 1f : newClipMaxB);
                    }

                    if (editPullRadii)
                    {
                        m.pullRadiusMinA = newPullMinA <= 0f ? 1f : newPullMinA;
                        m.pullRadiusMaxA = Mathf.Max(m.pullRadiusMinA, newPullMaxA <= 0f ? 1f : newPullMaxA);

                        m.pullRadiusMinB = newPullMinB <= 0f ? 1f : newPullMinB;
                        m.pullRadiusMaxB = Mathf.Max(m.pullRadiusMinB, newPullMaxB <= 0f ? 1f : newPullMaxB);
                    }

                    m.MarkDirty();
                    comp.UpdateRendering();
                    EditorUtility.SetDirty(comp);
                }
            }
        }
    }

}

#endif