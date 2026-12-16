using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;

using Unity.Mathematics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

using Swole.Morphing;
using Swole.Cloth;
using Swole.DataStructures;
 

namespace Swole.API.Unity
{
    /// <summary>
    /// Runtime system to mold clothing to a body mesh using a compute shader.
    /// </summary>
    public class BodyMoldSystem : MonoBehaviour, IDisposable, IThumbnailSource
    {
        public const string clothingMatProp_skinBindings = "_SkinBindings";
        public const string clothingMatProp_characterVertices = "_CharacterVertices";
        public const string clothingMatProp_clothingVertexDeltas = "_ClothingVertexDeltas";
        public const string clothingMatProp_clothingStretch = "_ClothingStretch";
        public const string clothingMatProp_bindingIndices = "_BindingIndices";
        public const string clothingMatProp_bindingWeights = "_BindingWeights";

        public const string bodyMatProp_finalWorldDeltas = "_FinalWorldDeltas"; 

        public const string boundMatProp_tuckOffsets = "_BoundTuckOffsets";
        public const string boundMatProp_useTuckOffsets = "_UseBoundTuckOffsets";

        public static void PrewarmMaterialBuffers(Material mat, bool asBoundToProxy)
        {
            if (!asBoundToProxy)
            {
                mat.SetBuffer(clothingMatProp_skinBindings, PersistentJobDataTracker.GetEmptyGraphicsBuffer());
            }
            else
            {
                mat.SetBuffer(boundMatProp_tuckOffsets, PersistentJobDataTracker.GetEmptyGraphicsBuffer());
                mat.SetInt(boundMatProp_useTuckOffsets, 0);
            }
            
            mat.SetBuffer(clothingMatProp_characterVertices, PersistentJobDataTracker.GetEmptyGraphicsBuffer());
            mat.SetBuffer(clothingMatProp_clothingVertexDeltas, PersistentJobDataTracker.GetEmptyGraphicsBuffer());
            mat.SetBuffer(clothingMatProp_clothingStretch, PersistentJobDataTracker.GetEmptyGraphicsBuffer());
            mat.SetBuffer(clothingMatProp_bindingIndices, PersistentJobDataTracker.GetEmptyGraphicsBuffer());
            mat.SetBuffer(clothingMatProp_bindingWeights, PersistentJobDataTracker.GetEmptyGraphicsBuffer());
        }

        protected void PrewarmMaterial(Material mat, bool asBoundToProxy)
        {
            if (mat == null) return;

            PrewarmMaterialBuffers(mat, asBoundToProxy);
        }

        public static string SdfIdToShapeId(Collision3dTexture.OutputCollision output) => output == null ? "default" : (string.IsNullOrWhiteSpace(output.MeshShapeName) ? "default" : ($"{output.MeshShapeName}{BoundMeshData.shapeIdFrameSuffix}.{output.MeshShapeFrame}"));  

        public Transform rootTransform;
        public Transform RootTransform => rootTransform == null ? transform.parent : rootTransform;

        public ComputeShader computeShader;
        public bool dontInstantiateShader;
        private bool shaderIsInstantiated;

        public Mesh tempMesh;

        [SerializeField]
        protected BodyMoldBindings bindings;
        protected Mesh mainMesh;

        [SerializeField]
        protected BodyMoldBindings maskBindings;

        [SerializeField]
        protected BodyMoldBindings pushBackVertexBindings;

        [SerializeField, Tooltip("Meshes bound to this mold mesh as their proxy.")]
        protected BoundMesh[] boundToProxy;
        public bool IsProxy => boundToProxy != null && boundToProxy.Length > 0;

        [Header("Algorithm Parameters")]
        public float preserveFactor = 0.3f;
        public float penetrationDistance = 0.01f;
        public float penetrationRecovery = 0.002f;
        [Range(0f, 1.5f)] public float forceDepenStrength = 1f;
        public float deltaMultiplier = 1.05f;
        public int collisionPasses = 4;
        public float collisionRelaxation = 0.3f;
        [Range(0f, 1f), Tooltip("How much baked crevice factors (BodyMoldBindings) dampen collision/depenetration. 1 = fully remove correction at crevice factor 1.")]
        public float creviceDampening = 0.85f;
        [Range(0f, 1f), Tooltip("How strongly creviced clothing vertices are pulled toward their neighbors' average delta so the fabric spans the crease instead of being sucked in and spiking. Scaled by the baked crevice factor; applies every iteration.")]
        public float creviceBridging = 0.5f;
        [Range(0, 32), Tooltip("Extra standalone crevice bridging passes dispatched after every mold iteration. Raise for dense meshes or wide creases that don't span with the single in-kernel pass.")]
        public int creviceBridgingExtraPasses = 0;
        [Range(1, 3), Tooltip("Neighborhood rings sampled by crevice bridging (1 = direct neighbors, 2 = neighbors of neighbors, 3 = three rings). Wider spans creases faster on dense meshes but costs much more.")]
        public int creviceBridgingRadius = 1;

        [Header("Debug"), Tooltip("Draw baked crevice factors as rays along clothing normals (black = 0, white = 1). Select the object to see them.")]
        public bool debugDrawCreviceFactors;
        [Min(1), Tooltip("Only every Nth clothing vertex is drawn.")]
        public int debugCreviceVertexStep = 100;
        public float debugCreviceRayLength = 0.05f;

#if UNITY_EDITOR
        protected virtual void OnDrawGizmosSelected()
        {
            if (!debugDrawCreviceFactors || bindings == null) return;

            var mesh = bindings.GetMesh(0);
            if (mesh == null) return;

            var factors = bindings.creviceFactors;
            if (factors == null || factors.Length != mesh.vertexCount)
            {
                UnityEditor.Handles.Label(transform.position, factors == null || factors.Length == 0 ? "No crevice factors baked" : $"Crevice factor count mismatch ({factors.Length} vs {mesh.vertexCount} verts)");
                return;
            }

            Transform space = transform;
            if (targetClothingRenderers != null && targetClothingRenderers.Length > 0 && targetClothingRenderers[0] != null) space = targetClothingRenderers[0].transform;

            var vertices = mesh.vertices;
            var normals = mesh.normals;
            bool hasNormals = normals != null && normals.Length == vertices.Length;
            int step = Mathf.Max(1, debugCreviceVertexStep);
            float max = 0f;
            for (int i = 0; i < factors.Length; i++) max = Mathf.Max(max, factors[i]);

            var prevMatrix = Gizmos.matrix;
            Gizmos.matrix = space.localToWorldMatrix;
            for (int i = 0; i < vertices.Length; i += step)
            {
                float v = Mathf.Clamp01(factors[i]);
                Gizmos.color = new Color(v, v, v, 1f);
                Vector3 dir = hasNormals ? normals[i] : Vector3.up;
                Gizmos.DrawRay(vertices[i], dir * debugCreviceRayLength);
            }
            Gizmos.matrix = prevMatrix;

            UnityEditor.Handles.Label(space.position, $"Crevice max: {max:0.###}");
        }
#endif
        public int shapeChangeFollowUpIterations = 5;
        public float thickness = 0.03f;
        public float sdfOuterThicknessStrength = 0.05f;
        public float sdfOuterThicknessStrengthCloth = 0.08f;
        [Range(0f, 1f), Tooltip("Cloth-like bridging in loose areas (low vertex color G). 0 = legacy behaviour.")]
        public float clothBlend = 1f;
        public bool recalculateNormalsAfterMold = true;
        [Range(0f, 1f)]
        public float normalRecalculationBlend = 0.7f;

        public enum CollisionMode { VertexCloud = 0, Triangle = 1, SDF = 2, TriangleSDF = 3 }
        public CollisionMode collisionMode = CollisionMode.VertexCloud;

        [Header("Tucking")]
        [Tooltip("Enables the final tuck pass, which pushes this clothing beneath the clothing it is tucked under.")]
        public bool enableTucking;
        [Tooltip("Clothing meshes this clothing is explicitly tucked under.")]
        public List<BodyMoldSystem> tuckUnder = new List<BodyMoldSystem>();
        [Tooltip("Automatically tuck under any active mold system sharing the same root transform with a higher clothing layer.")]
        public bool autoTuck;
        [Tooltip("Higher layers are worn over lower layers (used by auto tucking).")]
        public int clothingLayer;
        [Tooltip("Signed clearance. Positive keeps the tucked vertex beneath the source surface by this distance; negative allows it to stay above/away from the body.")]
        public float tuckClearance = 0.003f;
        [Tooltip("Maximum distance along the tuck direction at which a source surface is considered.")]
        public float tuckMaxNormalDistance = 0.05f;
        [Tooltip("Source faces are expanded by this distance along their plane so they also capture tucked vertices just past their borders.")]
        public float tuckFaceExpansion = 0.01f;
        [Tooltip("Distance inside the expanded face border over which the tuck fades out.")]
        public float tuckFaceExpansionFalloff = 0.008f;
        [Range(0f, 1f)]
        public float tuckStrength = 1f;
        [Tooltip("Extra margin added when comparing the baked vertex bounds of two meshes. If the bounds don't intersect (with margin), the tuck against that source is skipped entirely.")]
        public float tuckBoundsMargin = 0.05f;

        protected static readonly List<BodyMoldSystem> activeSystems = new List<BodyMoldSystem>();
        protected static int tuckNotifyDepth;

        public event Action<BodyMoldSystem> OnMoldPublished;

        protected readonly Dictionary<BoundMesh, ComputeBuffer> boundTuckOffsets = new Dictionary<BoundMesh, ComputeBuffer>();

        /// <summary>
        /// cbClothingOffsets: holds the current per-vertex offset/deformation applied to the clothing (Vector3 per vertex).
        /// </summary>
        ComputeBuffer cbClothingOffsetsA;
        ComputeBuffer cbClothingOffsetsB;
        ComputeBuffer cbClothingProxyDeltasA;
        ComputeBuffer cbClothingProxyDeltasB;
        bool bufferSwapFlag;

        [Tooltip("Show only the final molded result: clothing keeps displaying the last finished result until all queued molding iterations complete. Disable to watch iterations live (debugging).")]
        public bool hideIntermediateMolding = true;
        ComputeBuffer cbClothingOffsetsDisplay;
        ComputeBuffer lastWrittenOffsetsBuffer;
        bool displayHasResult;

        ComputeBuffer stretchBuffer;

        ComputeBuffer dynamicBoneWeightsBuffer;

        ComputeBuffer worldSpaceVertexDataBuffer;
         
        protected int3 GetOffsetsBufferStartIndexAndGrow(int frameIndex)
        {
            if (mainMesh == null) return default;

            int startIndex = cbClothingOffsetsA == null ? 0 : cbClothingOffsetsA.count;
            int newCount = startIndex + mainMesh.vertexCount;
            var newBufferA = new ComputeBuffer(newCount, UnsafeUtility.SizeOf(typeof(MeshVertexDelta)));
            var newBufferB = new ComputeBuffer(newCount, UnsafeUtility.SizeOf(typeof(MeshVertexDelta)));
            var newProxyBufferA = new ComputeBuffer(newCount, UnsafeUtility.SizeOf(typeof(float3)));
            var newProxyBufferB = new ComputeBuffer(newCount, UnsafeUtility.SizeOf(typeof(float3)));
            // Copy existing data to new buffers
            if (cbClothingOffsetsA != null || cbClothingOffsetsB != null || cbClothingProxyDeltasA != null || cbClothingProxyDeltasB != null) 
            {
                MeshVertexDelta[] existingData = new MeshVertexDelta[newCount];

                if (cbClothingOffsetsA != null)
                {
                    cbClothingOffsetsA.GetData(existingData, 0, 0, cbClothingOffsetsA.count);
                    newBufferA.SetData(existingData);
                    cbClothingOffsetsA.Release(); 
                }

                if (cbClothingOffsetsB != null)
                {
                    cbClothingOffsetsB.GetData(existingData, 0, 0, cbClothingOffsetsB.count);
                    newBufferB.SetData(existingData);
                    cbClothingOffsetsB.Release();
                }

                float3[] existingProxyNormals = new float3[newCount];

                if (cbClothingProxyDeltasA != null)
                {
                    cbClothingProxyDeltasA.GetData(existingProxyNormals, 0, 0, cbClothingProxyDeltasA.count); 
                    newProxyBufferA.SetData(existingProxyNormals); 
                    cbClothingProxyDeltasA.Release();
                }
                if (cbClothingProxyDeltasB != null)
                {
                    cbClothingProxyDeltasB.GetData(existingProxyNormals, 0, 0, cbClothingProxyDeltasB.count);
                    newProxyBufferB.SetData(existingProxyNormals);
                    cbClothingProxyDeltasB.Release();
                }
            }

            if (cbClothingOffsetsA == null || cbClothingOffsetsB == null)
            {
                using(var emptyData = new NativeArray<MeshVertexDelta>(newCount, Allocator.Temp, NativeArrayOptions.ClearMemory))
                {
                    newBufferA.SetData(emptyData);
                    newBufferB.SetData(emptyData);
                }
            }

            if (cbClothingProxyDeltasA == null || cbClothingProxyDeltasB == null)
            {
                using (var emptyData = new NativeArray<float3>(newCount, Allocator.Temp, NativeArrayOptions.ClearMemory))
                {
                    newProxyBufferA.SetData(emptyData);
                    newProxyBufferB.SetData(emptyData);  
                }
            }

            // Assign new buffers
            cbClothingOffsetsA = newBufferA;
            cbClothingOffsetsB = newBufferB;
            cbClothingProxyDeltasA = newProxyBufferA;
            cbClothingProxyDeltasB = newProxyBufferB;

            if (cbClothingOffsetsDisplay != null) cbClothingOffsetsDisplay.Release();
            cbClothingOffsetsDisplay = new ComputeBuffer(newCount, UnsafeUtility.SizeOf(typeof(MeshVertexDelta)));
            lastWrittenOffsetsBuffer = null;
            displayHasResult = false;


            return new int3(startIndex / vertexCount, frameIndex, startIndex);
        }

