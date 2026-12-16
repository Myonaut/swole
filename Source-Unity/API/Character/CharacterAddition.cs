#if (UNITY_STANDALONE || UNITY_EDITOR)

using System;
using System.Collections;
using System.Collections.Generic;

using UnityEngine;

using Swole.API.Unity;
using Swole.API.Unity.Animation;
using Swole.Morphing;
using Swole.API.Unity.Store;
using Swole.Rendering;

namespace Swole
{

    [CreateAssetMenu(fileName = "CharacterAddition", menuName = "Swole/Character/CharacterAddition", order = 1)]
    public class CharacterAddition : ScriptableObject, ISelectableAsset
    {

        [Serializable]
        public class PrefabSpawner
        {
            public GameObject prefab;
            [Tooltip("Optional bone/child name under the root to parent this prefab to (e.g. a head bone for hats). Position/rotation/scale are then local to that bone.")]
            public string parentBone;
            public Vector3 positionInRoot;
            public Vector3 rotationInRoot;
            public Vector3 scaleInRoot = Vector3.one;
            [Tooltip("If true, every SkinnedMeshRenderer in the spawned prefab is rebound to the character's bones by name.")]
            public bool bindSkinnedMeshesToRig;
            [Tooltip("Optional name of the rig container under the root to search for bones. Empty searches the whole root.")]
            public string rigContainer;
            [Tooltip("Names of SkinnedMeshRenderers to bind. Empty binds all.")]
            public string[] includeRenderers;
            [Tooltip("Names of SkinnedMeshRenderers to skip. Applied after includeRenderers.")]
            public string[] excludeRenderers;
        }

        [Serializable]
        public class TransformConfiguration
        {
            public string id;
            public string displayName;
            [Tooltip("If true, the main object is parented to parentBone instead of the addition's default parent bone.")]
            public bool overrideParentBone;
            public string parentBone;
            public Vector3 offset;
            public Vector3 rotation;
            public Vector3 scale = Vector3.one;
            [Tooltip("If true, spawned prefabs are also transformed by this configuration (applied on top of each prefab's own local transform).")]
            public bool applyToPrefabs = true;

            public string Name => string.IsNullOrWhiteSpace(displayName) ? id : displayName;
        }

        [Serializable]
        public class PrefabGroup
        {
            public string id;
            public string displayName;
            public PrefabSpawner[] prefabs;

            public string Name => string.IsNullOrWhiteSpace(displayName) ? id : displayName;
        }

        [Serializable]
        public class SpawnConfiguration
        {
            public string id;
            public string displayName;
            [Tooltip("Id of a transform configuration. Empty uses the addition's default transform.")]
            public string transformConfigurationId;
            [Tooltip("Id of a prefab group spawned instead of the default prefabsToSpawn. Empty uses prefabsToSpawn.")]
            public string prefabGroupId;
            [Tooltip("If false, the main mesh is not spawned (useful when the prefab group fully replaces the visual).")]
            public bool spawnMainObject = true;

            public string Name => string.IsNullOrWhiteSpace(displayName) ? id : displayName;
        }

        [Header("Configurations")]
        public TransformConfiguration[] transformConfigurations;
        public PrefabGroup[] prefabGroups;
        [Tooltip("Selectable spawn configurations. The first one is the default. If empty, the addition spawns with its default settings.")]
        public SpawnConfiguration[] configurations;

        public int ConfigurationCount => configurations == null ? 0 : configurations.Length;
        public SpawnConfiguration GetConfiguration(int index) => configurations == null || index < 0 || index >= configurations.Length ? null : configurations[index];
        public string DefaultConfigurationId => ConfigurationCount > 0 ? configurations[0].id : null;

        public int IndexOfConfiguration(string id)
        {
            if (configurations == null || string.IsNullOrWhiteSpace(id)) return -1;
            for (int a = 0; a < configurations.Length; a++) if (configurations[a] != null && configurations[a].id == id) return a;
            return -1;
        }

        /// <summary>The configuration with the given id, or the default (first) configuration. Null if the addition has none.</summary>
        public SpawnConfiguration ResolveConfiguration(string id)
        {
            int index = IndexOfConfiguration(id);
            return index >= 0 ? configurations[index] : GetConfiguration(0);
        }

        public TransformConfiguration FindTransformConfiguration(string id)
        {
            if (transformConfigurations == null || string.IsNullOrWhiteSpace(id)) return null;
            foreach (var t in transformConfigurations) if (t != null && t.id == id) return t;
            return null;
        }

