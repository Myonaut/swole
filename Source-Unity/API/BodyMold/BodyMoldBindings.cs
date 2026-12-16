using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

using UnityEngine;

using Unity.Mathematics;
using Unity.Collections.LowLevel.Unsafe;

using Swole.Morphing;
using Swole.DataStructures;

namespace Swole.API.Unity
{
    [CreateAssetMenu(menuName = "Swole/Body Mold Bindings", fileName = "BodyMoldBindings")]
    public class BodyMoldBindings : ScriptableObject, IDisposable
    {
        [Serializable]
        public class GeneratedMeshLOD
        {
#if !UNITY_EDITOR
            [NonSerialized]
#endif
            public Mesh originalMesh;

            public MeshLOD meshLod;

            [Tooltip("If true, this LOD's material slots are built from materialIndices instead of using the main renderer's materials directly.")]
            public bool remapMaterials;
            [Tooltip("Indices into the main renderer's material slots, in the order they should be assigned to this LOD's submeshes. Omitted indices are ignored for this LOD.")]
            public int[] materialIndices;

#if UNITY_EDITOR
            [SerializeField]
            protected string originalMeshHash;
                        [SerializeField]
                        protected string sourceContentHash;
                        [NonSerialized]
                        private bool checkedThisSession;
#endif

#if UNITY_EDITOR
            public void RegenerateMesh(GeneratedMeshLOD highestDetailMesh, BodyMoldBindings bindings)
            {
                if (originalMesh == null) return; 

                meshLod.mesh = Instantiate(originalMesh);
                meshLod.mesh.name = originalMesh.name + "_MoldEdited";

                var rotOffset = Quaternion.Euler(bindings.eulerOffset);
                var vertices = meshLod.mesh.vertices;
                var normals = meshLod.mesh.normals;
                var tangents = meshLod.mesh.tangents;
                var indexUVs = meshLod.mesh.GetUVsByChannelV4(bindings.vertexIndexUVChannel);
                if (indexUVs == null || indexUVs.Length != vertices.Length)
                {
                    indexUVs = new Vector4[vertices.Length];
                    for (int a = 0; a < indexUVs.Length; a++)
                    {
                        indexUVs[a] = Vector4.zero;
                    }
                }

                if (ReferenceEquals(highestDetailMesh, this))
                {
                    switch (bindings.vertexIndexUVChannelElement)
                    {
                        case RGBAChannel.R:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.x = i;
                                    indexUVs[i] = c; 
                                }
                            }
                            break;

                        case RGBAChannel.G:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.y = i;
                                    indexUVs[i] = c;
                                }
                            }
                            break;

