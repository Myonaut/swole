using System;
using System.Collections;
using System.Collections.Generic;

using UnityEngine;

using Unity.Mathematics;

namespace Swole.API.Unity
{
    public class BoundMesh : MonoBehaviour, IDisposable, IThumbnailSource
    {
        /// <summary>
        /// Thumbnails draw the target renderers' own meshes; their materials rely on proxy and skinning buffers.
        /// </summary>
        public void GetThumbnailRenderables(List<ThumbnailRenderable> renderables)
        {
            if (targetRenderers == null) return;
            foreach (var target in targetRenderers)
            {
                if (target != null && target.renderer != null) renderables.Add(new ThumbnailRenderable() { renderer = target.renderer, needsStandaloneMaterials = true });
            }
        }

        public const string defaultMatProp_meshProxyBindings = "_MeshProxyBindings";

        public string isDynamicKeyword = "IS_DYNAMIC";
        public string proxyKeyword = "USE_PROXY_MESH";
        [Tooltip("Keyword that makes the shader use SV_VertexID instead of the UV stored vertex index. Disabled on lower LODs so they read LOD0 buffers through the index UV.")]
        public string rawVertexIdKeyword = "USE_RAW_VERTEX_ID";

        public string bindingsMaterialPropertyName = "_MeshProxyBindings";
        public string skinningBindingsMaterialPropertyName = "_SkinBindings";
        public string skinningMatricesMaterialPropertyName = "_SkinningMatrices";

        [SerializeField]
        protected MeshBindingData bindings; 
        public MeshBindingData Bindings => bindings;

        [Serializable]
        public class TargetRenderer : IDisposable
        {
            public Renderer renderer;

            public string isDynamicKeywordOverride;
            public string proxyKeywordOverride;

            public string bindingsMaterialPropertyNameOverride;
            public string skinningBindingsMaterialPropertyNameOverride;
            public string skinningMatricesMaterialPropertyNameOverride;

            public Material[] materials;

            [NonSerialized]
            public bool isLowerLOD;

            public void Init(BoundMesh bm)
            {
                if (renderer != null)
                {
                    materials = renderer.materials;

                    var bindingsPropertyName = string.IsNullOrWhiteSpace(bindingsMaterialPropertyNameOverride) ? bm.bindingsMaterialPropertyName : bindingsMaterialPropertyNameOverride;
                    var skinningBindingsPropertyName = string.IsNullOrWhiteSpace(skinningBindingsMaterialPropertyNameOverride) ? bm.skinningBindingsMaterialPropertyName : skinningBindingsMaterialPropertyNameOverride;
                    foreach (var material in materials) 
                    {
                        if (material != null)
                        {
                            material.EnableKeyword(string.IsNullOrWhiteSpace(isDynamicKeywordOverride) ? bm.isDynamicKeyword : isDynamicKeywordOverride); 
                            material.EnableKeyword(string.IsNullOrWhiteSpace(proxyKeywordOverride) ? bm.proxyKeyword : proxyKeywordOverride);
                            material.SetBuffer(bindingsPropertyName, bm.bindings.BindingsBuffer);

                            material.SetBuffer(skinningBindingsPropertyName, bm.bindings.BoneWeightsBuffer);
                            if (bm.bindings.LodCount > 0 && !string.IsNullOrWhiteSpace(bm.rawVertexIdKeyword))
                            {
                                // LOD0 uses its own vertex ids, lower LODs read the LOD0 index from the index UV. Shader graph keywords may be referenced with a leading underscore.
                                string kw = bm.rawVertexIdKeyword.TrimStart('_');
                                if (isLowerLOD) { material.DisableKeyword(kw); material.DisableKeyword("_" + kw); }
                                else { material.EnableKeyword(kw); material.EnableKeyword("_" + kw); }
                            }
                        }
                    }
                }
            }

            public void Dispose()
            {
                if (materials != null)
                {
                    foreach (var mat in materials) Destroy(mat);
                    materials = null;
                }
            }
        }