        public PrefabGroup FindPrefabGroup(string id)
        {
            if (prefabGroups == null || string.IsNullOrWhiteSpace(id)) return null;
            foreach (var g in prefabGroups) if (g != null && g.id == id) return g;
            return null;
        }

        [Header("Cashshop"), SerializeField]
        protected CashShopProduct cashShopProduct;
        public CashShopProduct CashShopProduct => cashShopProduct;

        public static implicit operator CashShopProduct(CharacterAddition addition) => addition == null ? null : addition.cashShopProduct;

        public string ProductID => cashShopProduct == null ? null : cashShopProduct.ProductID;

        public bool IsCashShopProduct => cashShopProduct != null; 

        [Header("UI")]
        public Sprite icon;
        [Tooltip("Optional generated thumbnail. Used instead of the icon when it has an image.")]
        public ThumbnailAsset thumbnail;

        /// <summary>The generated thumbnail's sprite if there is one, otherwise the icon.</summary>
        public Sprite Icon => thumbnail != null && thumbnail.HasImage ? thumbnail.Sprite : icon;


        [Serializable]
        public enum MeshType
        {
            None, UnitySkinnedMesh, CustomizableCharacterMesh, UnityMeshRenderer
        }

        [Header("Settings")]
        public MeshType meshType;

        [Tooltip("Optional bone/child name under the spawn root to parent the main object to (e.g. a head bone for rigid hats). Offset/rotation/scale are then local to that bone.")]
        public string parentBone;

        public Transform ResolveParent(Transform root, string boneName)
        {
            if (root == null || string.IsNullOrWhiteSpace(boneName)) return root;
            var bone = root.FindDeepChildLiberal(boneName);
            if (bone == null)
            {
                Debug.LogWarning($"[{nameof(CharacterAddition)}] '{name}' could not find parent bone '{boneName}' under '{root.name}'. Parenting to root instead.");
                return root;
            }
            return bone;
        }

        public Vector3 offset;
        public Vector3 rotation;
        public Vector3 scale = Vector3.one; 

        [Header("Skinning")]
        public CustomAvatar avatar;

        [Header("Unity Mesh Renderer")]
        public Mesh mesh;
        public Material[] materials;

        public Vector3 boundsCenter;
        public Vector3 boundsExtents;

        public MeshRenderer SpawnAsMeshRenderer(Transform parent, string name = null)
        {
            var filter = new GameObject(this.name).AddComponent<MeshFilter>();
            var renderer = filter.gameObject.AddComponent<MeshRenderer>();
            var transform = filter.transform;

            if (!string.IsNullOrWhiteSpace(name)) transform.name = name;

            if (parent != null) transform.SetParent(parent, false);

            transform.SetLocalPositionAndRotation(offset, Quaternion.Euler(rotation));
            transform.localScale = scale;

            filter.sharedMesh = mesh;
            renderer.sharedMaterials = materials;
            renderer.localBounds = new Bounds(boundsCenter, boundsExtents);

            return renderer;
        }

        private Dictionary<string, Mesh> instantiatedMeshes = new Dictionary<string, Mesh>();
        public SkinnedMeshRenderer SpawnAsSkinnedMeshRenderer(Transform parent, string name = null, bool forceNewBindpose = false, string bindposeId = null, Matrix4x4[] bindpose = null)
        {
            var renderer = new GameObject(this.name).AddComponent<SkinnedMeshRenderer>();
            var transform = renderer.transform;

            if (!string.IsNullOrWhiteSpace(name)) transform.name = name;

            if (parent != null) transform.SetParent(parent, false);

            transform.SetLocalPositionAndRotation(offset, Quaternion.Euler(rotation));
            transform.localScale = scale;

            var mesh = this.mesh;
            if (forceNewBindpose && !string.IsNullOrWhiteSpace(bindposeId) && bindpose != null)
            {
                mesh = mesh.Duplicate();



                instantiatedMeshes[bindposeId] = mesh;
            }

            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = materials;
            renderer.localBounds = new Bounds(boundsCenter, boundsExtents);

            if (avatar != null)
            {
                var rigContainer = parent.FindDeepChildLiberal(avatar.rigContainer);
                if (rigContainer == null) rigContainer = parent == null ? transform : parent;

                if (rigContainer != null)
                {
                    Transform[] bones = new Transform[avatar.bones.Length];
                    for (int a = 0; a < avatar.bones.Length; a++) bones[a] = rigContainer.FindDeepChildLiberal(avatar.bones[a]);

                    if (bones.Length > 0) renderer.rootBone = bones[0]; 
                    renderer.bones = bones;
                }
            }

            return renderer;
        }

