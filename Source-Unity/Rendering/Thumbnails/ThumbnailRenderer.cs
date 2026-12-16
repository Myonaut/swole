using System.Collections.Generic;

using UnityEngine;

namespace Swole
{

    /// <summary>
    /// How one renderer of a thumbnail source should be drawn. Unset fields keep what the renderer already has.
    /// </summary>
    public struct ThumbnailRenderable
    {
        public Renderer renderer;
        /// <summary>Mesh to draw instead of the renderer's own (e.g. a mesh that is normally assigned at runtime).</summary>
        public Mesh mesh;
        /// <summary>Materials to draw instead of the renderer's own.</summary>
        public Material[] materials;
        /// <summary>The renderer is not drawn (e.g. lower detail duplicates).</summary>
        public bool hide;
        /// <summary>The materials rely on runtime data (buffers, skinning) and are drawn through temporary standalone copies.</summary>
        public bool needsStandaloneMaterials;
    }

    /// <summary>
    /// Implemented by components that set up their renderers at runtime, so thumbnails can show their default state without the component ever running.
    /// Read directly from the prefab asset; nothing is instantiated.
    /// </summary>
    public interface IThumbnailSource
    {
        void GetThumbnailRenderables(List<ThumbnailRenderable> renderables);
    }

    /// <summary>
    /// Renders a thumbnail image of a prefab or mesh. Only the meshes and materials of the source are drawn (LOD 0, bind pose);
    /// the source is never instantiated, so none of its components run. Works in edit mode and at runtime, and does not need a special scene:
    /// the subject is built on its own layer away from the scene, and other lights are switched off for the duration of the call.
    /// </summary>
    public static class ThumbnailRenderer
    {
        public static readonly Vector3 StageOrigin = new Vector3(0f, 5000f, 0f);

        private class Stage
        {
            public GameObject root;
            public GameObject subject;
            public Vector3 rotation;
            public Vector3 scale = Vector3.one;
            public int layer;
            public ThumbnailSettings settings;
            public Shader standaloneShader;
            public readonly List<Renderer> renderers = new List<Renderer>();
            public readonly List<Object> temp = new List<Object>();
            public readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        }

        private static void DestroyObject(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj); else Object.DestroyImmediate(obj);
        }

        /// <summary>
        /// Renders a prefab (or any GameObject hierarchy). Returns the texture, or null if there was nothing to render. Pass an existing texture to update it in place.
        /// </summary>
        public static Texture2D Render(GameObject source, ThumbnailSettings settings, Texture2D target = null, Vector3? subjectRotation = null, Vector3? subjectScale = null)
        {
            if (source == null) return null;
            if (settings == null) settings = new ThumbnailSettings();

            var stage = CreateStage(settings, subjectRotation, subjectScale);
            try
            {
                AddHierarchy(stage, source);
                return RenderStage(stage, target);
            }
            finally
            {
                DestroyStage(stage);
            }
        }

        /// <summary>
        /// Renders a single mesh. If no materials are given, a plain lit material is used.
        /// </summary>
        public static Texture2D Render(Mesh mesh, IList<Material> materials, ThumbnailSettings settings, Texture2D target = null, Vector3? subjectRotation = null, Vector3? subjectScale = null)
        {
            if (mesh == null) return null;
            if (settings == null) settings = new ThumbnailSettings();

            var stage = CreateStage(settings, subjectRotation, subjectScale);
            try
            {
                Material[] mats;
                if (materials == null || materials.Count <= 0)
                {
                    var shader = Shader.Find("Universal Render Pipeline/Lit");
                    var fallback = shader == null ? null : new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                    if (fallback != null) stage.temp.Add(fallback);
                    mats = new Material[Mathf.Max(1, mesh.subMeshCount)];
                    for (int a = 0; a < mats.Length; a++) mats[a] = fallback;
                }
                else
                {
                    mats = new Material[materials.Count];
                    for (int a = 0; a < mats.Length; a++) mats[a] = materials[a];
                }

                AddMesh(stage, mesh, mats, Matrix4x4.identity);
                return RenderStage(stage, target);
            }
            finally
            {
                DestroyStage(stage);
            }
        }

