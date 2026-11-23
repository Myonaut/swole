using System.Collections.Generic;

using UnityEngine;

using Swole.API.Unity.Worlds;

namespace Swole.API.Unity.Audio
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    public class SurfaceAudioSampler : MonoBehaviour
    {

        [Header("Debug Gizmos")]
        [SerializeField] private bool showGizmos = true;

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!showGizmos) return;

            Vector3 origin = transform.position;
            Vector3 dir = Vector3.down;

            if (Physics.Raycast(origin, dir, out RaycastHit hit, rayDistance, hitLayers, triggerInteraction))
            {
                Gizmos.color = Color.green;
                Gizmos.DrawLine(origin, hit.point);
                Gizmos.DrawSphere(hit.point, 0.035f);

                GatherSurfaceTags(hit, _surfaceTagBuffer, minTerrainLayerWeight);
                string tagsText = _surfaceTagBuffer.Count > 0 ? string.Join(", ", _surfaceTagBuffer) : "No Tags";
                UnityEditor.Handles.Label(hit.point + Vector3.up * 0.08f, $"Hit: {hit.collider.name}\nTags: {tagsText}");
            }
            else
            {
                Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.8f);
                Gizmos.DrawLine(origin, origin + dir * rayDistance);
                Gizmos.DrawWireSphere(origin + dir * rayDistance, 0.03f);
            }
        }