        [Header("Customizable Character Mesh")]
        public CustomizableCharacterMeshData customizableCharacterMeshData;
        public CustomizableCharacterMeshV2_DATA customizableCharacterMeshDataV2;
        public int meshGroupIndex;
        public int subMeshIndex;

        public string rigBufferId;
        public string shapeBufferId;
        public string morphBufferId;

        public string shapesInstanceReference;
        public string rigInstanceReference;
        public string characterInstanceReference;

        public ICustomizableCharacter SpawnAsCustomizableCharacterMesh(Transform parent, string name = null)
        {
            bool isV2 = customizableCharacterMeshDataV2 != null;

            ICustomizableCharacter ccm;
            if (isV2)
            {
                ccm = new GameObject(this.name).AddComponent<CustomizableCharacterMeshV2>();
            }
            else
            {
                ccm = new GameObject(this.name).AddComponent<CustomizableCharacterMesh>();
            }
                
            var transform = ccm.GameObject.transform;

            if (!string.IsNullOrWhiteSpace(name)) transform.name = name;

            if (parent != null) transform.SetParent(parent, false);

            transform.SetLocalPositionAndRotation(offset, Quaternion.Euler(rotation));
            transform.localScale = scale;

            if (avatar != null) ccm.SetAvatar(avatar);

            ccm.SetRigBufferID(rigBufferId);
            ccm.SetShapeBufferID(shapeBufferId);
            ccm.SetMorphBufferID(morphBufferId);

            if (ccm is CustomizableCharacterMeshV2 v2)
            {
                v2.SetData(customizableCharacterMeshDataV2); 
            }
            if (ccm is CustomizableCharacterMesh v1)
            {
                v1.SetMeshData(customizableCharacterMeshData);
                v1.SetMeshGroupIndex(meshGroupIndex);
                v1.SetSubMeshindex(subMeshIndex);
            }

            if (!string.IsNullOrWhiteSpace(shapesInstanceReference))
            {
                var child = parent.FindDeepChildLiberal(shapesInstanceReference);
                if (child != null)
                {
                    ccm.ShapesInstanceReference = child.GetComponent<ICustomizableCharacter>(); 
                }
            }
            if (!string.IsNullOrWhiteSpace(rigInstanceReference))
            {
                var child = parent.FindDeepChildLiberal(rigInstanceReference);
                if (child != null)
                {
                    ccm.RigInstanceReference = child.GetComponent<InstanceableSkinnedMeshBase>();
                }
            }
            if (!string.IsNullOrWhiteSpace(characterInstanceReference))
            {
                var child = parent.FindDeepChildLiberal(characterInstanceReference);
                if (child != null)
                {
                    ccm.CharacterInstanceReference = child.GetComponent<ICustomizableCharacter>();
                }
            }

            return ccm;
        }

        [Header("Prefabs")]
        public PrefabSpawner[] prefabsToSpawn; 

        public GameObject Spawn(Transform root) => Spawn(root, null);

        /// <summary>
        /// Spawns the addition under root. Every created top-level object (main object and prefabs) is appended to spawnedObjects if provided.
        /// </summary>
        public GameObject Spawn(Transform root, List<GameObject> spawnedObjects) => Spawn(root, spawnedObjects, null);

