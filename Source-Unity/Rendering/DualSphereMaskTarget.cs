using System;
using System.Collections.Generic;
using UnityEngine;

namespace Swole.Rendering
{
    public class DualSphereMaskTarget : MonoBehaviour
    {
        [Tooltip("Unique identifier for this mesh/hairstyle (e.g., 'Hair_TwinBuns'). Checked first by hat presets.")]
        public string maskingId;

        [SerializeField]
        protected DualSphereMaskTargetPreset[] presets;

        [Tooltip("Optional whitelist of Masker IDs (e.g., 'Hat', 'Collar') allowed to affect this target. Leave empty to accept any masker.")]
        public List<string> acceptedMaskerIds = new List<string>(); 

        [Tooltip("Descriptive tags used for fallback scoring when no explicit Masking ID matches (e.g., 'Long', 'SideVolume', 'Bangs').")]
        public List<string> tags = new List<string>();

        [Tooltip("Renderers to mask. If left empty, automatically grabs the Renderer on this GameObject.")]
        public List<Renderer> renderers = new List<Renderer>();

        [Tooltip("Automatically searches transform.parent for controllers on enable/disable. Disable if your spawner reparents after instantiation and calls NotifyControllers() manually.")]
        public bool autoNotifyOnLifecycle = true;

        public enum BindSpaceSource
        {
            [Tooltip("Root bone of the CustomAnimator combined with the mesh's bindpose for that bone.")]
            AnimatorRootBone,
            [Tooltip("The renderer's transform, with its rotation adjusted by the euler offset.")]
            RendererTransform
        }

        [Header("Bind Pose")]
        [Tooltip("How unskinned mesh positions are mapped to world space for masks evaluated in bind pose.")]
        public BindSpaceSource bindSpaceSource = BindSpaceSource.AnimatorRootBone;

        [Tooltip("Euler rotation offset applied to the renderer's rotation when Bind Space Source is Renderer Transform.")]
        public Vector3 bindRotationOffset;

        /// <summary>
        /// Resolved mapping from a renderer's unskinned mesh positions to world space. Resolve once, then call GetBindToWorld while the animator is in its reset pose.
        /// </summary>
        public struct BindSpace
        {
            public bool valid;
            public Transform space;
            public bool useRendererTRS;
            public Quaternion rotationOffset;
            public Matrix4x4 bindpose;

            public Matrix4x4 GetBindToWorld()
            {
                if (useRendererTRS) return Matrix4x4.TRS(space.position, space.rotation * rotationOffset, space.lossyScale);
                return space.localToWorldMatrix * bindpose;
            }
        }

        private static readonly List<Matrix4x4> scratchBindposes = new List<Matrix4x4>();

        [NonSerialized] private BindSpace[] resolvedBindSpaces;
        [NonSerialized] private Swole.API.Unity.Animation.CustomAnimator resolvedBindSpaceAnimator;

        /// <summary>
        /// Clears resolved bind spaces. Call if renderers, meshes, the root bone, or bind settings change at runtime.
        /// </summary>
        public void InvalidateBindSpaces() => resolvedBindSpaces = null;

        protected virtual void OnValidate() => InvalidateBindSpaces();

        public int IndexOfRenderer(Renderer rend)
        {
            var list = Renderers;
            return list == null ? -1 : renderers.IndexOf(rend);
        }

        /// <summary>
        /// Matrix mapping the renderer's unskinned mesh positions to world space. Call while the animator is in its reset pose.
        /// </summary>
        public bool TryGetBindToWorld(int rendererIndex, Swole.API.Unity.Animation.CustomAnimator animator, out Matrix4x4 bindToWorld)
        {
            bindToWorld = Matrix4x4.identity;
            var list = Renderers;
            if (list == null || rendererIndex < 0 || rendererIndex >= list.Count) return false;

            if (resolvedBindSpaces == null || resolvedBindSpaces.Length != list.Count || resolvedBindSpaceAnimator != animator)
            {
                resolvedBindSpaces = new BindSpace[list.Count];
                for (int i = 0; i < list.Count; i++) resolvedBindSpaces[i] = ResolveBindSpace(this, list[i], animator);
                resolvedBindSpaceAnimator = animator;
            }

            ref var bindSpace = ref resolvedBindSpaces[rendererIndex];
            if (!bindSpace.valid || bindSpace.space == null) return false;
            bindToWorld = bindSpace.GetBindToWorld();
            return true;
        }

