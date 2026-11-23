#if UNITY_EDITOR

using UnityEditor;
using UnityEngine;

using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace Swole.Modding
{

    public class MeshBinderWindow : EditorWindow
    {
        private Mesh sourceMesh;
        private Mesh targetMesh;

        private float normalPenalty;

        private float boneWeightMix;
        private SkinnedMeshRenderer sourceBoneReference;
        private SkinnedMeshRenderer targetBoneReference;

        private Vector3 sourceToTargetRot; 
        private bool useCustomSkinning;

        private Mesh tuckReferenceBodyMesh;
        private Vector3 tuckReferenceBodyRotation;
        private Swole.API.Unity.BodyMoldBindings proxyBindings;

        private MeshBindingData editingAsset;

        [MenuItem("Swole/Mesh Binding Baker")]
        public static void ShowWindow()
        {
            GetWindow<MeshBinderWindow>("Mesh Baker");
        }

        [MenuItem("Swole/Open All Bound Mesh Assets")]
        public static void OpenAllBoundMeshAssets()
        {
            var guids = AssetDatabase.FindAssets($"t:{typeof(MeshBindingData).Name}");

            foreach (string guid in guids)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                MeshBindingData asset = AssetDatabase.LoadAssetAtPath<MeshBindingData>(assetPath);

                if (asset != null)
                {
                    MeshBinderWindow window = ScriptableObject.CreateInstance<MeshBinderWindow>();

                    window.titleContent = new GUIContent(asset.name);
                    window.Show();
                    window.LoadFromAsset(asset); 
                }
            }
        }

        [MenuItem("CONTEXT/MeshBindingData/Edit Binding Data")]
        public static void EditBindingData(MenuCommand command)
        {
            var data = command.context as MeshBindingData;
            if (data == null) return;

            var window = GetWindow<MeshBinderWindow>("Mesh Baker");
            window.LoadFromAsset(data, true);
        }

        [MenuItem("CONTEXT/MeshBindingData/Regenerate Binding Data From Saved Settings")]
        public static void RegenerateBindingData(MenuCommand command)
        {
            var data = command.context as MeshBindingData;
            if (data == null) return;

            var window = GetWindow<MeshBinderWindow>("Mesh Baker");
            window.LoadFromAsset(data, true);
            if (window.sourceMesh == null || window.targetMesh == null)
            {
                EditorUtility.DisplayDialog("Cannot Regenerate", "Saved source/target meshes are missing. Assign them in the window and bake.", "OK");
                return;
            }
            var settings = data.GetGenerationSettings();
            if (settings != null && settings.boneWeightMix > 0f && ((settings.sourceBoneReference != null && window.sourceBoneReference == null) || (settings.targetBoneReference != null && window.targetBoneReference == null)))
            {
                EditorUtility.DisplayDialog("Cannot Regenerate", "Could not find the original bone reference renderers (original scene missing or objects renamed). The window has been filled in; assign them manually and bake.", "OK");
                return;
            }
            window.BakeData();
        }

        private void LoadFromAsset(MeshBindingData asset, bool openScene = false)
        {
            if (asset == null) return;

            editingAsset = asset;
            var settings = asset.GetGenerationSettings();
            if (settings == null) return;

            sourceMesh = asset.OriginalMesh;
            targetMesh = settings.targetMesh;
            normalPenalty = settings.normalPenalty;
            boneWeightMix = settings.boneWeightMix;
            sourceBoneReference = settings.sourceBoneReference != null ? (openScene ? settings.sourceBoneReference.ResolveOpeningScene() : settings.sourceBoneReference.Resolve()) : null;
            targetBoneReference = settings.targetBoneReference != null ? (openScene ? settings.targetBoneReference.ResolveOpeningScene() : settings.targetBoneReference.Resolve()) : null;
            sourceToTargetRot = asset.eulerOffset;
            useCustomSkinning = asset.useCustomSkinning;
            tuckReferenceBodyMesh = settings.tuckReferenceBodyMesh;
            tuckReferenceBodyRotation = settings.tuckReferenceBodyRotation;
            proxyBindings = settings.proxyBindings;
        }

        private void OnGUI()
        {
            GUILayout.Label("Mesh Binding Baker", EditorStyles.boldLabel);
            EditorGUILayout.Space();

            EditorGUI.BeginChangeCheck();
            var newEditingAsset = (MeshBindingData)EditorGUILayout.ObjectField("Load Existing Asset", editingAsset, typeof(MeshBindingData), false);
            if (EditorGUI.EndChangeCheck() && newEditingAsset != editingAsset)
            {
                if (newEditingAsset != null) LoadFromAsset(newEditingAsset); else editingAsset = null;
            }

            EditorGUILayout.Space();

            sourceMesh = (Mesh)EditorGUILayout.ObjectField("Source Mesh", sourceMesh, typeof(Mesh), true);
            targetMesh = (Mesh)EditorGUILayout.ObjectField("Bind Target Mesh", targetMesh, typeof(Mesh), true); 

            normalPenalty = EditorGUILayout.FloatField("Normal Penalty", normalPenalty);

            boneWeightMix = EditorGUILayout.Slider(new GUIContent("Bone Weight Mix", "0 = bind purely by proximity (and normals). Higher values prefer target faces whose bone weights resemble the source vertex's bone weights. Both meshes need bone weights."), boneWeightMix, 0f, 1f);
            if (boneWeightMix > 0f)
            {
                EditorGUI.indentLevel++;
                sourceBoneReference = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(new GUIContent("Source Bone Reference", "Optional renderer using the source mesh's bone order. When both references are set, bones are matched by name; otherwise by bone index."), sourceBoneReference, typeof(SkinnedMeshRenderer), true);
                targetBoneReference = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(new GUIContent("Target Bone Reference", "Optional renderer using the bind target mesh's bone order. When both references are set, bones are matched by name; otherwise by bone index."), targetBoneReference, typeof(SkinnedMeshRenderer), true);
                EditorGUI.indentLevel--;
            }

            sourceToTargetRot = EditorGUILayout.Vector3Field("Source to Target Rotation", sourceToTargetRot);

            useCustomSkinning = EditorGUILayout.Toggle("Use Custom Skinning", useCustomSkinning);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Tucking", EditorStyles.boldLabel);
            tuckReferenceBodyMesh = (Mesh)EditorGUILayout.ObjectField(new GUIContent("Tuck Reference Body Mesh", "Optional body mesh used to bake tuck directions. Use the rotation below to align it with the bind target's space. Takes priority over Proxy Bindings."), tuckReferenceBodyMesh, typeof(Mesh), false);
            if (tuckReferenceBodyMesh != null) tuckReferenceBodyRotation = EditorGUILayout.Vector3Field(new GUIContent("Tuck Reference Body Rotation", "Euler rotation applied to the reference body mesh so it aligns with the rotated source mesh space."), tuckReferenceBodyRotation);
            proxyBindings = (Swole.API.Unity.BodyMoldBindings)EditorGUILayout.ObjectField(new GUIContent("Proxy Body Mold Bindings", "Optional: the bind target's body mold bindings. Its baked tuck directions are interpolated onto this mesh if no reference body mesh is set."), proxyBindings, typeof(Swole.API.Unity.BodyMoldBindings), false);

            EditorGUILayout.Space();

            if (GUILayout.Button("Bake Binding Data"))
            {
                if (sourceMesh == null || targetMesh == null)
                {
                    EditorUtility.DisplayDialog("Error", "Please assign both source and target meshes.", "OK");
                    return;
                }

                BakeData();
            }
        }

        private void BakeTuckData(MeshBindingData asset)
        {
            var rot = Quaternion.Euler(sourceToTargetRot);
            var verts = sourceMesh.vertices;
            for (int i = 0; i < verts.Length; i++) verts[i] = rot * verts[i];

            TuckUtils.CalculateBounds(verts, out asset.minVertexPosition, out asset.maxVertexPosition);

            asset.tuckDirections = null;
            if (tuckReferenceBodyMesh != null)
            {
                var bodyRot = Quaternion.Euler(tuckReferenceBodyRotation);
                var bodyVerts = tuckReferenceBodyMesh.vertices;
                for (int i = 0; i < bodyVerts.Length; i++) bodyVerts[i] = bodyRot * bodyVerts[i];
                asset.tuckDirections = TuckUtils.ComputeTuckDirections(verts, bodyVerts, tuckReferenceBodyMesh.triangles);
            }
            else if (proxyBindings != null && proxyBindings.HasTuckDirections && asset.bindings != null)
            {
                var proxyDirs = proxyBindings.tuckDirections;
                var dirs = new Vector3[asset.bindings.Length];
                for (int i = 0; i < dirs.Length; i++)
                {
                    var b = asset.bindings[i];
                    Vector3 d = Vector3.zero;
                    int ix = (int)b.vertexIndices.x, iy = (int)b.vertexIndices.y, iz = (int)b.vertexIndices.z;
                    if (ix >= 0 && ix < proxyDirs.Length) d += proxyDirs[ix] * b.weights.x;
                    if (iy >= 0 && iy < proxyDirs.Length) d += proxyDirs[iy] * b.weights.y;
                    if (iz >= 0 && iz < proxyDirs.Length) d += proxyDirs[iz] * b.weights.z;
                    dirs[i] = d.normalized;
                }
                asset.tuckDirections = dirs;
            }
        }

        private void BakeData()
        {
            EditorUtility.DisplayProgressBar("Baking Mesh Binding Data", "Running parallel proximity job...", 0.5f);

            var asset = MeshDataTools.GenerateBindingDataAsset(sourceMesh, targetMesh, normalPenalty, sourceToTargetRot, boneWeightMix, sourceBoneReference != null ? sourceBoneReference.bones : null, targetBoneReference != null ? targetBoneReference.bones : null);
            asset.useCustomSkinning = useCustomSkinning;
            asset.SetGenerationSettings(new MeshBindingData.GenerationSettings
            {
                targetMesh = targetMesh,
                normalPenalty = normalPenalty,
                boneWeightMix = boneWeightMix,
                sourceBoneReference = sourceBoneReference != null ? Swole.API.Unity.BodyMoldBindings.SceneRendererRef.Create(sourceBoneReference) : null,
                targetBoneReference = targetBoneReference != null ? Swole.API.Unity.BodyMoldBindings.SceneRendererRef.Create(targetBoneReference) : null,
                tuckReferenceBodyMesh = tuckReferenceBodyMesh,
                tuckReferenceBodyRotation = tuckReferenceBodyRotation,
                proxyBindings = proxyBindings
            });
            BakeTuckData(asset);

            EditorUtility.ClearProgressBar();

            string defaultSaveDir = null;
            if (sourceMesh != null)
            {
                string meshPath = AssetDatabase.GetAssetPath(sourceMesh);
                if (!string.IsNullOrEmpty(meshPath))
                {
                    defaultSaveDir = System.IO.Path.GetDirectoryName(meshPath);
                }
            }

            // Save the Asset file
            string path;
            if (editingAsset != null)
            {
                path = AssetDatabase.GetAssetPath(editingAsset);
            }
            else
            {
                path = EditorUtility.SaveFilePanelInProject("Save Binding Data", sourceMesh.name + "_ProxyBinding", "asset", "Save your binding data asset", defaultSaveDir);
            }
            if (!string.IsNullOrEmpty(path))
            {
                // Check if asset already exists at this path
                var existingAsset = AssetDatabase.LoadAssetAtPath<MeshBindingData>(path);

                if (existingAsset != null)
                {
                    // Use reflection to copy all fields from asset to existingAsset
                    var type = typeof(MeshBindingData);
                    var fields = type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                    foreach (var field in fields)
                    {
                        // Skip Unity internal fields
                        if (field.Name.StartsWith("m_") && field.DeclaringType == typeof(UnityEngine.Object))
                            continue;

                        var value = field.GetValue(asset);
                        field.SetValue(existingAsset, value);
                    }

                    EditorUtility.SetDirty(existingAsset);
                    DestroyImmediate(asset);
                    editingAsset = existingAsset;
                    Selection.activeObject = existingAsset;
                }
                else
                {
                    AssetDatabase.CreateAsset(asset, path);
                    editingAsset = asset;
                    Selection.activeObject = asset;
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                EditorUtility.DisplayDialog("Success", $"Successfully baked {asset.bindings.Length} vertices to asset!", "OK");
            }
        }
    }

}

#endif