        /// <summary>
        /// Spawns the addition under root using the given spawn configuration (or the default one). Every created top-level object (main object and prefabs) is appended to spawnedObjects if provided.
        /// </summary>
        public GameObject Spawn(Transform root, List<GameObject> spawnedObjects, string configurationId)
        {
            GameObject mainObject = null; 

            var configuration = ResolveConfiguration(configurationId);
            var transformConfig = configuration == null ? null : FindTransformConfiguration(configuration.transformConfigurationId);
            var prefabGroup = configuration == null ? null : FindPrefabGroup(configuration.prefabGroupId);
            var prefabs = prefabGroup != null ? prefabGroup.prefabs : prefabsToSpawn;

            switch (configuration != null && !configuration.spawnMainObject ? MeshType.None : meshType)
            {
                case CharacterAddition.MeshType.UnitySkinnedMesh:
                    var smr = SpawnAsSkinnedMeshRenderer(root);
                    if (smr != null) mainObject = smr.gameObject;
                    break;

                case CharacterAddition.MeshType.CustomizableCharacterMesh:
                    var ccm = SpawnAsCustomizableCharacterMesh(root);
                    if (ccm != null) mainObject = ccm.GameObject; 
                    break;

                case CharacterAddition.MeshType.UnityMeshRenderer:
                    var mr = SpawnAsMeshRenderer(root);
                    if (mr != null) mainObject = mr.gameObject;
                    break;
            }

            if (mainObject != null)
            {
                var attachParent = ResolveParent(root, transformConfig != null && transformConfig.overrideParentBone ? transformConfig.parentBone : parentBone);
                if (attachParent != root) mainObject.transform.SetParent(attachParent, false);
                if (transformConfig != null)
                {
                    mainObject.transform.SetLocalPositionAndRotation(transformConfig.offset, Quaternion.Euler(transformConfig.rotation));
                    mainObject.transform.localScale = transformConfig.scale;
                }
                spawnedObjects?.Add(mainObject);
            }

            if (prefabs != null && prefabs.Length > 0)
            {
                bool transformPrefabs = transformConfig != null && transformConfig.applyToPrefabs;
                var configMatrix = transformPrefabs ? Matrix4x4.TRS(transformConfig.offset, Quaternion.Euler(transformConfig.rotation), transformConfig.scale) : Matrix4x4.identity;
                foreach (var prefabSpawner in prefabs)
                {
                    if (prefabSpawner == null || prefabSpawner.prefab == null) continue;

                    var go = GameObject.Instantiate(prefabSpawner.prefab, ResolveParent(root, prefabSpawner.parentBone));
                    if (!go.activeSelf) go.SetActive(true);
                    if (transformPrefabs)
                    {
                        var m = configMatrix * Matrix4x4.TRS(prefabSpawner.positionInRoot, Quaternion.Euler(prefabSpawner.rotationInRoot), prefabSpawner.scaleInRoot);
                        go.transform.SetLocalPositionAndRotation(m.GetColumn(3), m.rotation);
                        go.transform.localScale = m.lossyScale;
                    }
                    else
                    {
                        go.transform.localPosition = prefabSpawner.positionInRoot;
                        go.transform.localRotation = Quaternion.Euler(prefabSpawner.rotationInRoot); 
                        go.transform.localScale = prefabSpawner.scaleInRoot;
                    }
                    if (prefabSpawner.bindSkinnedMeshesToRig) BindSkinnedMeshesToRig(go, root, prefabSpawner.rigContainer, prefabSpawner.includeRenderers, prefabSpawner.excludeRenderers, avatar);

                    spawnedObjects?.Add(go);
                    _spawnedThisCall.Add(go);

                    if (mainObject == null) mainObject = go;
                }
            }

            if (mainObject != null && !_spawnedThisCall.Contains(mainObject)) _spawnedThisCall.Add(mainObject);
            SetupMasks(root, _spawnedThisCall);
            _spawnedThisCall.Clear();

            return mainObject;
        }

        private static readonly List<SkinnedMeshRenderer> _scratchSkinnedRenderers = new List<SkinnedMeshRenderer>();
        private static readonly Dictionary<string, Transform> _scratchRigBones = new Dictionary<string, Transform>();

