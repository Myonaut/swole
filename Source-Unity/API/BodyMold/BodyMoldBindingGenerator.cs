using System;
using System.Collections.Generic;

using UnityEngine;
using Unity.Mathematics;
using Unity.Jobs;
using Unity.Collections;
using Unity.Burst;

using Swole.API.Unity;

namespace Swole.Modding
{
    public static class BodyMoldBindingGenerator
    {

        private static readonly Dictionary<string, int> boneNameIndexConverter = new Dictionary<string, int>();

        /// <summary>
        /// Bakes per clothing vertex tuck directions that point toward the closest face of the reference (body) mesh.
        /// Both meshes are evaluated in world space using their current renderer transforms (as laid out in the generation scene), and the
        /// resulting directions are converted into the molded clothing mesh space (clothing local space rotated by clothingToBodyRot).
        /// </summary>
        public static Vector3[] GenerateTuckDirections(SkinnedMeshRenderer clothing, SkinnedMeshRenderer referenceBody, Quaternion clothingToBodyRot)
        {
            if (clothing == null || clothing.sharedMesh == null || referenceBody == null || referenceBody.sharedMesh == null) return null;

            var clothingTransform = clothing.transform;
            var bodyTransform = referenceBody.transform;

            var clothingVerts = clothing.sharedMesh.vertices;
            var worldClothing = new Vector3[clothingVerts.Length];
            for (int i = 0; i < clothingVerts.Length; i++) worldClothing[i] = clothingTransform.TransformPoint(clothingVerts[i]);

            var bodyVerts = referenceBody.sharedMesh.vertices;
            for (int i = 0; i < bodyVerts.Length; i++) bodyVerts[i] = bodyTransform.TransformPoint(bodyVerts[i]);

            var dirs = TuckUtils.ComputeTuckDirections(worldClothing, bodyVerts, referenceBody.sharedMesh.triangles);
            if (dirs == null) return null;

            for (int i = 0; i < dirs.Length; i++)
            {
                dirs[i] = (clothingToBodyRot * clothingTransform.InverseTransformDirection(dirs[i])).normalized;
            }

            return dirs;
        }
        /// <summary>
        /// Settings for the ray traced (ambient occlusion style) coverage mask.
        /// </summary>
        public class CoverageMaskSettings
        {
            /// <summary>Max ray length. Clothing further than this from the body doesn't occlude.</summary>
            public float maxDistance = 0.15f;
            /// <summary>Cosine weighted hemisphere rays cast per body vertex.</summary>
            public int rayCount = 64;
            /// <summary>Rays that hit the body itself before any clothing are ignored (skin occluding skin isn't clothing coverage).</summary>
            public bool ignoreBodyOccludedRays = true;
            /// <summary>Neighbor smoothing passes applied to the raw occlusion.</summary>
            public int smoothingPasses = 4;
            /// <summary>-1 = smoothing only lowers values (recede), 0 = plain averaging, 1 = smoothing only raises values (spread).</summary>
            public float smoothingBias = 0f;
            /// <summary>Optional remap of the final 0-1 occlusion value.</summary>
            public AnimationCurve remapCurve;
            public float minMaskThreshold = 0.001f;

            /// <summary>Ignore clothing hits on texels whose alpha is below the cutoff.</summary>
            public bool useTransparency;
            public float alphaCutoff = 0.5f;
            /// <summary>Alpha texture per clothing submesh (null = opaque). If a single entry is given, it's used for every submesh.</summary>
            public Texture[] transparencyTextures;

            /// <summary>Disconnected body mesh islands (e.g. floating nipple detail meshes) copy their mask from the main (largest) island instead of computing their own.</summary>
            public bool transferIslandMasks;
            /// <summary>Clothing occluder vertices are pushed out along their normals by this distance before ray casting (catches body detail poking through in bake space).</summary>
            public float occluderInflate;
            public IslandMaskTransferMode islandTransferMode = IslandMaskTransferMode.ClosestSurface;

            public static CoverageMaskSettings Default => new CoverageMaskSettings();
        }

        public enum IslandMaskTransferMode
        {
            /// <summary>Interpolate the mask from the closest point on the main island's surface.</summary>
            ClosestSurface,
            /// <summary>Interpolate the mask from the main island triangle that is closest in UV0 space.</summary>
            ClosestUV
        }

        public static void GenerateBindingsForBodies(SkinnedMeshRenderer clothing, string optionalBindingShapeName, float optionalBindingShapeWeight, ClothingEditor.WeightedRenderer[] bodies, Quaternion clothingToBodyRot, out int[][] localIndicesPerBody, out int4[][] indicesPerBody, out float4[][] weightsPerBody, out Triangles32[][] collisionTriangles, out PushBackVertex[][] pushBackVertices, out MaskedVertex[][] maskedVertices, bool includeCollisionTriangles = true, bool includePushBackVertices = true, bool includeCoverageMask = true, string clothingVertexMaskName = null, float distanceBindingWeight = 0.1f, bool maskByDistanceToFirst = false, CoverageMaskSettings coverageSettings = null)
        {
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));

            boneNameIndexConverter.Clear();
            var bindingData = ClothingEditor.GenerateSkinningBasedBindingData(boneNameIndexConverter, clothingVertexMaskName, false, false, false, false, clothing, bodies, optionalBindingShapeName, optionalBindingShapeWeight);

            localIndicesPerBody = new int[bodies.Length][];
            indicesPerBody = new int4[bodies.Length][];
            weightsPerBody = new float4[bodies.Length][];
            collisionTriangles = new Triangles32[bodies.Length][];
            pushBackVertices = new PushBackVertex[bodies.Length][];
            maskedVertices = new MaskedVertex[bodies.Length][];
            var finalData = new Dictionary<int, (int4, float4)>();

            // Use per-body influences to ensure each body mesh gets proper bindings
            var perBodyInfluences = ClothingEditor.GeneratePerBodyInfluences(bodies, bindingData, distanceBindingWeight, optionalBindingShapeName, optionalBindingShapeWeight); 
            var influenceLists = new List<float3>[bodies.Length];

            for(int bIndex = 0; bIndex < bodies.Length; bIndex++) 
            {
                influenceLists[bIndex] = new List<float3>();

                // Build influence list from this body's per-vertex influences
                var bodyInfluences = perBodyInfluences[bIndex];
                for (int cVIndex = 0; cVIndex < bodyInfluences.Length; cVIndex++)
                {
                    var inf = bodyInfluences[cVIndex];
                    if (inf.influenceA.meshIndex >= 0 && inf.influenceA.weight > 0f)
                    {
                        influenceLists[bIndex].Add(new float3(cVIndex, inf.influenceA.vertexIndex, inf.influenceA.weight));  
                    }
                    if (inf.influenceB.meshIndex >= 0 && inf.influenceB.weight > 0f)
                    {
                        influenceLists[bIndex].Add(new float3(cVIndex, inf.influenceB.vertexIndex, inf.influenceB.weight));  
                    }
                }
            }

            // Track minimum distances from clothing vertices to first body mesh vertices (for distance masking)
            Dictionary<int, float> firstBodyMinDistances = null;
            if (maskByDistanceToFirst && bodies.Length > 1)
            {
                firstBodyMinDistances = new Dictionary<int, float>();

                // the first body's weighted min distance per clothing vertex, used to reject later bodies that are further away
                if (bodies[0].weight >= 0f && bodies[0].renderer != null && bodies[0].renderer.sharedMesh != null)
                {
                    float firstWeight = bodies[0].weight <= 0f ? 1f : bodies[0].weight;
                    foreach (var listData in influenceLists[0])
                    {
                        int localIndex = (int)listData.x;
                        int bodyVIndex = (int)listData.y;
                        Vector3 clothingPos = bindingData.skinningData_clothing[localIndex].vertex.worldPosition;
                        Vector3 bodyPos = bindingData.skinningData_character[0][bodyVIndex].vertex.worldPosition;
                        float d = Vector3.Distance(clothingPos, bodyPos) / firstWeight;
                        if (!firstBodyMinDistances.TryGetValue(localIndex, out float existing) || d < existing) firstBodyMinDistances[localIndex] = d;
                    }
                }
            }

            for (int bIndex = 0; bIndex < bodies.Length; bIndex++)
            {
                var renderer = bodies[bIndex].renderer;
                bool isMaskOnly = bodies[bIndex].weight < 0f;
                if (renderer == null || renderer.sharedMesh == null || isMaskOnly)
                {
                    localIndicesPerBody[bIndex] = new int[0];
                    indicesPerBody[bIndex] = new int4[0];
                    weightsPerBody[bIndex] = new float4[0];
                    collisionTriangles[bIndex] = new Triangles32[0];
                    pushBackVertices[bIndex] = new PushBackVertex[0];
                    if (!isMaskOnly)
                    {
                        maskedVertices[bIndex] = new MaskedVertex[0];
                        continue;
                    }
                }

                var bodyMesh = renderer.sharedMesh;
                var bodyVerts = bodyMesh.vertices;
                var bodyTris = bodyMesh.triangles;
                int bodyTriCount = bodyTris.Length / 3;

                if (!isMaskOnly)
                {
                    // Build vertex->triangle adjacency for quick neighborhood expansion
                    List<int>[] vertexToTriangles = new List<int>[bodyMesh.vertexCount];
                    for (int v = 0; v < vertexToTriangles.Length; v++) vertexToTriangles[v] = new List<int>();
                    for (int t = 0; t < bodyTriCount; t++)
                    {
                        int a = bodyTris[t * 3 + 0];
                        int b = bodyTris[t * 3 + 1];
                        int c = bodyTris[t * 3 + 2];
                        vertexToTriangles[a].Add(t);
                        vertexToTriangles[b].Add(t);
                        vertexToTriangles[c].Add(t);
                    }

                    finalData.Clear();
                    var list = influenceLists[bIndex];

                    // Get body weight for distance scaling
                    float bodyWeight = bodies[bIndex].weight;
                    if (bodyWeight <= 0f) bodyWeight = 1f; // Avoid division by zero

                    for (int i = 0; i < list.Count; i++)
                    {
                        var listData = list[i];

                        int localIndex = (int)listData.x;
                        int bodyVIndex = (int)listData.y;
                        float weight = listData.z;

                        // Apply distance masking for subsequent body meshes
                        if (maskByDistanceToFirst && bIndex > 0 && firstBodyMinDistances != null)
                        {
                            // Calculate distance from clothing vertex to current body vertex
                            Vector3 clothingPos = bindingData.skinningData_clothing[localIndex].vertex.worldPosition;
                            Vector3 bodyPos = bindingData.skinningData_character[bIndex][bodyVIndex].vertex.worldPosition;
                            float currentDistance = Vector3.Distance(clothingPos, bodyPos) / bodyWeight;

                            // Check if this vertex has a binding to the first body
                            if (firstBodyMinDistances.TryGetValue(localIndex, out float firstBodyDistance))
                            {
                                // If current distance is further than first body distance, skip this binding
                                if (currentDistance > firstBodyDistance)
                                {
                                    continue;
                                }
                            }
                        }

                        if (!finalData.TryGetValue(localIndex, out var finalVal))
                        {
                            finalVal = (new int4(-1, -1, -1, -1), new float4(0f, 0f, 0f, 0f));
                        }

                        if (weight > 0f)
                        {
                            var finalIndices = finalVal.Item1;
                            var finalWeights = finalVal.Item2;

                            bool flag = true;
                            if (finalIndices.x == bodyVIndex)
                            {
                                if (weight > finalWeights.x) finalWeights.x = weight;
                                flag = false;
                            }
                            else if (finalIndices.y == bodyVIndex)
                            {
                                if (weight > finalWeights.y) finalWeights.y = weight;
                                flag = false;
                            }
                            else if (finalIndices.z == bodyVIndex)
                            {
                                if (weight > finalWeights.z) finalWeights.z = weight;
                                flag = false;
                            }
                            else if (finalIndices.w == bodyVIndex)
                            {
                                if (weight > finalWeights.w) finalWeights.w = weight;
                                flag = false;
                            }

                            if (flag)
                            {
                                if (finalIndices.x < 0 || finalWeights.x < weight)
                                {
                                    if (finalIndices.x >= 0)
                                    {
                                        finalIndices.w = finalIndices.z;
                                        finalWeights.w = finalWeights.z;

                                        finalIndices.z = finalIndices.y;
                                        finalWeights.z = finalWeights.y;

                                        finalIndices.y = finalIndices.x;
                                        finalWeights.y = finalWeights.x;
                                    }

                                    finalIndices.x = bodyVIndex;
                                    finalWeights.x = weight;
                                }
                                else if (finalIndices.y < 0 || finalWeights.y < weight)
                                {
                                    if (finalIndices.y >= 0)
                                    {
                                        finalIndices.w = finalIndices.z;
                                        finalWeights.w = finalWeights.z;

                                        finalIndices.z = finalIndices.y;
                                        finalWeights.z = finalWeights.y;
                                    }

                                    finalIndices.y = bodyVIndex;
                                    finalWeights.y = weight;
                                }
                                else if (finalIndices.z < 0 || finalWeights.z < weight)
                                {
                                    if (finalIndices.z >= 0)
                                    {
                                        finalIndices.w = finalIndices.z;
                                        finalWeights.w = finalWeights.z;
                                    }

                                    finalIndices.z = bodyVIndex;
                                    finalWeights.z = weight;
                                }
                                else if (finalIndices.w < 0 || finalWeights.w < weight)
                                {
                                    finalIndices.w = bodyVIndex;
                                    finalWeights.w = weight;
                                }
                            }

                            finalVal.Item1 = finalIndices;
                            finalVal.Item2 = finalWeights;
                        }

                        finalData[localIndex] = finalVal;
                    }

                    localIndicesPerBody[bIndex] = new int[finalData.Count];
                    indicesPerBody[bIndex] = new int4[finalData.Count];
                    weightsPerBody[bIndex] = new float4[finalData.Count];
                    collisionTriangles[bIndex] = new Triangles32[finalData.Count];
                    int entryIndex = -1;
                    foreach (var entry in finalData)
                    {
                        entryIndex++;
                        int clothingVIndex = entry.Key;
                        int4 bodyVIndices = entry.Value.Item1;
                        float4 bodyVWeights = entry.Value.Item2;
                        float weightSum = bodyVWeights.x + bodyVWeights.y + bodyVWeights.z + bodyVWeights.w;
                        bodyVWeights = bodyVWeights / weightSum;

                        localIndicesPerBody[bIndex][entryIndex] = clothingVIndex;
                        indicesPerBody[bIndex][entryIndex] = bodyVIndices;
                        weightsPerBody[bIndex][entryIndex] = bodyVWeights;

                        if (!includeCollisionTriangles)
                        {
                            // marker: fill with -1 to indicate empty
                            collisionTriangles[bIndex][entryIndex] = new Triangles32
                            {
                                trianglesA = new int4(-1, -1, -1, -1),
                                trianglesB = new int4(-1, -1, -1, -1),
                                trianglesC = new int4(-1, -1, -1, -1),
                                trianglesD = new int4(-1, -1, -1, -1),
                                trianglesE = new int4(-1, -1, -1, -1),
                                trianglesF = new int4(-1, -1, -1, -1),
                                trianglesG = new int4(-1, -1, -1, -1),
                                trianglesH = new int4(-1, -1, -1, -1),
                            };
                            continue;
                        }

                        // Collect up to 32 triangle indices using the four body vertex indices and their weights
                        var vertsArr = new int[4] { bodyVIndices.x, bodyVIndices.y, bodyVIndices.z, bodyVIndices.w };
                        var weightsArr = new float[4] { bodyVWeights.x, bodyVWeights.y, bodyVWeights.z, bodyVWeights.w };

                        var selectedSet = new HashSet<int>();
                        var selectionOrder = new List<int>();
                        var q = new Queue<int>();

                        // Seed triangles by iterating vertices in order of descending weight so higher-weight verts prioritize their triangles
                        int[] order = new int[4] { 0, 1, 2, 3 };
                        Array.Sort(order, (a, b) => weightsArr[b].CompareTo(weightsArr[a]));
                        for (int oi = 0; oi < 4; oi++)
                        {
                            int idx = order[oi];
                            int v = vertsArr[idx];
                            if (v < 0 || v >= vertexToTriangles.Length) continue;
                            foreach (var triIdx in vertexToTriangles[v])
                            {
                                if (selectedSet.Add(triIdx)) { q.Enqueue(triIdx); selectionOrder.Add(triIdx); }
                            }
                            if (selectedSet.Count >= 32) break;
                        }

                        // Expand by adjacency until we have enough triangles or run out
                        while (selectedSet.Count < 32 && q.Count > 0)
                        {
                            int tri = q.Dequeue();
                            int a = bodyTris[tri * 3 + 0];
                            int b = bodyTris[tri * 3 + 1];
                            int c = bodyTris[tri * 3 + 2];
                            int[] triVerts = new int[] { a, b, c };
                            foreach (var v in triVerts)
                            {
                                foreach (var neighborTri in vertexToTriangles[v])
                                {
                                    if (selectedSet.Add(neighborTri)) { q.Enqueue(neighborTri); selectionOrder.Add(neighborTri); }
                                    if (selectedSet.Count >= 32) break;
                                }
                                if (selectedSet.Count >= 32) break;
                            }
                        }

                        // If still not enough, add nearest triangles by a score combining centroid distance and overlap with weighted verts
                        if (selectedSet.Count < 32)
                        {
                            var remaining = new List<KeyValuePair<float, int>>();
                            // compute a representative position weighted by body vertex weights
                            Vector3 repPos = Vector3.zero;
                            float repTotal = 0f;
                            for (int k = 0; k < 4; k++)
                            {
                                int vv = vertsArr[k];
                                if (vv >= 0 && vv < bodyVerts.Length)
                                {
                                    repPos += bodyVerts[vv] * weightsArr[k];
                                    repTotal += weightsArr[k];
                                }
                            }
                            if (repTotal > 0f) repPos /= repTotal;
                            else repPos = (vertsArr[0] >= 0 && vertsArr[0] < bodyVerts.Length) ? bodyVerts[vertsArr[0]] : Vector3.zero;

                            for (int t = 0; t < bodyTriCount; t++)
                            {
                                if (selectedSet.Contains(t)) continue;
                                int a = bodyTris[t * 3 + 0];
                                int b = bodyTris[t * 3 + 1];
                                int c = bodyTris[t * 3 + 2];
                                Vector3 centroid = (bodyVerts[a] + bodyVerts[b] + bodyVerts[c]) / 3f;
                                float d = (centroid - repPos).sqrMagnitude;
                                // overlap score: sum of weights for body verts that appear in this triangle
                                float overlap = 0f;
                                for (int k = 0; k < 4; k++)
                                {
                                    int vv = vertsArr[k];
                                    if (vv == a || vv == b || vv == c) overlap += weightsArr[k];
                                }
                                float score = d / (1f + overlap);
                                remaining.Add(new KeyValuePair<float, int>(score, t));
                            }
                            remaining.Sort((x, y) => x.Key.CompareTo(y.Key));
                            for (int r = 0; r < remaining.Count && selectedSet.Count < 32; r++) { selectedSet.Add(remaining[r].Value); selectionOrder.Add(remaining[r].Value); }
                        }

                        // Pack up to 32 triangle indices into Triangles32 fields in order
                        int[] packed = new int[32];
                        for (int k = 0; k < 32; k++) packed[k] = -1;
                        for (int k = 0; k < selectionOrder.Count && k < 32; k++) packed[k] = selectionOrder[k];

                        collisionTriangles[bIndex][entryIndex] = new Triangles32
                        {
                            trianglesA = new int4(packed[0], packed[1], packed[2], packed[3]),
                            trianglesB = new int4(packed[4], packed[5], packed[6], packed[7]),
                            trianglesC = new int4(packed[8], packed[9], packed[10], packed[11]),
                            trianglesD = new int4(packed[12], packed[13], packed[14], packed[15]),
                            trianglesE = new int4(packed[16], packed[17], packed[18], packed[19]),
                            trianglesF = new int4(packed[20], packed[21], packed[22], packed[23]),
                            trianglesG = new int4(packed[24], packed[25], packed[26], packed[27]),
                            trianglesH = new int4(packed[28], packed[29], packed[30], packed[31]),
                        };
                    }

                    // For the first body mesh, populate the minimum distances dictionary
                    if (maskByDistanceToFirst && bIndex == 0 && firstBodyMinDistances != null)
                    {
                        float firstBodyWeight = bodies[0].weight;
                        if (firstBodyWeight <= 0f) firstBodyWeight = 1f;

                        foreach (var entry in finalData)
                        {
                            int clothingVIndex = entry.Key;
                            int4 bodyVIndices = entry.Value.Item1;
                            float4 bodyVWeights = entry.Value.Item2;

                            Vector3 clothingPos = bindingData.skinningData_clothing[clothingVIndex].vertex.worldPosition;
                            float minDist = float.MaxValue;

                            // Calculate weighted average distance or minimum distance to bound body vertices
                            for (int k = 0; k < 4; k++)
                            {
                                int bodyVIdx = -1;
                                if (k == 0) bodyVIdx = bodyVIndices.x;
                                else if (k == 1) bodyVIdx = bodyVIndices.y;
                                else if (k == 2) bodyVIdx = bodyVIndices.z;
                                else if (k == 3) bodyVIdx = bodyVIndices.w;

                                if (bodyVIdx >= 0 && bodyVIdx < bindingData.skinningData_character[0].Length)
                                {
                                    Vector3 bodyPos = bindingData.skinningData_character[0][bodyVIdx].vertex.worldPosition;
                                    float dist = Vector3.Distance(clothingPos, bodyPos) / firstBodyWeight;
                                    if (dist < minDist)
                                    {
                                        minDist = dist;
                                    }
                                }
                            }

                            if (minDist < float.MaxValue)
                            {
                                firstBodyMinDistances[clothingVIndex] = minDist;
                            }
                        }
                    }

                    if (includePushBackVertices)
                    {
                        pushBackVertices[bIndex] = GeneratePushBackTriangles(bodyMesh, clothing.sharedMesh, clothingToBodyRot, distanceBindingWeight);
                    }
                    else
                    {
                        pushBackVertices[bIndex] = new PushBackVertex[0];
                    }

                } 

                if (includeCoverageMask)
                {
                    maskedVertices[bIndex] = GenerateCoveredVertexMaskOcclusion(bodyMesh, clothing.sharedMesh, clothingToBodyRot, coverageSettings ?? CoverageMaskSettings.Default);
                }
                else
                {
                    maskedVertices[bIndex] = new MaskedVertex[0];
                }
            }