                        case RGBAChannel.B:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.z = i;
                                    indexUVs[i] = c;
                                }
                            }
                            break;

                        case RGBAChannel.A:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.w = i;
                                    indexUVs[i] = c;
                                }
                            }
                            break;
                    }
                }
                else
                {
                    int[] nearestVertices = new int[meshLod.mesh.vertexCount];
                    if (bindings.useUVsToFindClosestVertex)
                    {
                        var baseUV = highestDetailMesh.originalMesh.GetUVsByChannelAsList((int)bindings.nearestVertexUVChannel);
                        var lodUV = meshLod.mesh.GetUVsByChannelAsList((int)bindings.nearestVertexUVChannel);
                        MeshDataTools.FindClosestVerticesUV(lodUV, baseUV, nearestVertices);
                    }
                    else
                    {
                        var baseV = highestDetailMesh.originalMesh.vertices;
                        var lodV = originalMesh.vertices;
                        MeshDataTools.FindClosestVertices(lodV, baseV, nearestVertices);
                    }

                    switch (bindings.vertexIndexUVChannelElement)
                    {
                        case RGBAChannel.R:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.x = nearestVertices[i];
                                    indexUVs[i] = c;
                                }
                            }
                            break;

                        case RGBAChannel.G:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.y = nearestVertices[i];
                                    indexUVs[i] = c;
                                }
                            }
                            break;

                        case RGBAChannel.B:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.z = nearestVertices[i];
                                    indexUVs[i] = c;
                                }
                            }
                            break;

                        case RGBAChannel.A:
                            {
                                for (int i = 0; i < indexUVs.Length; i++)
                                {
                                    var c = indexUVs[i];
                                    c.w = nearestVertices[i];
                                    indexUVs[i] = c;
                                }
                            }
                            break;
                    }
                }

                meshLod.mesh.SetUVs((int)bindings.vertexIndexUVChannel, indexUVs);

                var blendShapes = meshLod.mesh.GetBlendShapes();
                bool hasBlendShapes = blendShapes.Count > 0;

                bool hasNormals = normals != null && normals.Length == vertices.Length;
                bool hasTangents = tangents != null && tangents.Length == vertices.Length;

                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i] = rotOffset * vertices[i];

                    if (hasNormals)
                    {
                        normals[i] = Vector3.Normalize(rotOffset * normals[i]);
                    }

                    if (hasTangents)
                    {
                        var tangent = tangents[i];
                        var tangentVec3 = new Vector3(tangent.x, tangent.y, tangent.z);
                        tangentVec3 = Vector3.Normalize(rotOffset * tangentVec3);
                        tangents[i] = new Vector4(tangentVec3.x, tangentVec3.y, tangentVec3.z, tangent.w);
                    }

                    if (hasBlendShapes)
                    {
                        foreach (var shape in blendShapes)
                        {
                            if (shape.frames == null) continue;
                            foreach (var frame in shape.frames)
                            {
                                frame.deltaVertices[i] = rotOffset * frame.deltaVertices[i];
                                frame.deltaNormals[i] = rotOffset * frame.deltaNormals[i];
                                frame.deltaTangents[i] = rotOffset * frame.deltaTangents[i];
                            }
                        }
                    }
                }

                meshLod.mesh.vertices = vertices;

                if (hasNormals)
                {
                    meshLod.mesh.normals = normals;
                }
                else
                {
                    meshLod.mesh.RecalculateNormals();
                }

                if (hasTangents)
                {
                    meshLod.mesh.tangents = tangents;
                }
                else if (hasNormals)
                {
                    meshLod.mesh.RecalculateTangents();
                }

                if (hasBlendShapes)
                {
                    meshLod.mesh.ClearBlendShapes();
                    foreach (var shape in blendShapes) shape.AddToMesh(meshLod.mesh, false);
                }

                meshLod.mesh.UploadMeshData(false);

                if (Application.isPlaying)
                {
                    // never write assets (and trigger an asset database refresh/reload) mid gameplay; keep the in-memory mesh instead
                    regeneratedInPlayMode = true;
                    return;
                }

                UnityEditor.AssetDatabase.DisallowAutoRefresh();
                try
                {
                string assetDir = UnityEditor.AssetDatabase.GetAssetPath(originalMesh);
                assetDir = Path.GetDirectoryName(assetDir);
                string assetPath = Path.Combine(assetDir, meshLod.mesh.name + ".asset");
                                Mesh existingAsset = null;
                /*int j = 0;
                while (UnityEditor.AssetDatabase.AssetPathExists(assetPath))
                {
                    j++;
                    assetPath = Path.Combine(assetDir, meshLod.mesh.name + "_" + j + ".asset");
                }*/
#if UNITY_6000_0_OR_NEWER
                if (UnityEditor.AssetDatabase.AssetPathExists(assetPath))
#else
                if (UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
#endif
                {
                    // overwritten in place below so the asset keeps its GUID (deleting it would break every reference to the old mesh)
                    existingAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
                } 

                if (existingAsset != null)
                                {
                                    meshLod.mesh.CopyMeshInto(existingAsset);
                                    UnityEngine.Object.DestroyImmediate(meshLod.mesh);
                                    meshLod.mesh = existingAsset;
                                    UnityEditor.EditorUtility.SetDirty(existingAsset);
                                }
                                else
                                {
                                    UnityEditor.AssetDatabase.CreateAsset(meshLod.mesh, assetPath);
                                }
                var origPath = UnityEditor.AssetDatabase.GetAssetPath(originalMesh);
                originalMeshHash = UnityEditor.AssetDatabase.GetAssetDependencyHash(origPath).ToString();
                                sourceContentHash = ComputeSourceContentHash(bindings).ToString();
                                checkedThisSession = true;

                UnityEditor.EditorUtility.SetDirty(bindings);
                UnityEditor.AssetDatabase.SaveAssets(); 
                }
                finally
                {
                    UnityEditor.AssetDatabase.AllowAutoRefresh();
                }
            }

            [NonSerialized]
            private bool regeneratedInPlayMode;

            /// <summary>Hash of everything the generated mesh is derived from. Unlike the asset database dependency hash (which changes on any reimport, importer/Unity version change or material/texture dependency change), this only changes when the source mesh data or generation settings really change.</summary>
            private Hash128 ComputeSourceContentHash(BodyMoldBindings bindings)
            {
                var hash = new Hash128();
                if (originalMesh == null) return hash;

                hash.Append(originalMesh.vertexCount);
                hash.Append(originalMesh.vertices);
                hash.Append(originalMesh.triangles);
                hash.Append(originalMesh.subMeshCount);
                var colors = originalMesh.colors32;
                if (colors != null && colors.Length > 0) hash.Append(colors);
                hash.Append($"{bindings.eulerOffset}|{bindings.vertexIndexUVChannel}|{bindings.vertexIndexUVChannelElement}|{bindings.useUVsToFindClosestVertex}|{bindings.nearestVertexUVChannel}");
                return hash;
            }