        /// <summary>
        /// Rebinds every SkinnedMeshRenderer under the spawned object to the character's bones, matched by bone name.
        /// Bones that can't be found on the character keep their original transform.
        /// Renderers with no bone references (e.g. their rig was deleted from the prefab) are given the avatar's exact bone layout, with the first avatar bone as the root.
        /// </summary>
        public static void BindSkinnedMeshesToRig(GameObject spawned, Transform root, string rigContainerName = null, IList<string> includeRenderers = null, IList<string> excludeRenderers = null, CustomAvatar avatar = null)
        {
            if (spawned == null || root == null)
            {
#if UNITY_EDITOR
                Debug.Log($"[BindSkinnedMeshesToRig] Aborted: spawned={(spawned == null ? "null" : spawned.name)}, root={(root == null ? "null" : root.name)}");
#endif
                return;
            }

#if UNITY_EDITOR
            var log = new System.Text.StringBuilder();
#endif
            if (avatar == null)
            {
                var animator = root.GetComponentInChildren<CustomAnimator>(true);
                if (animator != null) avatar = animator.avatar;
#if UNITY_EDITOR
                log.AppendLine($"No avatar on addition; CustomAnimator under root -> {(animator == null ? "NOT FOUND" : $"'{animator.name}' avatar={(animator.avatar == null ? "null" : animator.avatar.name)}")}");
#endif
            }
#if UNITY_EDITOR
            log.AppendLine($"[BindSkinnedMeshesToRig] spawned='{spawned.name}' root='{root.name}' rigContainerName='{rigContainerName}' avatar={(avatar == null ? "NULL" : $"'{avatar.name}' (rigContainer='{avatar.rigContainer}', bones={(avatar.bones == null ? 0 : avatar.bones.Length)})")}");
#endif

            if (string.IsNullOrWhiteSpace(rigContainerName) && avatar != null) rigContainerName = avatar.rigContainer;
            Transform rig = string.IsNullOrWhiteSpace(rigContainerName) ? root : root.FindDeepChildLiberal(rigContainerName);
#if UNITY_EDITOR
            log.AppendLine($"Rig container lookup '{rigContainerName}' -> {(rig == null ? "NOT FOUND (falling back to root)" : $"'{rig.name}'")}");
#endif
            if (rig == null) rig = root;

            Transform[] avatarBones = null;

            _scratchSkinnedRenderers.Clear();
            spawned.GetComponentsInChildren(true, _scratchSkinnedRenderers);
#if UNITY_EDITOR
            log.AppendLine($"Found {_scratchSkinnedRenderers.Count} SkinnedMeshRenderer(s) in spawned prefab.");
            if (_scratchSkinnedRenderers.Count == 0) Debug.Log(log.ToString());
#endif
            if (_scratchSkinnedRenderers.Count == 0) return;

            _scratchRigBones.Clear();
            var spawnedTransform = spawned.transform;
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            {
                if (t.IsChildOf(spawnedTransform)) continue;
                if (!_scratchRigBones.ContainsKey(t.name)) _scratchRigBones[t.name] = t;
            }

            foreach (var smr in _scratchSkinnedRenderers)
            {
                if (!PassesNameFilter(smr.name, includeRenderers, excludeRenderers))
                {
#if UNITY_EDITOR
                    log.AppendLine($"  '{smr.name}': skipped by include/exclude filter.");
#endif
                    continue;
                }

                var bones = smr.bones;
                bool hasRig = HasAnyBone(bones, smr.rootBone);
#if UNITY_EDITOR
                log.AppendLine($"  '{smr.name}': bones={(bones == null ? "null" : bones.Length.ToString())}, hasNonNullBone={hasRig}, rootBone={(smr.rootBone == null ? "null" : smr.rootBone.name)}, mesh={(smr.sharedMesh == null ? "null" : $"'{smr.sharedMesh.name}' bindposes={smr.sharedMesh.bindposes.Length}")}");
#endif
                if (!hasRig && avatar != null && avatar.bones != null && avatar.bones.Length > 0)
                {
                    if (avatarBones == null)
                    {
                        avatarBones = new Transform[avatar.bones.Length];
                        for (int a = 0; a < avatar.bones.Length; a++) avatarBones[a] = rig.FindDeepChildLiberal(avatar.bones[a]);
#if UNITY_EDITOR
                        var missing = new List<string>();
                        for (int a = 0; a < avatarBones.Length; a++) if (avatarBones[a] == null) missing.Add(avatar.bones[a]);
                        log.AppendLine($"  Avatar bone lookup: {avatarBones.Length - missing.Count}/{avatarBones.Length} found under '{rig.name}'. Missing: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}");
#endif
                    }
                    smr.bones = (Transform[])avatarBones.Clone();
                    smr.rootBone = avatarBones[0];
#if UNITY_EDITOR
                    log.AppendLine($"  '{smr.name}': assigned avatar layout, rootBone={(smr.rootBone == null ? "null" : smr.rootBone.name)}");
#endif
                    continue;
                }
#if UNITY_EDITOR
                if (!hasRig) log.AppendLine($"  '{smr.name}': no rig but avatar fallback unavailable (avatar null or has no bones).");
#endif

                if (bones != null)
                {
                    for (int i = 0; i < bones.Length; i++)
                    {
                        if (bones[i] != null && _scratchRigBones.TryGetValue(bones[i].name, out var match)) bones[i] = match;
                    }
                    smr.bones = bones;
                }

                if (smr.rootBone != null && _scratchRigBones.TryGetValue(smr.rootBone.name, out var rootMatch)) smr.rootBone = rootMatch;
            }

            _scratchSkinnedRenderers.Clear();
            _scratchRigBones.Clear();
#if UNITY_EDITOR
            Debug.Log(log.ToString());
#endif
        }

