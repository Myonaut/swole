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

        private string bindShapeName = "bind";
        private float bindShapeWeight = 100f;

        private MeshDataTools.BindingWeldMode weldMode = MeshDataTools.BindingWeldMode.Position;
        private float weldThreshold = MeshDataTools.DefaultBindingWeldThreshold;
        private Swole.DataStructures.UVChannelURP weldUVChannel = Swole.DataStructures.UVChannelURP.UV0;

        private Vector3 sourceToTargetRot; 
        private bool useCustomSkinning;

        private Mesh tuckReferenceBodyMesh;
        private Vector3 tuckReferenceBodyRotation;
        private Swole.API.Unity.BodyMoldBindings proxyBindings;

        private MeshBindingData editingAsset;

        [System.Serializable]
        private class LODEntry
        {
            public Mesh mesh;
            public float screenRelativeTransitionHeight = 0.1f;
            public bool remapMaterials;
            public string materialIndices = "";

            public int[] ParseMaterialIndices()
            {
                var list = new System.Collections.Generic.List<int>();
                if (!string.IsNullOrWhiteSpace(materialIndices))
                {
                    foreach (var part in materialIndices.Split(new char[] { ',', ' ' }, System.StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (int.TryParse(part, out int index)) list.Add(index);
                    }
                }
                return list.ToArray();
            }
        }
        private static LODEntry CreateLODEntry(MeshBindingData.ProxyLOD lod)
        {
            var entry = new LODEntry();
            entry.mesh = lod.originalMesh;
            entry.screenRelativeTransitionHeight = lod.screenRelativeTransitionHeight;
            entry.remapMaterials = lod.remapMaterials;
            entry.materialIndices = lod.materialIndices == null ? "" : string.Join(",", lod.materialIndices);
            return entry;
        }
        private System.Collections.Generic.List<LODEntry> lodEntries = new System.Collections.Generic.List<LODEntry>();
        private float lod0ScreenRelativeTransitionHeight = 0.5f;
        private Swole.DataStructures.UVChannelURP vertexIndexUVChannel = Swole.DataStructures.UVChannelURP.UV3;
        private Swole.DataStructures.RGBAChannel vertexIndexUVChannelElement = Swole.DataStructures.RGBAChannel.R;
        private bool useUVsToFindClosestVertex = true;
        private Swole.DataStructures.UVChannelURP nearestVertexUVChannel = Swole.DataStructures.UVChannelURP.UV0;
        private bool useNormalsToFindClosestVertex = true;
        private float closestVertexPositionTolerance = 0.0005f;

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

        /// <summary>When true, baking runs without blocking dialogs or selection changes (used by batch regeneration).</summary>
        private static bool batchMode;
        private static bool batchSucceeded;

        [MenuItem("Swole/Regenerate All Proxy Bindings")]
        public static void RegenerateAllProxyBindings()
        {
            BindingBatchRegenerateWindow.Open("Proxy Bindings", FindRegenerableProxyPaths, GetProxyScenePath, RegenerateProxyInBatch, path => AssetDatabase.LoadAssetAtPath<MeshBindingData>(path)?.GetLastGenerationDate());
        }

        private static System.Collections.Generic.List<string> FindRegenerableProxyPaths()
        {
            var paths = new System.Collections.Generic.List<string>();
            foreach (string guid in AssetDatabase.FindAssets($"t:{typeof(MeshBindingData).Name}"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                try
                {
                    var asset = AssetDatabase.LoadAssetAtPath<MeshBindingData>(path);
                    if (asset != null && asset.GetGenerationSettings() != null) paths.Add(path);
                }
                catch (System.Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
            return paths;
        }

        private static string RegenerateProxyInBatch(string assetPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<MeshBindingData>(assetPath);
            if (asset == null) return "Asset could not be loaded.";

            var window = CreateInstance<MeshBinderWindow>();
            try
            {
                var settings = asset.GetGenerationSettings();
                if (settings == null) return "No saved generation settings.";

                window.LoadFromAsset(asset, false);
                if (window.sourceMesh == null || window.targetMesh == null) return "Saved source/target meshes are missing.";

                bool missingSourceBones = settings.sourceBoneReference != null && window.sourceBoneReference == null;
                bool missingTargetBones = settings.targetBoneReference != null && window.targetBoneReference == null;
                if (settings.boneWeightMix > 0f && (missingSourceBones || missingTargetBones)) return "Could not find the original bone reference renderers.";

                batchMode = true;
                batchSucceeded = false;
                window.BakeData();
                return batchSucceeded ? null : "Bake failed (see console).";
            }
            finally
            {
                batchMode = false;
                EditorUtility.ClearProgressBar();
                if (window != null) DestroyImmediate(window);
            }
        }

        private static string GetProxyScenePath(string assetPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<MeshBindingData>(assetPath);
            if (asset == null) return string.Empty;
            var settings = asset.GetGenerationSettings();
            if (settings == null) return string.Empty;
            if (settings.boneWeightMix <= 0f) return string.Empty;
            if (settings.sourceBoneReference != null && !string.IsNullOrEmpty(settings.sourceBoneReference.ScenePath)) return settings.sourceBoneReference.ScenePath;
            if (settings.targetBoneReference != null && !string.IsNullOrEmpty(settings.targetBoneReference.ScenePath)) return settings.targetBoneReference.ScenePath;
            return string.Empty;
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

            lodEntries.Clear();
            if (asset.lods != null)
            {
                foreach (var lod in asset.lods)
                {
                    if (lod != null) lodEntries.Add(CreateLODEntry(lod));
                }
            }
            lod0ScreenRelativeTransitionHeight = asset.lod0ScreenRelativeTransitionHeight;
            vertexIndexUVChannel = asset.vertexIndexUVChannel;
            vertexIndexUVChannelElement = asset.vertexIndexUVChannelElement;
            useUVsToFindClosestVertex = asset.useUVsToFindClosestVertex;
            nearestVertexUVChannel = asset.nearestVertexUVChannel;
            useNormalsToFindClosestVertex = asset.useNormalsToFindClosestVertex;
            closestVertexPositionTolerance = asset.closestVertexPositionTolerance;

            var settings = asset.GetGenerationSettings();
            if (settings == null) return;

            sourceMesh = asset.OriginalMesh;
            targetMesh = settings.targetMesh;
            normalPenalty = settings.normalPenalty;
            boneWeightMix = settings.boneWeightMix;
            sourceBoneReference = settings.sourceBoneReference != null ? (openScene ? settings.sourceBoneReference.ResolveOpeningScene() : settings.sourceBoneReference.Resolve()) : null;
            targetBoneReference = settings.targetBoneReference != null ? (openScene ? settings.targetBoneReference.ResolveOpeningScene() : settings.targetBoneReference.Resolve()) : null;
            sourceToTargetRot = asset.eulerOffset;
            bindShapeName = settings.bindShapeName;
            bindShapeWeight = settings.bindShapeWeight;
            weldMode = settings.weldMode;
            weldThreshold = settings.weldThreshold;
            weldUVChannel = settings.weldUVChannel;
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

            bindShapeName = EditorGUILayout.TextField(new GUIContent("Binding Shape Name", "Blend shape on the source mesh applied when picking binding targets. Leave empty or missing to use base positions."), bindShapeName);
            if (!string.IsNullOrWhiteSpace(bindShapeName)) bindShapeWeight = EditorGUILayout.FloatField("Binding Shape Weight", bindShapeWeight);

            weldMode = (MeshDataTools.BindingWeldMode)EditorGUILayout.EnumPopup(new GUIContent("Weld Mode", "Vertices welded together share the same binding, so they receive identical shape deltas. Position = same location, UV = same UV coordinate."), weldMode);
            if (weldMode != MeshDataTools.BindingWeldMode.None)
            {
                EditorGUI.indentLevel++;
                weldThreshold = EditorGUILayout.FloatField(new GUIContent("Weld Threshold", "Max distance (in position or UV space) for vertices to be treated as the same."), weldThreshold);
                if (weldMode == MeshDataTools.BindingWeldMode.UV) weldUVChannel = (Swole.DataStructures.UVChannelURP)EditorGUILayout.EnumPopup("Weld UV Channel", weldUVChannel);
                EditorGUI.indentLevel--;
            }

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
            EditorGUILayout.LabelField("LODs", EditorStyles.boldLabel);
            lod0ScreenRelativeTransitionHeight = EditorGUILayout.Slider("LOD0 Transition Height", lod0ScreenRelativeTransitionHeight, 0f, 1f);
            for (int i = 0; i < lodEntries.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                lodEntries[i].mesh = (Mesh)EditorGUILayout.ObjectField($"LOD{i + 1}", lodEntries[i].mesh, typeof(Mesh), false);
                lodEntries[i].screenRelativeTransitionHeight = EditorGUILayout.FloatField(lodEntries[i].screenRelativeTransitionHeight, GUILayout.Width(50));
                if (GUILayout.Button("X", GUILayout.Width(20))) { lodEntries.RemoveAt(i); i--; EditorGUILayout.EndHorizontal(); continue; }
                EditorGUILayout.EndHorizontal();
                EditorGUI.indentLevel++;
                lodEntries[i].remapMaterials = EditorGUILayout.Toggle(new GUIContent("Remap Materials", "Build this LOD's material slots from indices into the main renderer's materials."), lodEntries[i].remapMaterials);
                if (lodEntries[i].remapMaterials) lodEntries[i].materialIndices = EditorGUILayout.TextField(new GUIContent("Material Indices", "Comma separated main renderer material slot indices, in this LOD's submesh order (e.g. 1,0). Omitted slots are ignored."), lodEntries[i].materialIndices);
                EditorGUI.indentLevel--;
            }
            if (GUILayout.Button("Add LOD")) lodEntries.Add(new LODEntry());
            if (lodEntries.Count > 0)
            {
                EditorGUI.indentLevel++;
                vertexIndexUVChannel = (Swole.DataStructures.UVChannelURP)EditorGUILayout.EnumPopup(new GUIContent("Vertex Index UV Channel", "UV channel the LOD0 vertex index is written to on lower LODs. Must match where the proxy shader reads the vertex index."), vertexIndexUVChannel);
                vertexIndexUVChannelElement = (Swole.DataStructures.RGBAChannel)EditorGUILayout.EnumPopup("Vertex Index UV Element", vertexIndexUVChannelElement);
                useUVsToFindClosestVertex = EditorGUILayout.Toggle(new GUIContent("Match LOD Vertices By UV", "Find the closest LOD0 vertex by UV instead of position."), useUVsToFindClosestVertex);
                if (useUVsToFindClosestVertex) nearestVertexUVChannel = (Swole.DataStructures.UVChannelURP)EditorGUILayout.EnumPopup("Match UV Channel", nearestVertexUVChannel);
                else
                {
                    useNormalsToFindClosestVertex = EditorGUILayout.Toggle(new GUIContent("Match LOD Vertices By Normal", "Among LOD0 vertices at (nearly) the closest distance, prefer the one with the most similar normal, then UV."), useNormalsToFindClosestVertex);
                    if (useNormalsToFindClosestVertex) closestVertexPositionTolerance = EditorGUILayout.FloatField("Position Tolerance", closestVertexPositionTolerance);
                }
                EditorGUI.indentLevel--;
            }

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

            var asset = MeshDataTools.GenerateBindingDataAsset(sourceMesh, targetMesh, normalPenalty, sourceToTargetRot, boneWeightMix, sourceBoneReference != null ? sourceBoneReference.bones : null, targetBoneReference != null ? targetBoneReference.bones : null, bindShapeName, bindShapeWeight, weldMode, weldThreshold, weldUVChannel);
            asset.useCustomSkinning = useCustomSkinning;
            asset.lod0ScreenRelativeTransitionHeight = lod0ScreenRelativeTransitionHeight;
            asset.vertexIndexUVChannel = vertexIndexUVChannel;
            asset.vertexIndexUVChannelElement = vertexIndexUVChannelElement;
            asset.useUVsToFindClosestVertex = useUVsToFindClosestVertex;
            asset.nearestVertexUVChannel = nearestVertexUVChannel;
            asset.useNormalsToFindClosestVertex = useNormalsToFindClosestVertex;
            asset.closestVertexPositionTolerance = closestVertexPositionTolerance;
            var lodList = new System.Collections.Generic.List<MeshBindingData.ProxyLOD>();
            foreach (var e in lodEntries)
            {
                if (e == null || e.mesh == null) continue;
                var proxyLOD = new MeshBindingData.ProxyLOD();
                proxyLOD.originalMesh = e.mesh;
                proxyLOD.screenRelativeTransitionHeight = e.screenRelativeTransitionHeight;
                proxyLOD.remapMaterials = e.remapMaterials;
                proxyLOD.materialIndices = e.ParseMaterialIndices();
                lodList.Add(proxyLOD);
            }
            asset.lods = lodList.ToArray();
            asset.SetGenerationSettings(new MeshBindingData.GenerationSettings
            {
                targetMesh = targetMesh,
                normalPenalty = normalPenalty,
                boneWeightMix = boneWeightMix,
                sourceBoneReference = sourceBoneReference != null ? Swole.API.Unity.BodyMoldBindings.SceneRendererRef.Create(sourceBoneReference) : null,
                targetBoneReference = targetBoneReference != null ? Swole.API.Unity.BodyMoldBindings.SceneRendererRef.Create(targetBoneReference) : null,
                bindShapeName = bindShapeName,
                bindShapeWeight = bindShapeWeight,
                weldMode = weldMode,
                weldThreshold = weldThreshold,
                weldUVChannel = weldUVChannel,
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

                if (editingAsset != null && editingAsset.LodCount > 0) editingAsset.GenerateLODMeshes();

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                if (batchMode)
                {
                    batchSucceeded = true;
                    return;
                }
                EditorUtility.DisplayDialog("Success", $"Successfully baked {asset.bindings.Length} vertices to asset!", "OK");
            }
        }
    }

}

#endif