        [SerializeField]
        protected TargetRenderer[] targetRenderers;

        protected bool initialized;
        public bool IsInitialized => initialized;

        protected LODGroup lodGroup;
        public LODGroup LODGroup => lodGroup;

        /// <summary>Duplicates each target renderer for every proxy LOD in the bindings and groups them under a LODGroup. All LODs share the LOD0 binding buffers.</summary>
        protected void SetupLODs()
        {
            if (bindings == null || bindings.LodCount <= 0 || targetRenderers == null || targetRenderers.Length <= 0) return;

            var lod0Renderers = new List<Renderer>();
            foreach (var t in targetRenderers) if (t != null && t.renderer != null) lod0Renderers.Add(t.renderer);
            if (lod0Renderers.Count <= 0) return;

            var first = lod0Renderers[0];
            var parent = first.transform.parent;
            lodGroup = parent == null ? null : parent.GetComponent<LODGroup>();
            if (lodGroup == null)
            {
                var lodObj = new GameObject(first.name + "_LODGroup");
                if (parent != null) lodObj.transform.SetParent(parent, false);
                else lodObj.transform.SetPositionAndRotation(first.transform.position, first.transform.rotation);
                lodGroup = lodObj.AddComponent<LODGroup>();
            }

            var lods = new List<LOD>();
            lods.Add(new LOD(bindings.lod0ScreenRelativeTransitionHeight, lod0Renderers.ToArray()));

            var newTargets = new List<TargetRenderer>(targetRenderers);
            for (int l = 0; l < bindings.LodCount; l++)
            {
                var lodData = bindings.GetLOD(l);
                if (lodData == null || lodData.generatedMesh == null) continue;

                var lodRenderers = new List<Renderer>();
                foreach (var t in targetRenderers)
                {
                    if (t == null || t.renderer == null) continue;

                    GameObject clone;
                    suppressInitialize = true; // the clone may carry a copy of this BoundMesh; its Awake must not clone LODs again (infinite recursion)
                    try
                    {
                        clone = Instantiate(t.renderer.gameObject, t.renderer.transform.parent, false);
                    }
                    finally
                    {
                        suppressInitialize = false;
                    }
                    foreach (var copiedBoundMesh in clone.GetComponents<BoundMesh>()) DestroyImmediate(copiedBoundMesh);
                    clone.name = t.renderer.name + "_LOD" + (l + 1);
                    var cloneRenderer = clone.GetComponent<Renderer>();
                    if (cloneRenderer is SkinnedMeshRenderer smr) smr.sharedMesh = lodData.generatedMesh;
                    else
                    {
                        var filter = clone.GetComponent<MeshFilter>();
                        if (filter != null) filter.sharedMesh = lodData.generatedMesh;
                    }
                    var mainMaterials = t.renderer.sharedMaterials;
                    if (lodData.remapMaterials && lodData.materialIndices != null)
                    {
                        var remapped = new List<Material>(lodData.materialIndices.Length);
                        foreach (var index in lodData.materialIndices) if (index >= 0 && index < mainMaterials.Length) remapped.Add(mainMaterials[index]);
                        cloneRenderer.sharedMaterials = remapped.ToArray();
                    }
                    else cloneRenderer.sharedMaterials = mainMaterials;
                    lodRenderers.Add(cloneRenderer);

                    newTargets.Add(new TargetRenderer()
                    {
                        renderer = cloneRenderer,
                        isDynamicKeywordOverride = t.isDynamicKeywordOverride,
                        proxyKeywordOverride = t.proxyKeywordOverride,
                        bindingsMaterialPropertyNameOverride = t.bindingsMaterialPropertyNameOverride,
                        skinningBindingsMaterialPropertyNameOverride = t.skinningBindingsMaterialPropertyNameOverride,
                        skinningMatricesMaterialPropertyNameOverride = t.skinningMatricesMaterialPropertyNameOverride,
                        isLowerLOD = true
                    });
                }

                if (lodRenderers.Count > 0) lods.Add(new LOD(lodData.screenRelativeTransitionHeight, lodRenderers.ToArray()));
            }

            foreach (var r in lod0Renderers) r.transform.SetParent(lodGroup.transform, true);
            foreach (var lod in lods) foreach (var r in lod.renderers) r.transform.SetParent(lodGroup.transform, true);

            targetRenderers = newTargets.ToArray();
            lodGroup.SetLODs(lods.ToArray());
            lodGroup.RecalculateBounds();
        }