        private static Stage CreateStage(ThumbnailSettings settings, Vector3? subjectRotation, Vector3? subjectScale)
        {
            var stage = new Stage() { settings = settings, layer = Mathf.Clamp(settings.renderLayer, 0, 31) };
            stage.root = new GameObject("ThumbnailStage") { hideFlags = HideFlags.HideAndDontSave };
            stage.root.transform.position = StageOrigin;

            stage.subject = new GameObject("ThumbnailSubject") { hideFlags = HideFlags.HideAndDontSave };
            stage.subject.transform.SetParent(stage.root.transform, false);

            stage.rotation = subjectRotation ?? settings.subjectRotation;
            stage.scale = subjectScale ?? settings.subjectScale;
            if (stage.scale == Vector3.zero) stage.scale = Vector3.one;

            stage.standaloneShader = settings.standaloneShader != null ? settings.standaloneShader : Shader.Find("Universal Render Pipeline/Lit");
            return stage;
        }

        private static void DestroyStage(Stage stage)
        {
            if (stage.root != null) stage.root.SetActive(false);
            foreach (var obj in stage.temp) DestroyObject(obj);
            stage.temp.Clear();
            DestroyObject(stage.root);
        }

        private static Material ResolveMaterial(Stage stage, Material source, bool needsStandalone)
        {
            var mode = stage.settings.materials;
            bool useCopy = mode == ThumbnailSettings.MaterialMode.StandaloneCopy || (mode == ThumbnailSettings.MaterialMode.Auto && needsStandalone);

            var shader = stage.standaloneShader;
            if (!useCopy || source == null || shader == null || source.shader == shader) return source;

            if (!stage.copies.TryGetValue(source, out var copy))
            {
                copy = new Material(shader) { name = source.name + "_Thumbnail", hideFlags = HideFlags.HideAndDontSave };
                copy.CopyMatchingPropertiesFromMaterial(source);
                copy.renderQueue = source.renderQueue;

                if (copy.HasProperty("_BumpMap") && copy.GetTexture("_BumpMap") != null) copy.EnableKeyword("_NORMALMAP");
                if (copy.HasProperty("_MetallicGlossMap") && copy.GetTexture("_MetallicGlossMap") != null) copy.EnableKeyword("_METALLICSPECGLOSSMAP");
                if (source.IsKeywordEnabled("_ALPHATEST_ON"))
                {
                    copy.EnableKeyword("_ALPHATEST_ON");
                    if (copy.HasProperty("_AlphaClip")) copy.SetFloat("_AlphaClip", 1f);
                }

                stage.copies[source] = copy;
                stage.temp.Add(copy);
            }
            return copy;
        }

        private static void AddMesh(Stage stage, Mesh mesh, Material[] materials, Matrix4x4 localToRoot, bool needsStandalone = false)
        {
            if (mesh == null || !localToRoot.ValidTRS()) return;

            var go = new GameObject(mesh.name) { hideFlags = HideFlags.HideAndDontSave, layer = stage.layer };
            go.transform.SetParent(stage.subject.transform, false);
            go.transform.localPosition = localToRoot.GetColumn(3);
            go.transform.localRotation = localToRoot.rotation;
            go.transform.localScale = localToRoot.lossyScale;

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            var mats = new Material[materials == null ? 0 : materials.Length];
            for (int a = 0; a < mats.Length; a++) mats[a] = ResolveMaterial(stage, materials[a], needsStandalone);
            renderer.sharedMaterials = mats;

            stage.renderers.Add(renderer);
        }

        private static bool IsActiveUnder(Transform transform, Transform root)
        {
            while (transform != null)
            {
                if (!transform.gameObject.activeSelf) return false;
                if (transform == root) break;
                transform = transform.parent;
            }
            return true;
        }

