#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

using Swole.Modding;
using Swole.Morphing;
using Swole.API.Unity;
using Swole.DataStructures;
using Swole;

public class BodyMoldBindingWindow : EditorWindow
{
    SkinnedMeshRenderer clothingRenderer;
    float mainClothingMeshScreenRelativeTransitionHeight;
    List<MeshLOD> additionalClothingLODs = new List<MeshLOD>();
    class LODMaterialRemap
    {
        public bool remapMaterials;
        public string materialIndices = "";

        public int[] ParseMaterialIndices()
        {
            var list = new List<int>();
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
    List<LODMaterialRemap> additionalClothingLODRemaps = new List<LODMaterialRemap>();
    List<Material> materials = new List<Material>();

    // Select Mesh assets or CustomizableCharacterMeshV2 references for body meshes
    [Serializable]
    public class BodyMeshAsset
    {
        public SkinnedMeshRenderer renderer;
        public bool maskOnly;
        public float weight = 1f;

        public Mesh Mesh => renderer != null ? renderer.sharedMesh : null;
    }
    string bindingShapeName = "bind";
    float bindingShapeWeight = 100f;
    bool dynamicBoneWeights;
    UVChannelURP vertexIndexUVChannel = UVChannelURP.UV3;
    RGBAChannel vertexIndexUVChannelElement = RGBAChannel.R;
    bool useUVsToFindClosestVertex = true;
    UVChannelURP nearestVertexUVChannel = UVChannelURP.UV0;
    MeshDataTools.BindingWeldMode weldMode = MeshDataTools.BindingWeldMode.Position;
    float weldThreshold = MeshDataTools.DefaultBindingWeldThreshold;
    UVChannelURP weldUVChannel = UVChannelURP.UV0;
    Vector3 eulerOffset;
    List<BodyMeshAsset> bodyMeshAssets = new List<BodyMeshAsset>();
    bool maskByDistanceToFirst = true;
    string clothingVertexMaskName = null;
    float distanceBindingWeight = 0.1f;
    bool includeCollisionTriangles = true;
    bool includePushBackVertices = true;
    bool includeCoverageMask = true;
    float coverageMaxDistance = 0.15f;
    int coverageRayCount = 64;
    bool coverageIgnoreBodyOccludedRays = true;
    int coverageSmoothingPasses = 4;
    float coverageSmoothingBias = 0f;
    bool coverageTransferIslands = false;
    float coverageOccluderInflate = 0f;
    BodyMoldBindingGenerator.IslandMaskTransferMode coverageIslandTransferMode = BodyMoldBindingGenerator.IslandMaskTransferMode.ClosestSurface;
    AnimationCurve coverageRemapCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    bool coverageUseTransparency;
    float coverageAlphaCutoff = 0.5f;
    Texture coverageTransparencyTexture;
    bool bakeTuckDirections = true;
    bool bakeCreviceFactors = true;
    float creviceMaxDistance = 0.08f;
    float creviceMinHitDistance = 0.004f;
    int creviceRayCount = 48;
    int creviceSmoothingPasses = 3;
    float creviceSmoothingBias = 0f;
    AnimationCurve creviceRemapCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

    BodyMoldBindings editingAsset;

    [MenuItem("Swole/Body Mold Binding Generator")]
    public static void ShowWindow()
    {
        GetWindow<BodyMoldBindingWindow>("Body Mold Bindings");
    }

    [MenuItem("Swole/Open All Body Mold Binding Assets")]
    public static void OpenAllBodyMoldBindingAssets()
    {
        var guids = AssetDatabase.FindAssets($"t:{typeof(BodyMoldBindings).Name}");

        foreach (string guid in guids)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            BodyMoldBindings asset = AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(assetPath);

            if (asset != null)
            {
                BodyMoldBindingWindow window = ScriptableObject.CreateInstance<BodyMoldBindingWindow>();

                window.titleContent = new GUIContent(asset.name);
                window.Show();
                window.LoadFromAsset(asset); 
            }
        }
    }

    /// <summary>When true, generation runs without blocking dialogs or selection changes (used by batch regeneration).</summary>
    static bool batchMode;
    static bool batchSucceeded;

    [MenuItem("Swole/Regenerate All Body Mold Bindings")]
    public static void RegenerateAllBodyMoldBindings()
    {
        BindingBatchRegenerateWindow.Open("Body Mold Bindings", FindRegenerableBodyMoldPaths, GetBodyMoldScenePath, RegenerateBodyMoldInBatch, path => AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(path)?.GetLastGenerationDate(), BodyMoldBindingFixWindow.Open);
    }

    /// <summary>Renderer overrides used by batch regeneration in place of renderers that could not be resolved. Keyed by asset path.</summary>
    public class BatchOverride
    {
        public SkinnedMeshRenderer clothingRenderer;
        public SkinnedMeshRenderer[] bodyRenderers;
    }
    public static Dictionary<string, BatchOverride> batchOverrides = new Dictionary<string, BatchOverride>();

    public const string missingClothingError = "Could not find the original clothing renderer.";
    public const string missingBodyError = "Could not find the original body renderer(s).";
    public const string missingClothingAndBodyError = "Could not find the original clothing and body renderer(s).";