        public static BindSpace ResolveBindSpace(DualSphereMaskTarget target, Renderer rend, Swole.API.Unity.Animation.CustomAnimator animator)
        {
            var result = default(BindSpace);
            if (rend == null) return result;

            var source = target != null ? target.bindSpaceSource : BindSpaceSource.AnimatorRootBone;
            if (source == BindSpaceSource.RendererTransform)
            {
                result.space = rend.transform;
                result.useRendererTRS = true;
                result.rotationOffset = Quaternion.Euler(target.bindRotationOffset);
                result.valid = true;
                return result;
            }

            if (animator == null || !animator.HasBones) return result;
            var rootBone = animator.RootBoneUnity;
            if (rootBone == null) return result;
            int rootIndex = Array.IndexOf(animator.Bones.bones, rootBone);
            if (rootIndex < 0) return result;

            var filter = rend.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : (rend is SkinnedMeshRenderer smr ? smr.sharedMesh : null);
            if (mesh == null) return result;

            scratchBindposes.Clear();
            mesh.GetBindposes(scratchBindposes);
            if (rootIndex < scratchBindposes.Count)
            {
                result.space = rootBone;
                result.bindpose = scratchBindposes[rootIndex];
                result.valid = true;
            }
            scratchBindposes.Clear();
            return result;
        }

        private static readonly List<DualSphereMaskController> scratchControllers = new List<DualSphereMaskController>();

        public IReadOnlyList<Renderer> Renderers
        {
            get
            {
                if (renderers == null || renderers.Count == 0)
                {
                    var r = GetComponent<Renderer>();
                    if (r != null)
                    {
                        renderers = new List<Renderer> { r };
                    }
                }
                return renderers;
            }
        }

        protected virtual void Awake()
        {
            if (presets != null && presets.Length > 0)
            {
                for (int i = 0; i < presets.Length; i++)
                {
                    ApplyPreset(presets[i], clearExistingMaskerIds: false, clearExistingTags: false);
                }
            }
        }

        protected virtual void OnEnable()
        {
            if (autoNotifyOnLifecycle)
            {
                NotifyControllers();
            }
        }

        protected virtual void OnDisable()
        {
            if (autoNotifyOnLifecycle)
            {
                NotifyControllersUnderSavedRoot();
            }
        }

        /// <summary>
        /// Searches under the passed-in root (or transform.parent if null) for active DualSphereMaskControllers and refreshes them.
        /// </summary>
        public void NotifyControllers(Transform root = null)
        {
            Transform searchRoot = root != null ? root : transform.parent;
            if (searchRoot == null) return;

            searchRoot.GetComponentsInChildren(includeInactive: false, scratchControllers);
            for (int i = 0; i < scratchControllers.Count; i++)
            {
                var controller = scratchControllers[i];
                if (controller != null && controller.isActiveAndEnabled)
                {
                    Debug.Log("Notifying DualSphereMaskController: " + controller.name + " of change in target: " + name);
                    controller.RefreshMasks();
                }
            }
            scratchControllers.Clear();
        }

        private Transform savedRoot;

        public void NotifyControllersAndSaveRoot(Transform root)
        {
            savedRoot = root;
            NotifyControllers(root);
        }

        public void NotifyControllersUnderSavedRoot()
        {
            NotifyControllers(savedRoot);
        }

        public bool AcceptsMasker(string maskerId)
        {
            if (acceptedMaskerIds == null || acceptedMaskerIds.Count == 0)
                return true;

            if (string.IsNullOrWhiteSpace(maskerId))
                return false;

            string trimmed = maskerId.Trim();
            for (int i = 0; i < acceptedMaskerIds.Count; i++)
            {
                if (string.Equals(acceptedMaskerIds[i]?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool HasId(string id)
        {
            return !string.IsNullOrWhiteSpace(maskingId) &&
                   string.Equals(maskingId.Trim(), id?.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public bool HasTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag) || tags == null) return false;
            string trimmed = tag.Trim();
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i]?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public void ApplyPreset(DualSphereMaskTargetPreset preset, bool clearExistingMaskerIds = false, bool clearExistingTags = false)
        {
            if (preset == null) return;

            if (acceptedMaskerIds == null) acceptedMaskerIds = new List<string>();
            if (clearExistingMaskerIds) acceptedMaskerIds.Clear();
            if (preset.acceptedMaskerIds != null) acceptedMaskerIds.AddRange(preset.acceptedMaskerIds);

            if (tags == null) tags = new List<string>();
            if (clearExistingTags) tags.Clear();
            if (preset.tags != null) tags.AddRange(preset.tags);
        }
    }

}