        /// <summary>
        /// Copies the visible meshes of a hierarchy onto the stage. For LOD groups only the highest detail level is used.
        /// </summary>
        private static void AddHierarchy(Stage stage, GameObject source)
        {
            var root = source.transform;
            var rootMatrix = Matrix4x4.TRS(Vector3.zero, root.localRotation, root.localScale) * root.worldToLocalMatrix;

            var lowerLods = new HashSet<Renderer>();
            var topLods = new HashSet<Renderer>();
            foreach (var group in source.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = group.GetLODs();
                for (int a = 0; a < lods.Length; a++)
                {
                    if (lods[a].renderers == null) continue;
                    foreach (var r in lods[a].renderers)
                    {
                        if (r == null) continue;
                        if (a == 0) topLods.Add(r); else lowerLods.Add(r);
                    }
                }
            }

            var overrides = new Dictionary<Renderer, ThumbnailRenderable>();
            var reported = new List<ThumbnailRenderable>();
            foreach (var thumbnailSource in source.GetComponentsInChildren<IThumbnailSource>(true))
            {
                reported.Clear();
                thumbnailSource.GetThumbnailRenderables(reported);
                foreach (var entry in reported) if (entry.renderer != null) overrides[entry.renderer] = entry;
            }

            foreach (var renderer in source.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled || !IsActiveUnder(renderer.transform, root)) continue;
                if (lowerLods.Contains(renderer) && !topLods.Contains(renderer)) continue;

                bool hasOverride = overrides.TryGetValue(renderer, out var info);
                if (hasOverride && info.hide) continue;

                Mesh mesh = hasOverride ? info.mesh : null;
                if (mesh == null)
                {
                    if (renderer is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
                    else if (renderer is MeshRenderer)
                    {
                        var filter = renderer.GetComponent<MeshFilter>();
                        mesh = filter == null ? null : filter.sharedMesh;
                    }
                }
                if (mesh == null) continue;

                var materials = hasOverride && info.materials != null && info.materials.Length > 0 ? info.materials : renderer.sharedMaterials;
                AddMesh(stage, mesh, materials, rootMatrix * renderer.transform.localToWorldMatrix, hasOverride && info.needsStandaloneMaterials);
            }
        }

        private static void SetLayer(Transform transform, int layer)
        {
            transform.gameObject.layer = layer;
            for (int a = 0; a < transform.childCount; a++) SetLayer(transform.GetChild(a), layer);
        }