#endif

            public Mesh GetMesh(BodyMoldBindings bindings)
            {
#if UNITY_EDITOR
                if (originalMesh != null && !(Application.isPlaying && regeneratedInPlayMode && meshLod.mesh != null) && !(checkedThisSession && meshLod.mesh != null))
                {
                    bool flag = meshLod.mesh == null || (string.IsNullOrWhiteSpace(originalMeshHash) && string.IsNullOrWhiteSpace(sourceContentHash));
                    if (!flag)
                    {
                        var currentHash = ComputeSourceContentHash(bindings).ToString();
                        if (string.IsNullOrWhiteSpace(sourceContentHash))
                        {
                            // generated before content hashing existed: adopt the current state instead of regenerating
                            sourceContentHash = currentHash;
                            if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(bindings);
                        }
                        else
                        {
                            flag = currentHash != sourceContentHash;
                        }
                    }
                    checkedThisSession = true;

                    if (flag)
                    {
                        Debug.Log($"REGENERATING MESH {originalMesh.name} FOR {bindings.name}"); 
                        RegenerateMesh(bindings.GetGeneratedMesh(0), bindings);  
                    }
                }
#endif

                return meshLod.mesh;
            }
        }

        [SerializeField]
        public UVChannelURP vertexIndexUVChannel = UVChannelURP.UV3;
        [SerializeField]
        public RGBAChannel vertexIndexUVChannelElement = RGBAChannel.R;
        [SerializeField]
        public bool useUVsToFindClosestVertex = true;
        [SerializeField]
        public UVChannelURP nearestVertexUVChannel = UVChannelURP.UV0;

        [SerializeField]
        protected GeneratedMeshLOD[] meshLods;
        public int LodCount => meshLods != null ? meshLods.Length : 0;
        public void SetGeneratedMeshes(GeneratedMeshLOD[] lods)
        {
            meshLods = lods;
        }
        public GeneratedMeshLOD GetGeneratedMesh(int lod)
        {
            if (meshLods == null || meshLods.Length <= 0 || lod < 0 || lod >= meshLods.Length) return null;
            return meshLods[lod];
        }
        public Mesh GetMesh(int lod)
        {
            var generatedMesh = GetGeneratedMesh(lod);
            if (generatedMesh == null) return null;

            return generatedMesh.GetMesh(this);
        }
        public Mesh GetMesh() => GetMesh(0);

        /// <summary>Makes sure every LOD's generated mesh asset exists and is up to date (regenerating if needed). Call in edit mode.</summary>
        public void EnsureGenerated()
        {
            for (int a = 0; a < LodCount; a++) GetMesh(a);
        }

#if UNITY_EDITOR
        [SerializeField, Tooltip("When toggled on, finds every BodyMoldBindings and MeshBindingData asset in the project and pre-generates/validates their meshes so nothing regenerates mid gameplay. Resets itself.")]
        protected bool pregenerateAllBindingAssets;

        protected void OnValidate()
        {
            if (!pregenerateAllBindingAssets) return;

            pregenerateAllBindingAssets = false;
            if (!Application.isPlaying) UnityEditor.EditorApplication.delayCall += PregenerateAllBindingAssets;
        }

        public static void PregenerateAllBindingAssets()
        {
            if (Application.isPlaying) return;

            UnityEditor.AssetDatabase.DisallowAutoRefresh();
            try
            {
                foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:BodyMoldBindings"))
                {
                    var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<BodyMoldBindings>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                    if (asset != null) asset.EnsureGenerated();
                }
                foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:MeshBindingData"))
                {
                    var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<MeshBindingData>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                    if (asset != null) asset.EnsureGenerated();
                }
            }
            finally
            {
                UnityEditor.AssetDatabase.AllowAutoRefresh();
            }

            UnityEditor.AssetDatabase.SaveAssets();
            Debug.Log("Pre-generated binding assets.");
        }