        private static bool HasAnyBone(Transform[] bones, Transform rootBone)
        {
            if (bones == null) return false;
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) return true;
            return false;
        }

        private static bool PassesNameFilter(string name, IList<string> include, IList<string> exclude)
        {
            if (HasAnyName(include) && !ContainsName(include, name)) return false;
            if (HasAnyName(exclude) && ContainsName(exclude, name)) return false;
            return true;
        }

        private static bool HasAnyName(IList<string> names)
        {
            if (names == null) return false;
            for (int i = 0; i < names.Count; i++) if (!string.IsNullOrWhiteSpace(names[i])) return true;
            return false;
        }

        private static bool ContainsName(IList<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(names[i]) && string.Equals(names[i].Trim(), name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static readonly List<GameObject> _spawnedThisCall = new List<GameObject>();
        private static readonly List<DualSphereMaskController> _scratchControllers = new List<DualSphereMaskController>();
        private static readonly List<DualSphereMaskTarget> _scratchTargets = new List<DualSphereMaskTarget>();

        /// <summary>
        /// Spawned mask controllers refresh in OnEnable during Instantiate, before they are parented under the character, so their root falls back to the bone they were spawned under.
        /// Assigns the character root to every spawned controller without one, then refreshes all controllers under the root once the spawned targets are in place.
        /// </summary>
        private static void SetupMasks(Transform root, List<GameObject> spawned)
        {
            if (root == null) return;

            bool anyTarget = false;
            DualSphereMaskTarget firstTarget = null;
            foreach (var go in spawned)
            {
                if (go == null) continue;

                go.GetComponentsInChildren(true, _scratchControllers);
                foreach (var controller in _scratchControllers) if (controller != null && controller.characterRoot == null) controller.characterRoot = root;
                _scratchControllers.Clear();

                go.GetComponentsInChildren(false, _scratchTargets);
                foreach (var mt in _scratchTargets)
                {
                    if (mt == null) continue;
                    if (firstTarget == null) firstTarget = mt;
                    anyTarget = true;
                }
                _scratchTargets.Clear();
            }

            if (anyTarget)
            {
                // Save the root on every target (used when they are disabled) but refresh the controllers only once.
                foreach (var go in spawned)
                {
                    if (go == null) continue;
                    go.GetComponentsInChildren(false, _scratchTargets);
                    foreach (var mt in _scratchTargets) if (mt != null && mt != firstTarget) mt.SaveRoot(root);
                    _scratchTargets.Clear();
                }
                firstTarget.NotifyControllersAndSaveRoot(root);
            }
            else
            {
                foreach (var go in spawned)
                {
                    if (go == null) continue;
                    go.GetComponentsInChildren(false, _scratchControllers);
                    foreach (var controller in _scratchControllers) if (controller != null && controller.isActiveAndEnabled) controller.RefreshMasks();
                    _scratchControllers.Clear();
                }
            }
        }

        [Header("Metadata")]
        public string displayName;
        public string description;
        public string[] attributes;
        public string[] tags;

        public string Name => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public string ID => name;

        public string Description => description;

        [Tooltip("If true, only listed in selection windows when running in the editor.")]
        public bool editorOnly;
        public bool EditorOnly => editorOnly;

        public int AttributeCount => attributes == null ? 0 : attributes.Length;

        public int TagCount => tags == null ? 0 : tags.Length;

        public string GetAttribute(int index)
        {
            if (index < 0 || index >= attributes.Length) return string.Empty;
            return attributes[index];
        }

        public string GetTag(int index)
        {
            if (index < 0 || index >= tags.Length) return string.Empty;
            return tags[index];
        }

        public bool HasAttribute(string attribute)
        {
            if (attributes == null) return false;
            foreach (var attr in attributes)
            {
                if (attr == attribute) return true;
            }

            return false;
        }

        public bool HasPrefixAttribute(string attributePrefix)
        {
            if (attributes == null) return false;
            foreach (var attr in attributes)
            {
                if (attr.StartsWith(attributePrefix)) return true;
            }

            return false;
        }

        public bool HasTag(string tag) => Tags.Contains(tags, tag);

    }

}

#endif