        /// <summary>
        /// Mapping from SDF texture ID to the offset in the clothing vertex offset buffer.
        /// </summary>
        protected readonly Dictionary<string, int3> shapeIdToBufferIndexOffsets = new Dictionary<string, int3>();

        [NonSerialized]
        protected Dictionary<Material, Material> clothingMaterials;
        public bool useTargetRendererMaterials;
        [SerializeField]
        protected MeshRenderer[] targetClothingRenderers;
        /// <summary>All clothing renderers across every LOD, including LOD renderers instantiated at setup.</summary>
        [NonSerialized]
        protected List<Renderer> clothingLODRenderers = new List<Renderer>();
        [NonSerialized]
        protected LODGroup clothingLODGroup;

        /// <summary>
        /// Clothing renderers take on the bounds of the main body reference renderer. Bound meshes then take on the bounds of this proxy, so this must run after the proxy has received its bounds.
        /// </summary>
        protected void ApplyBoundsFromBodyReference(Renderer referenceRenderer)
        {
            if (referenceRenderer == null) return;

            var bodyBounds = referenceRenderer.localBounds;
            Renderer proxyRenderer = null;
            if (targetClothingRenderers != null)
            {
                foreach (var rend in targetClothingRenderers)
                {
                    if (rend == null) continue;
                    rend.localBounds = bodyBounds;
                    if (proxyRenderer == null) proxyRenderer = rend;
                }
            }
            foreach (var rend in clothingLODRenderers)
            {
                if (rend == null) continue;
                rend.localBounds = bodyBounds;
                if (proxyRenderer == null) proxyRenderer = rend;
            }
            if (clothingLODGroup != null) clothingLODGroup.RecalculateBounds();

            if (boundToProxy == null || boundToProxy.Length <= 0) return;

            var proxyBounds = proxyRenderer != null ? proxyRenderer.localBounds : bodyBounds;
            foreach (var subMesh in boundToProxy)
            {
                if (subMesh == null) continue;
                foreach (var rend in subMesh.Renderers())
                {
                    if (rend == null) continue;
                    rend.localBounds = proxyBounds;
                }
                // LOD transitions are relative to the group size, which must match the (now enlarged) renderer bounds
                if (subMesh.LODGroup != null) subMesh.LODGroup.RecalculateBounds();
            }
        }
        [Serializable, Flags]
        public enum MeshTarget
        {
            None = 0, Local = 1, Bound = 2
        }
        [Serializable]
        public class BooleanKeywordSetter
        {
            public string keyword;
            public bool value;
            public MeshTarget target = MeshTarget.Local;
        }
        [SerializeField]
        protected BooleanKeywordSetter[] keywordsToSet;
        public int clothingFlexShapeStartIndex = 1;

        public IEnumerable<Material> AllClothingMaterials()
        {
            if (clothingMaterials != null)
            {
                foreach (var kvp in clothingMaterials) if (kvp.Value != null) yield return kvp.Value;
            }
            if (IsProxy)
            {
                foreach (var subMesh in boundToProxy)
                {
                    if (subMesh == null) continue;
                    foreach (var mat in subMesh.Materials()) yield return mat;
                }
            }
        }
        public IEnumerable<(Material, bool)> AllClothingMaterialsWithProxyFlag()
        {
            if (clothingMaterials != null)
            {
                foreach (var kvp in clothingMaterials) if (kvp.Value != null) yield return (kvp.Value, false); 
            }
            if (IsProxy)
            {
                foreach (var subMesh in boundToProxy)
                {
                    if (subMesh == null) continue;
                    foreach (var mat in subMesh.Materials()) yield return (mat, true);
                }
            }
        } 

        Vector3[] clothingOriginalPositions;
        Vector3[] clothingOriginalNormals;
        Vector4[] clothingOriginalTangents;
        // Per-mesh triangle indices when available (used by triangle kernel)

        int kernelHandle = -1;
        int clothKernelHandle = -1;
        int fallbackKernelHandle = -1;
        int fallbackClothKernelHandle = -1;
        int vertexCount = 0;

        protected int GetKernelHandle(bool hasSdf, out bool useSdf)
        {
            useSdf = false;
            switch (collisionMode)
            {
                case CollisionMode.TriangleSDF:
                    useSdf = hasSdf;
                    return hasSdf ? kernelHandle : fallbackKernelHandle;

                case CollisionMode.SDF:
                    useSdf = hasSdf;
                    return hasSdf ? kernelHandle : fallbackKernelHandle;
            }
             
            return kernelHandle;
        }
        protected int GetClothKernelHandle(bool hasSdf, out bool useSdf)
        {
            useSdf = false;
            switch (collisionMode)
            {
                case CollisionMode.TriangleSDF:
                    useSdf = hasSdf;
                    return hasSdf ? clothKernelHandle : fallbackClothKernelHandle;

                case CollisionMode.SDF:
                    useSdf = hasSdf;
                    return hasSdf ? clothKernelHandle : fallbackClothKernelHandle;
            }

            return clothKernelHandle;
        }

        // Per-bound-character mesh data
        public class BoundMeshData
        {
            public int index;
            public BodyMoldBindings.BodyMeshBinding binding;

            public CustomizableCharacterMeshV2 attachedMeshV2;
            public int vertexCount;

            public int clothingVertexIndexCount;
            public ComputeBuffer cbBindingLocalIndices;
            public ComputeBuffer cbBindingIndices;
            public ComputeBuffer cbBindingWeights;
            public ComputeBuffer cbCollisionTriangles;
            public ComputeBuffer cbWorldSpaceVertexDataBuffer;
            public ComputeBuffer cbPushbackVertices;
            public bool pushbackVerticesIsLocal;
            public ComputeBuffer cbFinalDeltas;

            public InstanceBuffer<MeshVertexDelta> deltaInstanceBuffer;
            public InstanceBuffer<MeshVertexDelta> prevDeltaInstanceBuffer;

            public Collision3dTexture sdfTexture;
            public readonly Dictionary<string, int3> shapeIdToLocalDeltaBufferIndexOffsets = new Dictionary<string, int3>(); // x = shape index offset by frames of previous shapes, y = frame index, z = local delta buffer index offset

            public const string shapeIdFrameSuffix = ".frame";

            public bool TryAddShapeIdToLocalDeltaBufferIndexOffset(string shapeId, int frameIndex) => TryAddShapeIdToLocalDeltaBufferIndexOffset(shapeId, frameIndex, out _); 
            public bool TryAddShapeIdToLocalDeltaBufferIndexOffset(string shapeId, int frameIndex, out int3 offset)
            {
                offset = default;
                if (shapeIdToLocalDeltaBufferIndexOffsets.TryGetValue(shapeId, out offset)) return true;

                string shapeName = shapeId;
                int shapeIdFrameSuffixIndex = shapeName.IndexOf(shapeIdFrameSuffix);
                if (shapeIdFrameSuffixIndex >= 0) shapeName = shapeName.Substring(0, shapeIdFrameSuffixIndex); 
                
                int shapeIndex = attachedMeshV2.SubData.IndexOfShapeInBuffer(shapeName);
                if (shapeIndex >= 0)
                {
                    shapeIdToLocalDeltaBufferIndexOffsets[shapeId] = new int3(shapeIndex, frameIndex, (shapeIndex + frameIndex) * vertexCount);   
                    return true;
                } 
                //else
                //{
                    //shapeIdToLocalDeltaBufferIndexOffsets[shapeId] = new int3(0, 0, 0); 
                //}
                
                return false;
            }

            public UnityAction meshListener;
            public UnityAction vertexMaskRebuildListener;

            public bool hasChangedShape;
            public int iterationsSinceLastShapeChange; 
            public void MarkDirty() 
            { 
                hasChangedShape = true;
            } 
            public bool ConsumeDirtyFlag()
            {
                bool flag = hasChangedShape;
                if (flag)
                {
                    iterationsSinceLastShapeChange = 0;
                    hasChangedShape = false;
                } 
                else
                {
                    iterationsSinceLastShapeChange++;
                }
                return flag;
            }

            private readonly HashSet<string> evaluatedShapeIds = new HashSet<string>();
            public bool HasEvaluatedShapeId(string shapeId)
            {
                return evaluatedShapeIds.Contains(shapeId);
            }
            public void MarkShapeIdEvaluated(string sdfId)
            {
                evaluatedShapeIds.Add(sdfId);
            }

            public void Release()
            {
                // These buffers are persistent and come from the BodyMoldBindings asset, so we don't release them here. They will be released when the asset is destroyed.
                //if (cbBindingLocalIndices != null) { cbBindingLocalIndices.Release(); cbBindingLocalIndices = null; }
                //if (cbBindingIndices != null) { cbBindingIndices.Release(); cbBindingIndices = null; }
                //if (cbBindingWeights != null) { cbBindingWeights.Release(); cbBindingWeights = null; }
                //if (cbCollisionTriangles != null) { cbCollisionTriangles.Release(); cbCollisionTriangles = null; }
                //if (cbPushbackVertices != null) { cbPushbackVertices.Release(); cbPushbackVertices = null; }

                if (pushbackVerticesIsLocal && cbPushbackVertices != null) { cbPushbackVertices.Release(); cbPushbackVertices = null; } 
                if (cbWorldSpaceVertexDataBuffer != null) { cbWorldSpaceVertexDataBuffer.Release(); cbWorldSpaceVertexDataBuffer = null; } 
                if (cbFinalDeltas != null) { cbFinalDeltas.Release(); cbFinalDeltas = null; }
            }
        }

        List<BoundMeshData> boundMeshes = new List<BoundMeshData>();
        public int BoundMeshCount => boundMeshes.Count;
        public BoundMeshData GetBoundMeshData(int index) => (index < 0 || index >= boundMeshes.Count) ? null : boundMeshes[index];
        List<BoundMeshData> shapeContributingBoundMeshes = new List<BoundMeshData>(); 