#endif
        public MeshLOD GetMeshLOD(int lod)
        {
            var generatedMesh = GetGeneratedMesh(lod);
            if (generatedMesh == null) return default;

            var meshLod = generatedMesh.meshLod;
            meshLod.mesh = generatedMesh.GetMesh(this);
            return meshLod;
        }

        [SerializeField]
        protected Material[] materials;
        public void SetMaterials(Material[] mats) => materials = mats;
        public Material[] GetMaterials() => materials;

        /// <summary>
        /// Builds the material array for a LOD from the main renderer's materials when that LOD has material remapping enabled. Returns false if the LOD uses the main materials as-is.
        /// </summary>
        public bool TryGetRemappedLODMaterials(int lod, Material[] mainMaterials, out Material[] lodMaterials)
        {
            lodMaterials = null;
            var generatedMesh = GetGeneratedMesh(lod);
            if (generatedMesh == null || !generatedMesh.remapMaterials || generatedMesh.materialIndices == null || mainMaterials == null) return false;

            var remapped = new List<Material>(generatedMesh.materialIndices.Length);
            foreach (var index in generatedMesh.materialIndices) if (index >= 0 && index < mainMaterials.Length) remapped.Add(mainMaterials[index]);
            lodMaterials = remapped.ToArray();
            return true;
        }

        /// <summary>
        /// Stores the original inputs/settings used by the Body Mold Binding Generator editor window, so that
        /// the window can be reopened later with the same targets and settings to regenerate this asset.
        /// This data is only relevant/serialized in the editor and has no effect on runtime behaviour.
        /// </summary>
        /// <summary>
        /// A reference to a SkinnedMeshRenderer that lives in a scene rather than as a project asset. Since scene
        /// object references stored on a project asset are unreliable (Unity will report a "type mismatch" in the
        /// inspector, and the reference can silently break), this also stores the referenced GameObject's instance ID
        /// and name so that, if the direct reference is ever null, the object can be relocated in the currently open
        /// scene(s) as a fallback (instance ID first, then name).
        /// </summary>
        [Serializable]
        public class SceneRendererRef
        {
#if UNITY_EDITOR
            [SerializeField]
#endif
            protected SkinnedMeshRenderer renderer;
#if UNITY_EDITOR
            [SerializeField]
#endif
            protected int instanceID;
#if UNITY_EDITOR
            [SerializeField]
#endif
            protected string objectName;
#if UNITY_EDITOR
            [SerializeField]
#endif
            protected string scenePath;
#if UNITY_EDITOR
            [SerializeField]
#endif
            protected string hierarchyPath;

#if UNITY_EDITOR
            public string ScenePath => scenePath;
            public string ObjectName => objectName;

            private static string GetHierarchyPath(Transform t)
            {
                string path = t.name;
                for (t = t.parent; t != null; t = t.parent) path = t.name + "/" + path;
                return path;
            }

            /// <summary>Like <see cref="Resolve"/>, but if the object can't be found and its scene is known but not loaded, opens that scene (asking to save modified scenes first) and tries again.</summary>
            public SkinnedMeshRenderer ResolveOpeningScene()
            {
                var found = Resolve();
                if (found != null || string.IsNullOrEmpty(scenePath)) return found;

                var scene = UnityEditor.SceneManagement.EditorSceneManager.GetSceneByPath(scenePath);
                if (!scene.isLoaded)
                {
                    if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return null;
                    UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
                }
                return Resolve();
            }

            public static SceneRendererRef Create(SkinnedMeshRenderer renderer)
            {
                if (renderer == null) return null;
                return new SceneRendererRef
                {
                    renderer = renderer,
                    instanceID = renderer.gameObject.GetInstanceID(),
                    objectName = renderer.gameObject.name,
                    scenePath = renderer.gameObject.scene.path,
                    hierarchyPath = GetHierarchyPath(renderer.transform)
                };
            }

            /// <summary>
            /// Returns the referenced renderer. Only if the stored reference is null does this fall back to
            /// searching the currently open scene(s) for a matching GameObject, first by instance ID then by name.
            /// </summary>
            public SkinnedMeshRenderer Resolve()
            {
                if (renderer != null) return renderer;

                if (instanceID == 0 && string.IsNullOrEmpty(objectName)) return null;

                var allRenderers = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);

                if (instanceID != 0)
                {
                    foreach (var r in allRenderers)
                    {
                        if (r != null && r.gameObject.GetInstanceID() == instanceID)
                        {
                            renderer = r;
                            return renderer;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(hierarchyPath))
                {
                    foreach (var r in allRenderers)
                    {
                        if (r != null && GetHierarchyPath(r.transform) == hierarchyPath && (string.IsNullOrEmpty(scenePath) || r.gameObject.scene.path == scenePath))
                        {
                            renderer = r;
                            return renderer;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(objectName))
                {
                    foreach (var r in allRenderers)
                    {
                        if (r != null && r.gameObject.name == objectName)
                        {
                            renderer = r;
                            return renderer;
                        }
                    }
                }

                return null;
            }
#endif
        }

        [Serializable]
        public class GenerationSettings
        {
            [Serializable]
            public class LODEntry
            {
#if UNITY_EDITOR
                [SerializeField]
#endif
                public Mesh mesh;
#if UNITY_EDITOR
                [SerializeField]
#endif
                public float screenRelativeTransitionHeight;
#if UNITY_EDITOR
                [SerializeField]
#endif
                public bool remapMaterials;
#if UNITY_EDITOR
                [SerializeField]
#endif
                public int[] materialIndices;
            }

            [Serializable]
            public class BodyMeshEntry
            {
#if UNITY_EDITOR
                [SerializeField]
#endif
                public SceneRendererRef renderer;
#if UNITY_EDITOR
                [SerializeField]
#endif
                public bool maskOnly;
#if UNITY_EDITOR
                [SerializeField]
#endif
                public float weight;
            }

#if UNITY_EDITOR
            [SerializeField]
#endif
            public SceneRendererRef clothingRenderer;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float mainClothingMeshScreenRelativeTransitionHeight;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public LODEntry[] additionalClothingLODs;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Material[] materials;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public string bindingShapeName;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float bindingShapeWeight;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool dynamicBoneWeights;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public UVChannelURP vertexIndexUVChannel;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public RGBAChannel vertexIndexUVChannelElement;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool useUVsToFindClosestVertex;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public UVChannelURP nearestVertexUVChannel;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public MeshDataTools.BindingWeldMode weldMode = MeshDataTools.BindingWeldMode.Position;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float weldThreshold = MeshDataTools.DefaultBindingWeldThreshold;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public UVChannelURP weldUVChannel = UVChannelURP.UV0;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Vector3 eulerOffset;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public BodyMeshEntry[] bodyMeshAssets;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool maskByDistanceToFirst;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public string clothingVertexMaskName;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float distanceBindingWeight;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool includeCollisionTriangles;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool includePushBackVertices;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool includeCoverageMask;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float coverageMaxDistance = 0.15f;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public int coverageRayCount = 64;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool coverageIgnoreBodyOccludedRays = true;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public int coverageSmoothingPasses = 4;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float coverageSmoothingBias;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool coverageTransferIslands;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float coverageOccluderInflate;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public int coverageIslandTransferMode; // BodyMoldBindingGenerator.IslandMaskTransferMode
#if UNITY_EDITOR
            [SerializeField]
#endif
            public AnimationCurve coverageRemapCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool coverageUseTransparency;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float coverageAlphaCutoff = 0.5f;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Texture coverageTransparencyTexture;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool bakeTuckDirections = true;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public bool bakeCreviceFactors;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float creviceMaxDistance = 0.08f;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float creviceMinHitDistance = 0.004f;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public int creviceRayCount = 48;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public int creviceSmoothingPasses = 3;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float creviceSmoothingBias;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public AnimationCurve creviceRemapCurve;
        }

#if UNITY_EDITOR
        [SerializeField]
#endif
        protected GenerationSettings generationSettings;
        public GenerationSettings GetGenerationSettings() => generationSettings;
        public void SetGenerationSettings(GenerationSettings settings)
        {
            generationSettings = settings;
            lastGenerationDate = System.DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
        }

#if UNITY_EDITOR
        [SerializeField]
#endif
        protected string lastGenerationDate;
        /// <summary>Returns the local time this binding was last generated, or null if it was never recorded or is invalid.</summary>
        public System.DateTime? GetLastGenerationDate()
        {
            if (string.IsNullOrEmpty(lastGenerationDate)) return null;
            if (System.DateTime.TryParse(lastGenerationDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var date)) return date.ToLocalTime();
            return null;
        }

        public bool dynamicBoneWeights;
        public Vector3 eulerOffset; 

        [Header("Tucking"), Tooltip("Minimum vertex position (bind space) baked by the generator. Used to skip tucks between meshes that aren't close together.")]
        public Vector3 minVertexPosition;
        [Tooltip("Maximum vertex position (bind space) baked by the generator. Used to skip tucks between meshes that aren't close together.")]
        public Vector3 maxVertexPosition;
        [HideInInspector, Tooltip("Per clothing vertex unit direction (bind space) pointing toward the closest reference body face. Used as the tuck direction.")]
        public Vector3[] tuckDirections;
        public bool HasVertexBounds => maxVertexPosition.x > minVertexPosition.x || maxVertexPosition.y > minVertexPosition.y || maxVertexPosition.z > minVertexPosition.z;
        public bool HasTuckDirections => tuckDirections != null && tuckDirections.Length > 0;

        [HideInInspector, Tooltip("Per clothing vertex 0-1 crevice factor (how deep in a body fold the bound body surface is). Dampens collision/depenetration response to stop spiking in creases.")]
        public float[] creviceFactors;
        public bool HasCreviceFactors => creviceFactors != null && creviceFactors.Length > 0;

        [NonSerialized]
        private ComputeBuffer creviceFactorsBuffer;
        /// <summary>Per vertex crevice factor buffer (float). Zero filled if nothing was baked.</summary>
        public ComputeBuffer CreviceFactorsBuffer
        {
            get
            {
                if (creviceFactorsBuffer == null)
                {
                    TrackDisposables();
                    var mesh = GetMesh(0);
                    float[] values = creviceFactors;
                    if (values == null || values.Length != mesh.vertexCount) values = new float[Mathf.Max(1, mesh.vertexCount)];
                    creviceFactorsBuffer = new ComputeBuffer(values.Length, sizeof(float), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    creviceFactorsBuffer.SetData(values);
                }

                return creviceFactorsBuffer;
            }
        }

        [NonSerialized]
        private ComputeBuffer tuckDirectionsBuffer;
        /// <summary>Per vertex tuck direction buffer (float3). Falls back to inverted base normals if no directions were baked.</summary>
        public ComputeBuffer TuckDirectionsBuffer
        {
            get
            {
                if (tuckDirectionsBuffer == null)
                {
                    TrackDisposables();
                    var mesh = GetMesh(0);
                    Vector3[] dirs = tuckDirections;
                    if (dirs == null || dirs.Length != mesh.vertexCount)
                    {
                        var normals = mesh.normals;
                        dirs = new Vector3[mesh.vertexCount];
                        for (int a = 0; a < dirs.Length; a++) dirs[a] = normals == null || a >= normals.Length ? Vector3.zero : -normals[a];
                    }
                    tuckDirectionsBuffer = new ComputeBuffer(dirs.Length, UnsafeUtility.SizeOf(typeof(float3)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    tuckDirectionsBuffer.SetData(dirs);
                }

                return tuckDirectionsBuffer;
            }
        }

        /// <summary>Recomputes the min/max vertex positions from the base clothing mesh.</summary>
        public void RecalculateVertexBounds()
        {
            var mesh = GetMesh(0);
            if (mesh == null) return;
            TuckUtils.CalculateBounds(mesh.vertices, out minVertexPosition, out maxVertexPosition);
        }

        public BodyMeshBinding[] perBodyBindings;

        [NonSerialized]
        protected BoneWeight8Float[] boneWeights;
        public bool BoneWeightsAreInitialized => boneWeights != null && boneWeights.Length > 0;
        public void InitializeBoneWeights()
        {
            if (BoneWeightsAreInitialized) return;

            var mesh = GetMesh(0);
            boneWeights = new BoneWeight8Float[mesh.vertexCount];

            var _boneCounts = mesh.GetBonesPerVertex();
            var _boneWeights = mesh.GetAllBoneWeights();
            int i = 0;
            for (int a = 0; a < _boneCounts.Length; a++)
            {
                int count = _boneCounts[a];

                BoneWeight8Float customBW = new BoneWeight8Float();

                for (int b = 0; b < math.min(8, count); b++)
                {

                    BoneWeight1 bw = _boneWeights[b + i];

                    customBW = customBW.Modify(b, bw.boneIndex, bw.weight); 

                }

                boneWeights[a] = customBW;

                i += count;
            }
            _boneCounts.Dispose();
            _boneWeights.Dispose();
        }
        [NonSerialized]
        private ComputeBuffer boneWeightsBuffer;
        public ComputeBuffer BoneWeightsBuffer
        {
            get
            {
                if (boneWeightsBuffer == null)
                {
                    InitializeBoneWeights();
                    TrackDisposables();
                    boneWeightsBuffer = new ComputeBuffer(boneWeights.Length, UnsafeUtility.SizeOf(typeof(BoneWeight8Float)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    boneWeightsBuffer.SetData(boneWeights);
                }

                return boneWeightsBuffer;
            }
        }

        [NonSerialized]
        private ComputeBuffer trianglesBuffer;
        public ComputeBuffer TrianglesBuffer
        {
            get
            {
                if (trianglesBuffer == null)
                {
                    TrackDisposables();
                    var mesh = GetMesh(0);
                    var triangles = mesh.triangles;
                    trianglesBuffer = new ComputeBuffer(triangles.Length, UnsafeUtility.SizeOf(typeof(int)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    trianglesBuffer.SetData(triangles); 
                }

                return trianglesBuffer;
            }
        }

        [NonSerialized]
        private ComputeBuffer vertexColorsBuffer;
        public ComputeBuffer VertexColorsBuffer
        {
            get
            {
                if (vertexColorsBuffer == null)
                {
                    TrackDisposables();
                    var mesh = GetMesh(0);
                    var vColors = mesh.colors;
                    if (vColors == null || vColors.Length <= 0)
                    {
                        vColors = new Color[mesh.vertexCount];
                        for (int a = 0; a < vColors.Length; a++)
                        {
                            vColors[a] = Color.white;
                        }
                    }
                    vertexColorsBuffer = new ComputeBuffer(vColors.Length, UnsafeUtility.SizeOf(typeof(float4)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    vertexColorsBuffer.SetData(vColors); 
                }

                return vertexColorsBuffer;
            }
        }

        [NonSerialized]
        private ComputeBuffer vertexDataBuffer;
        public ComputeBuffer VertexDataBuffer
        {
            get
            {
                if (vertexDataBuffer == null)
                {
                    TrackDisposables();
                    var mesh = GetMesh(0);
                    var vertices = mesh.vertices;
                    var normals = mesh.normals;
                    var tangents = mesh.tangents;
                    var vertexData = new MeshVertexData[mesh.vertexCount];
                    for (int a = 0; a < vertexData.Length; a++)
                    {
                        vertexData[a] = new MeshVertexData
                        {
                            position = vertices[a],
                            normal = normals == null || a >= normals.Length ? Vector3.zero : normals[a],
                            tangent = tangents == null || a >= tangents.Length ? Vector4.zero : tangents[a]
                        };
                    }
                    vertexDataBuffer = new ComputeBuffer(vertexData.Length, UnsafeUtility.SizeOf(typeof(MeshVertexData)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    vertexDataBuffer.SetData(vertexData);
                }

                return vertexDataBuffer;
            }
        }

        [HideInInspector]
        public MeshDataTools.WeightedVertexConnection[] vertexConnections;
        [HideInInspector]
        public int[] vertexConnectionCounts;
        [HideInInspector]
        public int[] vertexConnectionStartIndices;
        public bool VertexConnectionsAreInitialized => vertexConnections != null && vertexConnections.Length > 0;
        public void InitializeVertexConnections()
        {
            if (VertexConnectionsAreInitialized) return;

            var vertexConnections = new List<MeshDataTools.WeightedVertexConnection>();
            var vertexConnectionCounts = new List<int>();
            var vertexConnectionStartIndices = new List<int>();

            var mesh = GetMesh(0);
            var vertices = mesh.vertices;
            var arrays = MeshDataTools.GetDistanceWeightedVertexConnections(mesh.triangles, vertices, MeshDataTools.WeldVertices(vertices));

            int vertexConnectionIndex = 0;
            for (int a = 0; a < arrays.Length; a++)
            {
                var connections = arrays[a];

                vertexConnectionStartIndices.Add(vertexConnectionIndex);
                int connectionCount = connections.Length;
                vertexConnectionCounts.Add(connectionCount);
                for (int b = 0; b < connections.Length; b++)
                {
                    var connection = connections[b];
                    vertexConnections.Add(connection);
                }

                vertexConnectionIndex = vertexConnectionIndex + connectionCount;
            }

            this.vertexConnections = vertexConnections.ToArray();
            this.vertexConnectionCounts = vertexConnectionCounts.ToArray();
            this.vertexConnectionStartIndices = vertexConnectionStartIndices.ToArray();
        }

        [NonSerialized]
        private ComputeBuffer vertexConnectionsBuffer;
        [NonSerialized]
        private ComputeBuffer vertexConnectionCountsBuffer;
        [NonSerialized]
        private ComputeBuffer vertexConnectionStartIndicesBuffer;

        public ComputeBuffer VertexConnectionsBuffer
        {
            get
            {
                if (vertexConnectionsBuffer == null)
                {
                    TrackDisposables();
                    if (!VertexConnectionsAreInitialized) InitializeVertexConnections();
                    vertexConnectionsBuffer = new ComputeBuffer(vertexConnections.Length, UnsafeUtility.SizeOf(typeof(MeshDataTools.WeightedVertexConnection)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    vertexConnectionsBuffer.SetData(vertexConnections);
                }

                return vertexConnectionsBuffer;
            }
        }

        public ComputeBuffer VertexConnectionCountsBuffer
        {
            get
            {
                if (vertexConnectionCountsBuffer == null)
                {
                    TrackDisposables();
                    if (!VertexConnectionsAreInitialized) InitializeVertexConnections();
                    vertexConnectionCountsBuffer = new ComputeBuffer(vertexConnectionCounts.Length, UnsafeUtility.SizeOf(typeof(int)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    vertexConnectionCountsBuffer.SetData(vertexConnectionCounts);
                }

                return vertexConnectionCountsBuffer;
            }
        }

        public ComputeBuffer VertexConnectionStartIndicesBuffer
        {
            get
            {
                if (vertexConnectionStartIndicesBuffer == null)
                {
                    TrackDisposables();
                    if (!VertexConnectionsAreInitialized) InitializeVertexConnections();
                    vertexConnectionStartIndicesBuffer = new ComputeBuffer(vertexConnectionStartIndices.Length, UnsafeUtility.SizeOf(typeof(int)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    vertexConnectionStartIndicesBuffer.SetData(vertexConnectionStartIndices);
                }

                return vertexConnectionStartIndicesBuffer;
            }
        }

        /// <summary>Baked per vertex weld map (index of the first vertex in each weld group). Only generated at bake time.</summary>
        [HideInInspector]
        public uint[] vertexWeld;
        public bool VertexWeldingIsInitialized => vertexWeld != null && vertexWeld.Length > 0;
        public void BakeVertexWelding(MeshDataTools.BindingWeldMode weldMode, float weldThreshold, UVChannelURP weldUVChannel)
        {
            var mesh = GetMesh(0);
            int vertexCount = mesh.vertexCount;
            var weld = MeshDataTools.GetBindingWeldGroups(mesh, weldMode, weldThreshold, weldUVChannel);
            var vertexWeld = new uint[vertexCount];

            for (int a = 0; a < vertexWeld.Length; a++)
            {
                vertexWeld[a] = weld != null ? (uint)weld[a].firstIndex : (uint)a;
            }

            this.vertexWeld = vertexWeld; 
        }

        [NonSerialized]
        private ComputeBuffer vertexWeldBuffer;

        public ComputeBuffer VertexWeldBuffer
        {
            get
            {
                if (vertexWeldBuffer == null)
                {
                    TrackDisposables();
                    if (!VertexWeldingIsInitialized)
                    {
                        // never weld at runtime; unbaked assets use an identity map until regenerated
                        Debug.LogWarning($"[BodyMoldBindings] '{name}' has no baked vertex weld data. Regenerate the bindings to bake it.");
                        int count = GetMesh(0).vertexCount;
                        vertexWeld = new uint[count];
                        for (int a = 0; a < count; a++) vertexWeld[a] = (uint)a;
                    }
                    vertexWeldBuffer = new ComputeBuffer(vertexWeld.Length, UnsafeUtility.SizeOf(typeof(uint)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                    vertexWeldBuffer.SetData(vertexWeld);
                }

                return vertexWeldBuffer;
            }
        }

        [NonSerialized]
        private bool trackingDisposables = false;
        public void TrackDisposables()
        {
            if (trackingDisposables) return;

            trackingDisposables = true;
            PersistentJobDataTracker.Track(this);
        }
        public void UntrackDisposables()
        {
            if (!trackingDisposables) return;

            trackingDisposables = false;
            PersistentJobDataTracker.Untrack(this);
        }

        public void Dispose()
        {
            if (boneWeightsBuffer != null)
            {
                boneWeightsBuffer.Dispose();
                boneWeightsBuffer = null;
            }

            if (trianglesBuffer != null)
            {
                trianglesBuffer.Dispose();
                trianglesBuffer = null; 
            }

            if (vertexColorsBuffer != null)
            {
                vertexColorsBuffer.Dispose();
                vertexColorsBuffer = null; 
            }

            if (vertexDataBuffer != null)
            {
                vertexDataBuffer.Dispose();
                vertexDataBuffer = null;
            }         

            if (vertexConnectionsBuffer != null)
            {
                vertexConnectionsBuffer.Dispose();
                vertexConnectionsBuffer = null;
            }

            if (vertexConnectionCountsBuffer != null)
            {
                vertexConnectionCountsBuffer.Dispose();
                vertexConnectionCountsBuffer = null;
            }

            if (vertexConnectionStartIndicesBuffer != null)
            {
                vertexConnectionStartIndicesBuffer.Dispose();
                vertexConnectionStartIndicesBuffer = null;
            }

            if (vertexWeldBuffer != null)
            {
                vertexWeldBuffer.Dispose();
                vertexWeldBuffer = null;
            }

            if (creviceFactorsBuffer != null)
            {
                creviceFactorsBuffer.Dispose();
                creviceFactorsBuffer = null;
            }
            if (tuckDirectionsBuffer != null)
            {
                tuckDirectionsBuffer.Dispose();
                tuckDirectionsBuffer = null;
            }

            if (perBodyBindings != null)
            {
                foreach (var binding in perBodyBindings) binding.Dispose();
            }
        }

        [Serializable]
        public class BodyMeshBinding : IDisposable
        {

            public Mesh mesh;
            public string fallbackMeshName;
            public string FallbackMeshName => string.IsNullOrWhiteSpace(fallbackMeshName) ? (mesh == null ? string.Empty : mesh.name) : fallbackMeshName;

            public bool maskOnly;

            //[HideInInspector]
            public int[] vertexBindingLocalIndices;
            //[HideInInspector]
            public int4[] vertexBindingIndices;
            //[HideInInspector]
            public float4[] vertexBindingWeights;
            [HideInInspector]
            public Triangles32[] collisionTriangles;
            [HideInInspector]
            public PushBackVertex[] pushBackVertices;
            [HideInInspector]
            public MaskedVertex[] maskedVertices;


            public int BindingMaskLength => vertexBindingLocalIndices != null ? vertexBindingIndices.Length : 0;

            public int PushBackVerticesCount => pushBackVertices != null ? pushBackVertices.Length : 0;
            public bool HasPushBackVertices => PushBackVerticesCount > 0;

            public int MaskedVerticesCount => maskedVertices != null ? maskedVertices.Length : 0;
            public bool HasMaskedVertices => MaskedVerticesCount > 0;

            [NonSerialized]
            private bool trackingDisposables = false; 
            public void TrackDisposables()
            {
                if (trackingDisposables) return;

                trackingDisposables = true;
                PersistentJobDataTracker.Track(this);
            }
            public void UntrackDisposables()
            {
                if (!trackingDisposables) return;

                trackingDisposables = false;
                PersistentJobDataTracker.Untrack(this);
            }

            [NonSerialized]
            private ComputeBuffer localIndicesBuffer;
            [NonSerialized]
            private ComputeBuffer indicesBuffer;
            [NonSerialized]
            private ComputeBuffer weightsBuffer;
            [NonSerialized]
            private ComputeBuffer collisionTrianglesBuffer;
            [NonSerialized]
            private ComputeBuffer pushBackVerticesBuffer;
            [NonSerialized]
            private ComputeBuffer maskedVerticesBuffer;

            public ComputeBuffer LocalIndicesBuffer
            {
                get
                {
                    if (localIndicesBuffer == null)
                    {
                        TrackDisposables();
                        localIndicesBuffer = new ComputeBuffer(vertexBindingLocalIndices.Length, UnsafeUtility.SizeOf(typeof(int)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                        localIndicesBuffer.SetData(vertexBindingLocalIndices);
                    }

                    return localIndicesBuffer;
                }
            }

            public ComputeBuffer IndicesBuffer
            {
                get
                {
                    if (indicesBuffer == null)
                    {
                        TrackDisposables();
                        indicesBuffer = new ComputeBuffer(vertexBindingIndices.Length, UnsafeUtility.SizeOf(typeof(int4)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                        indicesBuffer.SetData(vertexBindingIndices);
                    }

                    return indicesBuffer;
                }
            }

            public ComputeBuffer WeightsBuffer
            {
                get
                {
                    if (weightsBuffer == null)
                    {
                        TrackDisposables();
                        weightsBuffer = new ComputeBuffer(vertexBindingWeights.Length, UnsafeUtility.SizeOf(typeof(float4)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                        weightsBuffer.SetData(vertexBindingWeights);
                    }

                    return weightsBuffer;
                }
            }

            public ComputeBuffer CollisionTrianglesBuffer
            {
                get
                {
                    if (collisionTrianglesBuffer == null)
                    {
                        TrackDisposables();
                        collisionTrianglesBuffer = new ComputeBuffer(collisionTriangles.Length, UnsafeUtility.SizeOf(typeof(Triangles32)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                        collisionTrianglesBuffer.SetData(collisionTriangles); 
                    }

                    return collisionTrianglesBuffer; 
                }
            }

            public ComputeBuffer PushBackVerticesBuffer
            {
                get
                {
                    if (pushBackVerticesBuffer == null)
                    {
                        TrackDisposables();
                        pushBackVerticesBuffer = new ComputeBuffer(pushBackVertices.Length, UnsafeUtility.SizeOf(typeof(PushBackVertex)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                        pushBackVerticesBuffer.SetData(pushBackVertices);
                    }

                    return pushBackVerticesBuffer;
                }
            }

            public ComputeBuffer MaskedVerticesBuffer
            {
                get
                {
                    if (maskedVerticesBuffer == null)
                    {
                        TrackDisposables();
                        maskedVerticesBuffer = new ComputeBuffer(maskedVertices.Length, UnsafeUtility.SizeOf(typeof(MaskedVertex)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                        maskedVerticesBuffer.SetData(maskedVertices);
                    }

                    return maskedVerticesBuffer;
                }
            }

            public void Dispose()
            {
                if (localIndicesBuffer != null)
                {
                    localIndicesBuffer.Dispose();
                    localIndicesBuffer = null;
                }

                if (indicesBuffer != null)
                {
                    indicesBuffer.Dispose();
                    indicesBuffer = null;
                }

                if (weightsBuffer != null)
                {
                    weightsBuffer.Dispose();
                    weightsBuffer = null;
                }

                if (collisionTrianglesBuffer != null)
                {
                    collisionTrianglesBuffer.Dispose();
                    collisionTrianglesBuffer = null;
                }

                if (pushBackVerticesBuffer != null)
                {
                    pushBackVerticesBuffer.Dispose();
                    pushBackVerticesBuffer = null;
                }

                if (maskedVerticesBuffer != null)
                {
                    maskedVerticesBuffer.Dispose();
                    maskedVerticesBuffer = null;
                }
            }

        }
    }
}