    static List<string> FindRegenerableBodyMoldPaths()
    {
        var paths = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets($"t:{typeof(BodyMoldBindings).Name}"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            try
            {
                var asset = AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(path);
                if (asset != null && asset.GetGenerationSettings() != null) paths.Add(path);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }
        return paths;
    }

    public static string RegenerateBodyMoldInBatch(string assetPath)
    {
        var asset = AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(assetPath);
        if (asset == null) return "Asset could not be loaded.";

        var window = CreateInstance<BodyMoldBindingWindow>();
        try
        {
            window.LoadFromAsset(asset, false);
            if (batchOverrides.TryGetValue(assetPath, out var ov) && ov != null)
            {
                if (ov.clothingRenderer != null) window.clothingRenderer = ov.clothingRenderer;
                if (ov.bodyRenderers != null)
                {
                    for (int i = 0; i < ov.bodyRenderers.Length && i < window.bodyMeshAssets.Count; i++)
                    {
                        if (ov.bodyRenderers[i] != null) window.bodyMeshAssets[i].renderer = ov.bodyRenderers[i];
                    }
                }
            }

            bool missingClothing = window.clothingRenderer == null;
            bool missingBody = window.bodyMeshAssets.Count == 0 || window.bodyMeshAssets.Exists(b => b.renderer == null);
            if (missingClothing && missingBody) return missingClothingAndBodyError;
            if (missingClothing) return missingClothingError;
            if (missingBody) return missingBodyError;

            batchMode = true;
            batchSucceeded = false;
            window.GenerateAndSave();
            return batchSucceeded ? null : "Generation failed (see console).";
        }
        finally
        {
            batchMode = false;
            if (window != null) DestroyImmediate(window);
        }
    }

    static string GetBodyMoldScenePath(string assetPath)
    {
        var asset = AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(assetPath);
        if (asset == null) return string.Empty;
        var settings = asset.GetGenerationSettings();
        if (settings == null) return string.Empty;
        if (settings.clothingRenderer != null && !string.IsNullOrEmpty(settings.clothingRenderer.ScenePath)) return settings.clothingRenderer.ScenePath;
        if (settings.bodyMeshAssets != null)
        {
            foreach (var body in settings.bodyMeshAssets)
            {
                if (body != null && body.renderer != null && !string.IsNullOrEmpty(body.renderer.ScenePath)) return body.renderer.ScenePath;
            }
        }
        return string.Empty;
    }

    [MenuItem("CONTEXT/BodyMoldBindings/Edit Bindings")]
    public static void EditBindings(MenuCommand command)
    {
        var bindings = command.context as BodyMoldBindings;
        if (bindings == null) return;

        var window = GetWindow<BodyMoldBindingWindow>("Body Mold Bindings");
        window.LoadFromAsset(bindings, true);
    }

    [MenuItem("CONTEXT/BodyMoldBindings/Regenerate Bindings From Saved Settings")]
    public static void RegenerateBindings(MenuCommand command)
    {
        var bindings = command.context as BodyMoldBindings;
        if (bindings == null) return;

        var window = GetWindow<BodyMoldBindingWindow>("Body Mold Bindings");
        window.LoadFromAsset(bindings, true);
        if (window.clothingRenderer == null || window.bodyMeshAssets.Count == 0 || window.bodyMeshAssets.Exists(b => b.renderer == null))
        {
            EditorUtility.DisplayDialog("Cannot Regenerate", "Could not find the original clothing/body renderers (original scene missing or objects renamed). The window has been filled in; assign them manually and press Generate.", "OK");
            return;
        }
        window.GenerateAndSave();
    }

    void LoadFromAsset(BodyMoldBindings asset, bool openScene = false)
    {
        if (asset == null) return;

        editingAsset = asset;
        var settings = asset.GetGenerationSettings();
        if (settings == null) return;

        clothingRenderer = settings.clothingRenderer != null ? (openScene ? settings.clothingRenderer.ResolveOpeningScene() : settings.clothingRenderer.Resolve()) : null;
        mainClothingMeshScreenRelativeTransitionHeight = settings.mainClothingMeshScreenRelativeTransitionHeight;

        additionalClothingLODs.Clear();
        additionalClothingLODRemaps.Clear();
        if (settings.additionalClothingLODs != null)
        {
            foreach (var lod in settings.additionalClothingLODs)
            {
                if (lod == null) continue;
                additionalClothingLODs.Add(new MeshLOD() { mesh = lod.mesh, screenRelativeTransitionHeight = lod.screenRelativeTransitionHeight });
                var remap = new LODMaterialRemap();
                remap.remapMaterials = lod.remapMaterials;
                remap.materialIndices = lod.materialIndices == null ? "" : string.Join(",", lod.materialIndices);
                additionalClothingLODRemaps.Add(remap);
            }
        }

        materials.Clear();
        if (settings.materials != null) materials.AddRange(settings.materials);

        bindingShapeName = settings.bindingShapeName;
        bindingShapeWeight = settings.bindingShapeWeight;
        dynamicBoneWeights = settings.dynamicBoneWeights;
        vertexIndexUVChannel = settings.vertexIndexUVChannel;
        vertexIndexUVChannelElement = settings.vertexIndexUVChannelElement;
        useUVsToFindClosestVertex = settings.useUVsToFindClosestVertex;
        nearestVertexUVChannel = settings.nearestVertexUVChannel;
        weldMode = settings.weldMode;
        weldThreshold = settings.weldThreshold;
        weldUVChannel = settings.weldUVChannel;
        eulerOffset = settings.eulerOffset;

        bodyMeshAssets.Clear();
        if (settings.bodyMeshAssets != null)
        {
            foreach (var body in settings.bodyMeshAssets)
            {
                if (body == null) continue;
                bodyMeshAssets.Add(new BodyMeshAsset() { renderer = body.renderer != null ? (openScene ? body.renderer.ResolveOpeningScene() : body.renderer.Resolve()) : null, maskOnly = body.maskOnly, weight = body.weight });
            }
        }

        maskByDistanceToFirst = settings.maskByDistanceToFirst;
        clothingVertexMaskName = settings.clothingVertexMaskName;
        distanceBindingWeight = settings.distanceBindingWeight;
        includeCollisionTriangles = settings.includeCollisionTriangles;
        includePushBackVertices = settings.includePushBackVertices;
        includeCoverageMask = settings.includeCoverageMask;
        coverageMaxDistance = settings.coverageMaxDistance;
        coverageRayCount = settings.coverageRayCount;
        coverageIgnoreBodyOccludedRays = settings.coverageIgnoreBodyOccludedRays;
        coverageSmoothingPasses = settings.coverageSmoothingPasses;
        coverageSmoothingBias = settings.coverageSmoothingBias;
        coverageTransferIslands = settings.coverageTransferIslands;
        coverageOccluderInflate = settings.coverageOccluderInflate;
        coverageIslandTransferMode = (BodyMoldBindingGenerator.IslandMaskTransferMode)settings.coverageIslandTransferMode;
        coverageRemapCurve = settings.coverageRemapCurve != null && settings.coverageRemapCurve.length > 0 ? new AnimationCurve(settings.coverageRemapCurve.keys) : AnimationCurve.Linear(0f, 0f, 1f, 1f);
        coverageUseTransparency = settings.coverageUseTransparency;
        coverageAlphaCutoff = settings.coverageAlphaCutoff;
        coverageTransparencyTexture = settings.coverageTransparencyTexture;
        bakeTuckDirections = settings.bakeTuckDirections;
        bakeCreviceFactors = settings.bakeCreviceFactors;
        creviceMaxDistance = settings.creviceMaxDistance;
        creviceMinHitDistance = settings.creviceMinHitDistance;
        creviceRayCount = settings.creviceRayCount;
        creviceSmoothingPasses = settings.creviceSmoothingPasses;
        creviceSmoothingBias = settings.creviceSmoothingBias;
        creviceRemapCurve = settings.creviceRemapCurve != null && settings.creviceRemapCurve.length > 0 ? new AnimationCurve(settings.creviceRemapCurve.keys) : AnimationCurve.Linear(0f, 0f, 1f, 1f);
    }

    void OnGUI()
    {
        GUILayout.Label("Body Mold Binding Generator", EditorStyles.boldLabel);

        EditorGUI.BeginChangeCheck();
        var newEditingAsset = (BodyMoldBindings)EditorGUILayout.ObjectField("Load Existing Asset", editingAsset, typeof(BodyMoldBindings), false);
        if (EditorGUI.EndChangeCheck() && newEditingAsset != editingAsset)
        {
            if (newEditingAsset != null) LoadFromAsset(newEditingAsset); else editingAsset = null;
        }

        GUILayout.Space(4);
        clothingRenderer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField("Clothing Mesh", clothingRenderer, typeof(SkinnedMeshRenderer), true);
        mainClothingMeshScreenRelativeTransitionHeight = EditorGUILayout.FloatField("Main LOD Transition Height", mainClothingMeshScreenRelativeTransitionHeight <= 0 ? 1f : mainClothingMeshScreenRelativeTransitionHeight);

        EditorGUILayout.LabelField("LOD Meshes");
        int removeAssetIdx = -1;
        while (additionalClothingLODRemaps.Count < additionalClothingLODs.Count) additionalClothingLODRemaps.Add(new LODMaterialRemap());
        for (int i = 0; i < additionalClothingLODs.Count; i++)
        {
            var entry = additionalClothingLODs[i];
            EditorGUILayout.BeginHorizontal();
            entry.mesh = (Mesh)EditorGUILayout.ObjectField(entry.mesh, typeof(Mesh), true);
            entry.screenRelativeTransitionHeight = EditorGUILayout.FloatField("Transition Height", entry.screenRelativeTransitionHeight);
            if (GUILayout.Button("-", GUILayout.Width(20))) removeAssetIdx = i;
            EditorGUILayout.EndHorizontal();
            additionalClothingLODs[i] = entry;

            var remap = additionalClothingLODRemaps[i];
            EditorGUI.indentLevel++;
            remap.remapMaterials = EditorGUILayout.Toggle(new GUIContent("Remap Materials", "Build this LOD's material slots from indices into the main renderer's materials."), remap.remapMaterials);
            if (remap.remapMaterials) remap.materialIndices = EditorGUILayout.TextField(new GUIContent("Material Indices", "Comma separated main renderer material slot indices, in this LOD's submesh order (e.g. 1,0). Omitted slots are ignored."), remap.materialIndices);
            EditorGUI.indentLevel--;
        }
        if (removeAssetIdx >= 0)
        {
            additionalClothingLODs.RemoveAt(removeAssetIdx);
            additionalClothingLODRemaps.RemoveAt(removeAssetIdx);
        }
        if (GUILayout.Button("Add LOD Mesh")) additionalClothingLODs.Add(new MeshLOD() { screenRelativeTransitionHeight = additionalClothingLODs.Count <= 0 ? (mainClothingMeshScreenRelativeTransitionHeight - 0.1f) : (additionalClothingLODs[additionalClothingLODs.Count - 1].screenRelativeTransitionHeight - 0.1f) });

        if (materials == null) materials = new List<Material>();
        if (materials.Count <= 0 && clothingRenderer != null) materials.AddRange(clothingRenderer.sharedMaterials);
        removeAssetIdx = -1;
        for (int i = 0; i < materials.Count; i++)
        {
            var entry = materials[i];
            EditorGUILayout.BeginHorizontal();
            entry = (Material)EditorGUILayout.ObjectField(entry, typeof(Material), true);
            if (GUILayout.Button("-", GUILayout.Width(20))) removeAssetIdx = i;
            EditorGUILayout.EndHorizontal();
            materials[i] = entry;
        }
        if (removeAssetIdx >= 0) materials.RemoveAt(removeAssetIdx);
        if (GUILayout.Button("Add Material")) materials.Add(null); 

        bindingShapeName = EditorGUILayout.TextField("Binding Shape Name", bindingShapeName);
        if (!string.IsNullOrWhiteSpace(bindingShapeName)) bindingShapeWeight = EditorGUILayout.FloatField("Binding Shape Weight", bindingShapeWeight); 

        EditorGUILayout.LabelField("Dynamic Bone Weights");
        dynamicBoneWeights = EditorGUILayout.ToggleLeft("", dynamicBoneWeights);

        vertexIndexUVChannel = (UVChannelURP)EditorGUILayout.EnumPopup("Vertex Index UV Channel", vertexIndexUVChannel);
        vertexIndexUVChannelElement = (RGBAChannel)EditorGUILayout.EnumPopup("Vertex Index UV Channel Element", vertexIndexUVChannelElement); 
        useUVsToFindClosestVertex = EditorGUILayout.ToggleLeft(new GUIContent("Use UVs to Find Closest Vertex for LODs", "Matches each LOD mesh vertex to its LOD 0 counterpart by UV (instead of position) so LODs can reuse the LOD 0 binding data."), useUVsToFindClosestVertex);
        if (useUVsToFindClosestVertex) 
        {
            nearestVertexUVChannel = (UVChannelURP)EditorGUILayout.EnumPopup("LOD Nearest Vertex UV Channel", nearestVertexUVChannel);
        } 

        weldMode = (MeshDataTools.BindingWeldMode)EditorGUILayout.EnumPopup(new GUIContent("Weld Mode", "Vertices welded together are treated as the same vertex. Position = same location, UV = same UV coordinate."), weldMode);
        if (weldMode != MeshDataTools.BindingWeldMode.None)
        {
            EditorGUI.indentLevel++;
            weldThreshold = EditorGUILayout.FloatField(new GUIContent("Weld Threshold", "Max distance (in position or UV space) for vertices to be treated as the same."), weldThreshold);
            if (weldMode == MeshDataTools.BindingWeldMode.UV) weldUVChannel = (UVChannelURP)EditorGUILayout.EnumPopup("Weld UV Channel", weldUVChannel);
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.LabelField("Euler Offset");
        eulerOffset = EditorGUILayout.Vector3Field("", eulerOffset);  

        EditorGUILayout.LabelField("Body Meshes");
        removeAssetIdx = -1;
        for (int i = 0; i < bodyMeshAssets.Count; i++)
        {
            var entry = bodyMeshAssets[i];
            if (entry == null) entry = new BodyMeshAsset();
            EditorGUILayout.BeginHorizontal();
            entry.renderer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(entry.renderer, typeof(SkinnedMeshRenderer), true);
            entry.maskOnly = EditorGUILayout.ToggleLeft("Mask Only", entry.maskOnly, GUILayout.Width(100));
            if (!entry.maskOnly && maskByDistanceToFirst && bodyMeshAssets.Count > 1)
            {
                entry.weight = EditorGUILayout.FloatField(new GUIContent("Weight", "Distance bias used by Mask By Distance To First: distances to this mesh are divided by this value, so a higher weight makes this mesh win over the first mesh at slightly greater distances. Has no effect when Mask By Distance To First is disabled."), entry.weight);
            }
            if (GUILayout.Button("-", GUILayout.Width(20))) removeAssetIdx = i;
            EditorGUILayout.EndHorizontal();
            bodyMeshAssets[i] = entry;
        }
        if (removeAssetIdx >= 0) bodyMeshAssets.RemoveAt(removeAssetIdx);
        if (GUILayout.Button("Add Body Mesh")) bodyMeshAssets.Add(new BodyMeshAsset());

        if (bodyMeshAssets.Count > 1)
        {
            maskByDistanceToFirst = EditorGUILayout.ToggleLeft(new GUIContent("Mask By Distance To First", "When enabled, the first body mesh is the baseline and binds every clothing vertex. Each later body mesh only keeps a clothing vertex's binding if it is closer to that vertex than the first mesh is, with distances divided by each mesh's Weight (higher weight = treated as closer). When disabled, every body mesh binds every clothing vertex in range independently and Weight has no effect."), maskByDistanceToFirst);
            if (maskByDistanceToFirst) EditorGUILayout.HelpBox("The first body mesh is the baseline. Each later body mesh only binds clothing vertices where it is closer than the first mesh (distance divided by weight).", MessageType.Info);
        }
        clothingVertexMaskName = EditorGUILayout.TextField("Clothing Vertex Mask", clothingVertexMaskName);
        distanceBindingWeight = EditorGUILayout.FloatField("Distance Binding Weight", distanceBindingWeight);
        includeCollisionTriangles = EditorGUILayout.ToggleLeft("Include Collision Tris", includeCollisionTriangles);
        includePushBackVertices = EditorGUILayout.ToggleLeft("Include Push Back Vertices", includePushBackVertices);
        includeCoverageMask = EditorGUILayout.ToggleLeft("Include Coverage Mask", includeCoverageMask); 
        if (includeCoverageMask)
        {
            EditorGUI.indentLevel++;
            coverageMaxDistance = Mathf.Max(0.001f, EditorGUILayout.FloatField(new GUIContent("Occlusion Distance", "Max ray length from the body. Clothing further than this doesn't occlude. Hits are attenuated by distance, so nearby clothing occludes more."), coverageMaxDistance));
            coverageRayCount = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("Rays Per Vertex", "Cosine weighted hemisphere rays cast from each body vertex. More rays = less noise, slower bake."), coverageRayCount), 4, 1024);
            coverageIgnoreBodyOccludedRays = EditorGUILayout.Toggle(new GUIContent("Ignore Body Occluded Rays", "Rays that hit the body itself before any clothing are excluded, so skin folds (armpits, crotch) aren't treated as uncovered or covered by skin."), coverageIgnoreBodyOccludedRays);
            coverageSmoothingPasses = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("Smoothing Passes", "Neighbor smoothing passes applied to the raw occlusion. More passes = wider, softer gradient."), coverageSmoothingPasses), 0, 1024);
            coverageSmoothingBias = EditorGUILayout.Slider(new GUIContent("Smoothing Bias", "-1 = smoothing recedes (only lowers values), 0 = plain averaging, 1 = smoothing spreads (only raises values)."), coverageSmoothingBias, -1f, 1f);
            coverageTransferIslands = EditorGUILayout.Toggle(new GUIContent("Transfer Island Masks", "Disconnected body mesh islands (e.g. floating nipple detail meshes) copy their mask from the largest connected part of the body instead of computing their own."), coverageTransferIslands);
            if (coverageTransferIslands)
            {
                EditorGUI.indentLevel++;
                coverageIslandTransferMode = (BodyMoldBindingGenerator.IslandMaskTransferMode)EditorGUILayout.EnumPopup(new GUIContent("Transfer Mode", "ClosestSurface: interpolate from the closest point on the main surface. ClosestUV: interpolate from the main triangle closest in UV0 space."), coverageIslandTransferMode);
                EditorGUI.indentLevel--;
            }
            coverageRemapCurve = EditorGUILayout.CurveField(new GUIContent("Remap Curve", "Remaps the final 0-1 occlusion (x) to masking (y). Steepen to be more aggressive, flatten the low end to spare open areas."), coverageRemapCurve, Color.green, new Rect(0f, 0f, 1f, 1f));
            coverageOccluderInflate = EditorGUILayout.FloatField(new GUIContent("Occluder Inflate", "Clothing is pushed out along its normals by this distance before ray casting, so body detail poking slightly through the clothing in bake space still gets masked."), coverageOccluderInflate);
            coverageUseTransparency = EditorGUILayout.Toggle(new GUIContent("Use Clothing Transparency", "Clothing texels with alpha below the cutoff don't block rays (mesh, cutouts, holes)."), coverageUseTransparency);
            if (coverageUseTransparency)
            {
                EditorGUI.indentLevel++;
                coverageTransparencyTexture = (Texture)EditorGUILayout.ObjectField(new GUIContent("Alpha Texture", "Texture whose alpha (UV0) defines transparency for every submesh. Leave empty to fetch it per submesh from the materials (_BaseMap, _MainTex, ...)."), coverageTransparencyTexture, typeof(Texture), false);
                coverageAlphaCutoff = EditorGUILayout.Slider("Alpha Cutoff", coverageAlphaCutoff, 0f, 1f);
                EditorGUI.indentLevel--;
            }
            EditorGUI.indentLevel--;
        }
        bakeTuckDirections = EditorGUILayout.ToggleLeft(new GUIContent("Bake Tuck Directions", "Bake per vertex directions toward the closest face of the first non-mask body mesh (used by the tuck pass)."), bakeTuckDirections);
        bakeCreviceFactors = EditorGUILayout.ToggleLeft(new GUIContent("Bake Crevice Dampening", "Bake a per clothing vertex factor from how enclosed (self occluded) the bound body surface is. Dampens collision/depenetration in deep folds like the butt crack to stop spiking. Strength is set on the BodyMoldSystem."), bakeCreviceFactors);
        if (bakeCreviceFactors)
        {
            EditorGUI.indentLevel++;
            creviceMaxDistance = EditorGUILayout.FloatField(new GUIContent("Max Distance", "Body surfaces further than this don't count as enclosing."), creviceMaxDistance);
            creviceMinHitDistance = EditorGUILayout.FloatField(new GUIContent("Min Hit Distance", "Ignore hits closer than this (neighboring faces on curved skin)."), creviceMinHitDistance);
            creviceRayCount = EditorGUILayout.IntSlider("Ray Count", creviceRayCount, 8, 256);
            creviceSmoothingPasses = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("Smoothing Passes", "Neighbor smoothing passes. More passes = wider, softer gradient."), creviceSmoothingPasses), 0, 1024);
            creviceSmoothingBias = EditorGUILayout.Slider(new GUIContent("Smoothing Bias", "-1 = smoothing recedes (only lowers values), 0 = plain averaging, 1 = smoothing spreads (only raises values)."), creviceSmoothingBias, -1f, 1f);
            creviceRemapCurve = EditorGUILayout.CurveField(new GUIContent("Remap Curve", "Maps raw body self occlusion (0-1) to crevice factor (0-1)."), creviceRemapCurve);
            EditorGUI.indentLevel--;
        }

        GUILayout.Space(8);
        if (GUILayout.Button("Generate Bindings and Save Asset"))
        {
            if (clothingRenderer == null || bodyMeshAssets.Count == 0)
            {
                EditorUtility.DisplayDialog("Error", "Assign clothing mesh and at least one body mesh asset.", "OK");
            }
            else
            {
                GenerateAndSave();
            }
        }
    }

    Texture[] GetTransparencyTextures()
    {
        if (!coverageUseTransparency) return null;
        if (coverageTransparencyTexture != null) return new Texture[] { coverageTransparencyTexture };

        Material[] mats = materials != null && materials.Count > 0 ? materials.ToArray() : (clothingRenderer != null ? clothingRenderer.sharedMaterials : null);
        if (mats == null || mats.Length == 0) return null;

        int subCount = clothingRenderer != null && clothingRenderer.sharedMesh != null ? clothingRenderer.sharedMesh.subMeshCount : mats.Length;
        var textures = new Texture[Mathf.Max(1, subCount)];
        for (int i = 0; i < textures.Length; i++) textures[i] = BodyMoldBindingGenerator.FindAlphaTexture(mats[Mathf.Min(i, mats.Length - 1)]);
        return textures;
    }

    void GenerateAndSave()
    {
        try
        {
            // Build body mesh array from selected BodyMeshAsset entries
            var bodyList = new List<BodyMeshAsset>();
            foreach (var entry in bodyMeshAssets)
            {
                if (entry == null || entry.renderer == null || entry.Mesh == null) continue;
                bodyList.Add(entry);
            }

            // Generate per-body vertex bindings
            ClothingEditor.WeightedRenderer[] weightedBodies = new ClothingEditor.WeightedRenderer[bodyList.Count]; 
            for(int i = 0; i < bodyList.Count; i++)
            {
                weightedBodies[i] = new ClothingEditor.WeightedRenderer
                {
                    renderer = bodyList[i].renderer,
                    weight = bodyList[i].maskOnly ? -9999f : bodyList[i].weight
                };
            }
            BodyMoldBindingGenerator.GenerateBindingsForBodies(clothingRenderer, bindingShapeName, bindingShapeWeight, weightedBodies, Quaternion.Euler(eulerOffset), out var localIndicesPerBody, out var indicesPerBody, out var weightsPerBody, out var trisPerBody, out var pushBackVerts, out var maskedVerts, includeCollisionTriangles, includePushBackVertices, includeCoverageMask, clothingVertexMaskName, distanceBindingWeight, maskByDistanceToFirst, new BodyMoldBindingGenerator.CoverageMaskSettings
                        {
                            maxDistance = coverageMaxDistance,
                            rayCount = coverageRayCount,
                            ignoreBodyOccludedRays = coverageIgnoreBodyOccludedRays,
                            smoothingPasses = coverageSmoothingPasses,
                            smoothingBias = coverageSmoothingBias,
                            transferIslandMasks = coverageTransferIslands,
                            occluderInflate = coverageOccluderInflate,
                            islandTransferMode = coverageIslandTransferMode,
                            remapCurve = coverageRemapCurve,
                            useTransparency = coverageUseTransparency,
                            alphaCutoff = coverageAlphaCutoff,
                            transparencyTextures = GetTransparencyTextures()
                        });

            // Create temporary asset with new data
            var tempAsset = ScriptableObject.CreateInstance<BodyMoldBindings>();
            BodyMoldBindings.GeneratedMeshLOD[] lods = new BodyMoldBindings.GeneratedMeshLOD[additionalClothingLODs.Count + 1];
            lods[0] = new BodyMoldBindings.GeneratedMeshLOD
            {
                originalMesh = clothingRenderer.sharedMesh,
                meshLod = new MeshLOD() { screenRelativeTransitionHeight = mainClothingMeshScreenRelativeTransitionHeight }
            };
            for (int a = 0; a < additionalClothingLODs.Count; a++)
            {
                var meshLod = additionalClothingLODs[a];
                var origMesh = meshLod.mesh;
                meshLod.mesh = null;
                var lodRemap = a < additionalClothingLODRemaps.Count ? additionalClothingLODRemaps[a] : null;
                lods[a + 1] = new BodyMoldBindings.GeneratedMeshLOD
                {
                    originalMesh = origMesh,
                    meshLod = meshLod,
                    remapMaterials = lodRemap != null && lodRemap.remapMaterials,
                    materialIndices = lodRemap != null ? lodRemap.ParseMaterialIndices() : null
                };
            } 
            tempAsset.SetGeneratedMeshes( lods );
            tempAsset.SetMaterials(materials.ToArray());
            tempAsset.vertexIndexUVChannel = vertexIndexUVChannel;
            tempAsset.vertexIndexUVChannelElement = vertexIndexUVChannelElement;
            tempAsset.useUVsToFindClosestVertex = useUVsToFindClosestVertex;
            tempAsset.nearestVertexUVChannel = nearestVertexUVChannel;
            tempAsset.dynamicBoneWeights = dynamicBoneWeights;
            tempAsset.eulerOffset = eulerOffset;

            // Tucking data: per vertex direction toward the closest reference body face + vertex bounds (molded mesh space)
            {
                var rot = Quaternion.Euler(eulerOffset);
                var srcVerts = clothingRenderer.sharedMesh.vertices;
                for (int v = 0; v < srcVerts.Length; v++) srcVerts[v] = rot * srcVerts[v];
                TuckUtils.CalculateBounds(srcVerts, out tempAsset.minVertexPosition, out tempAsset.maxVertexPosition);

                BodyMeshAsset referenceBody = null;
                foreach (var b in bodyList) if (!b.maskOnly) { referenceBody = b; break; }
                if (bakeTuckDirections && referenceBody != null)
                {
                    EditorUtility.DisplayProgressBar("Body Mold Bindings", "Baking tuck directions...", 0.9f);
                    tempAsset.tuckDirections = BodyMoldBindingGenerator.GenerateTuckDirections(clothingRenderer, referenceBody.renderer, rot);
                    EditorUtility.ClearProgressBar();
                }
            }
            tempAsset.perBodyBindings = new BodyMoldBindings.BodyMeshBinding[bodyList.Count];

            if (bakeCreviceFactors)
            {
                EditorUtility.DisplayProgressBar("Body Mold Bindings", "Baking crevice dampening...", 0.95f);
                try
                {
                    var creviceBodies = new Mesh[bodyList.Count];
                    for (int i = 0; i < bodyList.Count; i++) creviceBodies[i] = bodyList[i].maskOnly ? null : bodyList[i].Mesh;
                    tempAsset.creviceFactors = BodyMoldBindingGenerator.GenerateClothingCreviceFactors(clothingRenderer.sharedMesh.vertexCount, creviceBodies, localIndicesPerBody, indicesPerBody, weightsPerBody, new BodyMoldBindingGenerator.CreviceSettings
                    {
                        maxDistance = creviceMaxDistance,
                        minHitDistance = creviceMinHitDistance,
                        rayCount = creviceRayCount,
                        smoothingPasses = creviceSmoothingPasses,
                        smoothingBias = creviceSmoothingBias,
                        remapCurve = creviceRemapCurve
                    });
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }
            }

            for (int i = 0; i < bodyList.Count; i++)
            {
                tempAsset.perBodyBindings[i] = new BodyMoldBindings.BodyMeshBinding
                {
                    mesh = bodyList[i].Mesh,
                    vertexBindingLocalIndices = localIndicesPerBody[i],
                    vertexBindingIndices = indicesPerBody[i],
                    vertexBindingWeights = weightsPerBody[i],
                    collisionTriangles = trisPerBody[i],
                    pushBackVertices = pushBackVerts[i],
                    maskedVertices = maskedVerts[i],
                    maskOnly = bodyList[i].maskOnly
                };
            }

            tempAsset.InitializeVertexConnections();
            tempAsset.BakeVertexWelding(weldMode, weldThreshold, weldUVChannel);

            // Store the settings used to generate these bindings so the window can be reopened later with the same targets/settings
            var generationSettings = new BodyMoldBindings.GenerationSettings
            {
                clothingRenderer = BodyMoldBindings.SceneRendererRef.Create(clothingRenderer),
                mainClothingMeshScreenRelativeTransitionHeight = mainClothingMeshScreenRelativeTransitionHeight,
                additionalClothingLODs = new BodyMoldBindings.GenerationSettings.LODEntry[additionalClothingLODs.Count],
                materials = materials.ToArray(),
                bindingShapeName = bindingShapeName,
                bindingShapeWeight = bindingShapeWeight,
                dynamicBoneWeights = dynamicBoneWeights,
                vertexIndexUVChannel = vertexIndexUVChannel,
                vertexIndexUVChannelElement = vertexIndexUVChannelElement,
                useUVsToFindClosestVertex = useUVsToFindClosestVertex,
                nearestVertexUVChannel = nearestVertexUVChannel,
                weldMode = weldMode,
                weldThreshold = weldThreshold,
                weldUVChannel = weldUVChannel,
                eulerOffset = eulerOffset,
                bodyMeshAssets = new BodyMoldBindings.GenerationSettings.BodyMeshEntry[bodyMeshAssets.Count],
                maskByDistanceToFirst = maskByDistanceToFirst,
                clothingVertexMaskName = clothingVertexMaskName,
                distanceBindingWeight = distanceBindingWeight,
                includeCollisionTriangles = includeCollisionTriangles,
                includePushBackVertices = includePushBackVertices,
                includeCoverageMask = includeCoverageMask,
                coverageMaxDistance = coverageMaxDistance,
                coverageRayCount = coverageRayCount,
                coverageIgnoreBodyOccludedRays = coverageIgnoreBodyOccludedRays,
                coverageSmoothingPasses = coverageSmoothingPasses,
                coverageSmoothingBias = coverageSmoothingBias,
                coverageTransferIslands = coverageTransferIslands,
                coverageOccluderInflate = coverageOccluderInflate,
                coverageIslandTransferMode = (int)coverageIslandTransferMode,
                coverageRemapCurve = coverageRemapCurve != null ? new AnimationCurve(coverageRemapCurve.keys) : null,
                coverageUseTransparency = coverageUseTransparency,
                coverageAlphaCutoff = coverageAlphaCutoff,
                coverageTransparencyTexture = coverageTransparencyTexture,
                bakeTuckDirections = bakeTuckDirections,
                bakeCreviceFactors = bakeCreviceFactors,
                creviceMaxDistance = creviceMaxDistance,
                creviceMinHitDistance = creviceMinHitDistance,
                creviceRayCount = creviceRayCount,
                creviceSmoothingPasses = creviceSmoothingPasses,
                creviceSmoothingBias = creviceSmoothingBias,
                creviceRemapCurve = creviceRemapCurve != null ? new AnimationCurve(creviceRemapCurve.keys) : null
            };
            for (int a = 0; a < additionalClothingLODs.Count; a++)
            {
                var lod = additionalClothingLODs[a];
                var settingsEntry = new BodyMoldBindings.GenerationSettings.LODEntry();
                settingsEntry.mesh = lod.mesh;
                settingsEntry.screenRelativeTransitionHeight = lod.screenRelativeTransitionHeight;
                if (a < additionalClothingLODRemaps.Count)
                {
                    settingsEntry.remapMaterials = additionalClothingLODRemaps[a].remapMaterials;
                    settingsEntry.materialIndices = additionalClothingLODRemaps[a].ParseMaterialIndices();
                }
                generationSettings.additionalClothingLODs[a] = settingsEntry;
            }
            for (int a = 0; a < bodyMeshAssets.Count; a++)
            {
                var body = bodyMeshAssets[a];
                generationSettings.bodyMeshAssets[a] = new BodyMoldBindings.GenerationSettings.BodyMeshEntry { renderer = BodyMoldBindings.SceneRendererRef.Create(body.renderer), maskOnly = body.maskOnly, weight = body.weight };
            }
            tempAsset.SetGenerationSettings(generationSettings);

            string defaultSaveDir = null;
            if (clothingRenderer != null && clothingRenderer.sharedMesh != null)
            {
                string meshPath = AssetDatabase.GetAssetPath(clothingRenderer.sharedMesh);
                if (!string.IsNullOrEmpty(meshPath))
                {
                    defaultSaveDir = System.IO.Path.GetDirectoryName(meshPath);
                }
            }

            // Save or update asset
            string path;
            if (editingAsset != null)
            {
                path = AssetDatabase.GetAssetPath(editingAsset);
            }
            else
            {
                path = EditorUtility.SaveFilePanelInProject("Save Bindings", clothingRenderer.name + "_Bindings", "asset", "Choose where to save the bindings asset", defaultSaveDir);
            }
            if (string.IsNullOrEmpty(path))
            {
                DestroyImmediate(tempAsset); 
                return;
            }
             
            if (tempAsset.LodCount > 0)
            {
                for (int a = 0; a < tempAsset.LodCount; a++) tempAsset.GetMeshLOD(a); // force generation of edited meshes before saving
            }

            // Check if asset already exists at this path
            var existingAssetAtPath = AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(path);

            if (existingAssetAtPath != null)
            {
                // Use reflection to copy all fields from tempAsset to existingAssetAtPath
                var type = typeof(BodyMoldBindings);
                var fields = type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                foreach (var field in fields)
                {
                    // Skip Unity internal fields
                    if (field.Name.StartsWith("m_") && field.DeclaringType == typeof(UnityEngine.Object)) 
                        continue;

                    var value = field.GetValue(tempAsset);
                    field.SetValue(existingAssetAtPath, value);
                }

                EditorUtility.SetDirty(existingAssetAtPath);
                DestroyImmediate(tempAsset);
                editingAsset = existingAssetAtPath;
                Selection.activeObject = existingAssetAtPath;
            }
            else
            {
                AssetDatabase.CreateAsset(tempAsset, path);
                editingAsset = tempAsset;
                Selection.activeObject = tempAsset;
            }

            AssetDatabase.SaveAssets();
            if (batchMode)
            {
                batchSucceeded = true;
                return;
            }
            EditorUtility.FocusProjectWindow();

            EditorUtility.DisplayDialog("Success", "Bindings generated and saved.", "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            if (!batchMode) EditorUtility.DisplayDialog("Error", ex.Message, "OK");
        }
    }
}
#endif
