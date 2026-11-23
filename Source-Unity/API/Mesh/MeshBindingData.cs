#if UNITY_2017_1_OR_NEWER

using System;
using System.IO;
using System.Runtime.InteropServices;

using UnityEngine;

using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using Unity.Jobs;

using Swole.DataStructures;
using Swole.Morphing;

namespace Swole
{
    public class MeshBindingData : ScriptableObject, IDisposable
    {
        [SerializeField]
        protected Mesh mesh;
        public Mesh OriginalMesh => mesh;
        public void SetOriginalMesh(Mesh mesh) => this.mesh = mesh;

        [SerializeField]
        private Mesh editedMesh;
        public Mesh EditedMesh
        {
            get
            {
                if (editedMesh == null)
                {
                    if (eulerOffset != Vector3.zero && mesh != null)
                    {
                        editedMesh = Instantiate(mesh);
                        editedMesh.name = mesh.name + "_BindingEdited";

                        var rotOffset = Quaternion.Euler(eulerOffset);
                        var vertices = editedMesh.vertices;
                        var normals = editedMesh.normals;
                        var tangents = editedMesh.tangents;

                        var blendShapes = editedMesh.GetBlendShapes();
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

                        editedMesh.vertices = vertices;

                        if (hasNormals)
                        {
                            editedMesh.normals = normals;
                        }
                        else
                        {
                            editedMesh.RecalculateNormals();
                        }

                        if (hasTangents)
                        {
                            editedMesh.tangents = tangents;
                        }
                        else if (hasNormals)
                        {
                            editedMesh.RecalculateTangents();
                        }

                        if (hasBlendShapes)
                        {
                            editedMesh.ClearBlendShapes();
                            foreach (var shape in blendShapes) shape.AddToMesh(editedMesh, false);
                        }

                        editedMesh.UploadMeshData(false);

#if UNITY_EDITOR
                        // never write assets (and trigger an asset database refresh/reload) mid gameplay; the in-memory mesh is used instead. Use the pre-generation toggle on FlexUpCharacter to write it in edit mode.
                        if (!Application.isPlaying)
                        {
                        UnityEditor.AssetDatabase.DisallowAutoRefresh();
                        try
                        {
                        string assetDir = UnityEditor.AssetDatabase.GetAssetPath(mesh);
                        assetDir = Path.GetDirectoryName(assetDir);
                        string assetPath = Path.Combine(assetDir, editedMesh.name + ".asset");
                        /*int j = 0;
                        while (UnityEditor.AssetDatabase.AssetPathExists(assetPath))
                        {
                            j++;
                            assetPath = Path.Combine(assetDir, editedMesh.name + "_" + j + ".asset");
                        }*/
#if UNITY_6000_0_OR_NEWER
                        if (UnityEditor.AssetDatabase.AssetPathExists(assetPath))
#else
                        if (UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
#endif
                        {
                            // This deletes the asset file and its corresponding .meta file
                            UnityEditor.AssetDatabase.DeleteAsset(assetPath);
                        }

                        UnityEditor.AssetDatabase.CreateAsset(editedMesh, assetPath);
                        UnityEditor.AssetDatabase.SaveAssets();
                        editedMesh = UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
                        UnityEditor.EditorUtility.SetDirty(this);
                        UnityEditor.AssetDatabase.SaveAssets();
                        }
                        finally
                        {
                            UnityEditor.AssetDatabase.AllowAutoRefresh();
                        }
                        }
#endif
                    }
                    else
                    {
                        return mesh;
                    }
                }

                return editedMesh;
            }
        }

        /// <summary>Makes sure the edited mesh asset exists (generating and saving it if needed). Call in edit mode.</summary>
        public void EnsureGenerated()
        {
            var _ = EditedMesh;
        }

        public Vector3 eulerOffset;

        public bool useCustomSkinning;

        [Header("Tucking"), Tooltip("Minimum vertex position (bind space) baked by the generator. Used to skip tucks between meshes that aren't close together.")]
        public Vector3 minVertexPosition;
        [Tooltip("Maximum vertex position (bind space) baked by the generator. Used to skip tucks between meshes that aren't close together.")]
        public Vector3 maxVertexPosition;
        [HideInInspector, Tooltip("Per vertex unit direction (bind space) pointing toward the closest reference body face. Used as the tuck direction.")]
        public Vector3[] tuckDirections;
        public bool HasVertexBounds => maxVertexPosition.x > minVertexPosition.x || maxVertexPosition.y > minVertexPosition.y || maxVertexPosition.z > minVertexPosition.z;
        public bool HasTuckDirections => tuckDirections != null && tuckDirections.Length > 0 && (EditedMesh == null || tuckDirections.Length == EditedMesh.vertexCount);

        [NonSerialized]
        private GraphicsBuffer vertexDataBuffer;
        /// <summary>Base vertex data (MeshVertexData) of the (edited) bound mesh, used by the bound mesh tuck pass.</summary>
        public GraphicsBuffer VertexDataBuffer
        {
            get
            {
                if (vertexDataBuffer == null)
                {
                    TrackDisposables();
                    var mesh = EditedMesh;
                    int count = mesh == null ? 1 : mesh.vertexCount;
                    var data = new MeshVertexData[count];
                    if (mesh != null)
                    {
                        var vertices = mesh.vertices;
                        var normals = mesh.normals;
                        var tangents = mesh.tangents;
                        for (int a = 0; a < count; a++)
                        {
                            data[a] = new MeshVertexData
                            {
                                position = vertices[a],
                                normal = normals == null || a >= normals.Length ? Vector3.zero : normals[a],
                                tangent = tangents == null || a >= tangents.Length ? Vector4.zero : tangents[a]
                            };
                        }
                    }
                    vertexDataBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, UnsafeUtility.SizeOf<MeshVertexData>());
                    vertexDataBuffer.SetData(data);
                }
                return vertexDataBuffer;
            }
        }