            /*for(int i = 0; i < indicesPerBody.Length; i++)  
            {
                var linds = localIndicesPerBody[i];
                var inds = indicesPerBody[i];
                var ws = weightsPerBody[i];
                for(int j = 0; j < linds.Length; j++) 
                {
                    var lind = linds[j];
                    var ind = inds[j];
                    var w = ws[j];
                    Debug.Log($"{i}: {lind}: {ind} - {w}");  
                }
            }*/

            bindingData.Dispose();
        }

        public static void GenerateBindings(SkinnedMeshRenderer clothing, string optionalBindingShapeName, float optionalBindingShapeWeight, SkinnedMeshRenderer body, Quaternion clothingToBodyRot, out int[][] localIndicesPerBody, out int4[][] indicesPerBody, out float4[][] weightsPerBody, out Triangles32[][] collisionTriangles, out PushBackVertex[][] pushBackVertices, out MaskedVertex[][] maskedVertices, bool includeCollisionTriangles = true, bool includePushBackVertices = true, bool includeCoverageMask = true, string clothingVertexMaskName = null, float distanceBindingWeight = 0.1f, bool maskByDistanceToFirst = false)
        {
            GenerateBindingsForBodies(clothing, optionalBindingShapeName, optionalBindingShapeWeight, new ClothingEditor.WeightedRenderer[] { new ClothingEditor.WeightedRenderer() { renderer = body, weight = 1f } }, clothingToBodyRot, out localIndicesPerBody, out indicesPerBody, out weightsPerBody, out collisionTriangles, out pushBackVertices, out maskedVertices, includeCollisionTriangles, includePushBackVertices, includeCoverageMask, clothingVertexMaskName, distanceBindingWeight, maskByDistanceToFirst);
        }
        public static void GenerateBindings(SkinnedMeshRenderer clothing, string optionalBindingShapeName, float optionalBindingShapeWeight, SkinnedMeshRenderer[] bodies, Quaternion clothingToBodyRot, out int[][] localIndicesPerBody, out int4[][] indicesPerBody, out float4[][] weightsPerBody, out Triangles32[][] collisionTriangles, out PushBackVertex[][] pushBackVertices, out MaskedVertex[][] maskedVertices, bool includeCollisionTriangles = true, bool includePushBackVertices = true, bool includeCoverageMask = true, string clothingVertexMaskName = null, float distanceBindingWeight = 0.1f, bool maskByDistanceToFirst = false)
        {
            var arr = new ClothingEditor.WeightedRenderer[bodies.Length];
            for(int a = 0; a < bodies.Length; a++)
            {
                arr[a] = new ClothingEditor.WeightedRenderer() { renderer = bodies[a], weight = 1f };
            }

            GenerateBindingsForBodies(clothing, optionalBindingShapeName, optionalBindingShapeWeight, arr, clothingToBodyRot, out localIndicesPerBody, out indicesPerBody, out weightsPerBody, out collisionTriangles, out pushBackVertices, out maskedVertices, includeCollisionTriangles, includePushBackVertices, includeCoverageMask, clothingVertexMaskName, distanceBindingWeight, maskByDistanceToFirst);
        }

        // Job struct for push-back triangle generation
        [BurstCompile]
        private struct PushBackTrianglesJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> bodyVerts;
            [ReadOnly] public NativeArray<float3> bodyNormals;
            [ReadOnly] public NativeArray<float3> triCentroids;
            [ReadOnly] public NativeArray<float3> triNormals;
            [ReadOnly] public NativeArray<int> triAdjacencyOffsets;
            [ReadOnly] public NativeArray<int> triAdjacencyData;
            [ReadOnly] public float minDistSq;
            [ReadOnly] public float minOffsetDot;

            [WriteOnly] public NativeArray<PushBackVertex> results;
            [WriteOnly] public NativeArray<int> validFlags;

            public void Execute(int bv)
            {
                float3 bodyVertPos = bodyVerts[bv];
                float3 bodyVertNormal = math.normalizesafe(bodyNormals[bv], new float3(0, 1, 0));

                int closestTriIndex = -1;
                float closestScore = float.MaxValue;
                float closestDistSq = float.MaxValue;

                int clothingTriCount = triCentroids.Length;

                // Find closest valid triangle
                for (int t = 0; t < clothingTriCount; t++)
                {
                    float3 triCenter = triCentroids[t];
                    float3 triNormal = triNormals[t];
                    float3 bodyToTri = triCenter - bodyVertPos;
                    float distSq = math.lengthsq(bodyToTri);
                    float3 bodyToTriDir = math.normalizesafe(bodyToTri);

                    float offsetDot = math.dot(bodyToTriDir, bodyVertNormal);
                    if (offsetDot < minOffsetDot) continue;

                    float dot = math.dot(bodyToTriDir, triNormal);
                    if (dot > 0f)
                    {
                        float normalAlignment = math.dot(bodyVertNormal, triNormal) + offsetDot;
                        float score = distSq / (1f + math.max(0f, normalAlignment));

                        if (score < closestScore)
                        {
                            closestScore = score;
                            closestTriIndex = t;
                            closestDistSq = distSq;
                        }
                    }
                }

                if (closestTriIndex < 0 || closestDistSq > minDistSq)
                {
                    validFlags[bv] = 0;
                    return;
                }

                // Radial expansion using BFS
                NativeList<int> selectionOrder = new NativeList<int>(32, Allocator.Temp);
                NativeHashSet<int> selectedSet = new NativeHashSet<int>(32, Allocator.Temp);
                NativeQueue<int> queue = new NativeQueue<int>(Allocator.Temp);

                selectedSet.Add(closestTriIndex);
                selectionOrder.Add(closestTriIndex);
                queue.Enqueue(closestTriIndex);

                int maxIterations = 1000; // Hard limit to prevent infinite loops
                int iteration = 0;

                while (selectionOrder.Length < 32 && queue.Count > 0 && iteration < maxIterations)
                {
                    iteration++;
                    int currentTri = queue.Dequeue();

                    // Bounds check for adjacency offset
                    if (currentTri < 0 || currentTri >= triAdjacencyOffsets.Length)
                        continue;

                    int adjStart = triAdjacencyOffsets[currentTri];
                    int adjEnd = currentTri < triAdjacencyOffsets.Length - 1 ? triAdjacencyOffsets[currentTri + 1] : triAdjacencyData.Length;

                    // Validate adjacency range
                    if (adjStart < 0 || adjStart > triAdjacencyData.Length || adjEnd < adjStart || adjEnd > triAdjacencyData.Length)
                        continue;

                    for (int i = adjStart; i < adjEnd && selectionOrder.Length < 32; i++)
                    {
                        int neighborTri = triAdjacencyData[i];

                        // Validate neighbor index and check if already selected
                        if (neighborTri < 0 || neighborTri >= triCentroids.Length || selectedSet.Contains(neighborTri)) 
                            continue;

                        float3 triCenter = triCentroids[neighborTri];
                        float3 triNormal = triNormals[neighborTri];
                        float3 bodyToTri = triCenter - bodyVertPos;
                        float dot = math.dot(math.normalizesafe(bodyToTri), triNormal); 

                        if (dot > 0f)
                        {
                            selectedSet.Add(neighborTri);
                            selectionOrder.Add(neighborTri);

                            // Only enqueue if we haven't reached the limit
                            if (selectionOrder.Length < 32)
                            {
                                queue.Enqueue(neighborTri);
                            }
                        }
                    }
                }

                // Pack triangles
                PushBackVertex pushBack = new PushBackVertex { vertexIndex = bv };
                Triangles32 tris = new Triangles32();
                int4 empty = new int4(-1, -1, -1, -1);

                for (int i = 0; i < 32; i++)
                {
                    int val = i < selectionOrder.Length ? selectionOrder[i] : -1;
                    if (i < 4) { if (i == 0) tris.trianglesA.x = val; else if (i == 1) tris.trianglesA.y = val; else if (i == 2) tris.trianglesA.z = val; else tris.trianglesA.w = val; }
                    else if (i < 8) { if (i == 4) tris.trianglesB.x = val; else if (i == 5) tris.trianglesB.y = val; else if (i == 6) tris.trianglesB.z = val; else tris.trianglesB.w = val; }
                    else if (i < 12) { if (i == 8) tris.trianglesC.x = val; else if (i == 9) tris.trianglesC.y = val; else if (i == 10) tris.trianglesC.z = val; else tris.trianglesC.w = val; }
                    else if (i < 16) { if (i == 12) tris.trianglesD.x = val; else if (i == 13) tris.trianglesD.y = val; else if (i == 14) tris.trianglesD.z = val; else tris.trianglesD.w = val; }
                    else if (i < 20) { if (i == 16) tris.trianglesE.x = val; else if (i == 17) tris.trianglesE.y = val; else if (i == 18) tris.trianglesE.z = val; else tris.trianglesE.w = val; }
                    else if (i < 24) { if (i == 20) tris.trianglesF.x = val; else if (i == 21) tris.trianglesF.y = val; else if (i == 22) tris.trianglesF.z = val; else tris.trianglesF.w = val; }
                    else if (i < 28) { if (i == 24) tris.trianglesG.x = val; else if (i == 25) tris.trianglesG.y = val; else if (i == 26) tris.trianglesG.z = val; else tris.trianglesG.w = val; }
                    else { if (i == 28) tris.trianglesH.x = val; else if (i == 29) tris.trianglesH.y = val; else if (i == 30) tris.trianglesH.z = val; else tris.trianglesH.w = val; }
                }

                pushBack.pushBackTriangles = tris;
                results[bv] = pushBack;
                validFlags[bv] = 1;

                selectionOrder.Dispose();
                selectedSet.Dispose();
                queue.Dispose();
            }
        }

        /// <summary>
        /// Generate push-back triangles for body vertices: maps up to 32 clothing triangles to each body vertex.
        /// Only includes body vertices that are within minDistance of any clothing triangle and where the body vertex
        /// is behind (opposite direction of normal) the clothing triangles.
        /// JOBIFIED VERSION - Uses Unity Jobs System for parallel processing.
        /// </summary>
        public static PushBackVertex[] GeneratePushBackTriangles(Mesh bodyMesh, Mesh clothingMesh, Quaternion clothingToBodyRot, float minDistance = 0.08f, float minOffsetDot = 0.75f)
        {
            if (bodyMesh == null || clothingMesh == null)
                throw new ArgumentNullException(bodyMesh == null ? nameof(bodyMesh) : nameof(clothingMesh));

            var bodyVerts = bodyMesh.vertices;
            var bodyNormals = bodyMesh.normals;
            var clothingVerts = clothingMesh.vertices;
            var clothingNormals = clothingMesh.normals;
            var clothingTris = clothingMesh.triangles;
            int clothingTriCount = clothingTris.Length / 3;

            bool hasBodyNormals = bodyNormals != null && bodyNormals.Length == bodyVerts.Length;
            bool hasClothingNormals = clothingNormals != null && clothingNormals.Length == clothingVerts.Length;

            // Build vertex->triangle adjacency
            List<int>[] vertexToTriangles = new List<int>[clothingVerts.Length];
            for (int v = 0; v < vertexToTriangles.Length; v++) vertexToTriangles[v] = new List<int>();
            for (int t = 0; t < clothingTriCount; t++)
            {
                int a = clothingTris[t * 3 + 0];
                int b = clothingTris[t * 3 + 1];
                int c = clothingTris[t * 3 + 2];
                vertexToTriangles[a].Add(t);
                vertexToTriangles[b].Add(t);
                vertexToTriangles[c].Add(t);
            }

            // Build triangle->triangle adjacency and flatten for NativeArray
            List<int> adjDataList = new List<int>();
            List<int> adjOffsetsList = new List<int>();

            for (int t = 0; t < clothingTriCount; t++)
            {
                adjOffsetsList.Add(adjDataList.Count);
                int a = clothingTris[t * 3 + 0];
                int b = clothingTris[t * 3 + 1];
                int c = clothingTris[t * 3 + 2];
                var neighborSet = new HashSet<int>();
                foreach (var neighbor in vertexToTriangles[a]) if (neighbor != t) neighborSet.Add(neighbor);
                foreach (var neighbor in vertexToTriangles[b]) if (neighbor != t) neighborSet.Add(neighbor);
                foreach (var neighbor in vertexToTriangles[c]) if (neighbor != t) neighborSet.Add(neighbor);
                adjDataList.AddRange(neighborSet);
            }

            // Pre-compute triangle centroids and normals
            NativeArray<float3> triCentroids = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);
            NativeArray<float3> triNormals = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);

            for (int t = 0; t < clothingTriCount; t++)
            {
                int a = clothingTris[t * 3 + 0];
                int b = clothingTris[t * 3 + 1];
                int c = clothingTris[t * 3 + 2];

                float3 vA = clothingToBodyRot * (Vector3)clothingVerts[a];
                float3 vB = clothingToBodyRot * (Vector3)clothingVerts[b];
                float3 vC = clothingToBodyRot * (Vector3)clothingVerts[c];

                triCentroids[t] = (vA + vB + vC) / 3f;

                float3 edge1 = vB - vA;
                float3 edge2 = vC - vA;
                float3 faceNormal = math.normalizesafe(math.cross(edge1, edge2));

                if (hasClothingNormals)
                {
                    float3 avgNormal = math.normalizesafe(clothingToBodyRot * ((Vector3)(clothingNormals[a] + clothingNormals[b] + clothingNormals[c])));
                    triNormals[t] = avgNormal;
                }
                else
                {
                    triNormals[t] = faceNormal;
                }
            }

            // Prepare job data
            NativeArray<float3> nativeBodyVerts = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            NativeArray<float3> nativeBodyNormals = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                nativeBodyVerts[i] = bodyVerts[i];
                nativeBodyNormals[i] = hasBodyNormals ? (float3)bodyNormals[i] : new float3(0, 1, 0);
            }

            NativeArray<int> triAdjacencyOffsets = new NativeArray<int>(adjOffsetsList.ToArray(), Allocator.TempJob);
            NativeArray<int> triAdjacencyData = new NativeArray<int>(adjDataList.ToArray(), Allocator.TempJob);
            NativeArray<PushBackVertex> results = new NativeArray<PushBackVertex>(bodyVerts.Length, Allocator.TempJob);
            NativeArray<int> validFlags = new NativeArray<int>(bodyVerts.Length, Allocator.TempJob);

            // Schedule job
            var job = new PushBackTrianglesJob
            {
                bodyVerts = nativeBodyVerts,
                bodyNormals = nativeBodyNormals,
                triCentroids = triCentroids,
                triNormals = triNormals,
                triAdjacencyOffsets = triAdjacencyOffsets,
                triAdjacencyData = triAdjacencyData,
                minDistSq = minDistance * minDistance,
                minOffsetDot = minOffsetDot,
                results = results,
                validFlags = validFlags
            };

            JobHandle handle = job.Schedule(bodyVerts.Length, 32);
            handle.Complete();

            // Collect valid results
            var finalResult = new List<PushBackVertex>();
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                if (validFlags[i] == 1)
                {
                    finalResult.Add(results[i]);
                }
            }

            // Cleanup
            nativeBodyVerts.Dispose();
            nativeBodyNormals.Dispose();
            triCentroids.Dispose();
            triNormals.Dispose();
            triAdjacencyOffsets.Dispose();
            triAdjacencyData.Dispose();
            results.Dispose();
            validFlags.Dispose();

            if (finalResult.Count <= 0) Debug.LogError($"No push back vertices found for body {bodyMesh.name}.");

            return finalResult.ToArray();
        }

        /// <summary>
        /// Generate push-back triangles for body vertices: maps up to 32 clothing triangles to each body vertex.
        /// ORIGINAL NON-JOBIFIED VERSION - Kept for reference/fallback.
        /// </summary>
        private static PushBackVertex[] GeneratePushBackTriangles_Original(Mesh bodyMesh, Mesh clothingMesh, Quaternion clothingToBodyRot, float minDistance = 0.08f, float minOffsetDot = 0.75f)
        {
            if (bodyMesh == null || clothingMesh == null)
                throw new ArgumentNullException(bodyMesh == null ? nameof(bodyMesh) : nameof(clothingMesh));

            var bodyVerts = bodyMesh.vertices;
            var bodyNormals = bodyMesh.normals;
            var clothingVerts = clothingMesh.vertices;
            var clothingNormals = clothingMesh.normals;
            var clothingTris = clothingMesh.triangles;
            int clothingTriCount = clothingTris.Length / 3;

            bool hasBodyNormals = bodyNormals != null && bodyNormals.Length == bodyVerts.Length;
            bool hasClothingNormals = clothingNormals != null && clothingNormals.Length == clothingVerts.Length;

            var result = new List<PushBackVertex>();

            // Build triangle adjacency: for each clothing triangle, store its neighbors
            List<int>[] triToTriangles = new List<int>[clothingTriCount];
            for (int t = 0; t < clothingTriCount; t++) triToTriangles[t] = new List<int>();

            // Build vertex->triangle adjacency for clothing mesh
            List<int>[] vertexToTriangles = new List<int>[clothingVerts.Length];
            for (int v = 0; v < vertexToTriangles.Length; v++) vertexToTriangles[v] = new List<int>();
            for (int t = 0; t < clothingTriCount; t++)
            {
                int a = clothingTris[t * 3 + 0];
                int b = clothingTris[t * 3 + 1];
                int c = clothingTris[t * 3 + 2];
                vertexToTriangles[a].Add(t);
                vertexToTriangles[b].Add(t);
                vertexToTriangles[c].Add(t);
            }

            // Build triangle->triangle adjacency (triangles sharing at least one vertex)
            for (int t = 0; t < clothingTriCount; t++)
            {
                int a = clothingTris[t * 3 + 0];
                int b = clothingTris[t * 3 + 1];
                int c = clothingTris[t * 3 + 2];
                var neighborSet = new HashSet<int>();
                foreach (var neighbor in vertexToTriangles[a]) if (neighbor != t) neighborSet.Add(neighbor);
                foreach (var neighbor in vertexToTriangles[b]) if (neighbor != t) neighborSet.Add(neighbor);
                foreach (var neighbor in vertexToTriangles[c]) if (neighbor != t) neighborSet.Add(neighbor);
                triToTriangles[t].AddRange(neighborSet);
            }

            // Pre-compute triangle centroids and normals
            Vector3[] triCentroids = new Vector3[clothingTriCount];
            Vector3[] triNormals = new Vector3[clothingTriCount];
            //Vector3[] triPoints = new Vector3[clothingTriCount * 3];
            for (int t = 0; t < clothingTriCount; t++)
            {
                var t3 = t * 3;
                int a = clothingTris[t3 + 0];
                int b = clothingTris[t3 + 1];
                int c = clothingTris[t3 + 2];

                Vector3 vA = clothingToBodyRot * clothingVerts[a];
                Vector3 vB = clothingToBodyRot * clothingVerts[b];
                Vector3 vC = clothingToBodyRot * clothingVerts[c];

                triCentroids[t] = (vA + vB + vC) / 3f;
                //triPoints[t3 + 0] = vA;
                //triPoints[t3 + 1] = vB;
                //triPoints[t3 + 2] = vC;

                // Calculate face normal
                Vector3 edge1 = vB - vA;
                Vector3 edge2 = vC - vA;
                Vector3 faceNormal = Vector3.Cross(edge1, edge2).normalized;

                // If vertex normals available, average them for better accuracy
                if (hasClothingNormals)
                {
                    Vector3 avgNormal = (clothingToBodyRot * (clothingNormals[a] + clothingNormals[b] + clothingNormals[c])).normalized;
                    triNormals[t] = avgNormal;
                }
                else
                {
                    triNormals[t] = faceNormal;
                }
            }

            float minDistSq = minDistance * minDistance;

            // For each body vertex, find clothing triangles using radial expansion
            for (int bv = 0; bv < bodyVerts.Length; bv++)
            {
                Vector3 bodyVertPos = bodyVerts[bv];
                Vector3 bodyVertNormal = hasBodyNormals ? bodyNormals[bv].normalized : Vector3.up;

                // Find the closest clothing triangle that meets the "behind" criteria
                int closestTriIndex = -1;
                float closestScore = float.MaxValue;
                float closestDistSq = float.MaxValue;

                for (int t = 0; t < clothingTriCount; t++)
                {
                    Vector3 triCenter = triCentroids[t];
                    Vector3 triNormal = triNormals[t];

                    // Vector from body vertex to triangle centroid
                    Vector3 bodyToTri = triCenter - bodyVertPos;
                    float distSq = bodyToTri.sqrMagnitude;
                    Vector3 bodyToTriDir = bodyToTri.normalized;
                    
                    float offsetDot = Vector3.Dot(bodyToTriDir, bodyVertNormal);
                    if (offsetDot < minOffsetDot)
                        continue; // Skip if body vertex normal is not sufficiently aligned with direction to triangle

                    // Check if body vertex is behind the triangle
                    float dot = Vector3.Dot(bodyToTriDir, triNormal);

                    // Only consider if dot > 0 (body vertex is behind the triangle)
                    if (dot > 0f)
                    {
                        // Score: prefer closer triangles weighted by normal alignment
                        float normalAlignment = Vector3.Dot(bodyVertNormal, triNormal) + offsetDot; 
                        float score = distSq / (1f + Mathf.Max(0f, normalAlignment));

                        if (score < closestScore)
                        {
                            closestScore = score;
                            closestTriIndex = t;
                            closestDistSq = distSq;
                        }
                    }
                }

                // If no valid triangle found or closest is too far, skip this body vertex
                if (closestTriIndex < 0 || closestDistSq > minDistSq)
                    continue;

                // Radial expansion: fan out from the closest triangle to collect up to 32 triangles
                var selectedSet = new HashSet<int>();
                var selectionOrder = new List<int>();
                var queue = new Queue<int>();

                // Start with the closest triangle
                selectedSet.Add(closestTriIndex);
                selectionOrder.Add(closestTriIndex);
                queue.Enqueue(closestTriIndex);

                // Expand radially through adjacency until we have 32 triangles or run out
                while (selectedSet.Count < 32 && queue.Count > 0)
                {
                    int currentTri = queue.Dequeue();

                    // Add neighbors that are also "behind" the body vertex
                    foreach (var neighborTri in triToTriangles[currentTri])
                    {
                        if (selectedSet.Contains(neighborTri))
                            continue;

                        Vector3 triCenter = triCentroids[neighborTri];
                        Vector3 triNormal = triNormals[neighborTri];
                        Vector3 bodyToTri = triCenter - bodyVertPos;
                        float dot = Vector3.Dot(bodyToTri.normalized, triNormal);

                        // Only include if body vertex is behind this triangle too
                        if (dot > 0f)
                        {
                            selectedSet.Add(neighborTri);
                            selectionOrder.Add(neighborTri);
                            queue.Enqueue(neighborTri);

                            if (selectedSet.Count >= 32)
                                break;
                        }
                    }
                }

                // Pack up to 32 triangle indices
                int[] packed = new int[32];
                for (int k = 0; k < 32; k++) packed[k] = -1;
                for (int k = 0; k < selectionOrder.Count && k < 32; k++)
                {
                    packed[k] = selectionOrder[k];
                }

                var pushBack = new PushBackVertex
                {
                    vertexIndex = bv,
                    pushBackTriangles = new Triangles32
                    {
                        trianglesA = new int4(packed[0], packed[1], packed[2], packed[3]),
                        trianglesB = new int4(packed[4], packed[5], packed[6], packed[7]),
                        trianglesC = new int4(packed[8], packed[9], packed[10], packed[11]),
                        trianglesD = new int4(packed[12], packed[13], packed[14], packed[15]),
                        trianglesE = new int4(packed[16], packed[17], packed[18], packed[19]),
                        trianglesF = new int4(packed[20], packed[21], packed[22], packed[23]),
                        trianglesG = new int4(packed[24], packed[25], packed[26], packed[27]),
                        trianglesH = new int4(packed[28], packed[29], packed[30], packed[31])
                    }
                };

                result.Add(pushBack);
            }

            if (result.Count <= 0) Debug.LogError($"No push back vertices found for body {bodyMesh.name}. Are the meshes properly aligned?");

            return result.ToArray();
        }

        // Job struct for covered vertex mask generation
        [BurstCompile]
        private struct CoveredVertexMaskJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> bodyVerts;
            [ReadOnly] public NativeArray<float3> bodyNormals;
            [ReadOnly] public NativeArray<float3> clothingTriA;
            [ReadOnly] public NativeArray<float3> clothingTriB;
            [ReadOnly] public NativeArray<float3> clothingTriC;
            [ReadOnly] public NativeArray<float3> clothingTriNormals;
            [ReadOnly] public NativeArray<float3> bodyTriA;
            [ReadOnly] public NativeArray<float3> bodyTriB;
            [ReadOnly] public NativeArray<float3> bodyTriC;
            [ReadOnly] public NativeArray<float3> bodyTriNormals;
            [ReadOnly] public NativeArray<float3> viewDirections;
            [ReadOnly] public NativeArray<float3> hemisphereSamples;
            [ReadOnly] public float maxPrimaryDistance;
            [ReadOnly] public int bounceCount;
            [ReadOnly] public float bounceDistance;
            [ReadOnly] public float selfOcclusionDistance;
            [ReadOnly] public float minMaskThreshold;

            [WriteOnly] public NativeArray<MaskedVertex> results;
            [WriteOnly] public NativeArray<int> validFlags;

            public void Execute(int bv)
            {
                float3 bodyVertPos = bodyVerts[bv];
                float3 bodyVertNormal = math.normalizesafe(bodyNormals[bv], new float3(0, 1, 0));

                int clothingBlockedCount = 0; // Only count clothing occlusion
                int selfOccludedBehindClothing = 0; // Self-occlusion only matters if there's clothing
                float totalOcclusionDepth = 0f;
                int testedViewAngles = 0;

                for (int v = 0; v < viewDirections.Length; v++)
                {
                    float3 viewDir = viewDirections[v];

                    float normalAlignment = math.dot(viewDir, bodyVertNormal);
                    if (normalAlignment < -0.1f) continue; // Skip back-facing views

                    testedViewAngles++;

                    // Test primary ray against clothing FIRST
                    bool clothingBlocked = false;
                    float clothingHitDist = float.MaxValue;
                    float3 clothingHitPoint = float3.zero;
                    float3 clothingHitNormal = float3.zero;

                    for (int t = 0; t < clothingTriA.Length; t++)
                    {
                        if (RayTriangleIntersect(bodyVertPos, viewDir, clothingTriA[t], clothingTriB[t], clothingTriC[t], clothingTriNormals[t], out float hitDist))
                        {
                            if (hitDist > 0f && hitDist < clothingHitDist && hitDist <= maxPrimaryDistance)
                            {
                                clothingHitDist = hitDist;
                                clothingBlocked = true;
                                clothingHitPoint = bodyVertPos + viewDir * hitDist;
                                clothingHitNormal = clothingTriNormals[t];
                            }
                        }
                    }

                    // If clothing is blocking this view, test for escape via bounces
                    if (clothingBlocked)
                    {
                        bool escapeFound = false;

                        // Try bounce rays to see if vertex is still visible indirectly
                        // Much more restrictive - need a clear path out
                        for (int b = 0; b < bounceCount && !escapeFound; b++)
                        {
                            float3 reflectedDir = math.reflect(viewDir, clothingHitNormal);

                            // Use fewer bounce samples to be less forgiving
                            int bounceSamplesToTest = hemisphereSamples.Length / 2; // Only test half

                            for (int bd = 0; bd < bounceSamplesToTest; bd++)
                            {
                                float3 bounceDir = OrientToNormal(hemisphereSamples[bd], reflectedDir);

                                bool bounceBlocked = false;
                                for (int t = 0; t < clothingTriA.Length; t++)
                                {
                                    if (RayTriangleIntersect(clothingHitPoint + bounceDir * 0.001f, bounceDir, clothingTriA[t], clothingTriB[t], clothingTriC[t], clothingTriNormals[t], out float bounceDist))
                                    {
                                        if (bounceDist > 0f && bounceDist < bounceDistance)
                                        {
                                            bounceBlocked = true;
                                            break;
                                        }
                                    }
                                }

                                if (!bounceBlocked)
                                {
                                    escapeFound = true;
                                    break;
                                }
                            }
                        }

                        // If no escape found, this view is definitely blocked by clothing
                        if (!escapeFound)
                        {
                            clothingBlockedCount++;

                            // Depth contribution: inverse square to heavily favor close clothing
                            float normalizedDist = clothingHitDist / maxPrimaryDistance;
                            float depthContribution = 1f - (normalizedDist * normalizedDist);
                            totalOcclusionDepth += depthContribution;

                            // Now check if there's also body self-occlusion behind the clothing
                            // This adds extra masking weight for deep coverage
                            for (int t = 0; t < bodyTriA.Length; t++)
                            {
                                if (RayTriangleIntersect(bodyVertPos + viewDir * 0.001f, viewDir, bodyTriA[t], bodyTriB[t], bodyTriC[t], bodyTriNormals[t], out float bodyHitDist))
                                {
                                    if (bodyHitDist > 0f && bodyHitDist < clothingHitDist && bodyHitDist < selfOcclusionDistance)
                                    {
                                        selfOccludedBehindClothing++;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }

                // Only create masked vertex if there's actual clothing occlusion
                if (testedViewAngles > 0 && clothingBlockedCount > 0)
                {
                    // Ratio of views blocked by clothing (0-1)
                    float clothingBlockRatio = (float)clothingBlockedCount / testedViewAngles;

                    // Average depth of occlusion (0-1, where 1 = very close, 0 = far)
                    float avgDepth = totalOcclusionDepth / clothingBlockedCount;

                    // Aggressive base masking: heavily weight the block ratio
                    // Use power curve to make partial coverage more aggressive
                    float baseMasking = math.pow(clothingBlockRatio, 0.7f); // Power < 1 = more aggressive

                    // Depth bonus: closer clothing gets much higher masking
                    // Square the depth to heavily favor close coverage
                    float depthBonus = math.pow(avgDepth, 1.5f) * 0.5f;

                    float masking = math.min(1f, baseMasking + depthBonus);

                    // Major boost for deep coverage (self-occlusion behind clothing)
                    if (selfOccludedBehindClothing > 0)
                    {
                        float deepCoverageFactor = (float)selfOccludedBehindClothing / clothingBlockedCount;
                        // Deep vertices get pushed much harder toward full masking
                        masking = math.lerp(masking, 1f, deepCoverageFactor * 0.7f);
                    }

                    // Additional boost based on how many views are blocked
                    // If > 50% of views blocked, add exponential bonus
                    if (clothingBlockRatio > 0.5f)
                    {
                        float majorityBonus = math.pow((clothingBlockRatio - 0.5f) * 2f, 1.5f) * 0.3f;
                        masking = math.min(1f, masking + majorityBonus);
                    }

                    if (masking >= minMaskThreshold)
                    {
                        results[bv] = new MaskedVertex
                        {
                            vertexIndex = bv,
                            masking = math.clamp(masking, 0f, 1f)
                        };
                        validFlags[bv] = 1;
                        return;
                    }
                }

                validFlags[bv] = 0;
            }

            private bool RayTriangleIntersect(float3 rayOrigin, float3 rayDir, float3 v0, float3 v1, float3 v2, float3 triNormal, out float hitDistance)
            {
                hitDistance = 0f;

                float ndotRay = math.dot(triNormal, rayDir);
                if (math.abs(ndotRay) < 1e-6f) return false;

                float3 edge1 = v1 - v0;
                float3 edge2 = v2 - v0;
                float3 h = math.cross(rayDir, edge2);
                float a = math.dot(edge1, h);

                if (math.abs(a) < 1e-6f) return false;

                float f = 1f / a;
                float3 s = rayOrigin - v0;
                float u = f * math.dot(s, h);

                if (u < 0f || u > 1f) return false;

                float3 q = math.cross(s, edge1);
                float v = f * math.dot(rayDir, q);

                if (v < 0f || u + v > 1f) return false;

                float t = f * math.dot(edge2, q);
                hitDistance = t;

                return t > 1e-6f;
            }

            private float3 OrientToNormal(float3 direction, float3 normal)
            {
                float3 up = math.abs(normal.y) < 0.999f ? new float3(0, 1, 0) : new float3(0, 0, 1);
                float3 tangent = math.normalize(math.cross(up, normal));
                float3 bitangent = math.cross(normal, tangent);

                return tangent * direction.x + bitangent * direction.y + normal * direction.z;
            }
        }

        // Fast job struct for simplified coverage mask based on triangle area
        [BurstCompile]
        private struct FastCoveredVertexMaskJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> bodyVerts;
            [ReadOnly] public NativeArray<float3> bodyNormals;
            [ReadOnly] public NativeArray<float3> clothingTriCentroids;
            [ReadOnly] public NativeArray<float3> clothingTriNormals;
            [ReadOnly] public NativeArray<float> clothingTriAreas;
            [ReadOnly] public float maxDistance;
            [ReadOnly] public float areaThreshold;
            [ReadOnly] public float minNormalDot;

            [WriteOnly] public NativeArray<float> maskingResults;

            public void Execute(int bv)
            {
                float3 bodyVertPos = bodyVerts[bv];
                float3 bodyVertNormal = math.normalizesafe(bodyNormals[bv], new float3(0, 1, 0));

                float maxDistSq = maxDistance * maxDistance;  

                // Find closest valid triangle FAST
                int closestTriIndex = -1;
                float closestDistSq = float.MaxValue;
                float closestNormalDot = 0f;

                // Early-out check: sample every Nth triangle first for quick rejection
                int sampleStride = math.max(1, clothingTriCentroids.Length / 100);
                bool anyNearby = false;

                for (int t = 0; t < clothingTriCentroids.Length; t += sampleStride)
                {
                    float distSq = math.distancesq(bodyVertPos, clothingTriCentroids[t]);
                    if (distSq < maxDistSq * 4f) // Generous range for early detection
                    {
                        anyNearby = true;
                        break;
                    }
                }

                if (!anyNearby)
                {
                    maskingResults[bv] = 0f;
                    return;
                }

                // Find closest triangle with valid normal
                for (int t = 0; t < clothingTriCentroids.Length; t++)
                {
                    float3 triCenter = clothingTriCentroids[t];
                    float distSq = math.distancesq(bodyVertPos, triCenter);

                    if (distSq > maxDistSq)
                        continue;

                    float3 triNormal = clothingTriNormals[t];
                    float normalDot = math.dot(bodyVertNormal, triNormal);

                    if (normalDot < minNormalDot)
                        continue;

                    if (distSq < closestDistSq)
                    {
                        closestDistSq = distSq;
                        closestTriIndex = t;
                        closestNormalDot = normalDot;
                    }
                }

                if (closestTriIndex < 0)
                {
                    maskingResults[bv] = 0f;
                    return;
                }

                // Accumulate area from ONLY nearby triangles (within 2x distance of closest)
                float searchRadiusSq = closestDistSq * 4f; // 2x radius
                searchRadiusSq = math.min(searchRadiusSq, maxDistSq);

                float totalArea = 0f;
                float closestDist = math.sqrt(closestDistSq);

                // Sample triangles near the closest one
                for (int t = 0; t < clothingTriCentroids.Length; t++)
                {
                    float3 triCenter = clothingTriCentroids[t];
                    float distSq = math.distancesq(bodyVertPos, triCenter);

                    if (distSq > searchRadiusSq)
                        continue;

                    float3 triNormal = clothingTriNormals[t];
                    float normalDot = math.dot(bodyVertNormal, triNormal);

                    if (normalDot < minNormalDot)
                        continue;

                    // Weight by distance and normal
                    float dist = math.sqrt(distSq);
                    float distWeight = 1f - (dist / maxDistance);
                    float weight = distWeight * distWeight * normalDot;

                    totalArea += clothingTriAreas[t] * weight;
                }

                // Calculate masking
                float normalizedArea = math.min(totalArea / areaThreshold, 2f);
                float masking = 1f - math.exp(-normalizedArea * 3f);

                // Proximity boost
                if (closestDist < maxDistance * 0.3f)
                {
                    float proximityBoost = 1f - (closestDist / (maxDistance * 0.3f));
                    masking = math.lerp(masking, 1f, proximityBoost * 0.3f);
                }

                // Store masking value directly (threshold applied after blur)
                maskingResults[bv] = math.clamp(masking, 0f, 1f);
            }
        }

        /// <summary>
        /// FAST simplified coverage mask generation based on triangle area accumulation.
        /// Much faster than the ray-casting version - use this for real-time or frequent regeneration.
        /// Determines masking by calculating the weighted area of nearby clothing triangles.
        /// </summary>
        /// <param name="bodyMesh">The body mesh</param>
        /// <param name="clothingMesh">The clothing mesh</param>
        /// <param name="clothingToBodyRot">Rotation to align clothing to body space</param>
        /// <param name="maxDistance">Maximum distance to consider clothing triangles (default 0.15)</param>
        /// <param name="areaThreshold">Area threshold for full masking (default 0.04)</param>
        /// <param name="minNormalDot">Minimum dot product between normals (default 0.3)</param>
        /// <param name="minMaskThreshold">Minimum masking value to include vertex</param>
        /// <returns>Array of masked vertices with masking values</returns>
        public static MaskedVertex[] GenerateCoveredVertexMaskFast(
            Mesh bodyMesh,
            Mesh clothingMesh,
            Quaternion clothingToBodyRot,
            float maxDistance = 0.15f,
            float areaThreshold = 0.04f,
            float minNormalDot = 0.3f,
            float minMaskThreshold = 0.001f)
        {
            if (bodyMesh == null || clothingMesh == null)
                throw new ArgumentNullException(bodyMesh == null ? nameof(bodyMesh) : nameof(clothingMesh));

            var bodyVerts = bodyMesh.vertices;
            var bodyNormals = bodyMesh.normals;
            var clothingVerts = clothingMesh.vertices;
            var clothingTris = clothingMesh.triangles;
            int clothingTriCount = clothingTris.Length / 3;

            bool hasBodyNormals = bodyNormals != null && bodyNormals.Length == bodyVerts.Length;

            // ULTRA-FAST: Just find closest triangle and sample its neighbors within distance
            // Pre-compute triangle data
            NativeArray<float3> clothingTriCentroids = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);
            NativeArray<float3> clothingTriNormals = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);
            NativeArray<float> clothingTriAreas = new NativeArray<float>(clothingTriCount, Allocator.TempJob);

            for (int t = 0; t < clothingTriCount; t++)
            {
                int idxA = clothingTris[t * 3 + 0];
                int idxB = clothingTris[t * 3 + 1];
                int idxC = clothingTris[t * 3 + 2];

                float3 vA = clothingToBodyRot * (Vector3)clothingVerts[idxA];
                float3 vB = clothingToBodyRot * (Vector3)clothingVerts[idxB];
                float3 vC = clothingToBodyRot * (Vector3)clothingVerts[idxC];

                clothingTriCentroids[t] = (vA + vB + vC) / 3f;

                float3 edge1 = vB - vA;
                float3 edge2 = vC - vA;
                float3 crossProd = math.cross(edge1, edge2);

                clothingTriNormals[t] = math.normalize(crossProd);
                clothingTriAreas[t] = math.length(crossProd) * 0.5f;
            }

            // Prepare body vertex data
            NativeArray<float3> nativeBodyVerts = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            NativeArray<float3> nativeBodyNormals = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                nativeBodyVerts[i] = bodyVerts[i];
                nativeBodyNormals[i] = hasBodyNormals ? (float3)bodyNormals[i] : new float3(0, 1, 0);
            }

            NativeArray<float> maskingResults = new NativeArray<float>(bodyVerts.Length, Allocator.TempJob);

            // Schedule job with much smaller batch size for better parallelization
            var job = new FastCoveredVertexMaskJob
            {
                bodyVerts = nativeBodyVerts,
                bodyNormals = nativeBodyNormals,
                clothingTriCentroids = clothingTriCentroids,
                clothingTriNormals = clothingTriNormals,
                clothingTriAreas = clothingTriAreas,
                maxDistance = maxDistance,
                areaThreshold = areaThreshold,
                minNormalDot = minNormalDot,
                maskingResults = maskingResults
            };

            // CRITICAL: Use batch size of 1 for maximum parallelization
            JobHandle handle = job.Schedule(bodyVerts.Length, 1);
            handle.Complete();

            // POST-PROCESSING: Directional blur to reduce masking near openings
            // Allow unmasked areas to bleed INTO masked areas (not vice versa)
            // This creates falloff gradients near hems, sleeves, collars, etc.

            // WELD VERTICES: Treat duplicate vertices as the same vertex during blur
            var weldedVertices = MeshDataTools.WeldVertices(bodyVerts, 0.00001f);

            // Build welded vertex groups (only store unique groups)
            Dictionary<int, List<int>> weldedGroups = new Dictionary<int, List<int>>();
            for (int i = 0; i < weldedVertices.Length; i++)
            {
                var welded = weldedVertices[i];
                int groupId = welded.firstIndex;
                if (!weldedGroups.ContainsKey(groupId))
                {
                    weldedGroups[groupId] = welded.indices ?? new List<int> { groupId };
                }
            }

            // Build masking map with unified welded vertices
            NativeArray<float> maskingMap = new NativeArray<float>(bodyVerts.Length, Allocator.TempJob);
            foreach (var group in weldedGroups.Values)
            {
                // Average masking across all welded vertices in this group
                float avgMasking = 0f;
                foreach (int idx in group)
                {
                    avgMasking += maskingResults[idx];
                }
                avgMasking /= group.Count;

                // Apply same masking to ALL vertices in the welded group
                foreach (int idx in group)
                {
                    maskingMap[idx] = avgMasking;
                }
            }

            // Build vertex connectivity from body mesh triangles
            var bodyTris = bodyMesh.triangles;
            List<int>[] vertexNeighbors = new List<int>[bodyVerts.Length];
            for (int v = 0; v < vertexNeighbors.Length; v++) vertexNeighbors[v] = new List<int>();

            for (int t = 0; t < bodyTris.Length / 3; t++)
            {
                int a = bodyTris[t * 3 + 0];
                int b = bodyTris[t * 3 + 1];
                int c = bodyTris[t * 3 + 2];

                if (!vertexNeighbors[a].Contains(b)) vertexNeighbors[a].Add(b);
                if (!vertexNeighbors[a].Contains(c)) vertexNeighbors[a].Add(c);
                if (!vertexNeighbors[b].Contains(a)) vertexNeighbors[b].Add(a);
                if (!vertexNeighbors[b].Contains(c)) vertexNeighbors[b].Add(c);
                if (!vertexNeighbors[c].Contains(a)) vertexNeighbors[c].Add(a);
                if (!vertexNeighbors[c].Contains(b)) vertexNeighbors[c].Add(b); 
            }

            // Flatten neighbors for NativeArray
            List<int> neighborData = new List<int>();
            List<int> neighborOffsets = new List<int>();
            for (int v = 0; v < vertexNeighbors.Length; v++)
            {
                neighborOffsets.Add(neighborData.Count);
                neighborData.AddRange(vertexNeighbors[v]);
            }

            NativeArray<int> nativeNeighborOffsets = new NativeArray<int>(neighborOffsets.ToArray(), Allocator.TempJob);
            NativeArray<int> nativeNeighborData = new NativeArray<int>(neighborData.ToArray(), Allocator.TempJob);
            NativeArray<float> blurredMaskingMap = new NativeArray<float>(bodyVerts.Length, Allocator.TempJob);

            // Flatten welded groups for job system and build vertex-to-group lookup
            List<int> weldedGroupData = new List<int>();
            List<int> weldedGroupOffsets = new List<int>();
            int[] vertexToGroupIndex = new int[bodyVerts.Length];
            for (int i = 0; i < vertexToGroupIndex.Length; i++) vertexToGroupIndex[i] = -1; // -1 = not welded

            int currentGroupIndex = 0;
            foreach (var group in weldedGroups.Values)
            {
                weldedGroupOffsets.Add(weldedGroupData.Count);
                foreach (int vertexIndex in group)
                {
                    weldedGroupData.Add(vertexIndex);
                    vertexToGroupIndex[vertexIndex] = currentGroupIndex;
                }
                currentGroupIndex++;
            }
            weldedGroupOffsets.Add(weldedGroupData.Count); // Add final offset for bounds checking

            NativeArray<int> nativeWeldedGroupOffsets = new NativeArray<int>(weldedGroupOffsets.ToArray(), Allocator.TempJob);
            NativeArray<int> nativeWeldedGroupData = new NativeArray<int>(weldedGroupData.ToArray(), Allocator.TempJob);
            NativeArray<int> nativeVertexToGroupIndex = new NativeArray<int>(vertexToGroupIndex, Allocator.TempJob);

            // Run multiple blur passes for heavy smoothing
            int blurPasses = 1024;
            /*int batchSize = 32; // Complete every N passes to prevent job queue overflow

            JobHandle previousHandle = default;

            for (int pass = 0; pass < blurPasses; pass++)
            {
                // Blur: always read from maskingMap, write to blurredMaskingMap
                var blurJob = new DirectionalBlurJob
                {
                    inputMasking = maskingMap,
                    outputMasking = blurredMaskingMap,
                    neighborOffsets = nativeNeighborOffsets,
                    neighborData = nativeNeighborData,
                    blurStrength = 0.99f
                };

                JobHandle blurHandle = blurJob.Schedule(bodyVerts.Length, 64, previousHandle);

                // Sync: read blur output (blurredMaskingMap), write back to maskingMap
                var syncJob = new SyncWeldedVerticesJob
                {
                    inputMasking = blurredMaskingMap,
                    outputMasking = maskingMap,
                    weldedGroupOffsets = nativeWeldedGroupOffsets,
                    weldedGroupData = nativeWeldedGroupData,
                    vertexToGroupIndex = nativeVertexToGroupIndex
                };

                previousHandle = syncJob.Schedule(bodyVerts.Length, 64, blurHandle);

                // CRITICAL: Complete in batches to prevent Unity job scheduler deadlock
                // Without this, 1024 chained jobs can overflow the job system's internal queue
                if ((pass + 1) % batchSize == 0 || pass == blurPasses - 1)
                {
                    previousHandle.Complete();
                    previousHandle = default; 
                }
            }  */

            // Allocate a temporary 3rd tracking buffer for the sync ping-pong step
            var syncMaskingMap = new NativeArray<float>(maskingMap.Length, Allocator.TempJob);  

            var singleFrameJob = new CombinedBlurAndSyncJob
            {
                maskingMap = maskingMap,
                blurredMaskingMap = blurredMaskingMap,
                syncMaskingMap = syncMaskingMap,
                neighborOffsets = nativeNeighborOffsets,
                neighborData = nativeNeighborData,
                weldedGroupOffsets = nativeWeldedGroupOffsets,
                weldedGroupData = nativeWeldedGroupData,
                vertexToGroupIndex = nativeVertexToGroupIndex,
                totalBlurPasses = blurPasses,
                blurStrength = 0.99f,
                totalVertices = bodyVerts.Length
            };

            // 1. Schedule EXACTLY one job handle
            JobHandle finalHandle = singleFrameJob.Schedule();

            // 2. Call Complete EXACTLY once. Burst handles the thousands of iterations instantly.
            finalHandle.Complete();

            // 3. Dispose of temporary buffer
            syncMaskingMap.Dispose();

            // Result is always in maskingMap after sync - no swap needed!

            // Apply minMaskThreshold AFTER blurring is complete
            var finalResult = new List<MaskedVertex>();
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                float blurredMasking = maskingMap[i];

                // Only now apply the threshold after all smoothing is done
                if (blurredMasking >= minMaskThreshold)
                {
                    finalResult.Add(new MaskedVertex
                    {
                        vertexIndex = i,
                        masking = Mathf.Clamp01(blurredMasking)
                    });
                }
            }

            // Cleanup
            nativeBodyVerts.Dispose();
            nativeBodyNormals.Dispose();
            clothingTriCentroids.Dispose();
            clothingTriNormals.Dispose();
            clothingTriAreas.Dispose();
            maskingResults.Dispose();
            maskingMap.Dispose();
            blurredMaskingMap.Dispose();
            nativeNeighborOffsets.Dispose();
            nativeNeighborData.Dispose();
            nativeWeldedGroupOffsets.Dispose();
            nativeWeldedGroupData.Dispose();
            nativeVertexToGroupIndex.Dispose();

            return finalResult.ToArray();
        }

        [BurstCompile]
        private struct CoverageOcclusionJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> verts;
            [ReadOnly] public NativeArray<float3> normals;
            [ReadOnly] public NativeArray<float3> triA;
            [ReadOnly] public NativeArray<float3> triB;
            [ReadOnly] public NativeArray<float3> triC;
            [ReadOnly] public NativeArray<float3> triCenter;
            [ReadOnly] public NativeArray<float> triRadius;
            [ReadOnly] public NativeArray<byte> triIsBody;
            [ReadOnly] public NativeArray<int> cellStart;
            [ReadOnly] public NativeArray<int> cellCount;
            [ReadOnly] public NativeArray<int> cellTris;
            [ReadOnly] public NativeArray<float3> sampleDirs;
            [ReadOnly] public NativeArray<float2> triUVA;
            [ReadOnly] public NativeArray<float2> triUVB;
            [ReadOnly] public NativeArray<float2> triUVC;
            [ReadOnly] public NativeArray<int> triAlphaTexture;
            [ReadOnly] public NativeArray<byte> alphaPixels;
            [ReadOnly] public NativeArray<int3> alphaTextureInfo; // x = pixel offset, y = width, z = height
            public bool useTransparency;
            public float alphaCutoff;
            public float minHitDistance;
            public int3 gridDims;
            public float3 gridMin;
            public float cellSize;
            public float maxTriRadius;
            public float maxDistance;
            public bool ignoreBodyOccludedRays;

            [WriteOnly] public NativeArray<float> results;

            public void Execute(int i)
            {
                float3 p = verts[i];
                float3 n = math.normalizesafe(normals[i], new float3(0, 1, 0));

                float queryR = maxDistance + maxTriRadius;
                int3 cmin = math.clamp((int3)math.floor((p - queryR - gridMin) / cellSize), 0, gridDims - 1);
                int3 cmax = math.clamp((int3)math.floor((p + queryR - gridMin) / cellSize), 0, gridDims - 1);

                var candidates = new NativeList<int>(256, Allocator.Temp);
                bool anyClothing = false;
                for (int z = cmin.z; z <= cmax.z; z++)
                for (int y = cmin.y; y <= cmax.y; y++)
                for (int x = cmin.x; x <= cmax.x; x++)
                {
                    int cell = x + gridDims.x * (y + gridDims.y * z);
                    int start = cellStart[cell];
                    int end = start + cellCount[cell];
                    for (int k = start; k < end; k++)
                    {
                        int t = cellTris[k];
                        if (math.distance(p, triCenter[t]) - triRadius[t] > maxDistance) continue;
                        bool isBody = triIsBody[t] != 0;
                        if (isBody && !ignoreBodyOccludedRays) continue;
                        if (!isBody) anyClothing = true;
                        candidates.Add(t);
                    }
                }

                if (!anyClothing)
                {
                    candidates.Dispose();
                    results[i] = 0f;
                    return;
                }

                // per vertex random rotation around the normal to break up sampling patterns
                float angle = (math.hash(new uint2((uint)i, 0x9E3779B9u)) / (float)uint.MaxValue) * math.PI * 2f;
                math.sincos(angle, out float sa, out float ca);
                float3 up = math.abs(n.y) < 0.999f ? new float3(0, 1, 0) : new float3(1, 0, 0);
                float3 tangent = math.normalize(math.cross(up, n));
                float3 bitangent = math.cross(n, tangent);

                float3 origin = p + n * 0.0005f;
                const float selfHitEpsilon = 0.002f;

                float occluded = 0f;
                int counted = 0;
                float occludedIgnoringBody = 0f;

                for (int s = 0; s < sampleDirs.Length; s++)
                {
                    float3 sd = sampleDirs[s];
                    float lx = sd.x * ca - sd.y * sa;
                    float ly = sd.x * sa + sd.y * ca;
                    float3 dir = math.normalize(tangent * lx + bitangent * ly + n * sd.z);

                    float nearestCloth = float.MaxValue;
                    float nearestBody = float.MaxValue;
                    for (int c = 0; c < candidates.Length; c++)
                    {
                        int t = candidates[c];
                        if (!RayTriangle(origin, dir, triA[t], triB[t], triC[t], out float dist, out float bu, out float bv) || dist > maxDistance) continue;
                        if (triIsBody[t] != 0)
                        {
                            if (dist > selfHitEpsilon && dist < nearestBody) nearestBody = dist;
                        }
                        else if (dist < nearestCloth && dist > minHitDistance && !IsTransparentHit(t, bu, bv)) nearestCloth = dist;
                    }

                    float contribution = 0f;
                    if (nearestCloth < float.MaxValue)
                    {
                        float f = nearestCloth / maxDistance;
                        contribution = 1f - f * f;
                        occludedIgnoringBody += contribution;
                    }

                    if (nearestBody < nearestCloth) continue; // skin blocks this view before any clothing does
                    counted++;
                    occluded += contribution;
                }

                candidates.Dispose();
                results[i] = counted > 0 ? occluded / counted : occludedIgnoringBody / math.max(1, sampleDirs.Length);
            }

            private bool IsTransparentHit(int t, float u, float v)
            {
                if (!useTransparency) return false;
                int texIndex = triAlphaTexture[t];
                if (texIndex < 0) return false;
                var info = alphaTextureInfo[texIndex];
                float2 uv = triUVA[t] * (1f - u - v) + triUVB[t] * u + triUVC[t] * v;
                uv = uv - math.floor(uv);
                int px = math.clamp((int)(uv.x * info.y), 0, info.y - 1);
                int py = math.clamp((int)(uv.y * info.z), 0, info.z - 1);
                return alphaPixels[info.x + py * info.y + px] / 255f < alphaCutoff;
            }

            private static bool RayTriangle(float3 o, float3 d, float3 v0, float3 v1, float3 v2, out float t, out float u, out float v)
            {
                t = 0f;
                u = 0f;
                v = 0f;
                float3 e1 = v1 - v0;
                float3 e2 = v2 - v0;
                float3 h = math.cross(d, e2);
                float a = math.dot(e1, h);
                if (math.abs(a) < 1e-9f) return false;
                float f = 1f / a;
                float3 s = o - v0;
                u = f * math.dot(s, h);
                if (u < 0f || u > 1f) return false;
                float3 q = math.cross(s, e1);
                v = f * math.dot(d, q);
                if (v < 0f || u + v > 1f) return false;
                t = f * math.dot(e2, q);
                return t > 1e-6f;
            }
        }

        private static readonly string[] alphaTexturePropertyNames = { "_BaseMap", "_MainTex", "_BaseColorMap", "_AlbedoMap", "_Albedo", "_BaseTexture", "_Diffuse", "_DiffuseMap" };

        /// <summary>
        /// Finds the texture whose alpha channel defines transparency for a material (checks _BaseMap, _MainTex, etc).
        /// </summary>
        public static Texture FindAlphaTexture(Material material)
        {
            if (material == null) return null;
            foreach (var prop in alphaTexturePropertyNames)
            {
                if (!material.HasProperty(prop)) continue;
                var tex = material.GetTexture(prop);
                if (tex != null) return tex;
            }
            if (material.mainTexture != null) return material.mainTexture;
            return null;
        }

        /// <summary>
        /// Reads the alpha channel of any texture (readable or not) by blitting it into a temporary render texture.
        /// </summary>
        public static byte[] ReadTextureAlpha(Texture texture, out int width, out int height)
        {
            width = 0; height = 0;
            if (texture == null) return null;
            width = texture.width;
            height = texture.height;

            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            Graphics.Blit(texture, rt);
            RenderTexture.active = rt;
            var readable = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            readable.Apply(false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            var pixels = readable.GetPixels32();
            UnityEngine.Object.DestroyImmediate(readable);

            var alpha = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) alpha[i] = pixels[i].a;
            return alpha;
        }

        /// <summary>Applies a spread (positive) / recede (negative) bias to a smoothed value.</summary>
        public static float BiasSmoothedValue(float current, float smoothed, float bias)
        {
            if (bias > 0f) return Mathf.Lerp(smoothed, Mathf.Max(current, smoothed), bias);
            if (bias < 0f) return Mathf.Lerp(smoothed, Mathf.Min(current, smoothed), -bias);
            return smoothed;
        }

        /// <summary>
        /// Settings for the body crevice bake
        /// </summary>
        public class CreviceSettings
        {
            /// <summary>Max ray length. Body surfaces further than this don't count as enclosing.</summary>
            public float maxDistance = 0.08f;
            public int rayCount = 48;
            /// <summary>Hits closer than this are ignored (adjacent faces on a curved surface).</summary>
            public float minHitDistance = 0.004f;
            public int smoothingPasses = 3;
            /// <summary>-1 = smoothing only lowers values (recede), 0 = plain averaging, 1 = smoothing only raises values (spread).</summary>
            public float smoothingBias = 0f;
            /// <summary>Remaps raw body self occlusion (x) to crevice factor (y).</summary>
            public AnimationCurve remapCurve;

            public static CreviceSettings Default => new CreviceSettings();
        }

        /// <summary>
        /// Computes a 0-1 crevice factor per body vertex: ambient occlusion of the body by itself, so deep folds (butt crack, armpits, under the breasts) get high values.
        /// </summary>
        public static float[] GenerateBodyCreviceFactors(Mesh bodyMesh, CreviceSettings settings)
        {
            if (bodyMesh == null) throw new ArgumentNullException(nameof(bodyMesh));
            if (settings == null) settings = CreviceSettings.Default;

            float maxDistance = Mathf.Max(0.001f, settings.maxDistance);
            int rayCount = Mathf.Max(4, settings.rayCount);

            var bodyVerts = bodyMesh.vertices;
            var bodyNormals = bodyMesh.normals;
            var bodyTris = bodyMesh.triangles;
            bool hasBodyNormals = bodyNormals != null && bodyNormals.Length == bodyVerts.Length;
            int triCount = bodyTris.Length / 3;

            var triA = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triB = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triC = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triCenter = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triRadius = new NativeArray<float>(triCount, Allocator.TempJob);
            var triIsBody = new NativeArray<byte>(triCount, Allocator.TempJob); // all zero: body acts as the occluder
            var triUVA = new NativeArray<float2>(1, Allocator.TempJob);
            var triUVB = new NativeArray<float2>(1, Allocator.TempJob);
            var triUVC = new NativeArray<float2>(1, Allocator.TempJob);
            var triAlphaTexture = new NativeArray<int>(1, Allocator.TempJob);
            var alphaPixels = new NativeArray<byte>(1, Allocator.TempJob);
            var alphaInfo = new NativeArray<int3>(1, Allocator.TempJob);

            float maxTriRadius = 0f;
            float3 bmin = new float3(float.MaxValue), bmax = new float3(float.MinValue);
            for (int t = 0; t < triCount; t++)
            {
                float3 a = bodyVerts[bodyTris[t * 3]], b = bodyVerts[bodyTris[t * 3 + 1]], c = bodyVerts[bodyTris[t * 3 + 2]];
                triA[t] = a; triB[t] = b; triC[t] = c;
                float3 center = (a + b + c) / 3f;
                float r = math.max(math.distance(center, a), math.max(math.distance(center, b), math.distance(center, c)));
                triCenter[t] = center;
                triRadius[t] = r;
                maxTriRadius = math.max(maxTriRadius, r);
                bmin = math.min(bmin, center);
                bmax = math.max(bmax, center);
            }
            if (triCount <= 0) { bmin = float3.zero; bmax = float3.zero; }

            float cellSize = maxDistance * 0.5f;
            float3 extent = bmax - bmin;
            float largest = math.cmax(extent);
            if (largest / cellSize > 128f) cellSize = largest / 128f;
            int3 dims = math.max(1, (int3)math.ceil(extent / cellSize) + 1);
            int cellTotal = dims.x * dims.y * dims.z;

            var cellCount = new NativeArray<int>(cellTotal, Allocator.TempJob);
            var cellStart = new NativeArray<int>(cellTotal, Allocator.TempJob);
            var cellTris = new NativeArray<int>(math.max(1, triCount), Allocator.TempJob);
            var triCell = new int[triCount];
            for (int t = 0; t < triCount; t++)
            {
                int3 c = math.clamp((int3)math.floor((triCenter[t] - bmin) / cellSize), 0, dims - 1);
                int cell = c.x + dims.x * (c.y + dims.y * c.z);
                triCell[t] = cell;
                cellCount[cell] = cellCount[cell] + 1;
            }
            int running = 0;
            for (int c = 0; c < cellTotal; c++) { cellStart[c] = running; running += cellCount[c]; }
            var fill = new int[cellTotal];
            for (int t = 0; t < triCount; t++)
            {
                int cell = triCell[t];
                cellTris[cellStart[cell] + fill[cell]] = t;
                fill[cell]++;
            }

            var sampleDirs = new NativeArray<float3>(rayCount, Allocator.TempJob);
            float golden = (1f + Mathf.Sqrt(5f)) / 2f;
            for (int s = 0; s < rayCount; s++)
            {
                float u = (s + 0.5f) / rayCount;
                float r = Mathf.Sqrt(u);
                float phi = 2f * Mathf.PI * s / golden;
                sampleDirs[s] = new float3(r * Mathf.Cos(phi), r * Mathf.Sin(phi), Mathf.Sqrt(1f - u));
            }

            var nativeVerts = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            var nativeNormals = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                nativeVerts[i] = bodyVerts[i];
                nativeNormals[i] = hasBodyNormals ? (float3)bodyNormals[i] : new float3(0, 1, 0);
            }
            var raw = new NativeArray<float>(bodyVerts.Length, Allocator.TempJob);

            new CoverageOcclusionJob
            {
                verts = nativeVerts,
                normals = nativeNormals,
                triA = triA,
                triB = triB,
                triC = triC,
                triCenter = triCenter,
                triRadius = triRadius,
                triIsBody = triIsBody,
                cellStart = cellStart,
                cellCount = cellCount,
                cellTris = cellTris,
                sampleDirs = sampleDirs,
                triUVA = triUVA,
                triUVB = triUVB,
                triUVC = triUVC,
                triAlphaTexture = triAlphaTexture,
                alphaPixels = alphaPixels,
                alphaTextureInfo = alphaInfo,
                useTransparency = false,
                alphaCutoff = 0f,
                minHitDistance = Mathf.Max(0f, settings.minHitDistance),
                gridDims = dims,
                gridMin = bmin,
                cellSize = cellSize,
                maxTriRadius = maxTriRadius,
                maxDistance = maxDistance,
                ignoreBodyOccludedRays = false,
                results = raw
            }.Schedule(bodyVerts.Length, 16).Complete();

            float[] values = raw.ToArray();

            raw.Dispose(); nativeVerts.Dispose(); nativeNormals.Dispose(); sampleDirs.Dispose();
            triA.Dispose(); triB.Dispose(); triC.Dispose(); triCenter.Dispose(); triRadius.Dispose(); triIsBody.Dispose();
            cellCount.Dispose(); cellStart.Dispose(); cellTris.Dispose();
            triUVA.Dispose(); triUVB.Dispose(); triUVC.Dispose(); triAlphaTexture.Dispose(); alphaPixels.Dispose(); alphaInfo.Dispose();

            // weld + smooth across neighbors
            var welded = MeshDataTools.WeldVertices(bodyVerts, 0.00001f);
            var groupOf = new int[bodyVerts.Length];
            var groups = new List<List<int>>();
            var groupIdByFirst = new Dictionary<int, int>();
            for (int i = 0; i < welded.Length; i++)
            {
                var w = welded[i];
                if (!groupIdByFirst.TryGetValue(w.firstIndex, out int gid))
                {
                    gid = groups.Count;
                    groupIdByFirst[w.firstIndex] = gid;
                    groups.Add(w.indices ?? new List<int> { w.firstIndex });
                }
                groupOf[i] = gid;
            }

            var groupValues = new float[groups.Count];
            for (int g = 0; g < groups.Count; g++)
            {
                float sum = 0f;
                foreach (int idx in groups[g]) sum += values[idx];
                groupValues[g] = sum / Mathf.Max(1, groups[g].Count);
            }

            if (settings.smoothingPasses > 0)
            {
                var neighbors = new HashSet<int>[groups.Count];
                for (int g = 0; g < neighbors.Length; g++) neighbors[g] = new HashSet<int>();
                for (int t = 0; t + 2 < bodyTris.Length; t += 3)
                {
                    int a = groupOf[bodyTris[t]], b = groupOf[bodyTris[t + 1]], c = groupOf[bodyTris[t + 2]];
                    neighbors[a].Add(b); neighbors[a].Add(c);
                    neighbors[b].Add(a); neighbors[b].Add(c);
                    neighbors[c].Add(a); neighbors[c].Add(b);
                }
                var temp = new float[groups.Count];
                for (int pass = 0; pass < settings.smoothingPasses; pass++)
                {
                    for (int g = 0; g < groups.Count; g++)
                    {
                        float sum = groupValues[g];
                        foreach (int n in neighbors[g]) sum += groupValues[n];
                        temp[g] = BiasSmoothedValue(groupValues[g], sum / (neighbors[g].Count + 1), settings.smoothingBias);
                    }
                    Array.Copy(temp, groupValues, temp.Length);
                }
            }

            for (int i = 0; i < values.Length; i++)
            {
                float v = Mathf.Clamp01(groupValues[groupOf[i]]);
                if (settings.remapCurve != null && settings.remapCurve.length > 0) v = Mathf.Clamp01(settings.remapCurve.Evaluate(v));
                values[i] = v;
            }

            return values;
        }

        /// <summary>
        /// Projects body crevice factors onto clothing vertices through the clothing's per body bindings (max across bodies). Returns null if nothing was bound.
        /// </summary>
        public static float[] GenerateClothingCreviceFactors(int clothingVertexCount, Mesh[] bodyMeshes, int[][] localIndicesPerBody, int4[][] indicesPerBody, float4[][] weightsPerBody, CreviceSettings settings)
        {
            if (bodyMeshes == null || clothingVertexCount <= 0) return null;

            var result = new float[clothingVertexCount];
            bool any = false;
            for (int b = 0; b < bodyMeshes.Length; b++)
            {
                if (bodyMeshes[b] == null || localIndicesPerBody == null || b >= localIndicesPerBody.Length) continue;
                var local = localIndicesPerBody[b];
                var inds = indicesPerBody[b];
                var weights = weightsPerBody[b];
                if (local == null || inds == null || weights == null || local.Length == 0) continue;

                var bodyFactors = GenerateBodyCreviceFactors(bodyMeshes[b], settings);
                for (int e = 0; e < local.Length && e < inds.Length && e < weights.Length; e++)
                {
                    int cv = local[e];
                    if (cv < 0 || cv >= clothingVertexCount) continue;
                    int4 idx = inds[e];
                    float4 w = weights[e];
                    float sum = 0f, wSum = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        if (idx[k] < 0 || idx[k] >= bodyFactors.Length || w[k] <= 0f) continue;
                        sum += bodyFactors[idx[k]] * w[k];
                        wSum += w[k];
                    }
                    if (wSum <= 0f) continue;
                    result[cv] = Mathf.Max(result[cv], sum / wSum);
                    any = true;
                }
            }

            return any ? result : null;
        }

        /// <summary>
        /// Coverage mask computed as ray traced
        /// fraction blocked by clothing (attenuated by hit distance) becomes the masking value. Open areas like shorts hems naturally get partial
        /// values because many rays escape, while tight sleeves block nearly every ray. Rays that hit the body first are ignored.
        /// </summary>
        public static MaskedVertex[] GenerateCoveredVertexMaskOcclusion(Mesh bodyMesh, Mesh clothingMesh, Quaternion clothingToBodyRot, CoverageMaskSettings settings)
        {
            if (bodyMesh == null || clothingMesh == null)
                throw new ArgumentNullException(bodyMesh == null ? nameof(bodyMesh) : nameof(clothingMesh));
            if (settings == null) settings = CoverageMaskSettings.Default;

            float maxDistance = Mathf.Max(0.001f, settings.maxDistance);
            int rayCount = Mathf.Max(4, settings.rayCount);

            var bodyVerts = bodyMesh.vertices;
            var bodyNormals = bodyMesh.normals;
            var bodyTris = bodyMesh.triangles;
            var clothingVerts = clothingMesh.vertices;
            var clothingTris = clothingMesh.triangles;
            if (settings.occluderInflate != 0f)
            {
                var clothingNormals = clothingMesh.normals;
                if (clothingNormals != null && clothingNormals.Length == clothingVerts.Length)
                {
                    clothingVerts = (Vector3[])clothingVerts.Clone();
                    for (int i = 0; i < clothingVerts.Length; i++) clothingVerts[i] += clothingNormals[i].normalized * settings.occluderInflate;
                }
            }
            bool hasBodyNormals = bodyNormals != null && bodyNormals.Length == bodyVerts.Length;

            int clothingTriCount = clothingTris.Length / 3;
            int bodyTriCount = settings.ignoreBodyOccludedRays ? bodyTris.Length / 3 : 0;
            int triCount = clothingTriCount + bodyTriCount;

            var triA = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triB = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triC = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triCenter = new NativeArray<float3>(triCount, Allocator.TempJob);
            var triRadius = new NativeArray<float>(triCount, Allocator.TempJob);
            var triIsBody = new NativeArray<byte>(triCount, Allocator.TempJob);

            float maxTriRadius = 0f;
            float3 bmin = new float3(float.MaxValue), bmax = new float3(float.MinValue);
            void AddTri(int t, float3 a, float3 b, float3 c, bool isBody)
            {
                triA[t] = a; triB[t] = b; triC[t] = c;
                float3 center = (a + b + c) / 3f;
                float r = math.max(math.distance(center, a), math.max(math.distance(center, b), math.distance(center, c)));
                triCenter[t] = center;
                triRadius[t] = r;
                triIsBody[t] = (byte)(isBody ? 1 : 0);
                maxTriRadius = math.max(maxTriRadius, r);
                bmin = math.min(bmin, center);
                bmax = math.max(bmax, center);
            }

            for (int t = 0; t < clothingTriCount; t++)
            {
                AddTri(t, clothingToBodyRot * clothingVerts[clothingTris[t * 3]], clothingToBodyRot * clothingVerts[clothingTris[t * 3 + 1]], clothingToBodyRot * clothingVerts[clothingTris[t * 3 + 2]], false);
            }
            for (int t = 0; t < bodyTriCount; t++)
            {
                AddTri(clothingTriCount + t, bodyVerts[bodyTris[t * 3]], bodyVerts[bodyTris[t * 3 + 1]], bodyVerts[bodyTris[t * 3 + 2]], true);
            }
            if (triCount <= 0) { bmin = float3.zero; bmax = float3.zero; }

            // per triangle alpha lookup data (clothing only)
            var triUVA = new NativeArray<float2>(triCount, Allocator.TempJob);
            var triUVB = new NativeArray<float2>(triCount, Allocator.TempJob);
            var triUVC = new NativeArray<float2>(triCount, Allocator.TempJob);
            var triAlphaTexture = new NativeArray<int>(triCount, Allocator.TempJob);
            for (int t = 0; t < triCount; t++) triAlphaTexture[t] = -1;
            var alphaPixelList = new List<byte>();
            var alphaInfoList = new List<int3>();
            bool useTransparency = false;
            if (settings.useTransparency && settings.transparencyTextures != null && settings.transparencyTextures.Length > 0)
            {
                var clothingUVs = clothingMesh.uv;
                if (clothingUVs != null && clothingUVs.Length == clothingVerts.Length)
                {
                    var textureIndices = new Dictionary<Texture, int>();
                    int triOffset = 0;
                    for (int sub = 0; sub < clothingMesh.subMeshCount; sub++)
                    {
                        int subTriCount = (int)(clothingMesh.GetIndexCount(sub) / 3);
                        var tex = settings.transparencyTextures.Length == 1 ? settings.transparencyTextures[0] : (sub < settings.transparencyTextures.Length ? settings.transparencyTextures[sub] : null);
                        int texIndex = -1;
                        if (tex != null && !textureIndices.TryGetValue(tex, out texIndex))
                        {
                            var alpha = ReadTextureAlpha(tex, out int w, out int h);
                            texIndex = -1;
                            if (alpha != null && w > 0 && h > 0)
                            {
                                texIndex = alphaInfoList.Count;
                                alphaInfoList.Add(new int3(alphaPixelList.Count, w, h));
                                alphaPixelList.AddRange(alpha);
                            }
                            textureIndices[tex] = texIndex;
                        }

                        for (int t = triOffset; t < triOffset + subTriCount && t < clothingTriCount; t++)
                        {
                            triAlphaTexture[t] = texIndex;
                            triUVA[t] = clothingUVs[clothingTris[t * 3]];
                            triUVB[t] = clothingUVs[clothingTris[t * 3 + 1]];
                            triUVC[t] = clothingUVs[clothingTris[t * 3 + 2]];
                        }
                        triOffset += subTriCount;
                    }
                    useTransparency = alphaInfoList.Count > 0;
                }
            }
            var alphaPixels = new NativeArray<byte>(math.max(1, alphaPixelList.Count), Allocator.TempJob);
            for (int i = 0; i < alphaPixelList.Count; i++) alphaPixels[i] = alphaPixelList[i];
            var alphaInfo = new NativeArray<int3>(math.max(1, alphaInfoList.Count), Allocator.TempJob);
            for (int i = 0; i < alphaInfoList.Count; i++) alphaInfo[i] = alphaInfoList[i];

            // uniform grid over triangle centers
            float cellSize = maxDistance * 0.5f;
            float3 extent = bmax - bmin;
            float largest = math.cmax(extent);
            if (largest / cellSize > 128f) cellSize = largest / 128f;
            int3 dims = math.max(1, (int3)math.ceil(extent / cellSize) + 1);
            int cellTotal = dims.x * dims.y * dims.z;

            var cellCount = new NativeArray<int>(cellTotal, Allocator.TempJob);
            var cellStart = new NativeArray<int>(cellTotal, Allocator.TempJob);
            var cellTris = new NativeArray<int>(triCount, Allocator.TempJob);
            var triCell = new int[triCount];
            for (int t = 0; t < triCount; t++)
            {
                int3 c = math.clamp((int3)math.floor((triCenter[t] - bmin) / cellSize), 0, dims - 1);
                int cell = c.x + dims.x * (c.y + dims.y * c.z);
                triCell[t] = cell;
                cellCount[cell] = cellCount[cell] + 1;
            }
            int running = 0;
            for (int c = 0; c < cellTotal; c++) { cellStart[c] = running; running += cellCount[c]; }
            var fill = new int[cellTotal];
            for (int t = 0; t < triCount; t++)
            {
                int cell = triCell[t];
                cellTris[cellStart[cell] + fill[cell]] = t;
                fill[cell]++;
            }

            // cosine weighted hemisphere directions (z up)
            var sampleDirs = new NativeArray<float3>(rayCount, Allocator.TempJob);
            float golden = (1f + Mathf.Sqrt(5f)) / 2f;
            for (int s = 0; s < rayCount; s++)
            {
                float u = (s + 0.5f) / rayCount;
                float r = Mathf.Sqrt(u);
                float phi = 2f * Mathf.PI * s / golden;
                sampleDirs[s] = new float3(r * Mathf.Cos(phi), r * Mathf.Sin(phi), Mathf.Sqrt(1f - u));
            }

            var nativeVerts = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            var nativeNormals = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                nativeVerts[i] = bodyVerts[i];
                nativeNormals[i] = hasBodyNormals ? (float3)bodyNormals[i] : new float3(0, 1, 0);
            }
            var raw = new NativeArray<float>(bodyVerts.Length, Allocator.TempJob);

            var job = new CoverageOcclusionJob
            {
                verts = nativeVerts,
                normals = nativeNormals,
                triA = triA,
                triB = triB,
                triC = triC,
                triCenter = triCenter,
                triRadius = triRadius,
                triIsBody = triIsBody,
                cellStart = cellStart,
                cellCount = cellCount,
                cellTris = cellTris,
                sampleDirs = sampleDirs,
                triUVA = triUVA,
                triUVB = triUVB,
                triUVC = triUVC,
                triAlphaTexture = triAlphaTexture,
                alphaPixels = alphaPixels,
                alphaTextureInfo = alphaInfo,
                useTransparency = useTransparency,
                alphaCutoff = settings.alphaCutoff,
                minHitDistance = 0f,
                gridDims = dims,
                gridMin = bmin,
                cellSize = cellSize,
                maxTriRadius = maxTriRadius,
                maxDistance = maxDistance,
                ignoreBodyOccludedRays = settings.ignoreBodyOccludedRays,
                results = raw
            };
            job.Schedule(bodyVerts.Length, 16).Complete();

            float[] masking = raw.ToArray();

            raw.Dispose(); nativeVerts.Dispose(); nativeNormals.Dispose(); sampleDirs.Dispose();
            triA.Dispose(); triB.Dispose(); triC.Dispose(); triCenter.Dispose(); triRadius.Dispose(); triIsBody.Dispose();
            cellCount.Dispose(); cellStart.Dispose(); cellTris.Dispose();
            triUVA.Dispose(); triUVB.Dispose(); triUVC.Dispose(); triAlphaTexture.Dispose(); alphaPixels.Dispose(); alphaInfo.Dispose();

            // welded groups share one value so seams don't show
            var welded = MeshDataTools.WeldVertices(bodyVerts, 0.00001f);
            var groupOf = new int[bodyVerts.Length];
            var groups = new List<List<int>>();
            var groupIdByFirst = new Dictionary<int, int>();
            for (int i = 0; i < welded.Length; i++)
            {
                var w = welded[i];
                if (!groupIdByFirst.TryGetValue(w.firstIndex, out int gid))
                {
                    gid = groups.Count;
                    groupIdByFirst[w.firstIndex] = gid;
                    groups.Add(w.indices ?? new List<int> { w.firstIndex });
                }
                groupOf[i] = gid;
            }
            void SyncWelds(float[] values)
            {
                foreach (var g in groups)
                {
                    if (g.Count <= 1) continue;
                    float sum = 0f;
                    foreach (int idx in g) sum += values[idx];
                    sum /= g.Count;
                    foreach (int idx in g) values[idx] = sum;
                }
            }
            SyncWelds(masking);

            if (settings.smoothingPasses > 0)
            {
                // neighbors across welded seams
                var neighbors = new HashSet<int>[groups.Count];
                for (int g = 0; g < neighbors.Length; g++) neighbors[g] = new HashSet<int>();
                for (int t = 0; t < bodyTris.Length; t += 3)
                {
                    int a = groupOf[bodyTris[t]], b = groupOf[bodyTris[t + 1]], c = groupOf[bodyTris[t + 2]];
                    if (a != b) { neighbors[a].Add(b); neighbors[b].Add(a); }
                    if (a != c) { neighbors[a].Add(c); neighbors[c].Add(a); }
                    if (b != c) { neighbors[b].Add(c); neighbors[c].Add(b); }
                }

                var groupValues = new float[groups.Count];
                for (int g = 0; g < groups.Count; g++) groupValues[g] = masking[groups[g][0]];
                var temp = new float[groups.Count];
                for (int pass = 0; pass < settings.smoothingPasses; pass++)
                {
                    for (int g = 0; g < groups.Count; g++)
                    {
                        var nb = neighbors[g];
                        if (nb.Count == 0) { temp[g] = groupValues[g]; continue; }
                        float sum = 0f;
                        foreach (int o in nb) sum += groupValues[o];
                        temp[g] = BiasSmoothedValue(groupValues[g], Mathf.Lerp(groupValues[g], sum / nb.Count, 0.5f), settings.smoothingBias);
                    }
                    var swap = groupValues; groupValues = temp; temp = swap;
                }
                for (int i = 0; i < masking.Length; i++) masking[i] = groupValues[groupOf[i]];
            }

            if (settings.transferIslandMasks) TransferIslandMasks(masking, bodyVerts, bodyMesh.uv, bodyTris, groupOf, groups.Count, settings.islandTransferMode);

            var curve = settings.remapCurve;
            bool useCurve = curve != null && curve.length > 0;
            var result = new List<MaskedVertex>();
            for (int i = 0; i < masking.Length; i++)
            {
                float m = Mathf.Clamp01(masking[i]);
                if (useCurve) m = Mathf.Clamp01(curve.Evaluate(m));
                if (m >= settings.minMaskThreshold) result.Add(new MaskedVertex { vertexIndex = i, masking = m });
            }

            return result.ToArray();
        }

        /// <summary>
        /// Finds connected islands and makes every vertex outside the largest island copy the mask interpolated from the main island,
        /// either from the closest surface point or the closest triangle in UV space.
        /// Islands come from raw triangle topology; two raw islands are only merged when an open border edge of one coincides with an open border edge
        /// of the other (a real split seam). Floating detail meshes whose border sits on top of the body's interior edges stay separate.
        /// </summary>
        public static void TransferIslandMasks(float[] masking, Vector3[] verts, Vector2[] uvs, int[] tris, int[] groupOf, int groupCount, IslandMaskTransferMode mode)
        {
            var parent = new int[verts.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            for (int t = 0; t < tris.Length; t += 3)
            {
                Union(tris[t], tris[t + 1]); Union(tris[t], tris[t + 2]);
            }

            // open border edges (used by exactly one triangle) in raw index space
            var edgeUse = new Dictionary<long, int>();
            long RawKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            for (int t = 0; t < tris.Length; t += 3)
            {
                for (int e = 0; e < 3; e++)
                {
                    long k = RawKey(tris[t + e], tris[t + (e + 1) % 3]);
                    edgeUse.TryGetValue(k, out int n);
                    edgeUse[k] = n + 1;
                }
            }
            // border edges keyed by welded position, merge raw islands whose borders coincide
            var borderOwner = new Dictionary<long, int>();
            foreach (var kv in edgeUse)
            {
                if (kv.Value != 1) continue;
                int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xFFFFFFFF);
                int ga = groupOf[a], gb = groupOf[b];
                if (ga == gb) continue;
                long wk = RawKey(ga, gb);
                if (borderOwner.TryGetValue(wk, out int other)) Union(other, a); else borderOwner[wk] = a;
            }

            var islandSize = new Dictionary<int, int>();
            for (int i = 0; i < verts.Length; i++)
            {
                int r = Find(i);
                islandSize.TryGetValue(r, out int n);
                islandSize[r] = n + 1;
            }
            if (islandSize.Count <= 1) return;

            int mainRoot = -1, best = -1;
            foreach (var kv in islandSize) if (kv.Value > best) { best = kv.Value; mainRoot = kv.Key; }
            Debug.Log($"[BodyMold] Island mask transfer: {islandSize.Count - 1} island(s) ({verts.Length - best} vertices) copy masks from the main island ({best} vertices).");

            bool useUV = mode == IslandMaskTransferMode.ClosestUV && uvs != null && uvs.Length == verts.Length;
            if (mode == IslandMaskTransferMode.ClosestUV && !useUV) Debug.LogWarning("[BodyMold] Island mask transfer: body mesh has no UV0, falling back to closest surface.");

            var mainTris = new List<int>();
            for (int t = 0; t < tris.Length; t += 3) if (Find(tris[t]) == mainRoot) mainTris.Add(t);
            if (mainTris.Count == 0) return;

            var source = (float[])masking.Clone();
            for (int i = 0; i < verts.Length; i++)
            {
                if (Find(i) == mainRoot) continue;

                Vector3 p = useUV ? (Vector3)uvs[i] : verts[i];
                float bestDist = float.MaxValue;
                float value = masking[i];
                foreach (int t in mainTris)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    Vector3 a = useUV ? (Vector3)uvs[i0] : verts[i0];
                    Vector3 b = useUV ? (Vector3)uvs[i1] : verts[i1];
                    Vector3 c = useUV ? (Vector3)uvs[i2] : verts[i2];
                    Vector3 q = ClosestPointOnTriangle(p, a, b, c, out Vector3 bary);
                    float d = (q - p).sqrMagnitude;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        value = source[i0] * bary.x + source[i1] * bary.y + source[i2] * bary.z;
                    }
                }
                masking[i] = value;
            }
        }

        /// <summary>Closest point on triangle abc to p (Ericson), with barycentric weights of the result.</summary>
        public static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 bary)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) { bary = new Vector3(1, 0, 0); return a; }
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) { bary = new Vector3(0, 1, 0); return b; }
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) { float v = d1 / (d1 - d3); bary = new Vector3(1 - v, v, 0); return a + v * ab; }
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) { bary = new Vector3(0, 0, 1); return c; }
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) { float w = d2 / (d2 - d6); bary = new Vector3(1 - w, 0, w); return a + w * ac; }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f) { float w = (d4 - d3) / ((d4 - d3) + (d5 - d6)); bary = new Vector3(0, 1 - w, w); return b + w * (c - b); }
            float denom = 1f / (va + vb + vc);
            float vv = vb * denom, ww = vc * denom;
            bary = new Vector3(1 - vv - ww, vv, ww);
            return a + ab * vv + ac * ww;
        }

        // Directional blur job: allows low masking to bleed into high masking, not vice versa
        [BurstCompile]
        private struct DirectionalBlurJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> inputMasking;
            [ReadOnly] public NativeArray<int> neighborOffsets;
            [ReadOnly] public NativeArray<int> neighborData;
            [ReadOnly] public float blurStrength;

            [WriteOnly] public NativeArray<float> outputMasking;

            public void Execute(int v)
            {
                float currentMasking = inputMasking[v];

                // Get neighbors
                int start = neighborOffsets[v];
                int end = v < neighborOffsets.Length - 1 ? neighborOffsets[v + 1] : neighborData.Length;

                if (start >= end)
                {
                    outputMasking[v] = currentMasking; 
                    return;
                }

                // Collect neighbor masking values
                float neighborSum = 0f;
                int neighborCount = 0;
                float minNeighborMasking = currentMasking;

                for (int i = start; i < end; i++)
                {
                    int neighborIdx = neighborData[i];
                    float neighborMasking = inputMasking[neighborIdx];
                    neighborSum += neighborMasking;
                    neighborCount++;
                    minNeighborMasking = math.min(minNeighborMasking, neighborMasking);
                }

                if (neighborCount == 0)
                {
                    outputMasking[v] = currentMasking;
                    return;
                }

                float avgNeighborMasking = neighborSum / neighborCount;

                // DIRECTIONAL BLUR: Allow unmasked to reduce masked, prevent masked from increasing unmasked
                float blurred;

                if (currentMasking < 0.001f)
                {
                    // Current vertex is unmasked (zero) - do NOT let masked neighbors bleed in
                    blurred = currentMasking;
                }
                else if (avgNeighborMasking < currentMasking)
                {
                    // Neighbors are less masked - create strong falloff
                    blurred = math.lerp(currentMasking, avgNeighborMasking, blurStrength);
                }
                else
                {
                    // Neighbors are more masked - weak smoothing only
                    blurred = math.lerp(currentMasking, avgNeighborMasking, blurStrength * 0.1f);
                }

                outputMasking[v] = blurred;
            }
        }

        // Job to synchronize masking values across welded vertices
        [BurstCompile]
        private struct SyncWeldedVerticesJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> inputMasking;
            [WriteOnly] public NativeArray<float> outputMasking;
            [ReadOnly] public NativeArray<int> weldedGroupOffsets;
            [ReadOnly] public NativeArray<int> weldedGroupData;
            [ReadOnly] public NativeArray<int> vertexToGroupIndex;

            public void Execute(int vertexIndex)
            {
                int groupIndex = vertexToGroupIndex[vertexIndex];

                // If vertex is not part of any welded group, just copy the value
                if (groupIndex < 0)
                {
                    outputMasking[vertexIndex] = inputMasking[vertexIndex];
                    return;
                }

                int start = weldedGroupOffsets[groupIndex];
                int end = weldedGroupOffsets[groupIndex + 1];

                // Calculate average masking across all vertices in this welded group
                float sum = 0f;
                int count = end - start;

                for (int i = start; i < end; i++)
                {
                    int weldedVertexIndex = weldedGroupData[i];
                    sum += inputMasking[weldedVertexIndex];
                }

                float avgMasking = sum / count;

                // Write the average to THIS vertex only (no race condition)
                outputMasking[vertexIndex] = avgMasking;
            }
        }

        [BurstCompile(FloatMode = FloatMode.Fast, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
        public struct CombinedBlurAndSyncJob : IJob
        {
            // Pass 3 arrays to swap cleanly without race conditions
            public NativeArray<float> maskingMap;         // Buffer A
            public NativeArray<float> blurredMaskingMap;  // Buffer B
            public NativeArray<float> syncMaskingMap;     // Buffer C

            [ReadOnly] public NativeArray<int> neighborOffsets;
            [ReadOnly] public NativeArray<int> neighborData;
            [ReadOnly] public NativeArray<int> weldedGroupOffsets;
            [ReadOnly] public NativeArray<int> weldedGroupData;
            [ReadOnly] public NativeArray<int> vertexToGroupIndex;

            public int totalBlurPasses;
            public float blurStrength;
            public int totalVertices;

            public void Execute()
            {
                // Treat 'maskingMap' as our active source buffer at the start
                // We use boolean pointers to determine which buffer is source vs destination
                bool readFromBufferA = true;

                for (int pass = 0; pass < totalBlurPasses; pass++)
                {
                    // Pick our active buffers for this specific pass
                    NativeArray<float> currentSource = readFromBufferA ? maskingMap : syncMaskingMap;
                    NativeArray<float> currentBlurDest = blurredMaskingMap;
                    NativeArray<float> currentSyncDest = readFromBufferA ? syncMaskingMap : maskingMap;

                    // STEP 1: BLUR PASS (Loop through every vertex)
                    for (int v = 0; v < totalVertices; v++)
                    {
                        float currentMasking = currentSource[v];
                        int start = neighborOffsets[v];
                        int end = v < neighborOffsets.Length - 1 ? neighborOffsets[v + 1] : neighborData.Length;

                        if (start >= end)
                        {
                            currentBlurDest[v] = currentMasking;
                            continue;
                        }

                        float neighborSum = 0f;
                        int neighborCount = 0;

                        for (int i = start; i < end; i++)
                        {
                            int neighborIdx = neighborData[i];
                            neighborSum += currentSource[neighborIdx]; // Read safely from immutable source
                            neighborCount++;
                        }

                        if (neighborCount == 0)
                        {
                            currentBlurDest[v] = currentMasking;
                            continue;
                        }

                        float avgNeighborMasking = neighborSum / neighborCount;
                        float blurred;

                        if (currentMasking < 0.001f)
                        {
                            blurred = currentMasking;
                        }
                        else if (avgNeighborMasking < currentMasking)
                        {
                            blurred = math.lerp(currentMasking, avgNeighborMasking, blurStrength);
                        }
                        else
                        {
                            blurred = math.lerp(currentMasking, avgNeighborMasking, blurStrength * 0.1f);
                        }

                        currentBlurDest[v] = blurred; // Write cleanly to scratchpad buffer
                    }

                    // STEP 2: SYNC PASS (Loop through every vertex)
                    for (int v = 0; v < totalVertices; v++)
                    {
                        int groupIndex = vertexToGroupIndex[v];

                        if (groupIndex < 0)
                        {
                            currentSyncDest[v] = currentBlurDest[v];
                            continue;
                        }

                        int start = weldedGroupOffsets[groupIndex];
                        int end = weldedGroupOffsets[groupIndex + 1];

                        float sum = 0f;
                        int count = end - start;

                        for (int i = start; i < end; i++)
                        {
                            int weldedVertexIndex = weldedGroupData[i];
                            sum += currentBlurDest[weldedVertexIndex]; // Read from completed blur pass data
                        }

                        currentSyncDest[v] = sum / count; // Write back to the source for the next pass
                    }

                    // Ping-pong: the destination sync map becomes the next pass's source map
                    readFromBufferA = !readFromBufferA;
                }

                // Final Safety Check: If we ended on an odd pass, copy results back to maskingMap
                if (!readFromBufferA)
                {
                    maskingMap.CopyFrom(syncMaskingMap);
                }
            }
        }

        /// <summary>
        /// Generate masked vertices for body vertices that are obscured by the clothing mesh.
        /// Uses a multi-angle ray-casting approach with bounces to determine if a vertex is visible from any angle.
        /// A vertex is masked if it's deeply covered by clothing and not easily visible from multiple viewing angles.
        /// JOBIFIED VERSION - Uses Unity Jobs System for parallel processing.
        /// </summary>
        /// <param name="bodyMesh">The body mesh</param>
        /// <param name="clothingMesh">The clothing mesh</param>
        /// <param name="clothingToBodyRot">Rotation to align clothing to body space</param>
        /// <param name="viewAngleCount">Number of viewing angles to test (default 64 - more angles = more aggressive)</param>
        /// <param name="maxPrimaryDistance">Maximum distance for primary ray cast (default 0.15 - tighter range)</param>
        /// <param name="bounceCount">Number of ray bounces to test indirect visibility (default 1 - less forgiving)</param>
        /// <param name="bounceDistance">Distance for each bounce ray (default 0.1 - shorter escape distance)</param>
        /// <param name="selfOcclusionDistance">Distance to check for body self-occlusion (default 0.02)</param>
        /// <param name="minMaskThreshold">Minimum masking value to include vertex in result (default 0.15 - lower threshold)</param>
        /// <returns>Array of masked vertices with masking values</returns>
        public static MaskedVertex[] GenerateCoveredVertexMask(
            Mesh bodyMesh, 
            Mesh clothingMesh, 
            Quaternion clothingToBodyRot, 
            int viewAngleCount = 64, 
            float maxPrimaryDistance = 0.15f, 
            int bounceCount = 1,
            float bounceDistance = 0.1f,
            float selfOcclusionDistance = 0.02f,
            float minMaskThreshold = 0.15f)
        {
            if (bodyMesh == null || clothingMesh == null)
                throw new ArgumentNullException(bodyMesh == null ? nameof(bodyMesh) : nameof(clothingMesh));  

            var bodyVerts = bodyMesh.vertices;
            var bodyNormals = bodyMesh.normals;
            var bodyTris = bodyMesh.triangles;
            var clothingVerts = clothingMesh.vertices;
            var clothingTris = clothingMesh.triangles;
            int clothingTriCount = clothingTris.Length / 3;
            int bodyTriCount = bodyTris.Length / 3;

            bool hasBodyNormals = bodyNormals != null && bodyNormals.Length == bodyVerts.Length;

            // Transform clothing vertices to body space
            Vector3[] transformedClothingVerts = new Vector3[clothingVerts.Length]; 
            for (int i = 0; i < clothingVerts.Length; i++)
            {
                transformedClothingVerts[i] = clothingToBodyRot * clothingVerts[i];
            }

            // Pre-compute clothing triangle data
            NativeArray<float3> clothingTriA = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);
            NativeArray<float3> clothingTriB = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);
            NativeArray<float3> clothingTriC = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);
            NativeArray<float3> clothingTriNormals = new NativeArray<float3>(clothingTriCount, Allocator.TempJob);

            for (int t = 0; t < clothingTriCount; t++)
            {
                int idxA = clothingTris[t * 3 + 0];
                int idxB = clothingTris[t * 3 + 1];
                int idxC = clothingTris[t * 3 + 2];

                clothingTriA[t] = transformedClothingVerts[idxA];
                clothingTriB[t] = transformedClothingVerts[idxB];
                clothingTriC[t] = transformedClothingVerts[idxC];

                float3 edge1 = clothingTriB[t] - clothingTriA[t];
                float3 edge2 = clothingTriC[t] - clothingTriA[t];
                clothingTriNormals[t] = math.normalize(math.cross(edge1, edge2));
            }

            // Pre-compute body triangle data
            NativeArray<float3> bodyTriA = new NativeArray<float3>(bodyTriCount, Allocator.TempJob);
            NativeArray<float3> bodyTriB = new NativeArray<float3>(bodyTriCount, Allocator.TempJob);
            NativeArray<float3> bodyTriC = new NativeArray<float3>(bodyTriCount, Allocator.TempJob);
            NativeArray<float3> bodyTriNormals = new NativeArray<float3>(bodyTriCount, Allocator.TempJob);

            for (int t = 0; t < bodyTriCount; t++)
            {
                int idxA = bodyTris[t * 3 + 0];
                int idxB = bodyTris[t * 3 + 1];
                int idxC = bodyTris[t * 3 + 2];

                bodyTriA[t] = bodyVerts[idxA];
                bodyTriB[t] = bodyVerts[idxB];
                bodyTriC[t] = bodyVerts[idxC];

                float3 edge1 = bodyTriB[t] - bodyTriA[t];
                float3 edge2 = bodyTriC[t] - bodyTriA[t];
                bodyTriNormals[t] = math.normalize(math.cross(edge1, edge2));
            }

            // Generate viewing directions
            Vector3[] viewDirs = GenerateSphereSamples(viewAngleCount);
            NativeArray<float3> viewDirections = new NativeArray<float3>(viewDirs.Length, Allocator.TempJob);
            for (int i = 0; i < viewDirs.Length; i++)
            {
                viewDirections[i] = viewDirs[i];
            }

            // Generate hemisphere samples for bounces
            Vector3[] hemiSamples = GenerateHemisphereSamples(8);
            NativeArray<float3> hemisphereSamples = new NativeArray<float3>(hemiSamples.Length, Allocator.TempJob);
            for (int i = 0; i < hemiSamples.Length; i++)
            {
                hemisphereSamples[i] = hemiSamples[i];
            }

            // Prepare body vertex data
            NativeArray<float3> nativeBodyVerts = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            NativeArray<float3> nativeBodyNormals = new NativeArray<float3>(bodyVerts.Length, Allocator.TempJob);
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                nativeBodyVerts[i] = bodyVerts[i];
                nativeBodyNormals[i] = hasBodyNormals ? (float3)bodyNormals[i] : new float3(0, 1, 0);
            }

            NativeArray<MaskedVertex> results = new NativeArray<MaskedVertex>(bodyVerts.Length, Allocator.TempJob);
            NativeArray<int> validFlags = new NativeArray<int>(bodyVerts.Length, Allocator.TempJob);

            // Schedule job
            var job = new CoveredVertexMaskJob
            {
                bodyVerts = nativeBodyVerts,
                bodyNormals = nativeBodyNormals,
                clothingTriA = clothingTriA,
                clothingTriB = clothingTriB,
                clothingTriC = clothingTriC,
                clothingTriNormals = clothingTriNormals,
                bodyTriA = bodyTriA,
                bodyTriB = bodyTriB,
                bodyTriC = bodyTriC,
                bodyTriNormals = bodyTriNormals,
                viewDirections = viewDirections,
                hemisphereSamples = hemisphereSamples,
                maxPrimaryDistance = maxPrimaryDistance,
                bounceCount = bounceCount,
                bounceDistance = bounceDistance,
                selfOcclusionDistance = selfOcclusionDistance,
                minMaskThreshold = minMaskThreshold,
                results = results,
                validFlags = validFlags
            };

            JobHandle handle = job.Schedule(bodyVerts.Length, 32);
            handle.Complete();

            // Collect valid results
            var finalResult = new List<MaskedVertex>();
            for (int i = 0; i < bodyVerts.Length; i++)
            {
                if (validFlags[i] == 1)
                {
                    finalResult.Add(results[i]);

                    // Debug visualization
                    var mv = results[i];
                    Vector3 vertPos = bodyVerts[mv.vertexIndex];
                    Vector3 vertNormal = hasBodyNormals ? bodyNormals[mv.vertexIndex] : Vector3.up; 
                    Debug.DrawRay(vertPos, vertNormal * 0.01f, Color.Lerp(Color.green, Color.red, mv.masking), 200f); 
                }
            }

            // Cleanup
            nativeBodyVerts.Dispose();
            nativeBodyNormals.Dispose();
            clothingTriA.Dispose();
            clothingTriB.Dispose();
            clothingTriC.Dispose();
            clothingTriNormals.Dispose();
            bodyTriA.Dispose();
            bodyTriB.Dispose();
            bodyTriC.Dispose();
            bodyTriNormals.Dispose();
            viewDirections.Dispose();
            hemisphereSamples.Dispose();
            results.Dispose();
            validFlags.Dispose();

            return finalResult.ToArray();
        }

        /// <summary>
        /// Generate evenly distributed sample directions on a full sphere using Fibonacci sphere
        /// </summary>
        private static Vector3[] GenerateSphereSamples(int count)
        {
            Vector3[] samples = new Vector3[count];
            float goldenRatio = (1f + Mathf.Sqrt(5f)) / 2f;

            for (int i = 0; i < count; i++)
            {
                float theta = 2f * Mathf.PI * i / goldenRatio;
                float phi = Mathf.Acos(1f - 2f * (i + 0.5f) / count);

                float x = Mathf.Cos(theta) * Mathf.Sin(phi);
                float y = Mathf.Sin(theta) * Mathf.Sin(phi);
                float z = Mathf.Cos(phi);

                samples[i] = new Vector3(x, y, z);
            }

            return samples;
        }

        /// <summary>
        /// Generate evenly distributed sample directions on a hemisphere using Fibonacci sphere
        /// </summary>
        private static Vector3[] GenerateHemisphereSamples(int count)
        {
            Vector3[] samples = new Vector3[count];
            float goldenRatio = (1f + Mathf.Sqrt(5f)) / 2f;

            for (int i = 0; i < count; i++)
            {
                float theta = 2f * Mathf.PI * i / goldenRatio;
                float phi = Mathf.Acos(1f - 2f * (i + 0.5f) / count);

                // Only upper hemisphere (z >= 0 in local space)
                phi = phi * 0.5f; // Constrain to hemisphere

                float x = Mathf.Cos(theta) * Mathf.Sin(phi);
                float y = Mathf.Sin(theta) * Mathf.Sin(phi);
                float z = Mathf.Cos(phi);

                samples[i] = new Vector3(x, y, z);
            }

            return samples;
        }

        /// <summary>
        /// Orient a direction vector from Z-up space to align with a target normal
        /// </summary>
        private static Vector3 OrientToNormal(Vector3 direction, Vector3 normal)
        {
            // Build orthonormal basis from normal
            Vector3 up = Mathf.Abs(normal.y) < 0.999f ? Vector3.up : Vector3.forward;
            Vector3 tangent = Vector3.Cross(up, normal).normalized;
            Vector3 bitangent = Vector3.Cross(normal, tangent);

            // Transform direction to normal-oriented space
            return tangent * direction.x + bitangent * direction.y + normal * direction.z;  
        }

        /// <summary>
        /// Ray-triangle intersection test using Möller–Trumbore algorithm
        /// </summary>
        private static bool RayTriangleIntersect(Vector3 rayOrigin, Vector3 rayDir, Vector3 v0, Vector3 v1, Vector3 v2, Vector3 triNormal, out float hitDistance)
        {
            hitDistance = 0f;

            // Check if ray is parallel to triangle
            float ndotRay = Vector3.Dot(triNormal, rayDir);
            if (Mathf.Abs(ndotRay) < 1e-6f)
                return false;

            // Möller–Trumbore intersection
            Vector3 edge1 = v1 - v0;
            Vector3 edge2 = v2 - v0;
            Vector3 h = Vector3.Cross(rayDir, edge2);
            float a = Vector3.Dot(edge1, h);

            if (Mathf.Abs(a) < 1e-6f)
                return false;

            float f = 1f / a;
            Vector3 s = rayOrigin - v0;
            float u = f * Vector3.Dot(s, h);

            if (u < 0f || u > 1f)
                return false;

            Vector3 q = Vector3.Cross(s, edge1);
            float v = f * Vector3.Dot(rayDir, q);

            if (v < 0f || u + v > 1f)
                return false;

            float t = f * Vector3.Dot(edge2, q);
            hitDistance = t;

            return t > 1e-6f; // Ray hits triangle
        }
    }
}