        private static Texture2D RenderStage(Stage stage, Texture2D target)
        {
            var settings = stage.settings;
            if (stage.renderers.Count <= 0)
            {
                Debug.LogWarning("[Thumbnails] Nothing to render: the source has no enabled mesh renderers.");
                return null;
            }

            int width = Mathf.Max(16, settings.width);
            int height = Mathf.Max(16, settings.height);
            float aspect = (float)width / height;

            var subject = stage.subject.transform;
            subject.localRotation = Quaternion.Euler(stage.rotation);

            Bounds bounds = stage.renderers[0].bounds;
            for (int a = 1; a < stage.renderers.Count; a++) bounds.Encapsulate(stage.renderers[a].bounds);
            float radius = Mathf.Max(0.0001f, bounds.extents.magnitude);
            Vector3 center = bounds.center + settings.framingOffset * radius;

            // The camera frames the unscaled subject, then the subject is scaled around its center so the scale is visible in the image.
            Vector3 subjectScale = stage.scale;
            float maxScale = Mathf.Max(Mathf.Abs(subjectScale.x), Mathf.Max(Mathf.Abs(subjectScale.y), Mathf.Abs(subjectScale.z)));
            if (subjectScale != Vector3.one)
            {
                Vector3 localPivot = Quaternion.Inverse(subject.rotation) * (bounds.center - subject.position);
                subject.localScale = subjectScale;
                subject.position = bounds.center - subject.rotation * Vector3.Scale(subjectScale, localPivot);
            }

            if (settings.environmentPrefab != null)
            {
                var environment = Object.Instantiate(settings.environmentPrefab, stage.root.transform);
                environment.hideFlags = HideFlags.HideAndDontSave;
                SetLayer(environment.transform, stage.layer);
            }

            var cameraObj = new GameObject("ThumbnailCamera") { hideFlags = HideFlags.HideAndDontSave };
            cameraObj.transform.SetParent(stage.root.transform, false);
            var camera = cameraObj.AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 1 << stage.layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            var background = settings.backgroundColor;
            background.a = settings.transparentBackground ? 0f : 1f;
            camera.backgroundColor = background;
            camera.allowHDR = false;
            camera.aspect = aspect;

            Vector3 toCamera = Quaternion.Euler(-settings.viewAngles.y, settings.viewAngles.x, 0f) * Vector3.forward;
            float padding = Mathf.Max(0.1f, settings.padding);
            float distance;
            camera.orthographic = settings.orthographic;
            if (settings.orthographic)
            {
                camera.orthographicSize = radius * padding / Mathf.Min(1f, aspect);
                distance = radius * 2f + 1f;
            }
            else
            {
                camera.fieldOfView = settings.fieldOfView;
                float halfVertical = settings.fieldOfView * 0.5f * Mathf.Deg2Rad;
                float halfHorizontal = Mathf.Atan(Mathf.Tan(halfVertical) * aspect);
                distance = radius / Mathf.Sin(Mathf.Min(halfVertical, halfHorizontal)) * padding;
            }
            camera.transform.SetPositionAndRotation(center + toCamera * distance, Quaternion.LookRotation(-toCamera, Vector3.up));
            float reach = radius * Mathf.Max(1f, maxScale) * 1.5f;
            camera.nearClipPlane = Mathf.Max(radius * 0.01f, distance - reach);
            camera.farClipPlane = distance + reach;

            if (settings.lights != null)
            {
                foreach (var setup in settings.lights)
                {
                    if (setup == null || !setup.enabled) continue;

                    float scale = setup.scaleWithSubject ? radius : 1f;
                    var lightObj = new GameObject(string.IsNullOrWhiteSpace(setup.name) ? "ThumbnailLight" : setup.name) { hideFlags = HideFlags.HideAndDontSave };
                    lightObj.transform.SetParent(stage.root.transform, false);

                    Vector3 position = center + setup.position * scale;
                    Quaternion rotation = Quaternion.Euler(setup.rotation);
                    if (setup.aimAtSubject)
                    {
                        Vector3 direction = center - position;
                        if (direction.sqrMagnitude > 1E-12f) rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                    }
                    lightObj.transform.SetPositionAndRotation(position, rotation);

                    var light = lightObj.AddComponent<Light>();
                    light.type = setup.type;
                    light.color = setup.color;
                    light.intensity = setup.intensity;
                    light.range = setup.range * scale;
                    light.spotAngle = setup.spotAngle;
                    light.shadows = setup.shadows;
                    light.cullingMask = 1 << stage.layer;
                }
            }

            var disabledLights = new List<Light>();
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (light == null || !light.enabled || light.transform.IsChildOf(stage.root.transform)) continue;
                light.enabled = false;
                disabledLights.Add(light);
            }

            var savedAmbientMode = RenderSettings.ambientMode;
            var savedAmbientLight = RenderSettings.ambientLight;
            if (settings.overrideAmbient)
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = settings.ambientColor;
            }

            RenderTexture current = null;
            var previousActive = RenderTexture.active;
            try
            {
                int scale = Mathf.Clamp(settings.supersampling, 1, 4);
                current = RenderTexture.GetTemporary(width * scale, height * scale, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                current.filterMode = FilterMode.Bilinear;

                camera.targetTexture = current;
                camera.Render();
                camera.targetTexture = null;

                while (current.width > width)
                {
                    var next = RenderTexture.GetTemporary(Mathf.Max(width, current.width / 2), Mathf.Max(height, current.height / 2), 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    next.filterMode = FilterMode.Bilinear;
                    Graphics.Blit(current, next);
                    RenderTexture.ReleaseTemporary(current);
                    current = next;
                }

                if (target == null) target = new Texture2D(width, height, TextureFormat.RGBA32, false, false) { wrapMode = TextureWrapMode.Clamp };
                else if (target.width != width || target.height != height || target.format != TextureFormat.RGBA32) target.Reinitialize(width, height, TextureFormat.RGBA32, false);

                RenderTexture.active = current;
                target.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                target.Apply(false, false);
            }
            finally
            {
                RenderTexture.active = previousActive;
                camera.targetTexture = null;
                if (current != null) RenderTexture.ReleaseTemporary(current);

                RenderSettings.ambientMode = savedAmbientMode;
                RenderSettings.ambientLight = savedAmbientLight;
                foreach (var light in disabledLights) if (light != null) light.enabled = true;
            }

            return target;
        }
    }

}