        [NonSerialized]
        private GraphicsBuffer tuckDirectionsBuffer;
        /// <summary>Per vertex tuck direction buffer (float3). Falls back to inverted normals if no directions were baked.</summary>
        public GraphicsBuffer TuckDirectionsBuffer
        {
            get
            {
                if (tuckDirectionsBuffer == null)
                {
                    TrackDisposables();
                    var mesh = EditedMesh;
                    int count = mesh == null ? 1 : mesh.vertexCount;
                    Vector3[] dirs = tuckDirections;
                    if (dirs == null || dirs.Length != count)
                    {
                        var normals = mesh == null ? null : mesh.normals;
                        dirs = new Vector3[count];
                        for (int a = 0; a < count; a++) dirs[a] = normals == null || a >= normals.Length ? Vector3.zero : -normals[a];
                    }
                    tuckDirectionsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, UnsafeUtility.SizeOf<float3>());
                    tuckDirectionsBuffer.SetData(dirs);
                }
                return tuckDirectionsBuffer;
            }
        }

        [NonSerialized]
        private GraphicsBuffer trianglesBuffer;
        public GraphicsBuffer TrianglesBuffer
        {
            get
            {
                if (trianglesBuffer == null)
                {
                    TrackDisposables();
                    var mesh = EditedMesh;
                    var tris = mesh == null ? new int[3] : mesh.triangles;
                    trianglesBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, tris.Length, sizeof(int));
                    trianglesBuffer.SetData(tris);
                }
                return trianglesBuffer;
            }
        }

        /// <summary>
        /// Stores the original inputs/settings used by the Mesh Binding Baker editor window, so that the window
        /// can be reopened later with the same targets and settings to regenerate this asset. This data is only
        /// relevant/serialized in the editor and has no effect on runtime behaviour. Since the source/target
        /// meshes are project assets (not scene objects), storing the raw references is sufficient.
        /// </summary>
        [Serializable]
        public class GenerationSettings
        {
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Mesh targetMesh;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float normalPenalty;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public float boneWeightMix;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Swole.API.Unity.BodyMoldBindings.SceneRendererRef sourceBoneReference;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Swole.API.Unity.BodyMoldBindings.SceneRendererRef targetBoneReference;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Mesh tuckReferenceBodyMesh;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Vector3 tuckReferenceBodyRotation;
#if UNITY_EDITOR
            [SerializeField]
#endif
            public Swole.API.Unity.BodyMoldBindings proxyBindings;
        }