        [NonSerialized]
        private static bool suppressInitialize;

        public void Initialize()
        {
            if (initialized || suppressInitialize) return;

            SetupLODs();

            if (targetRenderers != null)
            {
                foreach (var target in targetRenderers)
                {
                    if (target != null)
                    {
                        target.Init(this);  
                    }
                }
            }

            initialized = true;
        }

        protected void Awake()
        {
            Initialize();
        }

        public IEnumerable<(Material, string)> SkinnedMaterials()
        {
            if (targetRenderers != null)
            {
                foreach (var target in targetRenderers)
                {
                    if (target != null && target.materials != null)
                    {
                        var skinningMatricesPropertyName = string.IsNullOrWhiteSpace(target.skinningMatricesMaterialPropertyNameOverride) ? skinningMatricesMaterialPropertyName : target.skinningMatricesMaterialPropertyNameOverride;
                        foreach (var mat in target.materials)
                        {
                            if (mat != null)
                            {
                                yield return (mat, skinningMatricesPropertyName);
                            }
                        }
                    }
                }
            }
        }

        public void SetSkinningMatrices(ComputeBuffer buffer) 
        {
            foreach(var v in SkinnedMaterials())
            {
                v.Item1.SetBuffer(v.Item2, buffer);
            }
        }
        public void SetSkinningMatrices(GraphicsBuffer buffer) 
        {
            foreach (var v in SkinnedMaterials())
            {
                v.Item1.SetBuffer(v.Item2, buffer);
            }
        }

        private List<InstanceBuffer<float4x4>> boundInstanceBuffers;
        public void BindSkinningMatrices(InstanceBuffer<float4x4> buffer)
        {
            if (boundInstanceBuffers == null) boundInstanceBuffers = new List<InstanceBuffer<float4x4>>();
            if (!boundInstanceBuffers.Contains(buffer)) boundInstanceBuffers.Add(buffer);

            foreach (var v in SkinnedMaterials())
            {
                buffer.BindMaterialProperty(v.Item1, v.Item2);  
            }
        }
        public void UnbindSkinningMatrices(InstanceBuffer<float4x4> buffer, bool removeFromBoundList = true)
        {
            foreach (var v in SkinnedMaterials())
            {
                buffer.UnbindMaterialProperty(v.Item1, v.Item2);
            }

            if (removeFromBoundList && boundInstanceBuffers != null) boundInstanceBuffers.Remove(buffer);
        }

        public void Dispose()
        {
            if (boundInstanceBuffers != null)
            {
                foreach (var buffer in boundInstanceBuffers)
                {
                    if (buffer != null && buffer.IsValid()) UnbindSkinningMatrices(buffer, false);  
                }

                boundInstanceBuffers = null;
            }

            if (targetRenderers != null)
            {
                foreach (var target in targetRenderers)
                {
                    if (target != null) target.Dispose();
                }
                targetRenderers = null;
            }
        }

        public void OnDestroy()
        {
            Dispose();
        }

        public IEnumerable<Material> Materials()
        {
            if (targetRenderers != null)
            {
                foreach (var target in targetRenderers)
                {
                    if (target != null && target.materials != null)
                    {
                        foreach (var mat in target.materials)
                        {
                            yield return mat;
                        }
                    }
                }
            }
        }

        public IEnumerable<Renderer> Renderers()
        {
            if (targetRenderers != null)
            {
                foreach (var target in targetRenderers)
                {
                    if (target != null && target.renderer != null)
                    {
                        yield return target.renderer;
                    }
                }
            }
        }

    }
}