        public void SetupFromBindings(BodyMoldBindings bindings)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));

            this.bindings = bindings;
            this.mainMesh = bindings.GetMesh(0);
            if (mainMesh == null)
            {
                Debug.LogError($"BodyMoldSystem.SetupFromBindings: '{bindings.name}' has no generated mesh for LOD 0 (on '{name}'). The generated mesh asset was never saved; open the bindings in the editor outside play mode (or use Pregenerate All Binding Assets) and rebuild.", this);
                enabled = false;
                return;
            }
            // Initialize core buffers (clothing positions/offsets) and kernel
            Setup();

            stretchBuffer = new ComputeBuffer(mainMesh.vertexCount, sizeof(float));
            using (var emptyStretch = new NativeArray<float>(mainMesh.vertexCount, Allocator.Temp, NativeArrayOptions.ClearMemory))
            {
                stretchBuffer.SetData(emptyStretch);
            }

            if (bindings.dynamicBoneWeights)
            {
                dynamicBoneWeightsBuffer = new ComputeBuffer(bindings.BoneWeightsBuffer.count, UnsafeUtility.SizeOf(typeof(BoneWeight8Float)));
                ComputeBuffer.CopyCount(bindings.BoneWeightsBuffer, dynamicBoneWeightsBuffer, 0);  
            }

            worldSpaceVertexDataBuffer = new ComputeBuffer(mainMesh.vertexCount, UnsafeUtility.SizeOf(typeof(MeshVertexData)));

            // Bind per-body binding arrays. This requires runtime CustomizableCharacterMeshV2 instances to exist so we can attach instance delta buffers.
            var runtimeMeshes = RootTransform.GetComponentsInChildren<CustomizableCharacterMeshV2>(true);

            if (bindings.perBodyBindings != null)
            {
                int bodyCount = bindings.perBodyBindings.Length;
                for (int i = 0; i < bodyCount; ++i)
                {
                    var binding = bindings.perBodyBindings[i];

                    // Find matching runtime mesh by comparing bound Mesh asset reference
                    CustomizableCharacterMeshV2 match = null; 
                    Mesh targetMesh = binding.mesh; 
                    if (targetMesh != null)
                    {
                        foreach (var rm in runtimeMeshes)
                        {
                            try
                            {
                                var sub = rm.SubData;
                                if (sub != null && sub.Mesh == targetMesh) { match = rm; break; }
                            }
                            catch { }
                        }
                    }

                    if (match == null)
                    {
                        var fallbackMeshName = binding.FallbackMeshName;
                        if (!string.IsNullOrWhiteSpace(fallbackMeshName)) 
                        {
                            foreach (var rm in runtimeMeshes)
                            {
                                try
                                {
                                    var sub = rm.SubData;
                                    if (sub != null && sub.Mesh != null && sub.Mesh.name == fallbackMeshName) { match = rm; break; }
                                }
                                catch { }
                            }
                        }
                    } 

                    if (match == null)
                    {
                        Debug.LogWarning($"BodyMoldSystem.SetupFromBindings: no runtime CustomizableCharacterMeshV2 found for body index {i}; skipping binding.\nEnsure the runtime mesh exists before calling SetupFromBindings.");
                        continue;
                    }

                    BindCharacterMesh(match, i); 
                }
            }
        }

        protected void InitClothingMaterial(Material material, bool asBoundToProxy)
        {
            if (material == null) return;

            if (asBoundToProxy)
            {
                material.SetInteger("_MeshProxyVertexCount", mainMesh.vertexCount);
            } 
            else
            {
                material.SetBuffer(clothingMatProp_skinBindings, bindings == null ? PersistentJobDataTracker.GetEmptyComputeBuffer() : bindings.BoneWeightsBuffer); 
            }

            material.SetBuffer(clothingMatProp_clothingVertexDeltas, PersistentJobDataTracker.GetEmptyGraphicsBuffer()); 

            if (keywordsToSet != null && keywordsToSet.Length > 0)
            {
                foreach (var keywordSetter in keywordsToSet)
                {
                    if (keywordSetter == null || string.IsNullOrWhiteSpace(keywordSetter.keyword)) continue;

                    if (keywordSetter.target.HasFlag(MeshTarget.Local) && !asBoundToProxy)
                    {
                        if (keywordSetter.value) material.EnableKeyword(keywordSetter.keyword); else material.DisableKeyword(keywordSetter.keyword);
                    }
                    else if (keywordSetter.target.HasFlag(MeshTarget.Bound) && asBoundToProxy)
                    {
                        if (keywordSetter.value) material.EnableKeyword(keywordSetter.keyword); else material.DisableKeyword(keywordSetter.keyword);
                    }
                }
            }
        }

        protected void UpdateClothingMaterial(Material material, bool asBoundToProxy, ComputeBuffer currentOffsetsBuffer)
        {
            if (material == null) return;

            material.SetBuffer(clothingMatProp_clothingVertexDeltas, currentOffsetsBuffer);
            material.SetInt("_ClothingFlexShapeIndexInBufferStart", clothingFlexShapeStartIndex);
        }
        protected void UpdateClothingMaterials(ComputeBuffer currentOffsetsBuffer)
        {
            lastWrittenOffsetsBuffer = currentOffsetsBuffer;
            if ((hideIntermediateMolding || enableTucking) && displayHasResult && cbClothingOffsetsDisplay != null) currentOffsetsBuffer = cbClothingOffsetsDisplay;

            if (clothingMaterials != null)
            {
                foreach (var kvp in clothingMaterials)
                {
                    UpdateClothingMaterial(kvp.Value, false, currentOffsetsBuffer);
                }
            }
            if (IsProxy)
            {
                foreach (var subMesh in boundToProxy)
                {
                    if (subMesh == null) continue;

                    foreach (var mat in subMesh.Materials()) UpdateClothingMaterial(mat, true, currentOffsetsBuffer); 
                }
            }
        }

        /// <summary>
        /// Thumbnails show the unmolded default state: the LOD 0 mesh and source materials on the first target renderer. The other target renderers are lower LODs.
        /// </summary>
        public void GetThumbnailRenderables(List<ThumbnailRenderable> renderables)
        {
            if (targetClothingRenderers == null) return;

            var mesh = bindings == null ? null : bindings.GetMesh(0);
            var sourceMaterials = useTargetRendererMaterials || bindings == null ? null : bindings.GetMaterials();
            for (int i = 0; i < targetClothingRenderers.Length; i++)
            {
                var rend = targetClothingRenderers[i];
                if (rend == null) continue;

                renderables.Add(new ThumbnailRenderable() { renderer = rend, hide = i > 0, mesh = mesh, materials = sourceMaterials, needsStandaloneMaterials = true });
            }
        }

        public void Prewarm()
        {
            if (clothingMaterials != null) return;

            Material[] materialsArray = null; 
            if (!useTargetRendererMaterials)
            {
                if (clothingMaterials == null) clothingMaterials = new Dictionary<Material, Material>();
                var baseMaterials = bindings.GetMaterials();
                materialsArray = new Material[baseMaterials.Length];
                for(int i = 0; i < baseMaterials.Length; i++)
                {
                    var origMat = baseMaterials[i];

                    if (origMat != null)
                    {
                        if (!clothingMaterials.TryGetValue(origMat, out var mat))
                        {
                            mat = Instantiate(origMat);
                            clothingMaterials[origMat] = mat;
                        }

                        materialsArray[i] = mat;
                    }
                }
            }

            if (targetClothingRenderers != null && targetClothingRenderers.Length > 0)
            {
                if (clothingMaterials == null) clothingMaterials = new Dictionary<Material, Material>();

                if (useTargetRendererMaterials)
                {
                    foreach (var rend in targetClothingRenderers)
                    {
                        if (rend == null) continue;

                        var origMats = rend.sharedMaterials;
                        for (int i = 0; i < origMats.Length; i++)
                        {
                            var mat = origMats[i];
                            if (mat == null) continue;

                            if (!clothingMaterials.TryGetValue(mat, out var instMat))
                            {
                                instMat = Instantiate(mat);
                                clothingMaterials[mat] = instMat;
                            }

                            origMats[i] = instMat;
                        }
                        rend.sharedMaterials = origMats;
                    }
                }
                else
                {
                    foreach (var rend in targetClothingRenderers)
                    {
                        if (rend == null) continue;
                        rend.sharedMaterials = materialsArray;
                    }
                }
            }

            if (clothingMaterials != null)
            {
                foreach (var kvp in clothingMaterials)
                {
                    PrewarmMaterial(kvp.Value, false);
                }
            }

            if (IsProxy)
            {
                foreach (var subMesh in boundToProxy)
                {
                    if (subMesh == null) continue;

                    subMesh.Initialize();
                    foreach (var mat in subMesh.Materials()) PrewarmMaterial(mat, true); 
                }
            }
        }

        // Setup with multiple body meshes. bodyTrianglesPerMesh can be null or contain triangle arrays parallel to bodies.
        public void Setup()
        {
            if (computeShader == null) throw new InvalidOperationException("ComputeShader not assigned.");

            if (!dontInstantiateShader && !shaderIsInstantiated)
            {
                computeShader = Instantiate(computeShader);
                shaderIsInstantiated = true;
            }

            if (targetClothingRenderers != null && targetClothingRenderers.Length > 0)
            {
                var lastTargetRenderer = targetClothingRenderers[targetClothingRenderers.Length - 1];
                var lodControllerParent = lastTargetRenderer.transform.parent;
                var lodController = lodControllerParent == null ? null : lodControllerParent.GetComponent<LODGroup>();
                if (lodController == null)
                {
                    var lodObj = new GameObject(lastTargetRenderer.name + "_LODGroup");
                    lodController = lodObj.AddComponent<LODGroup>();
                    if (lodControllerParent != null) lodObj.transform.SetParent(lodControllerParent, false); else
                    {
                        lodObj.transform.SetPositionAndRotation(lastTargetRenderer.transform.position, lastTargetRenderer.transform.rotation);
                        lodObj.transform.localScale = Vector3.one; 
                    }
                }

                LOD[] lods = new LOD[bindings.LodCount];
                var mainLODMaterials = targetClothingRenderers[0] != null ? targetClothingRenderers[0].sharedMaterials : null;
                for (int i = 0; i < bindings.LodCount; i++)
                {
                    var lodMesh = bindings.GetMeshLOD(i);
                    if (lodMesh.mesh == null) continue;

                    var lodRenderer = i >= targetClothingRenderers.Length ? Instantiate(lastTargetRenderer) : targetClothingRenderers[i];
                    if (lodRenderer != null)
                    {
                        var lodFilter = lodRenderer.gameObject.GetComponent<MeshFilter>();
                        if (lodFilter != null) lodFilter.sharedMesh = lodMesh.mesh;
                        if (bindings.TryGetRemappedLODMaterials(i, mainLODMaterials, out var lodMaterials)) lodRenderer.sharedMaterials = lodMaterials;
                    }

                    lodRenderer.transform.SetParent(lodController.transform, true);
                    if (!clothingLODRenderers.Contains(lodRenderer)) clothingLODRenderers.Add(lodRenderer);
                    var lod = new LOD() { renderers = new Renderer[] { lodRenderer }, screenRelativeTransitionHeight = lodMesh.screenRelativeTransitionHeight  };
                    lods[i] = lod;
                }

                lodController.SetLODs(lods);
                lodController.RecalculateBounds(); 
                clothingLODGroup = lodController;
            }

            if (clothingMaterials != null)
            {
                foreach (var kvp in clothingMaterials)
                {
                    InitClothingMaterial(kvp.Value, false);
                }
            }

            if (IsProxy)
            {
                foreach (var subMesh in boundToProxy)
                {
                    if (subMesh == null) continue;

                    subMesh.Initialize();
                    foreach (var mat in subMesh.Materials()) InitClothingMaterial(mat, true);
                }
            }

            vertexCount = mainMesh.vertexCount;

            // Release existing buffers if any
            ReleaseBuffers();

            // Choose specialized kernel based on selected collision mode to avoid runtime branching inside the shader.
            switch (collisionMode)
            {
                default:
                    kernelHandle = computeShader.FindKernel("BodyMold_VertexCloud");
                    fallbackKernelHandle = -1;
                    break;

                case CollisionMode.Triangle:
                    kernelHandle = computeShader.FindKernel("BodyMold_Triangle");
                    fallbackKernelHandle = -1;
                    break;

                case CollisionMode.SDF:
                    kernelHandle = computeShader.FindKernel("BodyMold_SDF");
                    fallbackKernelHandle = -1;
                    break;

                case CollisionMode.TriangleSDF:
                    kernelHandle = computeShader.FindKernel("BodyMold_TriangleSDF"); 
                    clothKernelHandle = computeShader.FindKernel("BodyMoldCloth_TriangleSDF");
                    fallbackKernelHandle = computeShader.FindKernel("BodyMold_Triangle");  
                    break;
            }

            // Set static params
            computeShader.SetFloat("_PenetrationDistance", penetrationDistance);
            computeShader.SetFloat("_PenetrationRecovery", penetrationRecovery);
            computeShader.SetInt("_VertexCount", vertexCount);
            // Collision mode is encoded by choosing the kernel; no runtime _CollisionMode value required.
        }

        protected bool initializedShader;
        protected LocalKeyword cskw_USE_PROXY_NORMAL_DELTAS;

        protected virtual void InitializeShader()
        {
            if (initializedShader) return;

            cskw_USE_PROXY_NORMAL_DELTAS = new LocalKeyword(computeShader, "USE_PROXY_NORMAL_DELTAS");
            computeShader.DisableKeyword(cskw_USE_PROXY_NORMAL_DELTAS);

            initializedShader = true;
        }

        protected virtual void PrepareShader()
        {
            InitializeShader();

            if (computeShader.IsKeywordEnabled(cskw_USE_PROXY_NORMAL_DELTAS))
            {
                if (!recalculateNormalsAfterMold)
                {
                    computeShader.DisableKeyword(cskw_USE_PROXY_NORMAL_DELTAS); 
                }
            } 
            else
            {
                if (recalculateNormalsAfterMold)
                {
                    computeShader.EnableKeyword(cskw_USE_PROXY_NORMAL_DELTAS);  
                }
            } 
        }
        protected virtual void PrepareShader(CommandBuffer cmd)
        {
            InitializeShader();

            if (recalculateNormalsAfterMold)
            {
                cmd.EnableKeyword(computeShader, cskw_USE_PROXY_NORMAL_DELTAS);
            } 
            else
            {
                cmd.DisableKeyword(computeShader, cskw_USE_PROXY_NORMAL_DELTAS);
            }
        }
        protected virtual void PrepareDispatch(CommandBuffer cmd, out int threadGroupSize)
        {
            if (kernelHandle < 0) throw new InvalidOperationException("Kernel not initialized");

            PrepareShader(cmd); 

            // update dynamic params
            cmd.SetComputeFloatParam(computeShader, "_PenetrationDistance", penetrationDistance);
            cmd.SetComputeFloatParam(computeShader, "_PenetrationRecovery", penetrationRecovery);
            cmd.SetComputeFloatParam(computeShader, "_PreserveFactor", preserveFactor);
            cmd.SetComputeFloatParam(computeShader, "_DeltaMultiplier", deltaMultiplier);
            cmd.SetComputeIntParam(computeShader, "_VertexCount", vertexCount);

            cmd.SetComputeFloatParam(computeShader, "_FrontPushFactor", forceDepenStrength);
            cmd.SetComputeFloatParam(computeShader, "_CollisionPasses", collisionPasses);
            cmd.SetComputeFloatParam(computeShader, "_CollisionRelaxation", collisionRelaxation);
            cmd.SetComputeFloatParam(computeShader, "_CreviceDampening", bindings != null && bindings.HasCreviceFactors ? creviceDampening : 0f);
            cmd.SetComputeFloatParam(computeShader, "_CreviceBridging", bindings != null && bindings.HasCreviceFactors ? creviceBridging : 0f);
            cmd.SetComputeIntParam(computeShader, "_CreviceBridgingRadius", Mathf.Clamp(creviceBridgingRadius, 1, 3));

            threadGroupSize = 256;
        }
        public void DispatchIterations(CommandBuffer cmd, int iterations, bool asCloth)
        {
            PrepareDispatch(cmd, out int threadGroupSize);

            for (int i = 0; i < iterations; i++)
            {
                for(int j = 0; j < shapeContributingBoundMeshes.Count; j++)
                {
                    var bm = shapeContributingBoundMeshes[j];
                    DispatchIteration(cmd, bm, threadGroupSize, j == shapeContributingBoundMeshes.Count - 1, asCloth); // swap buffers only after last mesh
                }
            }
        }
        public void DispatchIterations(int iterations, bool asCloth)
        {
            var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(DispatchIterations)}");

            DispatchIterations(cmd, iterations, asCloth);
            Graphics.ExecuteCommandBuffer(cmd);

            CommandBufferPool.Release(cmd);
        }

        public void DispatchIterations(CommandBuffer cmd, int boundMeshIndex, int iterations, bool asCloth) 
        { 
            if (boundMeshIndex < 0 || boundMeshIndex >= shapeContributingBoundMeshes.Count) throw new ArgumentOutOfRangeException(nameof(boundMeshIndex));
            DispatchIterations(cmd, shapeContributingBoundMeshes[boundMeshIndex], iterations, asCloth);
        }
        public void DispatchIterations(int boundMeshIndex, int iterations, bool asCloth)
        {
            if (boundMeshIndex < 0 || boundMeshIndex >= shapeContributingBoundMeshes.Count) throw new ArgumentOutOfRangeException(nameof(boundMeshIndex));
            DispatchIterations(shapeContributingBoundMeshes[boundMeshIndex], iterations, asCloth);
        }
        protected void DispatchIterations(CommandBuffer cmd, BoundMeshData bm, int iterations, bool asCloth)
        {
            PrepareDispatch(cmd, out int threadGroupSize);

            for (int i = 0; i < iterations; i++)
            {
                DispatchIteration(cmd, bm, threadGroupSize, true, asCloth);
            }
        }
        protected void DispatchIterations(BoundMeshData bm, int iterations, bool asCloth)
        {
            var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(DispatchIterations)}");

            PrepareDispatch(cmd, out int threadGroupSize);

            for (int i = 0; i < iterations; i++)
            {
                DispatchIteration(cmd, bm, threadGroupSize, true, asCloth);
            }

            Graphics.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }

        protected void SetDefaultShaderProperties(CommandBuffer cmd, BoundMeshData bm, int kernelHandle, ComputeShader computeShader, bool asCloth)
        {
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingBaseVertexData", bindings.VertexDataBuffer);

            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_VertexConnections", bindings.VertexConnectionsBuffer);
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_VertexConnectionCounts", bindings.VertexConnectionCountsBuffer);
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_VertexConnectionStartIndices", bindings.VertexConnectionStartIndicesBuffer); 

            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingVertexWeld", bindings.VertexWeldBuffer);
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_CreviceFactors", bindings.CreviceFactorsBuffer);

            // bind the character mesh vertex/triangle buffers provided by mesh.SubData
            var sub = bm.attachedMeshV2.SubData;
            if (sub != null)
            {
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_BodyVertexPositions", sub.VerticesBuffer);
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_BodyVertexNormals", sub.NormalsBuffer); 
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_TargetTriangles", sub.TrianglesBuffer);
                // set vertex count for bounds checks
                cmd.SetComputeIntParam(computeShader, "_BodyVertexCount", bm.vertexCount);
            }

            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_BindingLocalIndices", bm.cbBindingLocalIndices);
            cmd.SetComputeIntParam(computeShader, "_ClothingVertexIndexCount", bm.clothingVertexIndexCount); 
            cmd.SetComputeFloatParam(computeShader, "_ClothThickness", thickness); 

            // bind the per-clothing binding arrays for this target mesh
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_BindingIndices", bm.cbBindingIndices);
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_BindingWeights", bm.cbBindingWeights);
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_NearbyTriangles", bm.cbCollisionTriangles);
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingTriangles", bindings.TrianglesBuffer);
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingVertexColors", bindings.VertexColorsBuffer);  

            // bind the instance buffers for current/previous deltas for this attached mesh (if present)
            cmd.SetComputeIntParam(computeShader, "_BodyDeltasIndexOffset", bm.attachedMeshV2.InstanceSlot * bm.attachedMeshV2.SubData.VertexCount);
            if (bm.deltaInstanceBuffer != null)
            {
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_BodyDeltas", bm.deltaInstanceBuffer.BufferThisFrame);
            }
            if (bm.prevDeltaInstanceBuffer != null) 
            {
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_BodyPreviousDeltas", bm.prevDeltaInstanceBuffer.BufferThisFrame);  
            }

            if (asCloth)
            {
                cmd.SetComputeFloatParam(computeShader, "_SDFOuterThicknessStrengthCloth", sdfOuterThicknessStrengthCloth);
            } 
            else
            {
                cmd.SetComputeFloatParam(computeShader, "_SDFOuterThicknessStrength", sdfOuterThicknessStrength);
                cmd.SetComputeFloatParam(computeShader, "_ClothBlend", clothBlend);
            }
        }
        protected virtual void DispatchIteration(CommandBuffer cmd, BoundMeshData bm, int threadGroupSize, bool swapBuffers, bool asCloth)
        {
            if (bm.binding == null || bm.binding.maskOnly) return;  

            bool hasSdf = bm.sdfTexture != null;
            bool useSdf;
            var kernelHandle = asCloth ? GetClothKernelHandle(hasSdf, out useSdf) : GetKernelHandle(hasSdf, out useSdf); 
            if (kernelHandle < 0) return;

            SetDefaultShaderProperties(cmd, bm, kernelHandle, computeShader, asCloth);

            // indicate whether this dispatch is the first after a body update (applies delta diff once)
            cmd.SetComputeIntParam(computeShader, "_BodyDeltasChanged", bm.ConsumeDirtyFlag() ? 1 : 0);  

            ComputeBuffer currentOffsetsBuffer;
            if (bufferSwapFlag)
            {
                currentOffsetsBuffer = cbClothingOffsetsA;
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingVertexDeltasReadOnly", cbClothingOffsetsB);
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingVertexDeltas", currentOffsetsBuffer);

                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingProxyNormalDeltasReadOnly", recalculateNormalsAfterMold ? cbClothingProxyDeltasB : PersistentJobDataTracker.GetEmptyComputeBuffer());
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingProxyNormalDeltas", recalculateNormalsAfterMold ? cbClothingProxyDeltasA : PersistentJobDataTracker.GetEmptyComputeBuffer()); 

                if (bm.index == 0)
                {
                    UpdateClothingMaterials(currentOffsetsBuffer);
                }
            }
            else
            {
                currentOffsetsBuffer = cbClothingOffsetsB;
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingVertexDeltasReadOnly", cbClothingOffsetsA);
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingVertexDeltas", currentOffsetsBuffer);

                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingProxyNormalDeltasReadOnly", recalculateNormalsAfterMold ? cbClothingProxyDeltasA : PersistentJobDataTracker.GetEmptyComputeBuffer());
                cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingProxyNormalDeltas", recalculateNormalsAfterMold ? cbClothingProxyDeltasB : PersistentJobDataTracker.GetEmptyComputeBuffer());   

                if (bm.index == 0)
                {
                    UpdateClothingMaterials(currentOffsetsBuffer);
                }
            }
            
            cmd.SetComputeBufferParam(computeShader, kernelHandle, "_ClothingStretch", stretchBuffer);

            foreach (var entry in shapeIdToBufferIndexOffsets)
            {
                string shapeId = entry.Key;
                var bufferOffset = entry.Value;
                cmd.SetComputeIntParam(computeShader, "_IndexOffset", bufferOffset.z);
                bool firstRun = !bm.HasEvaluatedShapeId(shapeId);
                cmd.SetComputeIntParam(computeShader, "_FirstRun", firstRun ? 1 : 0);
                if (firstRun) bm.MarkShapeIdEvaluated(shapeId);

                if (useSdf)
                {
                    bm.sdfTexture.ApplyToShader(shapeId, computeShader, kernelHandle); 
                }

                if (bufferOffset.x > 0 && bm.shapeIdToLocalDeltaBufferIndexOffsets.TryGetValue(shapeId, out int3 localBufferOffset)) 
                {
                    cmd.SetComputeBufferParam(computeShader, kernelHandle, "_Deltas", bm.attachedMeshV2.SubData.MeshShapeFrameDeltasBuffer);
                    cmd.SetComputeIntParam(computeShader, "_DeltasIndexOffset", localBufferOffset.z);
                }
                else
                {
                    cmd.SetComputeBufferParam(computeShader, kernelHandle, "_Deltas", PersistentJobDataTracker.GetEmptyGraphicsBuffer());
                    cmd.SetComputeIntParam(computeShader, "_DeltasIndexOffset", -1); 
                }

                int dispatchGroups = Mathf.CeilToInt(bm.clothingVertexIndexCount / (float)threadGroupSize); 
                cmd.DispatchCompute(computeShader, kernelHandle, dispatchGroups, 1, 1);
            }

            if (swapBuffers && creviceBridgingExtraPasses > 0 && creviceBridging > 0f && bindings.HasCreviceFactors)
            {
                currentOffsetsBuffer = DispatchCreviceBridgePasses(cmd, bm, creviceBridgingExtraPasses);
            }

            if (bindings.dynamicBoneWeights && bm.index == 0)
            {
                var recalBwKernel = computeShader.FindKernel("AdjustSkinBindings"); 

                SetDefaultShaderProperties(cmd, bm, recalBwKernel, computeShader, asCloth);
                cmd.SetComputeIntParam(computeShader, "_IndexOffset", 0);
                cmd.SetComputeBufferParam(computeShader, recalBwKernel, "_ClothingVertexDeltasReadOnly", currentOffsetsBuffer); 
                cmd.SetComputeBufferParam(computeShader, recalBwKernel, "_SkinBindingsReadOnly", bindings.BoneWeightsBuffer);
                cmd.SetComputeBufferParam(computeShader, recalBwKernel, "_SkinBindings", dynamicBoneWeightsBuffer);
                cmd.SetComputeBufferParam(computeShader, recalBwKernel, "_BodySkinBindings", bm.attachedMeshV2.SubData.BoneWeightsBuffer);
                cmd.SetComputeBufferParam(computeShader, recalBwKernel, "_Deltas", PersistentJobDataTracker.GetEmptyGraphicsBuffer()); 
                cmd.SetComputeIntParam(computeShader, "_DeltasIndexOffset", -1);

                int dispatchGroups = Mathf.CeilToInt(bm.clothingVertexIndexCount / (float)threadGroupSize);
                cmd.DispatchCompute(computeShader, recalBwKernel, dispatchGroups, 1, 1);
            }

            if (swapBuffers) bufferSwapFlag = !bufferSwapFlag;
        }

        protected UnityEvent OnDispose;
        public void ListenForDispose(UnityAction listener)
        {
            if (listener == null) return;

            if (OnDispose == null) OnDispose = new UnityEvent();
            OnDispose.AddListener(listener);
        }
        public void EndListenForDispose(UnityAction listener) 
        {
            if (OnDispose == null) return;
            OnDispose.RemoveListener(listener);
        }

        void OnDestroy() 
        { 
            Dispose();

            if (boundMeshes != null && boundMeshes.Count > 0)
            {
                if (shapeContributingBoundMeshes.Count > 0)
                {
                    var bm = shapeContributingBoundMeshes[0];
                    if (bm.attachedMeshV2 != null)
                    {
                        var allClothingMaterials = AllClothingMaterials();

                        bm.attachedMeshV2.UnbindSkinningMatricesBufferFromMaterials(allClothingMaterials);
                        bm.attachedMeshV2.UnbindStandaloneShapesControlBufferFromMaterials(allClothingMaterials);
                        bm.attachedMeshV2.UnbindMuscleGroupsControlBufferFromMaterials(allClothingMaterials);
                        bm.attachedMeshV2.UnbindFatGroupsControlBufferFromMaterials(allClothingMaterials);
                    }
                }

                boundMeshes.Clear();
                shapeContributingBoundMeshes.Clear();
            }

            if (clothingMaterials != null)
            {
                foreach(var kvp in clothingMaterials)
                {
                    if (kvp.Value != null) Destroy(kvp.Value);
                }
                clothingMaterials.Clear(); 
                clothingMaterials = null; 
            }

            if (shaderIsInstantiated)
            {
                Destroy(computeShader);
                computeShader = null; 
            }
        }

        public void Dispose()
        {
            OnDispose?.Invoke();

            ReleaseBuffers(); 
        }

        void ReleaseBuffers()
        {
            if (cbClothingOffsetsA != null) { cbClothingOffsetsA.Release(); cbClothingOffsetsA = null; }
            if (cbClothingOffsetsDisplay != null) { cbClothingOffsetsDisplay.Release(); cbClothingOffsetsDisplay = null; }
            lastWrittenOffsetsBuffer = null;
            displayHasResult = false;
            if (cbClothingOffsetsB != null) { cbClothingOffsetsB.Release(); cbClothingOffsetsB = null; }
            if (cbClothingProxyDeltasA != null) { cbClothingProxyDeltasA.Release(); cbClothingProxyDeltasA = null; }
            if (cbClothingProxyDeltasB != null) { cbClothingProxyDeltasB.Release(); cbClothingProxyDeltasB = null; } 

            if (stretchBuffer != null) { stretchBuffer.Release(); stretchBuffer = null; }

            if (dynamicBoneWeightsBuffer != null) { dynamicBoneWeightsBuffer.Release(); dynamicBoneWeightsBuffer = null; }

            if (worldSpaceVertexDataBuffer != null) { worldSpaceVertexDataBuffer.Release(); worldSpaceVertexDataBuffer = null; }

            foreach (var kvp in boundTuckOffsets) if (kvp.Value != null) kvp.Value.Release();
            boundTuckOffsets.Clear();
            if (tuckPreparedTriangles != null) { tuckPreparedTriangles.Release(); tuckPreparedTriangles = null; }

            if (boundMeshes != null)
            {
                foreach (var bm in boundMeshes)
                {
                    if (bm == null) continue;
                    bm.Release();
                }
                boundMeshes.Clear();
            }
            if (shapeContributingBoundMeshes != null) shapeContributingBoundMeshes.Clear();

            shapeIdToBufferIndexOffsets.Clear(); 
        }

        protected IEnumerator BindCharacterMeshRoutine(CustomizableCharacterMeshV2 meshV2, int index)
        {
            if (bindings == null) throw new InvalidOperationException("Call SetupFromBindings(...) before binding character meshes.");

            if (meshV2 == null) throw new ArgumentNullException(nameof(meshV2));

            while (!meshV2.HasValidInstance) yield return null; 

            var subData = meshV2.SubData;

            var bm = new BoundMeshData();
            bm.index = index;
            bm.attachedMeshV2 = meshV2;
            bm.vertexCount = subData != null ? subData.VertexCount : 0;

            var binding = bindings.perBodyBindings[index];
            bm.clothingVertexIndexCount = binding.BindingMaskLength;
            bm.binding = binding;
            bool isMaskOnly = binding.maskOnly;
            if (!isMaskOnly)
            {
                bm.cbBindingLocalIndices = binding.LocalIndicesBuffer;
                bm.cbBindingIndices = binding.IndicesBuffer;
                bm.cbBindingWeights = binding.WeightsBuffer;
                bm.cbCollisionTriangles = binding.CollisionTrianglesBuffer;
            }

            var maskBinding = FindMatchingBinding(maskBindings, binding, meshV2) ?? binding;

            var pushBackBinding = binding;
            bool pushBackBindingIsDifferent = false;
            var foundPushBackBinding = FindMatchingBinding(pushBackVertexBindings, binding, meshV2);
            if (foundPushBackBinding != null)
            {
                pushBackBinding = foundPushBackBinding;
                pushBackBindingIsDifferent = true;
            }

            if (!isMaskOnly && pushBackBinding.HasPushBackVertices)
            {
                if (pushBackBindingIsDifferent)
                {
                    bm.pushbackVerticesIsLocal = true;
                    using (var pushBackVertices = new NativeList<PushBackVertex>(pushBackBinding.pushBackVertices.Length, Allocator.Temp))
                    {
                        for(int i = 0; i < bm.binding.pushBackVertices.Length; i++)
                        {
                            var pushBackVertex = bm.binding.pushBackVertices[i];
                            for(int j = 0; j < pushBackBinding.pushBackVertices.Length; j++)
                            {
                                var pushBackVertex2 = pushBackBinding.pushBackVertices[j];
                                if (pushBackVertex.vertexIndex == pushBackVertex2.vertexIndex)
                                {
                                    pushBackVertices.Add(pushBackVertex);
                                    break;
                                }
                            }
                        }

                        bm.cbPushbackVertices = new ComputeBuffer(pushBackVertices.Length, UnsafeUtility.SizeOf(typeof(PushBackVertex)), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                        bm.cbPushbackVertices.SetData(pushBackVertices.AsArray()); 
                    }
                }
                else
                {
                    bm.pushbackVerticesIsLocal = false;
                    bm.cbPushbackVertices = pushBackBinding.PushBackVerticesBuffer;
                }

                bm.cbWorldSpaceVertexDataBuffer = new ComputeBuffer(subData.VertexCount, UnsafeUtility.SizeOf(typeof(MeshVertexData)));
                bm.cbFinalDeltas = new ComputeBuffer(subData.VertexCount, UnsafeUtility.SizeOf(typeof(MeshVertexDelta)));
                using (var initData = new NativeArray<MeshVertexDelta>(subData.VertexCount, Allocator.Temp, NativeArrayOptions.ClearMemory))
                {
                    bm.cbFinalDeltas.SetData(initData);
                }

                var mats = meshV2.MaterialInstances;
                if (mats != null)
                {
                    foreach (var mat in mats)
                    {
                        if (mat == null) continue;
                        //mat.EnableKeyword("USE_FINAL_WORLD_DELTAS");
                        mat.SetBuffer(bodyMatProp_finalWorldDeltas, bm.cbFinalDeltas);
                    }
                }
            }

            if (!isMaskOnly)
            {
                bm.sdfTexture = meshV2.GetComponent<Collision3dTexture>();
                if (bm.sdfTexture != null)
                {
                    // Molding against a stale SDF wastes iterations; re-run the follow-up iterations once the fresh volume is live.
                    bm.sdfTexture.OnBakeCompleted -= DispatchDefaultIterations;
                    bm.sdfTexture.OnBakeCompleted += DispatchDefaultIterations;
                    foreach (var output in bm.sdfTexture.Outputs())
                    {
                        string shapeId = SdfIdToShapeId(output);
                        int shapeFrame = output.HasMeshShape ? output.MeshShapeFrame : 0;
                        if (!shapeIdToBufferIndexOffsets.ContainsKey(shapeId))
                        {
                            shapeIdToBufferIndexOffsets[shapeId] = GetOffsetsBufferStartIndexAndGrow(shapeFrame);

                            if (output.HasMeshShape)
                            {
                                foreach (var bm2 in shapeContributingBoundMeshes)
                                {
                                    if (bm2 == null || ReferenceEquals(bm, bm2)) continue;
                                    bm2.TryAddShapeIdToLocalDeltaBufferIndexOffset(shapeId, shapeFrame);
                                }
                            }
                        }

                        if (!output.HasMeshShape)
                        {
                            bm.shapeIdToLocalDeltaBufferIndexOffsets[shapeId] = new int3(0, 0, 0);
                        }
                    }
                }


                foreach (var shapeEntry in shapeIdToBufferIndexOffsets)
                {
                    var shapeId = shapeEntry.Key;
                    var bufferOffset = shapeEntry.Value;

                    if (bufferOffset.x <= 0) continue; // is default shape

                    if (!bm.shapeIdToLocalDeltaBufferIndexOffsets.ContainsKey(shapeId))
                    {
                        bm.TryAddShapeIdToLocalDeltaBufferIndexOffset(shapeId, bufferOffset.y);
                    }
                }

                // attach instance buffers if available
                meshV2.TryGetInstanceBuffer<MeshVertexDelta>(subData.PerVertexDeltaDataPropertyName, out bm.deltaInstanceBuffer);
                meshV2.TryGetInstanceBuffer<MeshVertexDelta>(subData.PerVertexPreviousDeltaDataPropertyName, out bm.prevDeltaInstanceBuffer);

            }

            boundMeshes.Add(bm);
            if (!isMaskOnly) shapeContributingBoundMeshes.Add(bm);

            if (!isMaskOnly)
            {

                bm.MarkDirty();
                bm.meshListener = () =>
                {
                    bm.MarkDirty();
                    if (!enabled || !gameObject.activeInHierarchy) return;

                    StartCoroutine(OnBodyShapeChanged(bm));
                };
                meshV2.AddListener(API.Unity.ICustomizableCharacter.ListenableEvent.OnAnyDataChanged, bm.meshListener);

                if (index == 0)
                {
                    var allClothingMaterials = AllClothingMaterials();

                    //float cx = math.cos(-bm.eulerOffsetRadians.x);
                    //float sx = math.sin(-bm.eulerOffsetRadians.x);
                    //float cy = math.cos(-bm.eulerOffsetRadians.y);
                    //float sy = math.sin(-bm.eulerOffsetRadians.y);
                    //float cz = math.cos(-bm.eulerOffsetRadians.z);
                    //float sz = math.sin(-bm.eulerOffsetRadians.z);

                    meshV2.BindSkinningMatricesBufferToMaterials(allClothingMaterials);
                    meshV2.BindStandaloneShapesControlBufferToMaterials(allClothingMaterials);
                    meshV2.BindMuscleGroupsControlBufferToMaterials(allClothingMaterials);
                    meshV2.BindFatGroupsControlBufferToMaterials(allClothingMaterials);
                    foreach (var mat in AllClothingMaterialsWithProxyFlag())
                    {
                        if (mat.Item1 == null) continue;

                        meshV2.MeshGroup2.ApplyMainMaterialOverrides(mat.Item1, false);

                        mat.Item1.SetInt(subData.RigInstanceIDPropertyName, meshV2.RigInstanceID);
                        mat.Item1.SetInt(subData.CharacterInstanceIDPropertyName, meshV2.CharacterInstanceID);
                        mat.Item1.SetFloat(subData.BustMixPropertyName, Mathf.Clamp01(meshV2.BustSize));
                        mat.Item1.SetBuffer(subData.MeshShapeIndicesPropertyName, subData.MeshShapeIndicesBuffer);
                        mat.Item1.SetBuffer(subData.MeshShapeFrameDeltasPropertyName, subData.MeshShapeFrameDeltasBuffer);
                        mat.Item1.SetBuffer(subData.MuscleGroupInfluencesPropertyName, subData.MuscleGroupInfluencesBuffer);
                        mat.Item1.SetBuffer(subData.FatGroupInfluencesPropertyName, subData.FatGroupInfluencesBuffer);
                        mat.Item1.SetInteger(subData.FlexShapeIndexPropertyName, subData.FlexShape);
                        mat.Item1.SetInteger("_CharacterVertexCount", subData.VertexCount);
                        mat.Item1.SetBuffer("_CharacterVertices", subData.VerticesBuffer);
                        mat.Item1.SetBuffer("_BindingIndices", bm.cbBindingIndices);
                        mat.Item1.SetBuffer("_BindingWeights", bm.cbBindingWeights);
                        mat.Item1.SetBuffer("_ClothingStretch", stretchBuffer);

                        if (!mat.Item2)
                        {
                            mat.Item1.SetInt("_VertexCount", vertexCount);
                            Debug.Log("Binding clothing material to skin bindings buffer: " + mat.Item1.name);
                            mat.Item1.SetBuffer(clothingMatProp_skinBindings, dynamicBoneWeightsBuffer == null ? bindings.BoneWeightsBuffer : dynamicBoneWeightsBuffer);
                        }
                    }


                    ApplyBoundsFromBodyReference(meshV2.FirstRenderer);
                }

            }

            if (maskBinding.HasMaskedVertices && bm.attachedMeshV2.RequestVertexMask())
            {

                bm.vertexMaskRebuildListener = () =>
                {
                    if (!enabled || !gameObject.activeInHierarchy) return;
                    bm.attachedMeshV2.WriteToVertexMask(maskBinding.maskedVertices); 
                    bm.attachedMeshV2.MeshGroup2.ApplyVertexMaskMaterialOverrides(bm.attachedMeshV2.MaterialInstances); 
                };

                bm.attachedMeshV2.ListenForVertexMaskRebuild(bm.vertexMaskRebuildListener); 
                bm.vertexMaskRebuildListener(); // <- apply the mask immediately
            }
        }
        /// <summary>
        /// Finds the per body binding in a secondary bindings asset (mask/push back overrides) that targets the same body mesh. Matches by mesh reference first, then by mesh name (runtime mesh or fallback name).
        /// </summary>
        protected static BodyMoldBindings.BodyMeshBinding FindMatchingBinding(BodyMoldBindings source, BodyMoldBindings.BodyMeshBinding binding, CustomizableCharacterMeshV2 meshV2)
        {
            if (source == null || source.perBodyBindings == null || binding == null) return null;

            foreach (var b in source.perBodyBindings)
            {
                if (b != null && b.mesh != null && ReferenceEquals(b.mesh, binding.mesh)) return b;
            }

            Mesh runtimeMesh = null;
            try { runtimeMesh = meshV2 == null || meshV2.SubData == null ? null : meshV2.SubData.Mesh; } catch { }

            foreach (var b in source.perBodyBindings)
            {
                if (b == null) continue;
                if (runtimeMesh != null && ReferenceEquals(b.mesh, runtimeMesh)) return b;
                var name = b.FallbackMeshName;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (name == binding.FallbackMeshName || (runtimeMesh != null && name == runtimeMesh.name)) return b;
            }

            return null;
        }

        public void BindCharacterMesh(CustomizableCharacterMeshV2 meshV2, int index)
        {
            StartCoroutine(BindCharacterMeshRoutine(meshV2, index)); 
        }

        protected void RecalculateNormals()
        {
            var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(RecalculateNormals)}");

            RecalculateNormals(cmd);

            Graphics.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
        protected void RecalculateNormals(CommandBuffer cmd)
        {
            foreach (var bm in shapeContributingBoundMeshes)
            {
                if (bm == null) continue; 

                RecalculateNormals(cmd, bm);
            }
        } 

        /// <summary>
        /// Ping-pongs standalone crevice bridging passes after a mold dispatch. Returns the buffer holding the final result.
        /// </summary>
        protected ComputeBuffer DispatchCreviceBridgePasses(CommandBuffer cmd, BoundMeshData bm, int passes)
        {
            var kernel = computeShader.FindKernel("BodyMold_CreviceBridge");
            SetDefaultShaderProperties(cmd, bm, kernel, computeShader, false);

            ComputeBuffer currentOffsetsBuffer = bufferSwapFlag ? cbClothingOffsetsA : cbClothingOffsetsB;
            int dispatchGroups = Mathf.CeilToInt(bm.clothingVertexIndexCount / 256f);
            for (int p = 0; p < passes; p++)
            {
                bufferSwapFlag = !bufferSwapFlag; // last written buffer becomes the read buffer
                if (bufferSwapFlag)
                {
                    currentOffsetsBuffer = cbClothingOffsetsA;
                    cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltasReadOnly", cbClothingOffsetsB);
                    cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingProxyNormalDeltasReadOnly", recalculateNormalsAfterMold ? cbClothingProxyDeltasB : PersistentJobDataTracker.GetEmptyComputeBuffer());
                    cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingProxyNormalDeltas", recalculateNormalsAfterMold ? cbClothingProxyDeltasA : PersistentJobDataTracker.GetEmptyComputeBuffer());
                }
                else
                {
                    currentOffsetsBuffer = cbClothingOffsetsB;
                    cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltasReadOnly", cbClothingOffsetsA);
                    cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingProxyNormalDeltasReadOnly", recalculateNormalsAfterMold ? cbClothingProxyDeltasA : PersistentJobDataTracker.GetEmptyComputeBuffer());
                    cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingProxyNormalDeltas", recalculateNormalsAfterMold ? cbClothingProxyDeltasB : PersistentJobDataTracker.GetEmptyComputeBuffer());
                }
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltas", currentOffsetsBuffer);

                foreach (var entry in shapeIdToBufferIndexOffsets)
                {
                    cmd.SetComputeIntParam(computeShader, "_IndexOffset", entry.Value.z);
                    cmd.DispatchCompute(computeShader, kernel, dispatchGroups, 1, 1);
                }
            }

            if (bm.index == 0) UpdateClothingMaterials(currentOffsetsBuffer);
            return currentOffsetsBuffer;
        }

        protected void RecalculateNormals(BoundMeshData bm)
        {
            if (bm.binding == null || bm.binding.maskOnly) return; 

            var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(RecalculateNormals)}");

            RecalculateNormals(cmd, bm);

            Graphics.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
        protected void RecalculateNormals(CommandBuffer cmd, BoundMeshData bm)
        {
            if (bm.binding == null || bm.binding.maskOnly) return;

            var kernel = computeShader.FindKernel("BodyMold_RecalculateNormals");  

            SetDefaultShaderProperties(cmd, bm, kernel, computeShader, false); 

            cmd.SetComputeFloatParam(computeShader, "_NormalRecalculationBlend", normalRecalculationBlend); 

            ComputeBuffer currentOffsetsBuffer;
            if (bufferSwapFlag)
            {
                currentOffsetsBuffer = cbClothingOffsetsA;
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltasReadOnly", cbClothingOffsetsB);
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltas", currentOffsetsBuffer);
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingProxyNormalDeltasReadOnly", recalculateNormalsAfterMold ? cbClothingProxyDeltasB : PersistentJobDataTracker.GetEmptyComputeBuffer());

                if (bm.index == 0)
                {
                    UpdateClothingMaterials(currentOffsetsBuffer);
                }
            }
            else
            {
                currentOffsetsBuffer = cbClothingOffsetsB;
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltasReadOnly", cbClothingOffsetsA); 
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltas", currentOffsetsBuffer);
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingProxyNormalDeltasReadOnly", recalculateNormalsAfterMold ? cbClothingProxyDeltasA : PersistentJobDataTracker.GetEmptyComputeBuffer());

                if (bm.index == 0)
                {
                    UpdateClothingMaterials(currentOffsetsBuffer);
                }
            }

            foreach (var entry in shapeIdToBufferIndexOffsets)
            {
                string shapeId = entry.Key;
                var bufferOffset = entry.Value;
                cmd.SetComputeIntParam(computeShader, "_IndexOffset", bufferOffset.z);

                if (bufferOffset.x > 0 && bm.shapeIdToLocalDeltaBufferIndexOffsets.TryGetValue(shapeId, out int3 localBufferOffset))
                {
                    cmd.SetComputeBufferParam(computeShader, kernel, "_Deltas", bm.attachedMeshV2.SubData.MeshShapeFrameDeltasBuffer); 
                    cmd.SetComputeIntParam(computeShader, "_DeltasIndexOffset", localBufferOffset.z);
                }
                else
                {
                    cmd.SetComputeBufferParam(computeShader, kernel, "_Deltas", PersistentJobDataTracker.GetEmptyGraphicsBuffer());
                    cmd.SetComputeIntParam(computeShader, "_DeltasIndexOffset", -1);
                }

                int dispatchGroups = Mathf.CeilToInt(bm.clothingVertexIndexCount / 256f);  
                cmd.DispatchCompute(computeShader, kernel, dispatchGroups, 1, 1);   
            }

            //bufferSwapFlag = !bufferSwapFlag;
            // DO NOT SWAP BUFFER FLAG
            // RecalculateNormals only modifies normals in the main buffer for rendering
            // It should not interfere with the molding ping-pong cycle
            // The molding kernel controls the buffer swap
        }

        public void MarkAllBoundMeshesDirty()
        {
            if (boundMeshes != null)
            {
                foreach (var mesh in boundMeshes) if (mesh != null) mesh.MarkDirty();
            }
        }

        protected int queuedIterations;
        protected int queuedClothIterations;

        [Min(1), Tooltip("How many queued molding iterations to dispatch per frame.")]
        public int iterationsPerFrame = 4;

        public void DispatchDefaultIterations()
        {
            queuedIterations = 1 + Mathf.Min(10, shapeChangeFollowUpIterations); 
            queuedClothIterations = 1 + shapeChangeFollowUpIterations;
        }

        protected IEnumerator OnBodyShapeChanged(BoundMeshData bm) 
        {
            yield return null;

            DispatchDefaultIterations();
        } 

        protected void PrepareLiveClothingVertexData(CommandBuffer cmd)
        {
            bool isLocalCommandBuffer = cmd == null;
            if (isLocalCommandBuffer) cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(PrepareLiveClothingVertexData)}");

            PrepareShader(cmd);

            var kernel = computeShader.FindKernel("PrepareLiveVertexData");

            ComputeBuffer currentOffsetsBuffer;
            ComputeBuffer proxyNormalOffsetsBuffer;
            if (bufferSwapFlag)
            {
                currentOffsetsBuffer = cbClothingOffsetsB;
                if (recalculateNormalsAfterMold) proxyNormalOffsetsBuffer = cbClothingProxyDeltasB; else proxyNormalOffsetsBuffer = PersistentJobDataTracker.GetEmptyComputeBuffer(); 
            }
            else
            {
                currentOffsetsBuffer = cbClothingOffsetsA;
                if (recalculateNormalsAfterMold) proxyNormalOffsetsBuffer = cbClothingProxyDeltasA; else proxyNormalOffsetsBuffer = PersistentJobDataTracker.GetEmptyComputeBuffer(); 
            }

            cmd.SetComputeBufferParam(computeShader, kernel, "_LiveBodyVertexData", bindings.VertexDataBuffer); // <- despite the property name, this is the original clothing vertex data buffer
            cmd.SetComputeBufferParam(computeShader, kernel, "_Deltas", currentOffsetsBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingProxyNormalDeltasReadOnly", proxyNormalOffsetsBuffer);  
            cmd.SetComputeBufferParam(computeShader, kernel, "_SkinBindingsReadOnly", bindings.BoneWeightsBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_SkinningMatrices", shapeContributingBoundMeshes[0].attachedMeshV2.SkinningMatricesBuffer.BufferThisFrame);
            cmd.SetComputeBufferParam(computeShader, kernel, "_OutputVertexData", worldSpaceVertexDataBuffer);
            cmd.SetComputeIntParam(computeShader, "_InstanceID", shapeContributingBoundMeshes[0].attachedMeshV2.RigInstanceID);
            cmd.SetComputeIntParam(computeShader, "_LiveDeltasIndexOffset", 0);
            cmd.SetComputeIntParam(computeShader, "_BoneCount", shapeContributingBoundMeshes[0].attachedMeshV2.SubData.BoneCount); 
            cmd.SetComputeIntParam(computeShader, "_VertexCount", mainMesh.vertexCount);

            int dispatchGroups = Mathf.CeilToInt(mainMesh.vertexCount / 256f);
            cmd.DispatchCompute(computeShader, kernel, dispatchGroups, 1, 1);

            if (isLocalCommandBuffer)
            {
                Graphics.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }
        }

        protected void PrepareLiveBodyMeshVertexData(CommandBuffer cmd, BoundMeshData bm)
        {
            bool isLocalCommandBuffer = cmd == null;
            if (isLocalCommandBuffer) cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(PrepareLiveBodyMeshVertexData)}");

            var kernel = computeShader.FindKernel("PrepareLiveVertexData");

            cmd.SetComputeBufferParam(computeShader, kernel, "_LiveBodyVertexData", bm.attachedMeshV2.SubData.VertexDataBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_Deltas", bm.deltaInstanceBuffer.BufferThisFrame);
            cmd.SetComputeBufferParam(computeShader, kernel, "_SkinBindingsReadOnly", bm.attachedMeshV2.SubData.BoneWeightsBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_SkinningMatrices", bm.attachedMeshV2.SkinningMatricesBuffer.BufferThisFrame);
            cmd.SetComputeBufferParam(computeShader, kernel, "_OutputVertexData", bm.cbWorldSpaceVertexDataBuffer); 
            cmd.SetComputeIntParam(computeShader, "_InstanceID", bm.attachedMeshV2.RigInstanceID);
            cmd.SetComputeIntParam(computeShader, "_LiveDeltasIndexOffset", bm.attachedMeshV2.InstanceSlot * bm.attachedMeshV2.SubData.VertexCount);
            cmd.SetComputeIntParam(computeShader, "_BoneCount", bm.attachedMeshV2.SubData.BoneCount);
            cmd.SetComputeIntParam(computeShader, "_VertexCount", bm.attachedMeshV2.SubData.VertexCount);

            int dispatchGroups = Mathf.CeilToInt(bm.attachedMeshV2.SubData.VertexCount / 256f);
            cmd.DispatchCompute(computeShader, kernel, dispatchGroups, 1, 1);

            if (isLocalCommandBuffer)
            {
                Graphics.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }
        }

        [Tooltip("Experimental: push body vertices back out of clothing. Disabled by default (previously hard-disabled).")]
        public bool enableBodyPushBack = false;

        protected void PushBackBodyVertices(CommandBuffer cmd, BoundMeshData bm)
        {
            if (!enableBodyPushBack) return;
            bool isLocalCommandBuffer = cmd == null;
            if (isLocalCommandBuffer) cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(PushBackBodyVertices)}");

            var kernel = computeShader.FindKernel("PushBackBodyFromClothing");

            cmd.SetComputeIntParam(computeShader, "_InstanceID", bm.attachedMeshV2.RigInstanceID);
            cmd.SetComputeIntParam(computeShader, "_VertexCount", bm.binding.PushBackVerticesCount);
            cmd.SetComputeIntParam(computeShader, "_BodyVertexCount", bm.attachedMeshV2.SubData.VertexCount);

            cmd.SetComputeBufferParam(computeShader, kernel, "_TargetTriangles", bindings.TrianglesBuffer);

            cmd.SetComputeBufferParam(computeShader, kernel, "_LiveBodyVertexData", bm.cbWorldSpaceVertexDataBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_LiveClothVertexData", worldSpaceVertexDataBuffer);

            cmd.SetComputeBufferParam(computeShader, kernel, "_AnchorMap", bm.cbPushbackVertices);

            cmd.SetComputeBufferParam(computeShader, kernel, "_PushBackDeltas", bm.cbFinalDeltas); 

            int dispatchGroups = Mathf.CeilToInt(bm.binding.PushBackVerticesCount / 64f);
            cmd.DispatchCompute(computeShader, kernel, dispatchGroups, 1, 1);

            if (isLocalCommandBuffer)
            {
                Graphics.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }
        }

        // Unbind
        public bool UnbindCharacterMesh(CustomizableCharacterMeshV2 meshV2) 
        {
            if (meshV2 == null) return false;
            if (boundMeshes == null) return false;
            for(int i = shapeContributingBoundMeshes.Count - 1; i >= 0; --i)
            {
                var bm = shapeContributingBoundMeshes[i];
                if (bm == null) continue;
                if (bm.attachedMeshV2 == meshV2)
                {
                    shapeContributingBoundMeshes.RemoveAt(i);
                    break;
                }
            }
            for (int i = boundMeshes.Count - 1; i >= 0; --i)
            {
                var bm = boundMeshes[i];
                if (bm == null) continue;
                if (bm.attachedMeshV2 == meshV2)
                {
                    bm.Release();
                    boundMeshes.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public void Awake()
        {
            Prewarm();
        }

        public void Start()
        {
            if (bindings != null) SetupFromBindings(bindings);
        }

        protected void OnEnable()
        {
            if (!activeSystems.Contains(this)) activeSystems.Add(this);
            if (boundMeshes != null)
            {
                foreach (var bm in boundMeshes)
                {
                    if (bm == null || bm.attachedMeshV2 == null) continue;
                    if (bm.meshListener != null && bm.binding != null && !bm.binding.maskOnly) bm.attachedMeshV2.AddListener(API.Unity.ICustomizableCharacter.ListenableEvent.OnAnyDataChanged, bm.meshListener);
                    if (bm.sdfTexture != null) { bm.sdfTexture.OnBakeCompleted -= DispatchDefaultIterations; bm.sdfTexture.OnBakeCompleted += DispatchDefaultIterations; }
                    if (bm.vertexMaskRebuildListener != null) 
                    { 
                        bm.attachedMeshV2.ListenForVertexMaskRebuild(bm.vertexMaskRebuildListener); 
                        bm.vertexMaskRebuildListener();
                    }
                }

                ComputeBufferPoolUploader.ListenPostUpload(UpdateA);
                ComputeBufferPoolUploader.ListenPostUpload(UpdateB);
            }
        }

        protected void OnDisable()
        {
            activeSystems.Remove(this);
            if (boundMeshes != null)
            {
                foreach (var bm in boundMeshes)
                {
                    if (bm == null || bm.attachedMeshV2 == null) continue; 
                    if (bm.meshListener != null) bm.attachedMeshV2.RemoveListener(API.Unity.ICustomizableCharacter.ListenableEvent.OnAnyDataChanged, bm.meshListener);
                    if (bm.sdfTexture != null) bm.sdfTexture.OnBakeCompleted -= DispatchDefaultIterations;
                    if (bm.vertexMaskRebuildListener != null)
                    {
                        bm.attachedMeshV2.EndListenForVertexMaskRebuild(bm.vertexMaskRebuildListener); 
                        bm.attachedMeshV2.RebuildVertexMask();
                    }
                }
            }

            ComputeBufferPoolUploader.EndListenPostUpload(UpdateA);
            ComputeBufferPoolUploader.EndListenPostUpload(UpdateB); 
        }

        protected void UpdateA()
        {
            if (queuedIterations <= 0 && queuedClothIterations <= 0) return;
            if (kernelHandle < 0) return; // not initialized yet; keep the queued iterations until it is
            int budget = Mathf.Max(1, iterationsPerFrame);
            for (int i = 0; i < budget && (queuedIterations > 0 || queuedClothIterations > 0); i++) UpdateAStep();
            if (queuedIterations <= 0 && queuedClothIterations <= 0) PublishMoldResult();
        }

        protected void UpdateAStep()
        {
            if (queuedIterations > 0)
            {
                try
                {
                    var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(UpdateA)}");

                    DispatchIterations(cmd, 1, false);
                    if (recalculateNormalsAfterMold) RecalculateNormals(cmd);

                    Graphics.ExecuteCommandBuffer(cmd);
                    CommandBufferPool.Release(cmd);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }

                queuedIterations--;
            }
            else if (queuedClothIterations > 0)
            {
                try
                {
                    var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(UpdateA)}");

                    DispatchIterations(cmd, 1, true);
                    if (recalculateNormalsAfterMold) RecalculateNormals(cmd);

                    Graphics.ExecuteCommandBuffer(cmd); 
                    CommandBufferPool.Release(cmd);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }

                queuedClothIterations--; 
            }
        }

        protected void PublishMoldResult()
        {
            if (lastWrittenOffsetsBuffer == null || cbClothingOffsetsDisplay == null) return;
            if (!hideIntermediateMolding && !enableTucking)
            {
                NotifyMoldPublished();
                return;
            }

            try
            {
                var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(PublishMoldResult)}");
                var kernel = computeShader.FindKernel("BodyMold_CopyDeltas");
                int count = Mathf.Min(lastWrittenOffsetsBuffer.count, cbClothingOffsetsDisplay.count);
                cmd.SetComputeBufferParam(computeShader, kernel, "_Deltas", lastWrittenOffsetsBuffer);
                cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltas", cbClothingOffsetsDisplay);
                cmd.SetComputeIntParam(computeShader, "_VertexCount", count);
                cmd.DispatchCompute(computeShader, kernel, Mathf.CeilToInt(count / 256f), 1, 1);

                if (enableTucking) DispatchTuck(cmd);

                Graphics.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);

                displayHasResult = true;
                UpdateClothingMaterials(lastWrittenOffsetsBuffer);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }

            NotifyMoldPublished();
        }

        /// <summary>Final (published) offsets of this mold, including any tuck already applied.</summary>
        public ComputeBuffer PublishedOffsetsBuffer => displayHasResult && cbClothingOffsetsDisplay != null ? cbClothingOffsetsDisplay : lastWrittenOffsetsBuffer;
        public BodyMoldBindings Bindings => bindings;
        public bool IsMolding => queuedIterations > 0 || queuedClothIterations > 0;

        protected void NotifyMoldPublished()
        {
            OnMoldPublished?.Invoke(this);

            if (tuckNotifyDepth > 8) return;
            tuckNotifyDepth++;
            try
            {
                for (int i = activeSystems.Count - 1; i >= 0; i--)
                {
                    var system = i < activeSystems.Count ? activeSystems[i] : null;
                    if (system == null || ReferenceEquals(system, this) || !system.enableTucking) continue;
                    if (system.IsTuckedUnder(this)) system.Retuck();
                }
            }
            finally
            {
                tuckNotifyDepth--;
            }
        }

        /// <summary>Re-applies the tuck pass on the last molded result (e.g. after a source clothing finishes molding).</summary>
        public void Retuck()
        {
            if (!enableTucking || IsMolding || lastWrittenOffsetsBuffer == null) return;
            PublishMoldResult();
        }

        public bool IsTuckedUnder(BodyMoldSystem source)
        {
            if (source == null || ReferenceEquals(source, this)) return false;
            if (tuckUnder != null && tuckUnder.Contains(source)) return true;
            return autoTuck && source.isActiveAndEnabled && source.rootTransform == rootTransform && source.clothingLayer > clothingLayer;
        }

        protected readonly List<BodyMoldSystem> tempTuckSources = new List<BodyMoldSystem>();
        protected List<BodyMoldSystem> GatherTuckSources()
        {
            tempTuckSources.Clear();
            if (tuckUnder != null)
            {
                foreach (var source in tuckUnder) if (source != null && !ReferenceEquals(source, this) && source.isActiveAndEnabled && !tempTuckSources.Contains(source)) tempTuckSources.Add(source);
            }
            if (autoTuck)
            {
                foreach (var source in activeSystems) if (IsTuckedUnder(source) && !tempTuckSources.Contains(source)) tempTuckSources.Add(source);
            }
            return tempTuckSources;
        }

        /// <summary>
        /// Early rejection using the baked vertex bounds: if the two meshes' bounds don't intersect (expanded by the tuck reach and margin), the tuck is skipped entirely.
        /// </summary>
        protected bool VertexBoundsOverlap(Vector3 minA, Vector3 maxA, bool hasA, Vector3 minB, Vector3 maxB, bool hasB)
        {
            if (!hasA || !hasB) return true; // no usable data, can't reject
            float margin = Mathf.Max(0f, tuckBoundsMargin) + Mathf.Max(0f, tuckMaxNormalDistance) + Mathf.Max(0f, tuckFaceExpansion);
            return TuckUtils.BoundsOverlap(minA, maxA, minB, maxB, margin);
        }

        protected const int tuckPreparedTriangleStride = sizeof(float) * 3 * 6;
        protected ComputeBuffer tuckPreparedTriangles;
        protected static float3[] tuckZeroData;

        protected void PrepareTuckSource(CommandBuffer cmd, BodyMoldSystem source, ComputeBuffer sourceOffsets, int sourceOffset)
        {
            var sourceBindings = source.bindings;
            int triCount = sourceBindings.TrianglesBuffer.count / 3;
            if (tuckPreparedTriangles == null || tuckPreparedTriangles.count < triCount)
            {
                if (tuckPreparedTriangles != null) tuckPreparedTriangles.Release();
                tuckPreparedTriangles = new ComputeBuffer(Mathf.Max(1, triCount), tuckPreparedTriangleStride);
            }

            var kernel = computeShader.FindKernel("BodyMold_TuckPrepareSource");
            cmd.SetComputeIntParam(computeShader, "_TuckSourceTriangleCount", triCount);
            cmd.SetComputeIntParam(computeShader, "_TuckSourceIndexOffset", sourceOffset);
            cmd.SetComputeFloatParam(computeShader, "_TuckMaxNormalDistance", Mathf.Max(0f, tuckMaxNormalDistance));
            cmd.SetComputeFloatParam(computeShader, "_TuckFaceExpansion", Mathf.Max(0f, tuckFaceExpansion));
            cmd.SetComputeBufferParam(computeShader, kernel, "_TuckSourceBaseVertexData", sourceBindings.VertexDataBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_TuckSourceDeltas", sourceOffsets);
            cmd.SetComputeBufferParam(computeShader, kernel, "_TuckSourceTriangles", sourceBindings.TrianglesBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_TuckPreparedTrianglesOut", tuckPreparedTriangles);
            cmd.DispatchCompute(computeShader, kernel, Mathf.Max(1, Mathf.CeilToInt(triCount / 256f)), 1, 1);
        }

        protected void SetTuckParams(CommandBuffer cmd, BodyMoldSystem source, int sourceIndexOffset, int targetIndexOffset, int vertexCount)
        {
            var sourceBindings = source.bindings;
            cmd.SetComputeIntParam(computeShader, "_TuckSourceTriangleCount", sourceBindings.TrianglesBuffer.count / 3);
            cmd.SetComputeIntParam(computeShader, "_TuckSourceIndexOffset", sourceIndexOffset);
            cmd.SetComputeIntParam(computeShader, "_TuckTargetIndexOffset", targetIndexOffset);
            cmd.SetComputeFloatParam(computeShader, "_TuckClearance", tuckClearance);
            cmd.SetComputeFloatParam(computeShader, "_TuckMaxNormalDistance", Mathf.Max(0f, tuckMaxNormalDistance));
            cmd.SetComputeFloatParam(computeShader, "_TuckFaceExpansion", Mathf.Max(0f, tuckFaceExpansion));
            cmd.SetComputeFloatParam(computeShader, "_TuckFaceExpansionFalloff", Mathf.Max(0f, tuckFaceExpansionFalloff));
            cmd.SetComputeFloatParam(computeShader, "_TuckStrength", tuckStrength);
            cmd.SetComputeIntParam(computeShader, "_VertexCount", vertexCount);
        }

        protected void DispatchTuck(CommandBuffer cmd)
        {
            if (bindings == null || mainMesh == null) return;

            var sources = GatherTuckSources();
            int vertexCount = mainMesh.vertexCount;
            bool anyBoundTucked = false;

            var boundKernel = computeShader.FindKernel("BodyMold_TuckBound");
            if (IsProxy)
            {
                foreach (var boundMesh in boundToProxy)
                {
                    if (boundMesh == null || boundMesh.Bindings == null) continue;
                    var buffer = GetBoundTuckOffsetsBuffer(boundMesh);
                    if (buffer != null)
                    {
                        if (tuckZeroData == null || tuckZeroData.Length < buffer.count) tuckZeroData = new float3[buffer.count];
                        cmd.SetBufferData(buffer, tuckZeroData, 0, 0, buffer.count);
                    }
                }
            }

            if (sources.Count > 0)
            {
                var kernel = computeShader.FindKernel("BodyMold_Tuck");
                foreach (var source in sources)
                {
                    var sourceBindings = source.bindings;
                    var sourceOffsets = source.PublishedOffsetsBuffer;
                    if (sourceBindings == null || sourceOffsets == null) continue;

                    if (VertexBoundsOverlap(bindings.minVertexPosition, bindings.maxVertexPosition, bindings.HasVertexBounds, sourceBindings.minVertexPosition, sourceBindings.maxVertexPosition, sourceBindings.HasVertexBounds))
                    {
                        // tuck every molded offset block, matching the source block by shape id (falls back to the source base block)
                        if (shapeIdToBufferIndexOffsets.Count <= 0)
                        {
                            DispatchTuckBlock(cmd, kernel, source, sourceOffsets, 0, 0, vertexCount);
                        }
                        else
                        {
                            bool didBaseBlock = false;
                            foreach (var entry in shapeIdToBufferIndexOffsets)
                            {
                                int targetOffset = entry.Value.z;
                                if (targetOffset == 0)
                                {
                                    if (didBaseBlock) continue;
                                    didBaseBlock = true;
                                }
                                int sourceOffset = source.shapeIdToBufferIndexOffsets.TryGetValue(entry.Key, out var sourceEntry) ? sourceEntry.z : 0;
                                if (sourceOffset + sourceBindings.VertexDataBuffer.count > sourceOffsets.count) sourceOffset = 0;
                                DispatchTuckBlock(cmd, kernel, source, sourceOffsets, sourceOffset, targetOffset, vertexCount);
                            }
                        }
                    }

                    if (IsProxy)
                    {
                        bool preparedBase = false;
                        foreach (var boundMesh in boundToProxy)
                        {
                            if (boundMesh == null) continue;
                            var boundBindings = boundMesh.Bindings;
                            // bound meshes purely follow their proxy (which is already tucked) unless they have their own baked tuck data
                            if (boundBindings == null || !boundBindings.HasTuckDirections) continue;
                            if (!boundTuckOffsets.TryGetValue(boundMesh, out var boundBuffer) || boundBuffer == null) continue;
                            if (!VertexBoundsOverlap(boundBindings.minVertexPosition, boundBindings.maxVertexPosition, boundBindings.HasVertexBounds, sourceBindings.minVertexPosition, sourceBindings.maxVertexPosition, sourceBindings.HasVertexBounds)) continue;

                            if (!preparedBase)
                            {
                                PrepareTuckSource(cmd, source, sourceOffsets, 0);
                                preparedBase = true;
                            }

                            SetTuckParams(cmd, source, 0, 0, boundBuffer.count);
                            cmd.SetComputeIntParam(computeShader, "_TuckBoundUseProxyDirections", 0);
                            cmd.SetComputeBufferParam(computeShader, boundKernel, "_TuckProxyDirections", bindings.TuckDirectionsBuffer);
                            cmd.SetComputeBufferParam(computeShader, boundKernel, "_TuckDirections", boundBindings.TuckDirectionsBuffer);
                            cmd.SetComputeBufferParam(computeShader, boundKernel, "_TuckBoundBaseVertexData", boundBindings.VertexDataBuffer);
                            cmd.SetComputeBufferParam(computeShader, boundKernel, "_TuckBoundProxyBindings", boundBindings.BindingsBuffer);
                            cmd.SetComputeBufferParam(computeShader, boundKernel, "_TuckBoundOffsets", boundBuffer);
                            cmd.SetComputeBufferParam(computeShader, boundKernel, "_ClothingVertexDeltasReadOnly", cbClothingOffsetsDisplay);
                            cmd.SetComputeBufferParam(computeShader, boundKernel, "_TuckPreparedTriangles", tuckPreparedTriangles);
                            cmd.DispatchCompute(computeShader, boundKernel, Mathf.CeilToInt(boundBuffer.count / 64f), 1, 1);
                            anyBoundTucked = true;
                        }
                    }
                }
            }

            if (IsProxy)
            {
                foreach (var boundMesh in boundToProxy)
                {
                    if (boundMesh == null) continue;
                    boundTuckOffsets.TryGetValue(boundMesh, out var boundBuffer);
                    foreach (var mat in boundMesh.Materials())
                    {
                        if (mat == null) continue;
                        if (boundBuffer != null) mat.SetBuffer(boundMatProp_tuckOffsets, boundBuffer);
                        mat.SetInt(boundMatProp_useTuckOffsets, anyBoundTucked && boundBuffer != null ? 1 : 0);
                    }
                }
            }
        }

        protected void DispatchTuckBlock(CommandBuffer cmd, int kernel, BodyMoldSystem source, ComputeBuffer sourceOffsets, int sourceOffset, int targetOffset, int vertexCount)
        {
            if (targetOffset + vertexCount > cbClothingOffsetsDisplay.count) return;

            PrepareTuckSource(cmd, source, sourceOffsets, sourceOffset);

            SetTuckParams(cmd, source, sourceOffset, targetOffset, vertexCount);
            cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingBaseVertexData", bindings.VertexDataBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_ClothingVertexDeltas", cbClothingOffsetsDisplay);
            cmd.SetComputeBufferParam(computeShader, kernel, "_TuckDirections", bindings.TuckDirectionsBuffer);
            cmd.SetComputeBufferParam(computeShader, kernel, "_TuckPreparedTriangles", tuckPreparedTriangles);
            cmd.DispatchCompute(computeShader, kernel, Mathf.CeilToInt(vertexCount / 64f), 1, 1);
        }

        protected ComputeBuffer GetBoundTuckOffsetsBuffer(BoundMesh boundMesh)
        {
            var boundBindings = boundMesh.Bindings;
            var mesh = boundBindings == null ? null : boundBindings.EditedMesh;
            if (mesh == null) return null;

            int count = Mathf.Max(1, mesh.vertexCount);
            if (boundTuckOffsets.TryGetValue(boundMesh, out var buffer) && buffer != null && buffer.count == count) return buffer;
            if (buffer != null) buffer.Release();

            buffer = new ComputeBuffer(count, UnsafeUtility.SizeOf(typeof(float3)));
            boundTuckOffsets[boundMesh] = buffer;
            return buffer;
        }

        protected void UpdateB()
        {
            // PrepareLive*VertexData only feed PushBackBodyVertices; skip the per-frame skinning dispatches entirely while push-back is disabled.
            if (!enableBodyPushBack) return;

            if (shapeContributingBoundMeshes != null)
            {
                foreach (var bm in shapeContributingBoundMeshes)
                {
                    if (bm == null || bm.attachedMeshV2 == null || bm.binding == null || bm.binding.maskOnly) continue;
                    if (bm.cbPushbackVertices != null)
                    {
                        var cmd = CommandBufferPool.Get($"{nameof(BodyMoldSystem)}.{nameof(UpdateB)}");

                        PrepareLiveClothingVertexData(cmd);
                        PrepareLiveBodyMeshVertexData(cmd, bm);
                        PushBackBodyVertices(cmd, bm);

                        Graphics.ExecuteCommandBuffer(cmd);
                        CommandBufferPool.Release(cmd);
                    }
                }
            }
        }
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Triangles32
    {
        public int4 trianglesA;
        public int4 trianglesB;
        public int4 trianglesC;
        public int4 trianglesD;

        public int4 trianglesE;
        public int4 trianglesF;
        public int4 trianglesG;
        public int4 trianglesH;
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct PushBackVertex
    {
        public int vertexIndex;
        public Triangles32 pushBackTriangles;
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct MaskedVertex
    {
        public int vertexIndex;
        public float masking;
    }

}