#if UNITY_EDITOR
        [SerializeField]
#endif
        protected GenerationSettings generationSettings;
        public GenerationSettings GetGenerationSettings() => generationSettings;
        public void SetGenerationSettings(GenerationSettings settings) => generationSettings = settings;

        [System.Serializable, StructLayout(LayoutKind.Sequential)]
        public struct VertexBinding
        {
            public int triangleIndex;
            [HideInInspector]
            public float pad0;
            [HideInInspector]
            public float pad1;
            [HideInInspector]
            public float pad2;

            public Vector4 vertexIndices;
            /// <summary>
            /// Barycentric weights
            /// </summary>
            public Vector4 weights;
            /// <summary>
            /// Optional: Distance from the actual triangle plane
            /// </summary>
            public Vector4 localOffset; 
        }

        //[HideInInspector] 
        public VertexBinding[] bindings;

        [NonSerialized]
        private GraphicsBuffer bindingsBuffer;
        public GraphicsBuffer BindingsBuffer
        {
            get
            {
                if (bindingsBuffer == null)
                {
                    TrackDisposables();
                    bindingsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                        GraphicsBuffer.UsageFlags.None, // Prevents CPU modification flags
                        bindings.Length, UnsafeUtility.SizeOf<VertexBinding>());

                    using (var tempData = new NativeArray<VertexBinding>(bindings, Allocator.Temp))
                    {
                        bindingsBuffer.SetData(tempData);
                    }
                }

                return bindingsBuffer;
            }
        }

        [NonSerialized]
        private GraphicsBuffer boneWeightsBuffer;
        public GraphicsBuffer BoneWeightsBuffer
        {
            get
            {
                if (boneWeightsBuffer == null)
                {
                    TrackDisposables();

                    var mesh = EditedMesh;
                    if (mesh == null)
                    {
                        boneWeightsBuffer = PersistentJobDataTracker.GetEmptyGraphicsBuffer();
                    }
                    else
                    {
                        using (var boneWeights = new NativeArray<BoneWeight8Float>(mesh.vertexCount, Allocator.Temp))
                        {
                            var boneWeights_ = boneWeights;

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

                                boneWeights_[a] = customBW;

                                i += count;
                            }
                            _boneCounts.Dispose();
                            _boneWeights.Dispose();

                            boneWeightsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                                GraphicsBuffer.UsageFlags.None, // Prevents CPU modification flags
                                boneWeights_.Length, UnsafeUtility.SizeOf<BoneWeight8Float>());
                            boneWeightsBuffer.SetData(boneWeights_);  

                            //Debug.Log("CREATED BONE WEIGHTS BUFFER FOR MESH: " + mesh.name + " with vertex count: " + boneWeights_.Length);
                        }
                    }
                }

                return boneWeightsBuffer;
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
            if (bindingsBuffer != null)
            {
                bindingsBuffer.Dispose();
                bindingsBuffer = null;
            }
            if (boneWeightsBuffer != null)
            {
                boneWeightsBuffer.Dispose();
                boneWeightsBuffer = null;
            }
            if (vertexDataBuffer != null)
            {
                vertexDataBuffer.Dispose();
                vertexDataBuffer = null;
            }
            if (tuckDirectionsBuffer != null)
            {
                tuckDirectionsBuffer.Dispose();
                tuckDirectionsBuffer = null;
            }
            if (trianglesBuffer != null)
            {
                trianglesBuffer.Dispose();
                trianglesBuffer = null;
            }
        }

    }

    public static class TuckUtils
    {
        public static void CalculateBounds(Vector3[] vertices, out Vector3 min, out Vector3 max)
        {
            min = Vector3.zero;
            max = Vector3.zero;
            if (vertices == null || vertices.Length == 0) return;
            min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var v in vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
        }

        public static bool BoundsOverlap(Vector3 minA, Vector3 maxA, Vector3 minB, Vector3 maxB, float margin)
        {
            return minA.x - margin <= maxB.x && minB.x - margin <= maxA.x
                && minA.y - margin <= maxB.y && minB.y - margin <= maxA.y
                && minA.z - margin <= maxB.z && minB.z - margin <= maxA.z;
        }

        /// <summary>
        /// For every source vertex, computes the unit direction pointing toward the closest point on the reference (body) mesh surface.
        /// Reference vertices must already be in the source mesh's space. Vertices lying on the surface fall back to the inverted reference face normal.
        /// </summary>
        public static Vector3[] ComputeTuckDirections(Vector3[] sourceVertices, Vector3[] referenceVertices, int[] referenceTriangles)
        {
            if (sourceVertices == null) return null;
            var result = new Vector3[sourceVertices.Length];
            if (referenceVertices == null || referenceTriangles == null || referenceTriangles.Length < 3) return result;

            using (var src = new NativeArray<Vector3>(sourceVertices, Allocator.TempJob))
            using (var refV = new NativeArray<Vector3>(referenceVertices, Allocator.TempJob))
            using (var refT = new NativeArray<int>(referenceTriangles, Allocator.TempJob))
            using (var output = new NativeArray<float3>(sourceVertices.Length, Allocator.TempJob))
            {
                new ComputeTuckDirectionsJob
                {
                    sourceVertices = src.Reinterpret<float3>(),
                    referenceVertices = refV.Reinterpret<float3>(),
                    referenceTriangles = refT,
                    output = output
                }.Schedule(sourceVertices.Length, 32).Complete();

                for (int i = 0; i < result.Length; i++) result[i] = output[i];
            }

            return result;
        }

        [global::Unity.Burst.BurstCompile(FloatMode = global::Unity.Burst.FloatMode.Fast, CompileSynchronously = true)]
        public struct ComputeTuckDirectionsJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> sourceVertices;
            [ReadOnly] public NativeArray<float3> referenceVertices;
            [ReadOnly] public NativeArray<int> referenceTriangles;
            [WriteOnly] public NativeArray<float3> output;

            public void Execute(int index)
            {
                float3 p = sourceVertices[index];
                float bestDistSq = float.MaxValue;
                float3 bestPoint = p;
                float3 bestFaceNormal = float3.zero;

                int triCount = referenceTriangles.Length / 3;
                for (int t = 0; t < triCount; t++)
                {
                    float3 a = referenceVertices[referenceTriangles[t * 3]];
                    float3 b = referenceVertices[referenceTriangles[t * 3 + 1]];
                    float3 c = referenceVertices[referenceTriangles[t * 3 + 2]];
                    float3 cp = Maths.ClosestPointOnTriangle(p, a, b, c, out float3 _);
                    float d = math.distancesq(p, cp);
                    if (d < bestDistSq)
                    {
                        bestDistSq = d;
                        bestPoint = cp;
                        bestFaceNormal = math.cross(b - a, c - a);
                    }
                }

                float3 dir = bestPoint - p;
                float len = math.length(dir);
                if (len > 1e-6f)
                {
                    dir /= len;
                }
                else
                {
                    dir = -math.normalizesafe(bestFaceNormal);
                }
                output[index] = dir;
            }
        }
    }
}

#endif