#endif

        [Header("Configuration")]
        [SerializeField] private SurfaceAudioLibrary library;
        [SerializeField] private LayerMask hitLayers = ~0;
        [SerializeField] private float rayDistance = 1.5f;
        [SerializeField] private QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore;

        [Header("Terrain Blending")]
        [Tooltip("Minimum splatmap weight (0-1) required for a terrain layer to contribute its surface tags.")]
        [Range(0.01f, 1f)]
        [SerializeField] private float minTerrainLayerWeight = 0.3f;

        // Reusable buffers to avoid runtime allocations
        private static readonly List<string> _surfaceTagBuffer = new List<string>(16);
        private static readonly List<Material> _sharedMaterialsBuffer = new List<Material>(8);
        private static readonly Dictionary<Mesh, int[]> _submeshTriangleOffsetsCache = new Dictionary<Mesh, int[]>();
        private static readonly string[] _nameDelimiters = new[] { "_", "-", " ", "(Instance)" };

        public SurfaceSampleResult Sample(Vector3 direction)
        {
            return Sample(transform.position, direction);
        }

        public SurfaceSampleResult Sample(Vector3 origin, Vector3 direction)
        {
            return SampleStatic(library, origin, direction, rayDistance, hitLayers, triggerInteraction, minTerrainLayerWeight);
        }

        public static SurfaceSampleResult SampleStatic(
            SurfaceAudioLibrary targetLibrary,
            Vector3 origin,
            Vector3 direction,
            float distance,
            LayerMask mask,
            QueryTriggerInteraction triggers = QueryTriggerInteraction.Ignore,
            float terrainWeightThreshold = 0.3f)
        {
            if (targetLibrary == null)
            {
                return new SurfaceSampleResult(false, null, default, Array.Empty<string>());
            }

            if (Physics.Raycast(origin, direction.normalized, out RaycastHit hit, distance, mask, triggers))
            {
                GatherSurfaceTags(hit, _surfaceTagBuffer, terrainWeightThreshold);
                AudioClip clip = targetLibrary.GetClip(_surfaceTagBuffer);

                // Copy buffer to a snapshot array so callers can safely store the result
                string[] tagSnapshot = _surfaceTagBuffer.Count > 0 ? _surfaceTagBuffer.ToArray() : Array.Empty<string>();
                return new SurfaceSampleResult(true, clip, hit, tagSnapshot);
            }

            return new SurfaceSampleResult(false, null, default, Array.Empty<string>());
        }

        public static void GatherSurfaceTags(RaycastHit hit, List<string> results, float terrainWeightThreshold = 0.3f)
        {
            results.Clear();

            Collider col = hit.collider;
            if (col == null) return;

            // 1. Terrain splatmap check
            Terrain terrain = col.GetComponent<Terrain>();
            if (terrain != null)
            {
                ExtractTerrainTags(terrain, hit.point, terrainWeightThreshold, results);
                return;
            }

            // 2. Explicit SurfaceTagProvider check
            SurfaceTagProvider provider = col.GetComponentInParent<SurfaceTagProvider>();
            bool skipImplicit = false;

            if (provider != null)
            {
                if (provider.tags != null)
                {
                    results.AddRange(provider.tags);
                }
                skipImplicit = provider.overrideImplicitTags;
            }

            // 3. Implicit fallback: PhysicMaterial & Submesh-aware Renderer Material
            if (!skipImplicit)
            {
                if (col.sharedMaterial != null)
                {
                    AddTokenizedName(col.sharedMaterial.name, results);
                }

                Material hitMat = GetHitMaterial(hit);
                if (hitMat != null)
                {
                    AddTokenizedName(hitMat.name, results);
                }
            }
        }

        /// <summary>
        /// Resolves the exact material hit on single or multi-material meshes using hit.triangleIndex.
        /// </summary>
        private static Material GetHitMaterial(RaycastHit hit)
        {
            Collider col = hit.collider;
            Renderer rend = col.GetComponentInParent<Renderer>();
            if (rend == null) return null;

            _sharedMaterialsBuffer.Clear();
            rend.GetSharedMaterials(_sharedMaterialsBuffer);

            if (_sharedMaterialsBuffer.Count == 0) return null;
            if (_sharedMaterialsBuffer.Count == 1 || hit.triangleIndex < 0)
            {
                return _sharedMaterialsBuffer[0];
            }

            // Attempt to match triangleIndex to submesh on MeshCollider or MeshFilter
            Mesh mesh = null;
            if (col is MeshCollider meshCol)
            {
                mesh = meshCol.sharedMesh;
            }
            else if (rend.TryGetComponent(out MeshFilter meshFilter))
            {
                mesh = meshFilter.sharedMesh;
            }

            if (mesh != null && mesh.subMeshCount > 1)
            {
                int submeshIndex = GetSubmeshIndexForTriangle(mesh, hit.triangleIndex);
                if (submeshIndex >= 0 && submeshIndex < _sharedMaterialsBuffer.Count)
                {
                    return _sharedMaterialsBuffer[submeshIndex];
                }
            }

            return _sharedMaterialsBuffer[0];
        }

        private static int GetSubmeshIndexForTriangle(Mesh mesh, int triangleIndex)
        {
            if (!_submeshTriangleOffsetsCache.TryGetValue(mesh, out int[] cumulativeTriangleCounts))
            {
                int submeshCount = mesh.subMeshCount;
                cumulativeTriangleCounts = new int[submeshCount];
                int runningTriangles = 0;

                for (int i = 0; i < submeshCount; i++)
                {
                    // indexCount / 3 gives the triangle count for standard triangle-topology submeshes
                    runningTriangles += (int)(mesh.GetIndexCount(i) / 3);
                    cumulativeTriangleCounts[i] = runningTriangles;
                }

                _submeshTriangleOffsetsCache[mesh] = cumulativeTriangleCounts;
            }

            for (int i = 0; i < cumulativeTriangleCounts.Length; i++)
            {
                if (triangleIndex < cumulativeTriangleCounts[i])
                {
                    return i;
                }
            }

            return 0;
        }

        private static void ExtractTerrainTags(Terrain terrain, Vector3 worldPos, float weightThreshold, List<string> results)
        {
            TerrainData data = terrain.terrainData;
            if (data == null || data.alphamapLayers == 0) return;

            Vector3 terrainLocalPos = worldPos - terrain.transform.position;
            float normX = Mathf.Clamp01(terrainLocalPos.x / data.size.x);
            float normZ = Mathf.Clamp01(terrainLocalPos.z / data.size.z);

            int mapX = Mathf.Clamp(Mathf.FloorToInt(normX * data.alphamapWidth), 0, data.alphamapWidth - 1);
            int mapZ = Mathf.Clamp(Mathf.FloorToInt(normZ * data.alphamapHeight), 0, data.alphamapHeight - 1);

            float[,,] splatWeights = data.GetAlphamaps(mapX, mapZ, 1, 1);
            TerrainLayer[] layers = data.terrainLayers;
            TerrainSurfaceTagProvider terrainProvider = terrain.GetComponent<TerrainSurfaceTagProvider>();

            int dominantIndex = 0;
            float maxWeight = -1f;
            bool addedAnyLayer = false;

            for (int i = 0; i < data.alphamapLayers; i++)
            {
                float weight = splatWeights[0, 0, i];
                if (weight > maxWeight)
                {
                    maxWeight = weight;
                    dominantIndex = i;
                }

                if (weight >= weightThreshold && i < layers.Length && layers[i] != null)
                {
                    AppendTerrainLayerTags(layers[i], terrainProvider, results);
                    addedAnyLayer = true;
                }
            }

            // Fallback: If all layers were blended below the threshold (e.g., 4 layers at 0.25 each), use the strongest one
            if (!addedAnyLayer && dominantIndex >= 0 && dominantIndex < layers.Length && layers[dominantIndex] != null)
            {
                AppendTerrainLayerTags(layers[dominantIndex], terrainProvider, results);
            }
        }

        private static void AppendTerrainLayerTags(TerrainLayer layer, TerrainSurfaceTagProvider terrainProvider, List<string> results)
        {
            if (terrainProvider != null && terrainProvider.TryGetTagsForLayer(layer, out List<string> mappedTags, out bool shouldOverride))
            {
                if (mappedTags != null)
                {
                    results.AddRange(mappedTags);
                }
                if (shouldOverride) return;
            }

            AddTokenizedName(layer.name, results);
            if (layer.diffuseTexture != null)
            {
                AddTokenizedName(layer.diffuseTexture.name, results);
            }
        }

        private static void AddTokenizedName(string rawName, List<string> results)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return;

            string[] tokens = rawName.Split(_nameDelimiters, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (tokens[i].Length > 1)
                {
                    results.Add(tokens[i]);
                }
            }
        }
    }


    public readonly struct SurfaceSampleResult
    {
        public readonly bool DidHit;
        public readonly AudioClip Clip;
        public readonly RaycastHit Hit;
        public readonly IReadOnlyList<string> SurfaceTags;

        public SurfaceSampleResult(bool didHit, AudioClip clip, RaycastHit hit, IReadOnlyList<string> surfaceTags)
        {
            DidHit = didHit;
            Clip = clip;
            Hit = hit;
            SurfaceTags = surfaceTags;
        }
    }

}
