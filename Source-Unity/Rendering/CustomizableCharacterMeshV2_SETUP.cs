#if UNITY_2017_1_OR_NEWER

using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;

using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

using Unity.Mathematics;
using Unity.Jobs;
using Unity.Burst;
using Unity.Collections;

using Swole.DataStructures;
using Swole.API.Unity.Animation;
using Swole.API.Unity;

using static Swole.Morphing.MorphUtils;

namespace Swole.Morphing
{

    [ExecuteAlways]
    public class CustomizableCharacterMeshV2_SETUP : MonoBehaviour
    {

        public void OnDrawGizmosSelected()
        {
            if (meshPointTrackers != null && meshPointTrackers.Length > 0)
            {
                UnityEngine.Random.InitState(GetInstanceID());
                foreach (var tracker in meshPointTrackers)
                {
                    if (tracker.points == null || tracker.points.Length <= 0) continue;

                    Gizmos.color = UnityEngine.Random.ColorHSV(0f, 1f, 0f, 1f, 0.5f, 1f); 
                    foreach (var point in tracker.points)
                    {
                        Gizmos.DrawSphere(transform.TransformPoint(point.bindOrigin), 0.01f);
                    }
                }
            }
        }

        public const string massShapeNameDefault = "MUSCLE_MASS";
        public const string flexShapeNameDefault = "MUSCLE_FLEX";
        public const string fatShapeNameDefault = "FAT";
        public const string fatMuscleBlendShapeNameDefault = "FAT_MUSCLE_BLEND";

        public const string splitTag = "_SPLIT";
        public const string leftTag = "_L";
        public const string rightTag = "_R";

        #region Sub Types

        [Serializable]
        public struct BodyMask
        {

            public string name;

            [Tooltip("Will groups using this mask allow control through animation?")]
            public bool animatable;

            public BlendShapeTarget initialShapeTarget;

            public bool isComposite;
            public CompositeVertexGroupBuilder composite;

        }

        [Serializable]
        public struct TextureToVertexColor
        {
            public UVChannelURP uvChannel;
            public bool useBaseMeshGroup;
            public bool treatAsMeshIslands;
            public Texture2D texture;
            public RGBAChannel targetTextureChannelsR;
            public RGBAChannel targetTextureChannelsG;
            public RGBAChannel targetTextureChannelsB;
            public RGBAChannel targetTextureChannelsA;
        }

        [Serializable]
        public struct UVTransferData
        {
            public UVChannelURP uvChannel;
            public Vector4[] data;
        }

        [Serializable]
        public struct VertexGroupToVertexColorChannel
        {
            public RGBAChannel targetChannel;
            public bool onlyWriteToIndicesWithWeight;
            public BlendShapeTarget groupShape;
        }

        [Serializable]
        public struct WeightedBaseMeshGroup
        {
            public string baseMeshGroup;
            public float weight;
            public NameFloat[] perShapeWeights;
        }

        [Serializable]
        public struct WeightedExistingSetup
        {
            public float weight;
            public NameFloat[] perShapeWeights;
            public ExistingSetup setup;
        }

        [Serializable]
        public struct WeightedMesh
        {
            public float weight;
            public NameFloat[] perShapeWeights;
            public Mesh mesh;
            public BaseMeshData baseMeshData;

            public static implicit operator MorphUtils.TransferSurfaceDataBase(WeightedMesh weightedMesh)
            {
                MorphUtils.TransferSurfaceDataBase output = weightedMesh.baseMeshData == null ? default : weightedMesh.baseMeshData;

                output.costWeight = weightedMesh.weight;

                if (weightedMesh.perShapeWeights != null && weightedMesh.perShapeWeights.Length > 0)
                {
                    output.shapeCostWeights = new Dictionary<string, float>();
                    foreach (var weight in weightedMesh.perShapeWeights) output.shapeCostWeights[weight.name] = weight.value;
                }

                return output;
            }
        }

        [Serializable]
        public struct SnapShapeCreator
        {
            public string name;

            public float finalFrameWeight;

            public bool recalculateSurfaceTransfer;

            public bool overrideSnapSurfaceOffset;
            public float snapSurfaceOffsetOverride;

            public NameFloat[] baseShapesToApply;
            public BlendShapeTarget[] localShapesToApply;
        }

        [Serializable]
        public struct ExistingSetup
        {
            public Mesh baseMeshOverride;
            public CustomizableCharacterMeshV2_DATA data;
        }

        [Serializable]
        public struct BaseMeshShapePreserve
        {
            public string shapeName;
            public float preserveMix;
        }

        [Serializable]
        public struct BaseMeshEdit
        {
            public BlendShapeTarget[] editShapesToApply;

            public bool applyNormals;
            public bool applyTangents;
            public float finalMix;

            public BaseMeshShapePreserve[] shapesToPreserve;

            public Mesh Apply(Mesh mesh, bool instantiate = false)
            {
                if (mesh == null) return null;

                if (instantiate) mesh = MeshUtils.DuplicateMesh(mesh);

                float finalMix = this.finalMix == 0f ? 1f : this.finalMix;
                if (editShapesToApply != null)
                {
                    Vector3[] editPosDeltas = new Vector3[mesh.vertexCount];
                    Vector3[] editNormalDeltas = applyNormals ? new Vector3[mesh.vertexCount] : null;
                    Vector3[] editTangentDeltas = applyTangents ? new Vector3[mesh.vertexCount] : null;
                    foreach (var shape in editShapesToApply)
                    {
                        if (shape.TryGetBlendShape(string.Empty, mesh, out var blendShape))
                        {
                            if (blendShape.frames != null)
                            {
                                foreach(var frame in blendShape.frames)
                                {
                                    for (int a = 0; a < mesh.vertexCount; a++)
                                    {
                                        editPosDeltas[a] += frame.deltaVertices[a] * finalMix;
                                        if (applyNormals) editNormalDeltas[a] += frame.deltaNormals[a] * finalMix;
                                        if (applyTangents) editTangentDeltas[a] += frame.deltaTangents[a] * finalMix;
                                    }
                                }
                            }
                        }
                    }

                    Vector3[] vertices = mesh.vertices;
                    Vector3[] normals = mesh.normals;
                    Vector4[] tangents = mesh.tangents;

                    var shapes = shapesToPreserve == null ? null : mesh.GetBlendShapes();
                    Dictionary<string, BlendShape> shapesDict = shapesToPreserve == null ? null : new Dictionary<string, BlendShape>();
                    if (shapesToPreserve != null)
                    {
                        foreach (var shape in shapes) shapesDict[shape.name] = shape; 
                    }

                    for (int a = 0; a < mesh.vertexCount; a++)
                    {
                        vertices[a] = vertices[a] + editPosDeltas[a];
                        if (applyNormals) normals[a] = normals[a] + editNormalDeltas[a];
                        if (applyTangents) tangents[a] = tangents[a] + (Vector4)new float4(editTangentDeltas[a], 0f);

                        if (shapesToPreserve != null)
                        {
                            foreach (var shapePreserve in shapesToPreserve)
                            {
                                if (!shapesDict.TryGetValue(shapePreserve.shapeName, out var blendShape) || blendShape.frames == null) continue;

                                foreach(var frame in blendShape.frames)
                                {
                                    frame.deltaVertices[a] = frame.deltaVertices[a] - editPosDeltas[a] * shapePreserve.preserveMix;
                                    if (applyNormals) frame.deltaNormals[a] = frame.deltaNormals[a] - editNormalDeltas[a] * shapePreserve.preserveMix;
                                    if (applyTangents) frame.deltaTangents[a] = frame.deltaTangents[a] - editTangentDeltas[a] * shapePreserve.preserveMix;
                                }
                            }
                        }
                    }

                    mesh.vertices = vertices;
                    mesh.normals = normals;
                    mesh.tangents = tangents;

                    mesh.ClearBlendShapes();
                    foreach(var shape in shapes) shape.AddToMesh(mesh);
                }

                return mesh;
            }
        }

        [Serializable]
        public struct Vector3StoreUV
        {
            public UVChannelURP uvChannel;
            public bool storeInYZW;
        }

        [Serializable]
        public struct CharacterClothBoneConfiguration
        {
            public string name;
            public Transform targetBone;
            [Tooltip("Will override the original parent of the target bone during position resets.")] 
            public Transform skinningParentBone;

            [Tooltip("During nearest vertex selection, vertices with bone weights that reference these bones will be ignored.")]
            public string[] invalidBoneBindings;

            public bool useSeparateInvalidBindingsForSkinning;
            [Tooltip("During nearest vertex selection, vertices with bone weights that reference these bones will be ignored.")]
            public string[] invalidSkinningBoneBindings;

            public bool IsInvalidBone(string boneName) 
            {
                if (invalidBoneBindings == null) return false;
                foreach (var invalid in invalidBoneBindings) if (invalid == boneName) return true;
                return false;
            }
            public bool IsInvalidBone(int boneIndex, Transform[] bones)
            {
                if (boneIndex < 0 || boneIndex >= bones.Length) return false;
                var bone = bones[boneIndex];
                if (bone == null) return false;

                return IsInvalidBone(bone.name);
            }

            public bool IsInvalidSkinningBone(string boneName)
            {
                if (useSeparateInvalidBindingsForSkinning)
                {
                    if (invalidSkinningBoneBindings == null) return false;
                    foreach (var invalid in invalidSkinningBoneBindings) if (invalid == boneName) return true;
                    return false;
                }

                return IsInvalidBone(boneName);
            }
            public bool IsInvalidSkinningBone(int boneIndex, Transform[] bones)
            {
                if (useSeparateInvalidBindingsForSkinning)
                {
                    if (boneIndex < 0 || boneIndex >= bones.Length) return false;
                    var bone = bones[boneIndex];
                    if (bone == null) return false;

                    return IsInvalidSkinningBone(bone.name);
                }

                return IsInvalidBone(boneIndex, bones);
            }

            public Swole.Cloth.CustomizableCharacterClothBone.Settings physicsSettings;

        }

        [Serializable]
        public struct MeshPointTrackerConfigurationPoint
        {
            public string pointName;
            public Vector3 bindOrigin;
            public CustomizableCharacterMeshPointTracker.PointTrackerSettings settings;

            [Tooltip("During nearest vertex selection, vertices with bone weights that reference these bones will be ignored.")]
            public string[] invalidBoneBindings;

            public bool useSeparateInvalidBindingsForSkinning;
            [Tooltip("During nearest vertex selection, vertices with bone weights that reference these bones will be ignored.")]
            public string[] invalidSkinningBoneBindings;

            public bool IsInvalidBone(string boneName)
            {
                if (invalidBoneBindings == null) return false;
                foreach (var invalid in invalidBoneBindings) if (invalid == boneName) return true;
                return false;
            }
            public bool IsInvalidBone(int boneIndex, Transform[] bones)
            {
                if (boneIndex < 0 || boneIndex >= bones.Length) return false;
                var bone = bones[boneIndex];
                if (bone == null) return false;

                return IsInvalidBone(bone.name);
            }

            public bool IsInvalidSkinningBone(string boneName)
            {
                if (useSeparateInvalidBindingsForSkinning)
                {
                    if (invalidSkinningBoneBindings == null) return false;
                    foreach (var invalid in invalidSkinningBoneBindings) if (invalid == boneName) return true;
                    return false;
                }

                return IsInvalidBone(boneName);
            }
            public bool IsInvalidSkinningBone(int boneIndex, Transform[] bones)
            {
                if (useSeparateInvalidBindingsForSkinning)
                {
                    if (boneIndex < 0 || boneIndex >= bones.Length) return false;
                    var bone = bones[boneIndex];
                    if (bone == null) return false;

                    return IsInvalidSkinningBone(bone.name);
                }

                return IsInvalidBone(boneIndex, bones);
            }
        }
        [Serializable]
        public struct MeshPointTrackerConfiguration
        {
            public string trackerName;
            public string meshName;
            public MeshPointTrackerConfigurationPoint[] points;  
        }

        [Serializable]
        public struct ControlGroupParent
        {
            public string meshObject;
            public string groupId;
        }
        [Serializable]
        public struct OneSidedVertexGroupReference
        {
            public string groupName;
            public string vertexGroupName;
            public bool isLeftSide;
        }
        [Serializable]
        public struct ControlGroupConfiguration
        {
            public string id;
            public string materialProperty;
            public int[] materialSlots;
            public bool clampWeights;
            public float2 weightRange;
            public float resetWeight;
            public bool includeZeroWeights;
            public CustomizableCharacterMeshVertexControlGroup.MixOperation mixOperation;
            public string[] vertexGroups;
            public OneSidedVertexGroupReference[] oneSidedVertexGroups;
            public ControlGroupParent parent;
        }

        [Serializable]
        public struct MeshObject
        {

            public string name;

            public bool skip;

            [TextArea]
            public string note;

            public Material[] materials;
            public CustomizableCharacterMeshV2.RenderSet[] renderSets;

            public Mesh mainMesh;

            public BaseMeshEdit[] mainMeshEdits;
            public BaseMeshEdit[] postTransferMainMeshEdits;

            public MeshLOD[] lods;
            public bool preserveLodMeshVertexColors;
            public MeshMergeSlot[] meshesToCombine;
            public MeshMergeSlot[] meshesToCombineLate;
            public BlendShapeTarget[] prepShapes;
            public MixedVertexGroupBuilder[] prepVertexGroups;

            public string[] vertexDeletionPrepGroups;
            public string[] morphDataMultiplyingPrepGroups;

            public CustomAvatar avatar;
            public SkinnedMeshRenderer skinnedRendererReference;
            public bool createAsSkinnedMeshRenderer;
            public bool useMonoGroupsForSkinnedMeshRenderer;

            public Vector3 boundsCenter;
            public Vector3 boundsExtents;

            public bool isBreastMesh;

            public string rigRootName;
            public string rigBufferId;
            public string shapeBufferId;
            public string morphBufferId;

            public string seamShape;
            public string baseMeshGroup;
            public WeightedBaseMeshGroup[] additionalBaseMeshGroups;
            public bool HasAdditionalBaseMeshGroups => additionalBaseMeshGroups != null && additionalBaseMeshGroups.Length > 0;

            public bool storeRecalculatedNormalsInUV;
            public Vector3StoreUV deltaNormalsStoreUV;

            public bool useUVsForBaseDataTransfers;
            public UVChannelURP baseUV_transferChannel;
            public UVChannelURP localUV_transferChannel;
            public float uvDistanceWeightForTransfers;
            public float positionDistanceWeightForTransfers;
            public float normalDotWeightForTransfers;
            public float triCoordinatesWeightForTransfers;
            public float maxPositionDistanceForTransfers;
            public float maxUV_DistanceForTransfers;

            public SeamMergeMethod seamMergeMethod;
            public bool mergeSeamTangents;
            public bool mergeSeamUVs;

            public bool snapToBaseSurface;
            public float snapSurfaceOffset;
            public List<SnapShapeCreator> snapShapesToCreate;
            public List<NameFloat> snapSurfaceOffsetShapeOverrides;
            public float GetSnapSurfaceOffsetForShape(string shapeName)
            {
                if (snapSurfaceOffsetShapeOverrides == null) return snapSurfaceOffset;
                foreach (var ovrd in snapSurfaceOffsetShapeOverrides) if (ovrd.name == shapeName) return ovrd.value;
                return snapSurfaceOffset;
            }
            public bool onlySnapOpenEdges;
            public float snapNormalsTransferWeight;
            public bool snapBlendShapes;
            [Tooltip("If Snap Blend Shapes is true and this list is empty, all shapes will be snapped.")]
            public List<string> shapesToSnap;

            public bool allowSurfaceDataTransfer;
            public bool surfaceTransferFromExistingSetup;
            [Tooltip("If surface transferring from a local base mesh, should a second transfer pass be performed after the base mesh has created its setup data - or should it be skipped?")]
            public bool skipSecondTransferPassFromBaseSetup;
            [Tooltip("Vertex groups whose values should be preserved during surface snapping")]
            public List<string> vertexGroupsToPreserve;
            public bool copyMeshShapeDataFromExistingSetup;
            [Tooltip("Mesh shapes whose values should be preserved during surface snapping")] 
            public List<string> meshShapesToPreserve;
            public ExistingSetup existingSetup;
            public WeightedExistingSetup[] additionalExistingSetups;
            public bool HasAdditionalExistingSetups => additionalExistingSetups != null && additionalExistingSetups.Length > 0;
            public bool createTransferDebugObject;
            public bool treatAsMeshIslands;
            public BlendShapeTarget meshIslandRootsVertexGroup;
            public BlendShapeTarget meshIslandBlendVertexGroup;
            public NameFloat[] shapesToApplyBeforeTransfer;

            public bool transferNormals;
            [Range(0, 1)]
            public float transferNormalsWeight;

            public NameFloat[] transferBaseNormalsToShapes;

            public bool transferVertexColors;

            public bool transferBoneWeights;

            public bool transferUVs;
            public bool preserveExistingUVData;
            public Vector2Int uvTransferRange;
            [Tooltip("UV Channel Index Offset to use when transferring UVs")]
            public int uvTransferOffset;

            public bool transferBlendShapes;
            public bool preserveExistingBlendShapeData;

            public Vector3 transferOffset;
            public Vector3 transferRotationOffset;

            public string shapesInstanceParent;
            public string rigInstanceParent;
            public string characterInstanceParent;
            [Tooltip("If set, this mesh will not own a vertex (coverage) mask buffer and will instead sample the buffer of the named mesh object. The transferred surface index of that mesh is stored in the vertex mask source index uv channel/element. The surface transfer base mesh must be the referenced mesh.")]
            public string vertexMaskInstanceParent;

            public bool applyInitialOffset;
            public Vector3 initialOffset;
            public Vector3 initialRotationOffset;

            public float solidifyThickness;

            public VertexColorDeltaTarget[] vertexColorDeltas;

            public MeshDataTools.UVSwizzle[] finalUvSwizzles;

            public VertexGroupToVertexColorChannel[] vertexGroupsToVertexColorChannels;

            public TextureToVertexColor[] textureToVertexColorBakes;

            public NameProperty[] meshShapeMaterialProperties;

            public CharacterClothBoneConfiguration[] clothBoneConfigurations;

            public ControlGroupConfiguration[] controlGroups;
            public string[] meshObjectsToShareControlGroups;

        }

        #endregion

        [Header("Control")]
        public bool execute;

        [Header("Asset Creation")]
        public string assetSavePath = "Baked/Meshes";
        public string dataSavePath = "Baked/Customization";
        public string prefabSavePath = "Prefabs";

        public string prefabName;
        [Tooltip("The game object that will be instantiated and have the mesh objects parented to it.")]
        public GameObject prefabRootReference;
        public bool deleteInactiveChildrenInPrefab = true;

        [Header("Meshes")]
        public bool storeNearestVertexInUV = true;
        public bool useUVsToFindClosestVertex = true;
        [Tooltip("The uv channel to use for determining the nearest vertex.")]
        public UVChannelURP nearestVertexUVChannel = UVChannelURP.UV0;
        [Tooltip("The uv channel to store the nearest vertex index in.")]
        public UVChannelURP nearestVertexIndexUVChannel = UVChannelURP.UV3;
        [Tooltip("The uv element to store the nearest vertex index in.")]
        public RGBAChannel nearestVertexIndexElement = RGBAChannel.R;
        protected Vector4 StoreIndexInUV(Vector4 uv, int index) => MorphUtils.StoreIndexInUV(nearestVertexIndexElement, uv, index);
        protected int FetchIndexFromUV(Vector4 uv) => MorphUtils.FetchIndexFromUV(nearestVertexIndexElement, uv);
        [Tooltip("The uv channel used by dependent meshes to store the vertex index of the referenced mesh whose vertex mask buffer they sample.")]
        public UVChannelURP vertexMaskSourceIndexUVChannel = UVChannelURP.UV3;
        [Tooltip("The uv element used by dependent meshes to store the vertex index of the referenced mesh whose vertex mask buffer they sample.")]
        public RGBAChannel vertexMaskSourceIndexElement = RGBAChannel.G;

        public int primaryMeshObject;

        public MeshObject[] meshObjects;

        public int IndexOfMeshObject(string targetMeshName)
        {
            if (meshObjects == null || string.IsNullOrWhiteSpace(targetMeshName)) return -1;

            for (int a = 0; a < meshObjects.Length; a++) if (meshObjects[a].name == targetMeshName) return a;
            return -1;
        }

        public MeshPointTrackerConfiguration[] meshPointTrackers;

        [Header("Initial Data")]
        public MultiBlendShapeTarget[] auxiliaryShapes;
        [Tooltip("Shapes that are applied within the shader.")]
        public MultiBlendShapeTarget[] standaloneShapes;

        public BlendShapeTarget[] standaloneVertexGroups;
        public CompositeVertexGroupBuilder[] compositeVertexGroups;

        public bool normalizeVertexGroups;
        public float defaultVertexGroupMaxWeight;

        public string midlineVertexGroup;

        public string bustVertexGroup;
        public string bustNerfVertexGroup;
        public string bustSizeShape;
        public string bustShapeShape;
        public string bustSizeMuscleShape;

        public string nippleMaskVertexGroup;
        public string genitalMaskVertexGroup;

        public string massShapeName = massShapeNameDefault;
        public string MassShapeName => string.IsNullOrWhiteSpace(massShapeName) ? massShapeNameDefault : massShapeName;

        public string flexShapeName = flexShapeNameDefault;
        public string FlexShapeName => string.IsNullOrWhiteSpace(flexShapeName) ? flexShapeNameDefault : flexShapeName;

        public string fatShapeName = fatShapeNameDefault;
        public string FatShapeName => string.IsNullOrWhiteSpace(fatShapeName) ? fatShapeNameDefault : fatShapeName;

        public string fatMuscleBlendShapeName = fatMuscleBlendShapeNameDefault;
        public string FatMuscleBlendShapeName => string.IsNullOrWhiteSpace(fatMuscleBlendShapeName) ? fatMuscleBlendShapeNameDefault : fatMuscleBlendShapeName;

        [Header("Physique")]
        public BlendShapeTarget[] massShapes;
        public BlendShapeTarget[] flexShapes;
        public BlendShapeTarget[] fatShapes;
        public BlendShapeTarget[] fatMuscleBlendShapes;

        public float defaultMassShapeWeight;
        public float minMassShapeWeight;

        public bool normalizeMuscleGroupsAsPool = true;
        public float normalizeMuscleGroupsAsPoolMaxWeight = 0f;
        public bool averageMuscleGroupsAsPool = true;
        public float averageMuscleGroupsAsPoolMaxWeight = 1f;
        public BodyMask[] muscleGroups;

        public bool normalizeFatGroupsAsPool = true;
        public float normalizeFatGroupsAsPoolMaxWeight = 0f;
        public bool averageFatGroupsAsPool = true;
        public float averageFatGroupsAsPoolMaxWeight = 1f;
        public BodyMask[] fatGroups;

        public ICustomizableCharacter.DefaultMuscleGroupConversion[] basicMuscleGroupConversions;

        public float flexEndPointWeight;
        public float flexExponent;

        public float flexNerfThreshold = 0.35f;
        public float flexNerfExponent = 1f;

        public string[] prepVertexGroupMuscleMasks;
        public string[] prepVertexGroupFatMasks;

        [Header("Customization")]
        public BlendShapeTarget[] variationShapes;
        
        public bool normalizeVariationGroupsAsPool = true;
        public float normalizeVariationGroupsAsPoolMaxWeight = 0f;
        public bool averageVariationGroupsAsPool = true;
        public float averageVariationGroupsAsPoolMaxWeight = 1f;
        public BodyMask[] variationGroups;

        public string[] prepVertexGroupVariationMasks;

        [Header("Other")]
        public List<string> nonSeamMergableBlendShapes;
        public List<string> nonSeamMergableVertexColorDeltas;

        [Tooltip("Defaults to the prefab root")]
        public Transform ikBonesParent;
        [Tooltip("IK Bones that are to be reparented to the prefab root")]
        public List<Transform> ikBonesToFloat;

        [Header("Output")]
        public GameObject outputPrefab;
        public List<Mesh> outputMeshes = new List<Mesh>();
        public List<ScriptableObject> outputDatas = new List<ScriptableObject>();

        #region Utility Fields

        protected List<MeshShape> finalMeshShapes = new List<MeshShape>();
        protected MeshShape FindFinalMeshShape(string shapeName)
        {
            foreach (var shape in finalMeshShapes) if (shape.name == shapeName) return shape;
            return null;
        }
        protected List<VertexGroup> finalVertexGroups = new List<VertexGroup>();
        protected VertexGroup FindFinalVertexGroup(string groupName)
        {
            foreach (var group in finalVertexGroups) if (group.name == groupName) return group;
            return null;
        }
        protected List<CustomizableCharacterMeshV2> finalMeshObjects = new List<CustomizableCharacterMeshV2>();
        protected List<SkinnedMeshRenderer> finalSkinnedRenderers = new List<SkinnedMeshRenderer>();

        protected List<BlendShape> seamShapes = new List<BlendShape>();
        protected List<MeshLOD> meshLODs = new List<MeshLOD>();

        protected List<BlendShapeTarget> tempBlendShapeTargets = new List<BlendShapeTarget>();
        protected List<BlendShape> tempBlendShapes = new List<BlendShape>();
        protected List<VertexGroup> tempVertexGroups = new List<VertexGroup>();
        protected List<VertexGroup> tempVertexGroups2 = new List<VertexGroup>();
        protected List<CompositeVertexGroupBuilder> tempCompositeGroups = new List<CompositeVertexGroupBuilder>();
        protected List<MeshShape> tempMeshShapes = new List<MeshShape>();
        protected List<Matrix4x4> tempMatrices = new List<Matrix4x4>();
        protected List<VertexColorDelta> tempVertexColorDeltas = new List<VertexColorDelta>();

        protected Dictionary<int, int> tempIndexRemapper = new Dictionary<int, int>();

        protected Dictionary<int, UVTransferData> tempUVTransfers = new Dictionary<int, UVTransferData>();

        #endregion

        public const double executeInitialDelaySeconds = 10;

        [NonSerialized]
        private DateTime enableTime = DateTime.MaxValue;

        protected void OnEnable()
        {
            enableTime = DateTime.UtcNow;
        }

        protected void Update()
        {
            if (execute)
            {
                execute = false;
                if ((DateTime.UtcNow - enableTime).TotalSeconds < executeInitialDelaySeconds) return;

                Execute();
            }
        }

        public virtual void Execute()
        {

            if (outputDatas == null) outputDatas = new List<ScriptableObject>();
            outputDatas.Clear();
            if (outputMeshes == null) outputMeshes = new List<Mesh>();
            outputMeshes.Clear();

            #region Utility Field Initialization

            if (finalMeshShapes == null) finalMeshShapes = new List<MeshShape>();
            if (finalVertexGroups == null) finalVertexGroups = new List<VertexGroup>();
            if (finalMeshObjects == null) finalMeshObjects = new List<CustomizableCharacterMeshV2>();
            if (finalSkinnedRenderers == null) finalSkinnedRenderers = new List<SkinnedMeshRenderer>();

            if (seamShapes == null) seamShapes = new List<BlendShape>();
            if (meshLODs == null) meshLODs = new List<MeshLOD>();

            if (tempBlendShapes == null) tempBlendShapes = new List<BlendShape>();
            if (tempBlendShapeTargets == null) tempBlendShapeTargets = new List<BlendShapeTarget>();
            if (tempVertexGroups == null) tempVertexGroups = new List<VertexGroup>();
            if (tempVertexGroups2 == null) tempVertexGroups2 = new List<VertexGroup>();
            if (tempCompositeGroups == null) tempCompositeGroups = new List<CompositeVertexGroupBuilder>();
            if (tempMeshShapes == null) tempMeshShapes = new List<MeshShape>();
            if (tempMatrices == null) tempMatrices = new List<Matrix4x4>();

            if (tempIndexRemapper == null) tempIndexRemapper = new Dictionary<int, int>();

            if (tempUVTransfers == null) tempUVTransfers = new Dictionary<int, UVTransferData>(); 

            #endregion

            PreSetup();

            #region Prepare Ouput Prefab

            outputPrefab = Instantiate(prefabRootReference);
            outputPrefab.SetActive(true);
            outputPrefab.name = string.IsNullOrWhiteSpace(prefabName) ? prefabRootReference.name : prefabName;
            var prefabRoot = outputPrefab.transform;
            if (deleteInactiveChildrenInPrefab)
            {
                var children = outputPrefab.GetComponentsInChildren<Transform>(true);
                foreach (var child in children)
                {
                    if (child == null || child.gameObject == outputPrefab) continue;

                    if (!child.gameObject.activeSelf) DestroyImmediate(child.gameObject);
                }
            }

            var animator = outputPrefab.GetComponent<CustomAnimator>();

            var trackerManager = outputPrefab.AddOrGetComponent<CustomizableCharacterMeshPointTracker>();
            var trackers = new List<CustomizableCharacterMeshPointTracker.MeshTracker>();

            #endregion

            Vector2Int indicesDefault = new Vector2Int(0, -1);

            List<CustomizableCharacterMeshBase> characterMeshes = new List<CustomizableCharacterMeshBase>();
            List<System.Action> postWork = new List<Action>();
            List<System.Action> finalWork = new List<Action>();
            if (meshObjects != null)
            {
                for(int objectIndex = 0; objectIndex < meshObjects.Length; objectIndex++)
                {
                    var objectSetup = meshObjects[objectIndex];
                    if (objectSetup.mainMesh == null)
                    {
                        Debug.LogWarning($"Mesh setup '{objectSetup.name}' has no main mesh assigned, skipping...");
                        continue;
                    }

                    int baseMeshIndex = IndexOfMeshObject(objectSetup.baseMeshGroup);

                    #region Initialize Output Data Object

                    string dataName = $"DATA_{objectSetup.name}";
                    //CustomizableCharacterMeshV2_DATA outputData = null;
                    ScriptableObject outputData = null;
                    bool canSkip = false;
#if UNITY_EDITOR
                    string savePath = Extensions.CreateUnityAssetPathString(dataSavePath, dataName, string.Empty);
                    outputData = objectSetup.createAsSkinnedMeshRenderer ? AssetDatabase.LoadAssetAtPath<CustomizableCharacterUnitySkinnedMesh_DATA>(savePath) : AssetDatabase.LoadAssetAtPath<CustomizableCharacterMeshV2_DATA>(savePath);
                    if (outputData == null) 
                    { 
                        outputData = objectSetup.createAsSkinnedMeshRenderer ? ScriptableObject.CreateInstance<CustomizableCharacterUnitySkinnedMesh_DATA>() : ScriptableObject.CreateInstance<CustomizableCharacterMeshV2_DATA>(); 
                    }
                    else
                    {
                        canSkip = true;
                    }
#endif
                    outputData.name = dataName;

                    #endregion

                    CustomizableCharacterMeshBase characterMesh = null;
                    CustomizableCharacterUnitySkinnedMesh characterMeshSkinned = null;
                    CustomizableCharacterMeshV2 characterMeshV2 = null;

                    if (!(objectSetup.skip && canSkip)) 
                    {

                        var mainMesh = objectSetup.mainMesh;
                        Mesh[] lodMeshes = objectSetup.lods == null ? null : new Mesh[objectSetup.lods.Length];
                        if (lodMeshes != null) for (int b = 0; b < objectSetup.lods.Length; b++) lodMeshes[b] = objectSetup.lods[b].mesh;

                        CustomizableCharacterMeshBase meshObject = null;
                        CustomizableCharacterUnitySkinnedMesh.SerializedData serializedDataSkinned = objectSetup.createAsSkinnedMeshRenderer ? new CustomizableCharacterUnitySkinnedMesh.SerializedData() : null;
                        CustomizableCharacterMeshV2.SerializedData serializedDataV2 = !objectSetup.createAsSkinnedMeshRenderer ? new CustomizableCharacterMeshV2.SerializedData() : null;
                        CustomizableCharacterMeshBase.ICustomizableCharacterMeshBaseData serializedData = objectSetup.createAsSkinnedMeshRenderer ? serializedDataSkinned : serializedDataV2;

                        finalMeshShapes.Clear();
                        finalVertexGroups.Clear();

                        PreMeshObjectSetup(objectIndex, objectSetup, meshObject, ref mainMesh, lodMeshes);

                        if (objectSetup.useUVsForBaseDataTransfers)
                        {
                            if (Mathf.Approximately(objectSetup.uvDistanceWeightForTransfers, 0f) && Mathf.Approximately(objectSetup.normalDotWeightForTransfers, 0f)) objectSetup.uvDistanceWeightForTransfers = 1f;
                        } 
                        else
                        {
                            if (Mathf.Approximately(objectSetup.positionDistanceWeightForTransfers, 0f) && Mathf.Approximately(objectSetup.normalDotWeightForTransfers, 0f)) objectSetup.positionDistanceWeightForTransfers = 1f;
                        } 
                        

                        if (objectSetup.mainMeshEdits != null && objectSetup.mainMeshEdits.Length > 0)
                        {
                            string meshName = mainMesh.name;
                            mainMesh = MeshUtils.DuplicateMesh(mainMesh);
                            mainMesh.name = meshName;
                            foreach (var edit in objectSetup.mainMeshEdits)
                            {
                                mainMesh = edit.Apply(mainMesh, false);  
                            }
                        }

                        Vector3[] mainVertices = null;
                        Vector3[] mainNormals = null;
                        Vector4[] mainTangents = null;
                        int[] mainTris = null;
                        Vector2[] mainNearestVertexIndexUVs = null;
                        Color[] mainColors = null;

                        MeshDataTools.WeldedVertex[] mainWeld = null;

                        void ResetMainMeshData()
                        {
                            mainVertices = mainMesh.vertices;
                            mainNormals = mainMesh.normals;
                            mainTangents = mainMesh.tangents;
                            mainTris = mainMesh.triangles;
                            mainNearestVertexIndexUVs = useUVsToFindClosestVertex ? mainMesh.GetUVsByChannel(nearestVertexUVChannel) : null;
                            mainColors = mainMesh.colors;

                            mainWeld = null;
                        }

                        #region Combine Specified Meshes

                        bool CombineMeshes(MeshMergeSlot[] meshesToCombine)
                        {
                            bool updatedMainMesh = false;
                            if (meshesToCombine != null && meshesToCombine.Length > 0)
                            {
                                var baseMeshData = new BaseMeshData();

                                baseMeshData.UpdateBaseMeshData(mainMesh);

                                foreach (var merger in meshesToCombine)
                                {
                                    void CombineWithMeshLOD(int lodSlot)
                                    {
                                        var meshToCombine = merger.mesh;
                                        meshToCombine = MeshUtils.DuplicateMesh(meshToCombine);
                                        meshToCombine.name = merger.mesh.name;

                                        #region Recalculate Normals/Tangents

                                        if (merger.recalculateNormals || merger.recalculateTangents) // recalculate normals/tangents of mesh and its shapes if specified
                                        {
                                            var vertices = meshToCombine.vertices;

                                            Mesh tempMesh = GameObject.Instantiate(meshToCombine);

                                            if (merger.recalculateNormals) tempMesh.RecalculateNormals();
                                            if (merger.recalculateTangents) tempMesh.RecalculateTangents();

                                            var normals = tempMesh.normals;
                                            var tangents = tempMesh.tangents;

                                            MeshDataTools.WeldedVertex[] mergedVertices = null;

                                            var shapes = tempMesh.GetBlendShapes();
                                            foreach (var shape in shapes)
                                            {
                                                for (int b = 0; b < shape.frames.Length; b++)
                                                {
                                                    var frame = shape.frames[b];

                                                    var tempVertices = meshToCombine.vertices;
                                                    for (int c = 0; c < tempVertices.Length; c++)
                                                    {
                                                        tempVertices[c] = vertices[c] + frame.deltaVertices[c];
                                                    }

                                                    tempMesh.vertices = tempVertices;

                                                    if (merger.recalculateNormals)
                                                    {
                                                        tempMesh.RecalculateNormals();
                                                        var tempNormals = tempMesh.normals;

                                                        if (mergedVertices == null) mergedVertices = MeshDataTools.WeldVertices(vertices);
                                                        for (int d = 0; d < mergedVertices.Length; d++)
                                                        {
                                                            var mv = mergedVertices[d];
                                                            if (d != mv.firstIndex) continue;

                                                            var normal = Vector3.zero;
                                                            for (int e = 0; e < mv.indices.Count; e++) normal = normal + tempNormals[mv.indices[e]];

                                                            normal = normal.normalized;
                                                            for (int e = 0; e < mv.indices.Count; e++) tempNormals[mv.indices[e]] = normal;
                                                        }

                                                        for (int c = 0; c < tempVertices.Length; c++) frame.deltaNormals[c] = tempNormals[c] - normals[c];
                                                    }

                                                    if (merger.recalculateTangents)
                                                    {
                                                        tempMesh.RecalculateTangents();
                                                        var tempTangents = tempMesh.tangents;

                                                        for (int c = 0; c < tempVertices.Length; c++) frame.deltaTangents[c] = tempTangents[c] - tangents[c];
                                                    }
                                                }
                                            }

                                            if (merger.recalculateNormals) meshToCombine.normals = normals;
                                            if (merger.recalculateTangents) meshToCombine.tangents = tangents;

                                            meshToCombine.ClearBlendShapes();
                                            foreach (var shape in shapes)
                                            {
                                                shape.AddToMesh(meshToCombine);
                                            }
                                        }

                                        #endregion

                                        #region Transfer Surface Data

                                        if (merger.allowSurfaceDataTransfer)
                                        {

                                            float[] meshIslandRootVertexGroup_ = null;
                                            float[] meshIslandBlendVertexGroup_ = null;

                                            if (merger.treatAsMeshIslands)
                                            {
                                                var combineVertices = meshToCombine.vertices;
                                                var combineNormals = meshToCombine.normals;
                                                var combineTangents = meshToCombine.tangents;
                                                var combineWeld = MeshDataTools.WeldVertices(combineVertices);
                                                var combineTris = meshToCombine.triangles;
                                                var combineNearestVertexIndexUVs = useUVsToFindClosestVertex ? meshToCombine.GetUVsByChannel(nearestVertexIndexUVChannel) : null;

                                                if (merger.meshIslandRootsVertexGroup.TryGetBlendShape(objectSetup.name, meshToCombine, out var blendShape_, combineVertices, combineNormals, combineTangents, combineWeld, combineTris, nearestVertexUVChannel))
                                                {
                                                    var vg = VertexGroup.ConvertToVertexGroup(blendShape_, true, string.Empty, 0.00001f);
                                                    meshIslandRootVertexGroup_ = vg.AsLinearWeightArray(meshToCombine.vertexCount);
                                                }
                                                if (merger.meshIslandBlendVertexGroup.TryGetBlendShape(objectSetup.name, meshToCombine, out blendShape_, combineVertices, combineNormals, combineTangents, combineWeld, combineTris, nearestVertexUVChannel))
                                                {
                                                    var vg = VertexGroup.ConvertToVertexGroup(blendShape_, true, string.Empty, 0.00001f);
                                                    meshIslandBlendVertexGroup_ = vg.AsLinearWeightArray(meshToCombine.vertexCount);
                                                }
                                            }

                                            var settings = new MorphUtils.TransferSurfaceDataSettings()
                                            {
                                                baseDataMain = baseMeshData,

                                                treatAsMeshIslands = merger.treatAsMeshIslands,
                                                meshIslandBlendWeights = meshIslandBlendVertexGroup_,
                                                meshIslandRootWeights = meshIslandRootVertexGroup_,

                                                transferNormals = merger.transferNormals,
                                                transferNormalsWeight = merger.transferNormalsWeight,

                                                transferVertexColors = merger.transferVertexColors,

                                                transferBoneWeights = merger.transferBoneWeights,

                                                transferUVs = merger.transferUVs,
                                                preserveExistingUVData = merger.preserveExistingUVData,
                                                uvTransferRange = merger.uvTransferRange,
                                                uvChannelIndexTransferOffset = merger.uvTransferOffset,

                                                transferBlendShapes = merger.transferBlendShapes,
                                                preserveExistingBlendShapeData = merger.preserveExistingBlendShapeData
                                            };

                                            meshToCombine = MorphUtils.TransferSurfaceData(meshToCombine, false, settings);

                                        }

                                        #endregion

                                        if (lodSlot == 0)
                                        {
                                            updatedMainMesh = true;
                                            int origVertexCount = mainMesh.vertexCount;
                                            string meshName = mainMesh.name;
                                            var mergeMesh = merger.mergeSeam ? MergeMeshSeam(meshToCombine, mainMesh, merger.seamShape, merger.seamMergeMethod, out _, true, true, merger.mergeSeamTangents, merger.mergeSeamUVs, nonSeamMergableBlendShapes) : meshToCombine;
                                            mainMesh = MeshDataTools.CombineMeshes(mainMesh, new Mesh[] { mergeMesh });
                                            mainMesh.name = meshName;

                                            if (merger.updateBaseMeshData)
                                            {
                                                baseMeshData.UpdateBaseMeshData(mainMesh);
                                            }
                                        }
                                        else if (lodMeshes != null && lodSlot - 1 >= 0 && lodSlot - 1 < lodMeshes.Length)
                                        {
                                            int slot = lodSlot - 1;

                                            string meshName = lodMeshes[slot].name;
                                            var mergeMesh = merger.mergeSeam ? MergeMeshSeam(meshToCombine, lodMeshes[slot], merger.seamShape, merger.seamMergeMethod, out _, true, true, merger.mergeSeamTangents, merger.mergeSeamUVs, nonSeamMergableBlendShapes) : meshToCombine;
                                            lodMeshes[slot] = MeshDataTools.CombineMeshes(lodMeshes[slot], new Mesh[] { mergeMesh });
                                            lodMeshes[slot].name = meshName;
                                        }
                                    }

                                    if (merger.lodSlot >= 0) CombineWithMeshLOD(merger.lodSlot);

                                    if (merger.additionalLodSlots != null)
                                    {
                                        for (int l = 0; l < merger.additionalLodSlots.Length; l++) CombineWithMeshLOD(merger.additionalLodSlots[l]);
                                    }
                                }

                                baseMeshData.Dispose();

                                if (updatedMainMesh) ResetMainMeshData(); 
                            }

                            return updatedMainMesh;
                        }

                        CombineMeshes(objectSetup.meshesToCombine);

                        #endregion

                        ResetMainMeshData();

                        Transform[] bones = null;
                        if (objectSetup.skinnedRendererReference != null)
                        {
                            bones = objectSetup.skinnedRendererReference.bones;
                        }

                        bool createdPrepMesh = false;

                        #region Create Prep Vertex Groups

                        List<VertexGroup> prepVertexGroups = new List<VertexGroup>();
                        bool TryFindPrepVertexGroup(string name, out VertexGroup prepVertexGroup)
                        {
                            prepVertexGroup = null;

                            foreach (var vg in prepVertexGroups)
                            {
                                if (vg != null && vg.name == name)
                                {
                                    prepVertexGroup = vg;
                                    return true;
                                }
                            }

                            return false;
                        }

                        void CreatePrepVertexGroups()
                        {
                            prepVertexGroups.Clear();

                            if (objectSetup.prepVertexGroups != null && objectSetup.prepVertexGroups.Length > 0)
                            {
                                if (mainWeld == null) mainWeld = MeshDataTools.WeldVertices(mainVertices);

                                var prepMesh = mainMesh;
                                if (!createdPrepMesh)
                                {
                                    prepMesh = MeshUtils.DuplicateMesh(mainMesh);
                                    prepMesh.name = mainMesh.name;
                                    createdPrepMesh = true;
                                }

                                foreach (var prepTarget in objectSetup.prepVertexGroups)
                                {
                                    var prepVG = prepTarget.Create(objectSetup.name, mainMesh, bones, null, null, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs);
                                    if (prepVG != null)
                                    {
                                        prepVertexGroups.Add(prepVG);
                                        prepVG.AsBlendShape(prepMesh.vertexCount).AddToMesh(prepMesh);
                                    }
                                }

                                mainMesh = prepMesh;
                            }
                        }

                        CreatePrepVertexGroups();

                        #endregion

                        #region Vertex Deletion

                        if (objectSetup.vertexDeletionPrepGroups != null && objectSetup.vertexDeletionPrepGroups.Length > 0)
                        {
                            var editedMesh = new MeshDataTools.EditedMesh(mainMesh);

                            //int test = 0;
                            foreach (var vertexDeletionGroup in objectSetup.vertexDeletionPrepGroups)
                            {
                                if (TryFindPrepVertexGroup(vertexDeletionGroup, out var deletionGroup))
                                {
                                    // Debug draw current candidates
                                    /*for (int i = 0; i < deletionGroup.EntryCount; i++)
                                    {
                                        deletionGroup.GetEntry(i, out int vIndex, out float weight);

                                        if (weight > 0.00001f)
                                        {
                                            Debug.DrawRay((objectSetup.skinnedRendererReference == null ? Matrix4x4.identity : objectSetup.skinnedRendererReference.transform.localToWorldMatrix).MultiplyPoint(editedMesh.GetVertex(vIndex) + Vector3.right * 0.0001f), Vector3.up * 0.05f, Color.green, 1000f);
                                        }
                                    }*/

                                    // Collect all indices to delete (weight > threshold)
                                    List<int> toDelete = new List<int>();
                                    for (int i = 0; i < deletionGroup.EntryCount; i++)
                                    {
                                        deletionGroup.GetEntry(i, out int vIndex, out float weight);
                                        if (weight > 0.00001f) toDelete.Add(vIndex);
                                    }

                                    if (toDelete.Count == 0) continue;

                                    toDelete.Sort();

                                    // Collapse into contiguous ranges [start,count]
                                    var ranges = new List<(int start, int count)>();
                                    int rangeStart = toDelete[0];
                                    int rangeEnd = toDelete[0];
                                    for (int i = 1; i < toDelete.Count; i++)
                                    {
                                        int idx = toDelete[i];
                                        if (idx == rangeEnd + 1)
                                        {
                                            rangeEnd = idx;
                                        }
                                        else
                                        {
                                            ranges.Add((rangeStart, rangeEnd - rangeStart + 1)); 
                                            rangeStart = idx;
                                            rangeEnd = idx;
                                        }
                                    }
                                    ranges.Add((rangeStart, rangeEnd - rangeStart + 1));

                                    // Delete ranges from highest start to lowest to avoid index shift issues
                                    ranges.Sort((a, b) => b.start.CompareTo(a.start));

                                    foreach (var (start, count) in ranges)
                                    {
                                        // Debug draw deleted verts
                                        /*for (int i = 0; i < count; i++)
                                        {
                                            Debug.DrawRay((objectSetup.skinnedRendererReference == null ? Matrix4x4.identity : objectSetup.skinnedRendererReference.transform.localToWorldMatrix).MultiplyPoint(editedMesh.GetVertex(start + i)), Vector3.up * 0.05f, Color.Lerp(Color.red, Color.blue, test / 30f), 700f);
                                        }
                                        test += count;*/

                                        int deleteEndIndex = start + count - 1;

                                        // Perform mesh deletion
                                        editedMesh.DeleteVertexData(start, deleteEndIndex); 

                                        // Update every prepGroup (including deletionGroup) by removing entries inside range and shifting indices above range.
                                        foreach (var prepGroup in prepVertexGroups)
                                        {
                                            for (int i = prepGroup.EntryCount - 1; i >= 0; i--) 
                                            {
                                                int vIndex = prepGroup.GetEntryIndex(i);
                                                if (vIndex >= start && vIndex <= deleteEndIndex)
                                                {
                                                    // Remove entries that were deleted from the mesh
                                                    prepGroup.RemoveEntry(i);
                                                }
                                                else if (vIndex > deleteEndIndex)
                                                {
                                                    // Shift indices that come after the deleted block
                                                    prepGroup.SetEntryIndex(i, vIndex - count);
                                                }
                                            }
                                        }
                                    }
                                }
                            }

                            mainMesh = editedMesh.Finalize();

                            ResetMainMeshData();
                            createdPrepMesh = false;

                            CreatePrepVertexGroups();
                        }

                        #endregion

                        #region Create Prep Shapes

                        if (objectSetup.prepShapes != null && objectSetup.prepShapes.Length > 0)
                        {
                            if (mainWeld == null) mainWeld = MeshDataTools.WeldVertices(mainVertices);

                            var prepMesh = mainMesh;
                            if (!createdPrepMesh)
                            {
                                prepMesh = MeshUtils.DuplicateMesh(mainMesh);
                                prepMesh.name = mainMesh.name;
                                createdPrepMesh = true;
                            }

                            foreach (var prepTarget in objectSetup.prepShapes)
                            {
                                if (prepTarget.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                {
                                    blendShape.AddToMesh(prepMesh);
                                }
                            }

                            mainMesh = prepMesh;
                        }

                        #endregion

                        var rendererBoundsCenter = objectSetup.boundsCenter;
                        var rendererBoundsExtents = objectSetup.boundsExtents; 
                        var boundsCenter = rendererBoundsCenter;
                        var boundsExtents = rendererBoundsExtents;
                    
                        #region Apply Initial Offsets

                        if (objectSetup.applyInitialOffset)
                        {
                            Quaternion offsetRot = Quaternion.Euler(objectSetup.initialRotationOffset);
                            Mesh ApplyInitialOffsetToMesh(Mesh mesh)
                            {
                                if (mesh == null) return null;

                                var meshOut = MeshUtils.DuplicateMesh(mesh);
                                meshOut.name = mesh.name;

                                var verts = meshOut.vertices;
                                var norms = meshOut.normals;
                                var tans = meshOut.tangents;
                                var shaps = meshOut.GetBlendShapes();

                                for (int i = 0; i < meshOut.vertexCount; i++)
                                {
                                    verts[i] = (offsetRot * verts[i]) + objectSetup.initialOffset;
                                    if (i < norms.Length) norms[i] = offsetRot * norms[i];
                                    if (i < tans.Length) tans[i] = new float4(math.rotate(offsetRot, new float3(tans[i].x, tans[i].y, tans[i].z)), tans[i].w);

                                    for (int j = 0; j < shaps.Count; j++)
                                    {
                                        var shape = shaps[j];
                                        if (shape == null || shape.frames == null) continue;

                                        for (int k = 0; k < shape.frames.Length; k++)
                                        {
                                            var frame = shape.frames[k];

                                            frame.deltaVertices[i] = offsetRot * frame.deltaVertices[i];
                                            frame.deltaNormals[i] = offsetRot * frame.deltaNormals[i];
                                            frame.deltaTangents[i] = offsetRot * frame.deltaTangents[i];
                                        }
                                    }
                                }

                                meshOut.vertices = verts;
                                meshOut.normals = norms;
                                meshOut.tangents = tans;

                                meshOut.ClearBlendShapes();
                                foreach (var shape in shaps) shape.AddToMesh(meshOut);

                                meshOut.RecalculateBounds();
                                return meshOut;
                            }

                            mainMesh = ApplyInitialOffsetToMesh(mainMesh);
                            if (lodMeshes != null)
                            {
                                for (int l = 0; l < lodMeshes.Length; l++) lodMeshes[l] = ApplyInitialOffsetToMesh(lodMeshes[l]);
                            }

                            boundsCenter = (offsetRot * boundsCenter) + objectSetup.initialOffset;
                            boundsExtents = offsetRot * boundsExtents;
                        }

                        #endregion

                        Mesh surfaceTransferredMesh = null;
                        Mesh surfaceTransferredMeshIslands = null;
                        SurfaceDataTransferVertex[] surfaceDataTransferVertexData = null;
                        Dictionary<string, SurfaceDataTransferVertex[]> perShapeSurfaceDataTransferVertexData = null;

                        #region Transfer Surface Data

                        List<WeightedMesh> surfaceTransferBaseMeshes = new List<WeightedMesh>();
                        void AddSurfaceTransferBaseMesh(CustomizableCharacterMeshV2_DATA existingSetup, int baseMeshIndex, float transferWeight, NameFloat[] perShapeTransferWeights, Mesh baseMeshOverride)
                        {
                            Mesh surfaceTransferBaseMesh = baseMeshOverride != null ? baseMeshOverride : (existingSetup != null ? existingSetup.SerializedData.Mesh : (baseMeshIndex >= 0 ? meshObjects[baseMeshIndex].mainMesh : null));
                            if (surfaceTransferBaseMesh != null)
                            {
                                surfaceTransferBaseMeshes.Add(new WeightedMesh()
                                {
                                    mesh = surfaceTransferBaseMesh,
                                    baseMeshData = new BaseMeshData(surfaceTransferBaseMesh),
                                    weight = transferWeight,
                                    perShapeWeights = perShapeTransferWeights
                                });
                            }
                        }
                        if (objectSetup.surfaceTransferFromExistingSetup)
                        {
                            AddSurfaceTransferBaseMesh(objectSetup.existingSetup.data, IndexOfMeshObject(objectSetup.baseMeshGroup), 1f, null, objectSetup.existingSetup.baseMeshOverride);
                            if (objectSetup.additionalExistingSetups != null)
                            {
                                foreach (var existingSetup_ in objectSetup.additionalExistingSetups)
                                {
                                    AddSurfaceTransferBaseMesh(existingSetup_.setup.data, -1, existingSetup_.weight, existingSetup_.perShapeWeights, existingSetup_.setup.baseMeshOverride); 
                                }
                            }
                        } 
                        else
                        {
                            AddSurfaceTransferBaseMesh(null, IndexOfMeshObject(objectSetup.baseMeshGroup), 1f, null, null);
                        }

                        if (objectSetup.additionalBaseMeshGroups != null)
                        {
                            foreach (var additionalBaseMeshGroup in objectSetup.additionalBaseMeshGroups)
                            {
                                AddSurfaceTransferBaseMesh(null, IndexOfMeshObject(additionalBaseMeshGroup.baseMeshGroup), additionalBaseMeshGroup.weight, additionalBaseMeshGroup.perShapeWeights, null);
                            }
                        }               
                    
                        if (surfaceTransferBaseMeshes != null && surfaceTransferBaseMeshes.Count > 0)
                        {
                            float[] meshIslandRootVertexGroup = null;
                            float[] meshIslandBlendVertexGroup = null;

                            if (objectSetup.meshIslandRootsVertexGroup.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape_, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                            {
                                var vg = VertexGroup.ConvertToVertexGroup(blendShape_, true, string.Empty, 0.00001f);
                                meshIslandRootVertexGroup = vg.AsLinearWeightArray(mainMesh.vertexCount);
                            }
                            if (objectSetup.meshIslandBlendVertexGroup.TryGetBlendShape(objectSetup.name, mainMesh, out blendShape_, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                            {
                                var vg = VertexGroup.ConvertToVertexGroup(blendShape_, true, string.Empty, 0.00001f);
                                meshIslandBlendVertexGroup = vg.AsLinearWeightArray(mainMesh.vertexCount);
                            }

                            MorphUtils.TransferSurfaceDataBase defaultBaseData = surfaceTransferBaseMeshes[0];
                            MorphUtils.TransferSurfaceDataBase[] additionalBaseDatas = surfaceTransferBaseMeshes.Count > 1 ? new TransferSurfaceDataBase[surfaceTransferBaseMeshes.Count - 1] : null;
                            if (additionalBaseDatas != null) 
                            { 
                                for (int i = 1; i < surfaceTransferBaseMeshes.Count; i++) additionalBaseDatas[i - 1] = surfaceTransferBaseMeshes[i]; 
                            }

                            if (objectSetup.snapToBaseSurface)
                            {
                                Mesh SnapMeshToSurface(Mesh origMesh, bool createSnapShapes)
                                {
                                    var triangles = origMesh.triangles;
                                    var vertices = origMesh.vertices;
                                    var normals = origMesh.normals;
                                    var tangents = origMesh.tangents;
                                    if (tangents == null || tangents.Length <= 0) tangents = new Vector4[origMesh.vertexCount];
                                    var blendShapes = objectSetup.snapBlendShapes ? origMesh.GetBlendShapes() : null;
                                    var weld = MeshDataTools.WeldVertices(vertices);
                                    var openEdgeData = objectSetup.onlySnapOpenEdges ? MeshDataTools.GetOpenEdgeData(origMesh.vertexCount, triangles, weld) : null;

                                    var settings = new MorphUtils.TransferSurfaceDataSettings()
                                    {
                                        baseDataMain = defaultBaseData,
                                        baseDatas = additionalBaseDatas,

                                        treatAsMeshIslands = false,

                                        useUVsForBaseDataTransfers = objectSetup.useUVsForBaseDataTransfers,
                                        baseUV_transferChannel = objectSetup.baseUV_transferChannel,
                                        localUV_transferChannel = objectSetup.localUV_transferChannel,
                                        uvDistanceWeight = objectSetup.uvDistanceWeightForTransfers,
                                        positionDistanceWeight = objectSetup.positionDistanceWeightForTransfers,
                                        normalDotWeight = objectSetup.normalDotWeightForTransfers,
                                        triCoordinatesWeight = objectSetup.triCoordinatesWeightForTransfers,
                                        maxDistancePosition = objectSetup.maxPositionDistanceForTransfers,
                                        maxDistanceUV = objectSetup.maxUV_DistanceForTransfers
                                    };
                                
                                    var newVertices = origMesh.vertices;
                                    var newNormals = origMesh.normals;
                                    var newTangents = origMesh.tangents;

                                    var tempSurfaceDataTransferVertexData = new SurfaceDataTransferVertex[origMesh.vertexCount];
                                    if (perShapeSurfaceDataTransferVertexData == null) perShapeSurfaceDataTransferVertexData = new Dictionary<string, SurfaceDataTransferVertex[]>();
                                    perShapeSurfaceDataTransferVertexData.Clear();
                                    var surfaceTransferredMesh = MorphUtils.TransferSurfaceData(origMesh, true, settings, tempSurfaceDataTransferVertexData, perShapeSurfaceDataTransferVertexData);
                                    for(int i = 0; i < vertices.Length; i++)
                                    {
                                        var vertexWeld = weld[i];
                                        if ((objectSetup.onlySnapOpenEdges && !openEdgeData[i].IsOpenEdge()) || vertexWeld.firstIndex != i) continue;

                                        var transferData = tempSurfaceDataTransferVertexData[i];
                                        var baseData = settings.GetBaseData(transferData.closestMesh);

                                        Vector3 originalNormal = normals[i];
                                        Vector3 newNormal = (baseData.baseMeshNormals[transferData.closestIndex0] * transferData.closestWeight0)
                                            + (baseData.baseMeshNormals[transferData.closestIndex1] * transferData.closestWeight1)
                                            + (baseData.baseMeshNormals[transferData.closestIndex2] * transferData.closestWeight2);

                                        Vector3 originalPosition = vertices[i];
                                        Vector3 newPosition = (baseData.baseMeshVertices[transferData.closestIndex0] * transferData.closestWeight0) 
                                            + (baseData.baseMeshVertices[transferData.closestIndex1] * transferData.closestWeight1) 
                                            + (baseData.baseMeshVertices[transferData.closestIndex2] * transferData.closestWeight2);

                                        newPosition = newPosition - newNormal.normalized * objectSetup.snapSurfaceOffset;
                                        newVertices[i] = newPosition;

                                        newNormals[i] = Vector3.LerpUnclamped(originalNormal, newNormal, objectSetup.snapNormalsTransferWeight).normalized;

                                        foreach(var sibling in vertexWeld.indices)
                                        {
                                            newVertices[sibling] = newVertices[vertexWeld.firstIndex];
                                            newNormals[sibling] = newNormals[vertexWeld.firstIndex];
                                        }
                                    }

                                    createSnapShapes = createSnapShapes && objectSetup.snapShapesToCreate != null && objectSetup.snapShapesToCreate.Count > 0;
                                    var mainSurfaceDataTransferVertexData = createSnapShapes ? ((SurfaceDataTransferVertex[])tempSurfaceDataTransferVertexData.Clone()) : null;
                                    //var mainPerShapeSurfaceDataTransferVertexData = new Dictionary<string, SurfaceDataTransferVertex[]>(perShapeSurfaceDataTransferVertexData);

                                    if (blendShapes != null)
                                    {
                                        var shapeMesh = MeshUtils.DuplicateMesh(origMesh);
                                        shapeMesh.ClearBlendShapes();
                                        var tempVerts = shapeMesh.vertices;
                                        var tempNormals = shapeMesh.normals;
                                        foreach (var shape in blendShapes)
                                        {
                                            if (shape == null || shape.frames == null || (objectSetup.shapesToSnap != null && objectSetup.shapesToSnap.Count > 0 && !objectSetup.shapesToSnap.Contains(shape.name))) continue;

                                            float snapSurfaceOffsetOverride = objectSetup.GetSnapSurfaceOffsetForShape(shape.name);
                                            for (int f = 0; f < shape.frames.Length; f++)
                                            {
                                                var frame = shape.frames[f];

                                                var shapeVerts = (Vector3[])tempVerts.Clone();
                                                var shapeNormals = (Vector3[])tempNormals.Clone();

                                                for(int v = 0; v < tempVerts.Length; v++)
                                                {
                                                    shapeVerts[v] = tempVerts[v] + frame.deltaVertices[v];
                                                    shapeNormals[v] = tempNormals[v] + frame.deltaNormals[v];
                                                }

                                                shapeMesh.vertices = shapeVerts;
                                                shapeMesh.normals = shapeNormals;

                                                perShapeSurfaceDataTransferVertexData.Clear();
                                                MorphUtils.TransferSurfaceData(shapeMesh, false, settings, tempSurfaceDataTransferVertexData, perShapeSurfaceDataTransferVertexData);

                                                var tempSurfaceDataTransferVertexData_ = tempSurfaceDataTransferVertexData;
                                                if (!perShapeSurfaceDataTransferVertexData.TryGetValue(shape.name, out tempSurfaceDataTransferVertexData_)) tempSurfaceDataTransferVertexData_ = tempSurfaceDataTransferVertexData;
                                                for (int i = 0; i < tempVerts.Length; i++)
                                                {
                                                    if (objectSetup.onlySnapOpenEdges && !openEdgeData[i].IsOpenEdge()) continue;

                                                    var transferData = tempSurfaceDataTransferVertexData_[i];
                                                    var baseData = settings.GetBaseData(transferData.closestMesh);

                                                    Vector3 originalNormal = shapeNormals[i];
                                                    Vector3 newNormal = (baseData.baseMeshNormals[transferData.closestIndex0] * transferData.closestWeight0)
                                                        + (baseData.baseMeshNormals[transferData.closestIndex1] * transferData.closestWeight1)
                                                        + (baseData.baseMeshNormals[transferData.closestIndex2] * transferData.closestWeight2); 

                                                    Vector3 originalPosition = shapeVerts[i];
                                                    Vector3 newPosition = (baseData.baseMeshVertices[transferData.closestIndex0] * transferData.closestWeight0)
                                                        + (baseData.baseMeshVertices[transferData.closestIndex1] * transferData.closestWeight1)
                                                        + (baseData.baseMeshVertices[transferData.closestIndex2] * transferData.closestWeight2);

                                                    newPosition = newPosition - newNormal.normalized * snapSurfaceOffsetOverride;
                                                    shapeVerts[i] = newPosition;

                                                    shapeNormals[i] = Vector3.LerpUnclamped(originalNormal, newNormal, objectSetup.snapNormalsTransferWeight).normalized;
                                                }

                                                for (int v = 0; v < tempVerts.Length; v++)
                                                {
                                                    var vertexWeld = weld[v];
                                                    if (v != vertexWeld.firstIndex) continue;

                                                    frame.deltaVertices[v] = shapeVerts[v] - newVertices[v];
                                                    frame.deltaNormals[v] = shapeNormals[v] - newNormals[v];

                                                    foreach(var sibling in vertexWeld.indices)
                                                    {
                                                        frame.deltaVertices[sibling] = frame.deltaVertices[vertexWeld.firstIndex];
                                                        frame.deltaNormals[sibling] = frame.deltaNormals[vertexWeld.firstIndex];
                                                    }
                                                }

                                            }

                                        }
                                    }

                                    if (createSnapShapes)
                                    {
                                        if (blendShapes == null) blendShapes = origMesh.GetBlendShapes();

                                        var shapeMesh = MeshUtils.DuplicateMesh(origMesh);
                                        shapeMesh.ClearBlendShapes();

                                        foreach (var snapShapeCreator in objectSetup.snapShapesToCreate)
                                        {
                                            if (snapShapeCreator.localShapesToApply == null || snapShapeCreator.localShapesToApply.Length <= 0) continue;
                                            
                                            float snapSurfaceOffsetOverride = snapShapeCreator.overrideSnapSurfaceOffset ? snapShapeCreator.snapSurfaceOffsetOverride : objectSetup.snapSurfaceOffset;

                                            var shapeVerts = (Vector3[])vertices.Clone();
                                            var shapeNormals = (Vector3[])normals.Clone();
                                            var shapeTangents = (Vector4[])tangents.Clone();

                                            foreach (var shapeTarget in snapShapeCreator.localShapesToApply) // apply local shapes
                                            {
                                                if (!shapeTarget.TryGetBlendShape(objectSetup.name, origMesh, out var tempShape, vertices, normals, tangents, weld, null, nearestVertexUVChannel, null)) continue;

                                                tempShape.GetTransformedData(shapeVerts, shapeNormals, shapeTangents, shapeTarget.weight, out shapeVerts, out shapeNormals, out shapeTangents, false);
                                            }

                                            var tempSurfaceDataTransferVertexData_ = mainSurfaceDataTransferVertexData;
                                            if (snapShapeCreator.recalculateSurfaceTransfer)
                                            {
                                                /*var tempShapeVerts = (Vector3[])shapeVerts.Clone();
                                                var tempShapeNormals = (Vector3[])shapeNormals.Clone();

                                                for (int i = 0; i < vertices.Length; i++)
                                                {
                                                    var transferData = tempSurfaceDataTransferVertexData_[i];
                                                    var baseData = settings.GetBaseData(transferData.closestMesh);

                                                    Vector3 newNormal = tempShapeNormals[i];
                                                    Vector3 newPosition = tempShapeVerts[i];

                                                    foreach (var baseShapeTarget in snapShapeCreator.baseShapesToApply) // apply base shapes using initial surface transfer
                                                    {
                                                        if (!baseData.TryGetBlendShape(baseShapeTarget.name, out var baseBlendShape)) continue;

                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);

                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);
                                                    }

                                                    tempShapeNormals[i] = newNormal;
                                                    tempShapeVerts[i] = newPosition;
                                                }

                                                shapeMesh.vertices = tempShapeVerts;
                                                shapeMesh.normals = tempShapeNormals;

                                                var settingsCopy = settings.ApplyBlendShapesToBaseData(snapShapeCreator.baseShapesToApply); // apply base shapes to base datas
                                                for (int e = 0; e < settingsCopy.BaseDataCount; e++)
                                                {
                                                    var baseData = settingsCopy.GetBaseData(e);
                                                    baseData.shapeCostWeights = null;
                                                }*/

                                                shapeMesh.vertices = shapeVerts;
                                                shapeMesh.normals = shapeNormals;
                                                var settingsCopy = settings;

                                                MorphUtils.TransferSurfaceData(shapeMesh, false, settingsCopy, tempSurfaceDataTransferVertexData, null);  

                                                tempSurfaceDataTransferVertexData_ = tempSurfaceDataTransferVertexData; 
                                            }

                                            for (int i = 0; i < vertices.Length; i++)
                                            {
                                                var transferData = tempSurfaceDataTransferVertexData_[i];
                                                var baseData = settings.GetBaseData(transferData.closestMesh);

                                                if (!objectSetup.onlySnapOpenEdges || openEdgeData[i].IsOpenEdge())
                                                {
                                                    Vector3 originalNormal = shapeNormals[i];
                                                    Vector3 newNormal = (baseData.baseMeshNormals[transferData.closestIndex0] * transferData.closestWeight0)
                                                        + (baseData.baseMeshNormals[transferData.closestIndex1] * transferData.closestWeight1)
                                                        + (baseData.baseMeshNormals[transferData.closestIndex2] * transferData.closestWeight2);

                                                    Vector3 newPosition = (baseData.baseMeshVertices[transferData.closestIndex0] * transferData.closestWeight0)
                                                        + (baseData.baseMeshVertices[transferData.closestIndex1] * transferData.closestWeight1)
                                                        + (baseData.baseMeshVertices[transferData.closestIndex2] * transferData.closestWeight2);

                                                    Vector4 newTangent = shapeTangents[i];

                                                    foreach (var baseShapeTarget in snapShapeCreator.baseShapesToApply)
                                                    {
                                                        if (!baseData.TryGetBlendShape(baseShapeTarget.name, out var baseBlendShape)) continue;

                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);

                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);

                                                        newTangent += baseBlendShape.GetTransformedTangent(Vector4.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newTangent += baseBlendShape.GetTransformedTangent(Vector4.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newTangent += baseBlendShape.GetTransformedTangent(Vector4.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);
                                                    }

                                                    newPosition = newPosition - newNormal.normalized * snapSurfaceOffsetOverride;
                                                    shapeVerts[i] = newPosition;

                                                    shapeNormals[i] = Vector3.LerpUnclamped(originalNormal, newNormal, objectSetup.snapNormalsTransferWeight).normalized;

                                                    shapeTangents[i] = newTangent;
                                                }
                                                else
                                                {
                                                    Vector3 newNormal = shapeNormals[i];
                                                    Vector3 newPosition = shapeVerts[i];
                                                    Vector4 newTangent = shapeTangents[i];

                                                    foreach (var baseShapeTarget in snapShapeCreator.baseShapesToApply)
                                                    {
                                                        if (!baseData.TryGetBlendShape(baseShapeTarget.name, out var baseBlendShape)) continue;

                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newNormal += baseBlendShape.GetTransformedNormal(Vector3.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);

                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newPosition += baseBlendShape.GetTransformedVertex(Vector3.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);

                                                        newTangent += baseBlendShape.GetTransformedTangent(Vector4.zero, transferData.closestIndex0, baseShapeTarget.value, transferData.closestWeight0);
                                                        newTangent += baseBlendShape.GetTransformedTangent(Vector4.zero, transferData.closestIndex1, baseShapeTarget.value, transferData.closestWeight1);
                                                        newTangent += baseBlendShape.GetTransformedTangent(Vector4.zero, transferData.closestIndex2, baseShapeTarget.value, transferData.closestWeight2);
                                                    }

                                                    shapeNormals[i] = newNormal;
                                                    shapeVerts[i] = newPosition;
                                                    shapeTangents[i] = newTangent;
                                                }
                                            }

                                            for (int v = 0; v < vertices.Length; v++)
                                            {
                                                shapeTangents[v] = shapeTangents[v] - newTangents[v];

                                                var vertexWeld = weld[v];
                                                if (v != vertexWeld.firstIndex) continue;

                                                shapeVerts[v] = shapeVerts[v] - newVertices[v];
                                                shapeNormals[v] = shapeNormals[v] - newNormals[v];

                                                foreach (var sibling in vertexWeld.indices)
                                                {
                                                    shapeVerts[sibling] = shapeVerts[vertexWeld.firstIndex];
                                                    shapeNormals[sibling] = shapeNormals[vertexWeld.firstIndex];
                                                }
                                            }

                                            var newBlendShape = new BlendShape(snapShapeCreator.name);
                                            newBlendShape.AddFrame(snapShapeCreator.finalFrameWeight <= 0f ? 1f : snapShapeCreator.finalFrameWeight, shapeVerts, shapeNormals, shapeTangents);
                                            blendShapes.Add(newBlendShape);
                                        }
                                    }

                                    var newMesh = MeshUtils.DuplicateMesh(origMesh);
                                    newMesh.name = origMesh.name;

                                    newMesh.vertices = newVertices;
                                    newMesh.normals = newNormals;
                                    if (blendShapes != null)
                                    {
                                        newMesh.ClearBlendShapes();
                                        foreach(var shape in blendShapes) shape.AddToMesh(newMesh);
                                    }

                                    return newMesh;
                                }

                                mainMesh = SnapMeshToSurface(mainMesh, true);
                                if (lodMeshes != null)
                                {
                                    for(int i = 0; i < lodMeshes.Length; i++) lodMeshes[i] = SnapMeshToSurface(lodMeshes[i], false);
                                }
                            }
                        
                            if (objectSetup.allowSurfaceDataTransfer)
                            {
                                surfaceDataTransferVertexData = new SurfaceDataTransferVertex[mainMesh.vertexCount];
                                if (perShapeSurfaceDataTransferVertexData == null) perShapeSurfaceDataTransferVertexData = new Dictionary<string, SurfaceDataTransferVertex[]>();
                                perShapeSurfaceDataTransferVertexData.Clear();

                                var settings = new MorphUtils.TransferSurfaceDataSettings()
                                {
                                    baseDataMain = defaultBaseData,
                                    baseDatas = additionalBaseDatas,

                                    treatAsMeshIslands = objectSetup.treatAsMeshIslands,
                                    meshIslandBlendWeights = meshIslandBlendVertexGroup,
                                    meshIslandRootWeights = meshIslandRootVertexGroup,

                                    transferNormals = objectSetup.transferNormals,
                                    transferNormalsWeight = objectSetup.transferNormalsWeight,

                                    transferBaseNormalsToShapes = objectSetup.transferBaseNormalsToShapes,

                                    transferVertexColors = objectSetup.transferVertexColors,

                                    transferBoneWeights = objectSetup.transferBoneWeights,

                                    transferUVs = objectSetup.transferUVs,
                                    preserveExistingUVData = objectSetup.preserveExistingUVData,
                                    uvTransferRange = objectSetup.uvTransferRange,
                                    uvChannelIndexTransferOffset = objectSetup.uvTransferOffset,

                                    transferBlendShapes = objectSetup.transferBlendShapes,
                                    preserveExistingBlendShapeData = objectSetup.preserveExistingBlendShapeData,

                                    useUVsForBaseDataTransfers = objectSetup.useUVsForBaseDataTransfers,
                                    baseUV_transferChannel = objectSetup.baseUV_transferChannel,
                                    localUV_transferChannel = objectSetup.localUV_transferChannel,
                                    uvDistanceWeight = objectSetup.uvDistanceWeightForTransfers,
                                    positionDistanceWeight = objectSetup.positionDistanceWeightForTransfers,
                                    normalDotWeight = objectSetup.normalDotWeightForTransfers,
                                    triCoordinatesWeight = objectSetup.triCoordinatesWeightForTransfers,
                                    maxDistancePosition = objectSetup.maxPositionDistanceForTransfers,
                                    maxDistanceUV = objectSetup.maxUV_DistanceForTransfers,

                                    shapesToApplyBeforeTransfer = objectSetup.shapesToApplyBeforeTransfer
                                };

                                if (objectSetup.treatAsMeshIslands)
                                {
                                    mainMesh = surfaceTransferredMeshIslands = MorphUtils.TransferSurfaceData(mainMesh, true, settings, surfaceDataTransferVertexData, perShapeSurfaceDataTransferVertexData); 
                                }
                                else
                                {
                                    mainMesh = surfaceTransferredMesh = MorphUtils.TransferSurfaceData(mainMesh, true, settings, surfaceDataTransferVertexData, perShapeSurfaceDataTransferVertexData);
                                }

                                if (!string.IsNullOrWhiteSpace(objectSetup.vertexMaskInstanceParent))
                                {
                                    var maskIndexUVs = mainMesh.GetUVsByChannelAsListV4((int)vertexMaskSourceIndexUVChannel);
                                    if (maskIndexUVs == null || maskIndexUVs.Count < mainMesh.vertexCount)
                                    {
                                        maskIndexUVs = new List<Vector4>();
                                        for (int v = 0; v < mainMesh.vertexCount; v++) maskIndexUVs.Add(Vector4.zero);
                                    }

                                    for (int v = 0; v < surfaceDataTransferVertexData.Length && v < maskIndexUVs.Count; v++)
                                    {
                                        var transferData = surfaceDataTransferVertexData[v];
                                        int sourceIndex = transferData.closestIndex0;
                                        float sourceWeight = transferData.closestWeight0;
                                        if (transferData.closestWeight1 > sourceWeight) { sourceIndex = transferData.closestIndex1; sourceWeight = transferData.closestWeight1; }
                                        if (transferData.closestWeight2 > sourceWeight) { sourceIndex = transferData.closestIndex2; }
                                        if (transferData.closestMesh != 0) sourceIndex = 0;

                                        maskIndexUVs[v] = MorphUtils.StoreIndexInUV(vertexMaskSourceIndexElement, maskIndexUVs[v], sourceIndex);
                                    }

                                    mainMesh.SetUVs((int)vertexMaskSourceIndexUVChannel, maskIndexUVs);
                                }

                            }
                        }

                        #endregion

                        if (objectSetup.createTransferDebugObject && objectSetup.skinnedRendererReference != null) 
                        {
                            var debugRenderer = GameObject.Instantiate(objectSetup.skinnedRendererReference);
                            debugRenderer.sharedMesh = MeshUtils.DuplicateMesh(mainMesh);
                        }

                        if (objectSetup.postTransferMainMeshEdits != null && objectSetup.postTransferMainMeshEdits.Length > 0)
                        {
                            string meshName = mainMesh.name;
                            mainMesh = MeshUtils.DuplicateMesh(mainMesh);
                            mainMesh.name = meshName;
                            foreach (var edit in objectSetup.postTransferMainMeshEdits)
                            {
                                mainMesh = edit.Apply(mainMesh, false);
                            }
                        }

                        #region Combine Meshes Late

                        if (CombineMeshes(objectSetup.meshesToCombineLate))
                        {
                            CreatePrepVertexGroups();
                        }

                        #endregion

                        #region Merge Seams

                        if (baseMeshIndex >= 0)
                        {

                            seamShapes.Clear();
                            if (!string.IsNullOrWhiteSpace(objectSetup.seamShape))
                            {
                                mainMesh = MergeMeshSeam(mainMesh, meshObjects[baseMeshIndex].mainMesh, objectSetup.seamShape, objectSetup.seamMergeMethod, out var seamShape, true, true, objectSetup.mergeSeamTangents, objectSetup.mergeSeamUVs, nonSeamMergableBlendShapes);
                                seamShapes.Add(seamShape);

                                for (int b = 0; b < lodMeshes.Length; b++)
                                {
                                    if (b >= meshObjects[baseMeshIndex].lods.Length) continue; // base mesh doesn't have the same amount of lods

                                    lodMeshes[b] = MergeMeshSeam(lodMeshes[b], meshObjects[baseMeshIndex].lods[b].mesh, objectSetup.seamShape, objectSetup.seamMergeMethod, out seamShape, true, true, objectSetup.mergeSeamTangents, objectSetup.mergeSeamUVs, nonSeamMergableBlendShapes);
                                    seamShapes.Add(seamShape);
                                }
                            }

                        }
                    
                        #endregion

                        #region Solidify

                        if (objectSetup.solidifyThickness > 0.00001f)
                        {
                            var solidifiedMesh = MeshDataTools.Solidify(mainMesh, objectSetup.solidifyThickness, 0f, true, true);
                            solidifiedMesh.name = mainMesh.name;
                            mainMesh = solidifiedMesh;
                            Debug.Log($"SOLIDIFIED: {objectSetup.name} : {objectSetup.solidifyThickness} : {solidifiedMesh.name} :: {solidifiedMesh.GetType().FullName}");
                        }

                        #endregion

                        mainVertices = mainMesh.vertices;
                        mainNormals = mainMesh.normals;
                        mainTangents = mainMesh.tangents;

                        mainWeld = MeshDataTools.WeldVertices(mainVertices);

                        var emptyVertices = new Vector3[mainMesh.vertexCount];
                        var emptyNormals = new Vector3[mainMesh.vertexCount];
                        var emptyTangents = new Vector3[mainMesh.vertexCount];

                        #region Bindpose

                        /*if (objectSetup.avatar != null)
                        {
                            if (bones != null)
                            {
                                for(int originalBoneIndex = 0; originalBoneIndex < bones.Length; originalBoneIndex++)
                                {
                                    var bone = bones[originalBoneIndex];
                                    var boneIndex = objectSetup.avatar.GetBoneIndex(bone.name);
                                    if (boneIndex >= 0) tempIndexRemapper[originalBoneIndex] = boneIndex;
                                }
                            }
                        }*/

                        tempMatrices.Clear();
                        var origBindPose = mainMesh.bindposes;
                        // bone weights transferred from the base meshes use the base bone order, so the base bindposes must take priority over any the local mesh was exported with
                        bool preferBaseBindPose = objectSetup.transferBoneWeights && surfaceTransferBaseMeshes != null && surfaceTransferBaseMeshes.Count > 0;
                        if (preferBaseBindPose) origBindPose = null;
                        if ((origBindPose == null || origBindPose.Length <= 0) && surfaceTransferBaseMeshes != null)
                        {
                            foreach(var baseMesh in surfaceTransferBaseMeshes)
                            {
                                if (baseMesh.mesh == null) continue;

                                origBindPose = baseMesh.mesh.bindposes;
                                if (origBindPose != null && origBindPose.Length > 0) break;
                            }
                        }
                        if ((origBindPose == null || origBindPose.Length <= 0) && (objectSetup.skinnedRendererReference != null && objectSetup.skinnedRendererReference.sharedMesh != null)) origBindPose = objectSetup.skinnedRendererReference.sharedMesh.bindposes;
                        if (preferBaseBindPose && (origBindPose == null || origBindPose.Length <= 0)) origBindPose = mainMesh.bindposes;
                        /*if (objectSetup.skinnedRendererReference == null || objectSetup.avatar == null)
                        {
                            tempMatrices.AddRange(origBindPose);
                        }
                        else
                        {
                            for (int i = 0; i < objectSetup.avatar.SkinnedBonesCount; i++) tempMatrices.Add(Matrix4x4.identity);

                            var originalBindPoses = origBindPose;
                            foreach(var entry in tempIndexRemapper)
                            {
                                if (entry.Value >= tempMatrices.Count || entry.Key >= originalBindPoses.Length) continue;
                                tempMatrices[entry.Value] = originalBindPoses[entry.Key];
                            }
                        }*/

                        #endregion

                        #region Extract Bone Weights

                        var mainBoneWeights = new BoneWeight8[mainVertices.Length];

                        try
                        {
                            using (var tempBoneWeights = new NativeArray<BoneWeight1>(mainMesh.GetAllBoneWeights(), Allocator.Persistent))
                            {
                                using (var tempBoneCounts = new NativeArray<byte>(mainMesh.GetBonesPerVertex(), Allocator.Persistent))
                                {

                                    if (tempBoneCounts.Length >= mainBoneWeights.Length)
                                    {
                                        int boneWeightIndex = 0;
                                        for (int b = 0; b < mainBoneWeights.Length; b++)
                                        {
                                            var count = tempBoneCounts[b];
                                            BoneWeight8 bw = new BoneWeight8();
                                            for (int i = 0; i < count; i++)
                                            {
                                                if (i < 8)
                                                {
                                                    var sourceBW = tempBoneWeights[boneWeightIndex];
                                                    if (tempIndexRemapper.Count > 0)
                                                    {
                                                        if (tempIndexRemapper.TryGetValue(sourceBW.boneIndex, out int newBoneIndex))
                                                        {
                                                            sourceBW.boneIndex = newBoneIndex;
                                                        }
                                                        else
                                                        {
                                                            sourceBW.boneIndex = 0;
                                                        }
                                                    }
                                                    bw = bw.Modify(i, sourceBW.boneIndex, sourceBW.weight);
                                                }

                                                boneWeightIndex++;
                                            }

                                            mainBoneWeights[b] = bw;
                                        }
                                    }
                                    else
                                    {
                                        Debug.LogWarning($"Bone count array length did not match vertex count for {objectSetup.name}");
                                        for (int b = 0; b < mainBoneWeights.Length; b++)
                                        {
                                            BoneWeight8 bw = new BoneWeight8();
                                            bw.boneWeight0 = 1f;
                                            mainBoneWeights[b] = bw;
                                        }
                                    }
                                }
                            }
                        } 
                        catch(Exception ex)
                        {
                            Debug.LogException(ex);
                        }

                        #endregion

                        if (objectSetup.createTransferDebugObject && objectSetup.skinnedRendererReference != null)
                        {
                            var debugRenderer = GameObject.Instantiate(objectSetup.skinnedRendererReference);
                            debugRenderer.sharedMesh = MeshUtils.DuplicateMesh(mainMesh);
                            debugRenderer.name = "PRE-MESH SHAPE EXTRACT";
                        }

                        #region Create Mesh Shapes

                        if (auxiliaryShapes != null)
                        {
                            foreach (var auxiliaryShape in auxiliaryShapes)
                            {
                                if (auxiliaryShape.targets == null || auxiliaryShape.targets.Length <= 0) continue;

                                tempBlendShapeTargets.Clear();
                                tempBlendShapeTargets.AddRange(auxiliaryShape.targets);
                                tempBlendShapeTargets.Sort(MorphUtils.CompareBlendShapeTargetsByWeight);

                                bool isEmpty = true;
                                tempBlendShapes.Clear();
                                foreach (var shape in tempBlendShapeTargets)
                                {
                                    if (shape.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, finalMeshShapes, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                    {
                                        if (shape.weight > 0f) blendShape.RemapFrameWeights(shape.weight);
                                        tempBlendShapes.Add(blendShape);
                                        isEmpty = false;
                                    }
                                    else
                                    {
                                        blendShape = new BlendShape(shape.targetName);
                                        blendShape.AddFrame(shape.weight, emptyVertices, emptyNormals, emptyTangents);
                                        tempBlendShapes.Add(blendShape);
                                    }
                                }

                                if (!isEmpty)
                                {
                                    var finalShape = MeshShape.CreateFromBlendShapes(auxiliaryShape.name, tempBlendShapes, true);
                                    finalMeshShapes.Add(finalShape);
                                } 
                                else
                                {
                                    Debug.LogWarning($"Skipped adding empty auxiliary shape {auxiliaryShape.name} to {objectSetup.name}");
                                }
                            }
                        }

                        if (serializedDataSkinned != null) serializedDataSkinned.standaloneShapes = indicesDefault;
                        if (serializedDataV2 != null) serializedDataV2.standaloneShapes = indicesDefault;
                        if (standaloneShapes != null)
                        {
                            int rangeStartIndex = finalMeshShapes.Count;
                            foreach (var standaloneShape in standaloneShapes)
                            {
                                if (standaloneShape.targets == null || standaloneShape.targets.Length <= 0) continue;

                                tempBlendShapeTargets.Clear();
                                tempBlendShapeTargets.AddRange(standaloneShape.targets);
                                tempBlendShapeTargets.Sort(MorphUtils.CompareBlendShapeTargetsByWeight);

                                bool isEmpty = true;
                                tempBlendShapes.Clear();
                                foreach (var shape in tempBlendShapeTargets)
                                {
                                    Debug.Log($"Processing standalone shape '{shape.targetName}' for mesh '{objectSetup.name}'...");
                                    if (shape.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, finalMeshShapes, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                    {
                                        Debug.Log($" - Successfully extracted blend shape '{blendShape.name}' for standalone shape.");
                                        if (shape.weight > 0f) blendShape.RemapFrameWeights(shape.weight);
                                        tempBlendShapes.Add(blendShape);
                                        isEmpty = false;
                                    }
                                    else
                                    {
                                        Debug.Log($" - Created empty blend shape '{shape.targetName}' for standalone shape."); 
                                        blendShape = new BlendShape(shape.targetName);
                                        blendShape.AddFrame(shape.weight, emptyVertices, emptyNormals, emptyTangents);
                                        tempBlendShapes.Add(blendShape);
                                    }
                                }

                                if (!isEmpty || standaloneShape.mandatory)
                                {
                                    var finalShape = MeshShape.CreateFromBlendShapes(standaloneShape.name, tempBlendShapes, true);
                                    finalShape.animatable = standaloneShape.animatable;
                                    finalMeshShapes.Add(finalShape);
                                }
                                else
                                {
                                    Debug.LogWarning($"Skipped adding empty standalone shape {standaloneShape.name} to {objectSetup.name}");
                                }
                            }

                            if (serializedDataSkinned != null) serializedDataSkinned.standaloneShapes = new Vector2Int(rangeStartIndex, finalMeshShapes.Count - 1);
                            if (serializedDataV2 != null) serializedDataV2.standaloneShapes = new Vector2Int(rangeStartIndex, finalMeshShapes.Count - 1);
                        }

                        if (massShapes != null)
                        {
                            tempBlendShapeTargets.Clear();
                            tempBlendShapeTargets.AddRange(massShapes);
                            tempBlendShapeTargets.Sort(MorphUtils.CompareBlendShapeTargetsByWeight);

                            tempBlendShapes.Clear();
                            foreach (var shape in tempBlendShapeTargets)
                            {
                                Debug.Log($"Processing mass shape '{shape.targetName}' for mesh '{objectSetup.name}'...");
                                if (shape.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, finalMeshShapes, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                {
                                    Debug.Log($" - Successfully extracted blend shape '{blendShape.name}' for mass shape.");
                                    if (shape.weight > 0f) blendShape.RemapFrameWeights(shape.weight);
                                    tempBlendShapes.Add(blendShape);
                                } 
                                else
                                {
                                    Debug.Log($" - Created empty blend shape '{shape.targetName}' for mass shape.");  
                                    blendShape = new BlendShape(shape.targetName);
                                    blendShape.AddFrame(shape.weight, emptyVertices, emptyNormals, emptyTangents);
                                    tempBlendShapes.Add(blendShape);
                                }
                            }

                            var massShape = MeshShape.CreateFromBlendShapes(massShapeName, tempBlendShapes, true);
                            if (serializedDataSkinned != null) serializedDataSkinned.massShape = finalMeshShapes.Count;
                            if (serializedDataV2 != null) serializedDataV2.massShape = finalMeshShapes.Count;
                            finalMeshShapes.Add(massShape);

                            if (prepVertexGroupMuscleMasks != null)
                            {
                                foreach(var mask in prepVertexGroupMuscleMasks)
                                {
                                    if (TryFindPrepVertexGroup(mask, out var prepVertexGroup))
                                    {
                                        foreach(var frame in massShape.frames)
                                        {
                                            for(int i = 0; i < prepVertexGroup.EntryCount; i++)
                                            {
                                                prepVertexGroup.GetEntry(i, out var vertexIndex, out var weight);
                                                frame.deltas[vertexIndex] = frame.deltas[vertexIndex] * weight;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        if (flexShapes != null)
                        {
                            tempBlendShapeTargets.Clear();
                            tempBlendShapeTargets.AddRange(flexShapes);
                            tempBlendShapeTargets.Sort(MorphUtils.CompareBlendShapeTargetsByWeight);

                            tempBlendShapes.Clear();
                            foreach (var shape in tempBlendShapeTargets)
                            {
                                if (shape.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, finalMeshShapes, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                {
                                    if (shape.weight > 0f) blendShape.RemapFrameWeights(shape.weight);
                                    tempBlendShapes.Add(blendShape);
                                }
                                else
                                {
                                    Debug.LogWarning($"Skipped adding empty flex shape {shape.targetName} to {objectSetup.name}");
                                }
                            }

                            var flexShape = MeshShape.CreateFromBlendShapes(flexShapeName, tempBlendShapes, true);
                            if (serializedDataSkinned != null) serializedDataSkinned.flexShape = finalMeshShapes.Count;
                            if (serializedDataV2 != null) serializedDataV2.flexShape = finalMeshShapes.Count;
                            finalMeshShapes.Add(flexShape);

                            if (prepVertexGroupMuscleMasks != null)
                            {
                                foreach (var mask in prepVertexGroupMuscleMasks)
                                {
                                    if (TryFindPrepVertexGroup(mask, out var prepVertexGroup))
                                    {
                                        foreach (var frame in flexShape.frames)
                                        {
                                            for (int i = 0; i < prepVertexGroup.EntryCount; i++)
                                            {
                                                prepVertexGroup.GetEntry(i, out var vertexIndex, out var weight);
                                                frame.deltas[vertexIndex] = frame.deltas[vertexIndex] * weight;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        if (fatShapes != null)
                        {
                            tempBlendShapeTargets.Clear();
                            tempBlendShapeTargets.AddRange(fatShapes);
                            tempBlendShapeTargets.Sort(MorphUtils.CompareBlendShapeTargetsByWeight);

                            tempBlendShapes.Clear();
                            foreach (var shape in tempBlendShapeTargets)
                            {
                                if (shape.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, finalMeshShapes, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                {
                                    if (shape.weight > 0f) blendShape.RemapFrameWeights(shape.weight);
                                    tempBlendShapes.Add(blendShape);
                                }
                                else
                                {
                                    Debug.LogWarning($"Skipped adding empty fat shape {shape.targetName} to {objectSetup.name}");
                                }
                            }

                            var fatShape = MeshShape.CreateFromBlendShapes(fatShapeName, tempBlendShapes, true);
                            if (serializedDataSkinned != null) serializedDataSkinned.fatShape = finalMeshShapes.Count;
                            if (serializedDataV2 != null) serializedDataV2.fatShape = finalMeshShapes.Count;
                            finalMeshShapes.Add(fatShape);

                            if (prepVertexGroupFatMasks != null)
                            {
                                foreach (var mask in prepVertexGroupFatMasks)
                                {
                                    if (TryFindPrepVertexGroup(mask, out var prepVertexGroup))
                                    {
                                        foreach (var frame in fatShape.frames)
                                        {
                                            for (int i = 0; i < prepVertexGroup.EntryCount; i++)
                                            {
                                                prepVertexGroup.GetEntry(i, out var vertexIndex, out var weight);
                                                frame.deltas[vertexIndex] = frame.deltas[vertexIndex] * weight;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        if (fatMuscleBlendShapes != null)
                        {
                            tempBlendShapeTargets.Clear();
                            tempBlendShapeTargets.AddRange(fatMuscleBlendShapes);
                            tempBlendShapeTargets.Sort(MorphUtils.CompareBlendShapeTargetsByWeight);

                            tempBlendShapes.Clear();
                            foreach (var shape in tempBlendShapeTargets)
                            {
                                if (shape.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, finalMeshShapes, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                {
                                    if (shape.weight > 0f) blendShape.RemapFrameWeights(shape.weight);
                                    tempBlendShapes.Add(blendShape);
                                }
                                else
                                {
                                    Debug.LogWarning($"Skipped adding empty fat muscle shape {shape.targetName} to {objectSetup.name}");
                                }
                            }

                            var fatMuscleBlendShape = MeshShape.CreateFromBlendShapes(fatMuscleBlendShapeName, tempBlendShapes, true);
                            if (serializedDataSkinned != null) serializedDataSkinned.fatMuscleBlendShape = finalMeshShapes.Count;
                            if (serializedDataV2 != null) serializedDataV2.fatMuscleBlendShape = finalMeshShapes.Count;
                            finalMeshShapes.Add(fatMuscleBlendShape);

                            if (prepVertexGroupFatMasks != null)
                            {
                                foreach (var mask in prepVertexGroupFatMasks)
                                {
                                    if (TryFindPrepVertexGroup(mask, out var prepVertexGroup))
                                    {
                                        foreach (var frame in fatMuscleBlendShape.frames)
                                        {
                                            for (int i = 0; i < prepVertexGroup.EntryCount; i++)
                                            {
                                                prepVertexGroup.GetEntry(i, out var vertexIndex, out var weight);
                                                frame.deltas[vertexIndex] = frame.deltas[vertexIndex] * weight;
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        if (variationShapes != null)
                        {
                            tempBlendShapeTargets.Clear();
                            tempBlendShapeTargets.AddRange(variationShapes);
                            tempBlendShapeTargets.Sort(MorphUtils.CompareBlendShapeTargetsByWeight);

                            int startIndex = finalMeshShapes.Count;
                            foreach (var shape in tempBlendShapeTargets)
                            {
                                if (shape.TryGetBlendShape(objectSetup.name, mainMesh, out var blendShape, finalMeshShapes, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                {
                                    var variationShape = MeshShape.CreateFromBlendShape(blendShape);
                                    finalMeshShapes.Add(variationShape);

                                    if (prepVertexGroupVariationMasks != null)
                                    {
                                        foreach (var mask in prepVertexGroupVariationMasks)
                                        {
                                            if (TryFindPrepVertexGroup(mask, out var prepVertexGroup))
                                            {
                                                foreach (var frame in variationShape.frames)
                                                {
                                                    for (int i = 0; i < prepVertexGroup.EntryCount; i++)
                                                    {
                                                        prepVertexGroup.GetEntry(i, out var vertexIndex, out var weight);
                                                        frame.deltas[vertexIndex] = frame.deltas[vertexIndex] * weight;
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    Debug.Log($" - Created empty blend shape '{shape.targetName}' for variation shape.");
                                    blendShape = new BlendShape(shape.targetName);
                                    blendShape.AddFrame(shape.weight, emptyVertices, emptyNormals, emptyTangents);
                                    var variationShape = MeshShape.CreateFromBlendShape(blendShape);
                                    finalMeshShapes.Add(variationShape);
                                }
                            }

                            if (serializedDataSkinned != null) serializedDataSkinned.variationShapes = new Vector2Int(startIndex, finalMeshShapes.Count - 1);
                            if (serializedDataV2 != null) serializedDataV2.variationShapes = new Vector2Int(startIndex, finalMeshShapes.Count - 1);
                        }

                        #endregion

                        #region Merge Mesh Shapes At Seam

                        if (baseMeshIndex >= 0 && baseMeshIndex < objectIndex && seamShapes.Count > 0)
                        {
                            var baseData = outputDatas[baseMeshIndex];

                            if (baseData is CustomizableCharacterMeshV2_DATA baseDataV2)
                            {
                                tempMeshShapes.Clear();
                                baseDataV2.SerializedData.GetShapes(tempMeshShapes);
                                MergeMeshShapesAtSeam(mainMesh, baseDataV2.SerializedData.Mesh, seamShapes[0], finalMeshShapes, tempMeshShapes, nonSeamMergableBlendShapes);
                            }
                        }

                        #endregion

                        #region Create Vertex Color Deltas

                        if (objectSetup.vertexColorDeltas != null)
                        {

                            tempVertexColorDeltas.Clear();

                            foreach (var delta in objectSetup.vertexColorDeltas)
                            {
                                if (delta.targetMesh == null || delta.targetChannels == RGBAChannel.None) continue;

                                if (delta.TryGet(mainMesh, out var deltaObj, mainColors, mainTris, nearestVertexUVChannel, mainNearestVertexIndexUVs))
                                {
                                    tempVertexColorDeltas.Add(deltaObj);
                                }
                            }

                            if (serializedDataV2 != null) serializedDataV2.vertexColorDeltas = tempVertexColorDeltas.ToArray();
                            tempVertexColorDeltas.Clear();
                        }
                 
                        #endregion

                        #region Merge Vertex Color Deltas At Seam

                        if (baseMeshIndex >= 0 && baseMeshIndex < objectIndex && seamShapes.Count > 0)
                        {
                            var baseData = outputDatas[baseMeshIndex];

                            if (baseData is CustomizableCharacterMeshV2_DATA baseDataV2)
                            {
                                tempVertexColorDeltas.Clear();
                                baseDataV2.SerializedData.GetVertexColorDeltas(tempVertexColorDeltas);
                                MergeVertexColorDeltasAtSeam(mainMesh, meshObjects[baseMeshIndex].mainMesh, seamShapes[0], serializedDataV2.vertexColorDeltas, tempVertexColorDeltas, nonSeamMergableVertexColorDeltas);
                            }
                        }

                        #endregion

                        if (objectSetup.createTransferDebugObject && objectSetup.skinnedRendererReference != null)
                        {
                            var debugRenderer = GameObject.Instantiate(objectSetup.skinnedRendererReference);
                            debugRenderer.sharedMesh = MeshUtils.DuplicateMesh(mainMesh);
                            debugRenderer.name = "PRE-VGROUP EXTRACT";
                        }

                        bool[] leftRightFlags = new bool[mainMesh.vertexCount];
                        var baseVertices = mainMesh.vertices;
                        /*var mainUV = mainMesh.uv;
                        if (mainUV != null && mainUV.Length > 0)
                        {
                            for (int i = 0; i < mainUV.Length; i++) leftRightFlags[i] = mainUV[i].x < 0.5f;
                        }*/
                        for (int i = 0; i < baseVertices.Length; i++) leftRightFlags[i] = baseVertices[i].x > 0f;

                        #region Extract Main Vertex Groups

                        if (standaloneVertexGroups != null)
                        {
                            MorphUtils.ExtractVertexGroups(mainMesh, standaloneVertexGroups, false, finalVertexGroups, objectSetup.name, normalizeVertexGroups, 0.00001f, defaultVertexGroupMaxWeight, true, mainVertices, mainNormals, mainTangents, mainWeld);
                            int vGroupCount = finalVertexGroups.Count; 
                            
                            for(int i = 0; i < vGroupCount; i++)
                            {
                                var vg = finalVertexGroups[i];

                                if (vg.name.EndsWith(splitTag))
                                {
                                    var vgName = vg.name.Replace(splitTag, string.Empty);

                                    vg.name = vgName + leftTag;
                                    var vg_right = new VertexGroup(vgName + rightTag);
                                    vg_right.Copy(vg);

                                    for (int j = 0; j < vg.EntryCount; j++)
                                    {
                                        vg.GetEntry(j, out int vIndex, out float weight);
                                        var xPos = baseVertices[i].x;
                                        float midBlend = 1f - Mathf.Min(1f, Mathf.Abs(xPos / 0.001f)); 
                                        bool isRight = xPos > 0f;

                                        float halfWeight = weight * 0.5f;
                                        float midWeight = (midBlend * halfWeight);
                                        float sideWeight = (weight - midWeight);
                                        vg.SetEntry(j, vIndex, isRight ? midWeight : sideWeight);
                                        vg_right.SetEntry(j, vIndex, isRight ? sideWeight : midWeight); 
                                    }

                                    finalVertexGroups.Add(vg_right);
                                }
                            }
                        }

                        int standaloneIndicesEnd = finalVertexGroups.Count - 1;

                        Vector2Int muscleGroupIndices = indicesDefault;
                        muscleGroupIndices.x = finalVertexGroups.Count;
                        if (muscleGroups != null)
                        {
                            tempBlendShapeTargets.Clear();
                            foreach(var group in muscleGroups)
                            {
                                if (group.isComposite) continue;

                                var target = group.initialShapeTarget;
                                target.animatable = target.animatable || group.animatable;
                                if (string.IsNullOrWhiteSpace(target.newName)) target.newName = group.name;
                                tempBlendShapeTargets.Add(target);
                            }

                            MorphUtils.ExtractVertexGroups(mainMesh, tempBlendShapeTargets, true, finalVertexGroups, objectSetup.name, false, 0.00001f, 0f, false, mainVertices, mainNormals, mainTangents, mainWeld);
                            muscleGroupIndices.y = finalVertexGroups.Count - 1;
                        }

                        Vector2Int fatGroupIndices = indicesDefault;
                        fatGroupIndices.x = finalVertexGroups.Count;
                        if (fatGroups != null)
                        {
                            tempBlendShapeTargets.Clear();
                            foreach (var group in fatGroups)
                            {
                                if (group.isComposite) continue;

                                var target = group.initialShapeTarget;
                                if (string.IsNullOrWhiteSpace(target.newName)) target.newName = group.name;
                                tempBlendShapeTargets.Add(target);
                            }

                            MorphUtils.ExtractVertexGroups(mainMesh, tempBlendShapeTargets, true, finalVertexGroups, objectSetup.name, false, 0.00001f, 0f, false, mainVertices, mainNormals, mainTangents, mainWeld);
                            fatGroupIndices.y = finalVertexGroups.Count - 1;
                        }

                        Vector2Int variationGroupIndices = indicesDefault;
                        variationGroupIndices.x = finalVertexGroups.Count;
                        if (variationGroups != null)
                        {
                            tempBlendShapeTargets.Clear();
                            foreach (var group in variationGroups)
                            {
                                if (group.isComposite) continue;

                                var target = group.initialShapeTarget;
                                if (string.IsNullOrWhiteSpace(target.newName)) target.newName = group.name;
                                tempBlendShapeTargets.Add(target);
                            }

                            MorphUtils.ExtractVertexGroups(mainMesh, tempBlendShapeTargets, true, finalVertexGroups, objectSetup.name, false, 0.00001f, 0f, false, mainVertices, mainNormals, mainTangents, mainWeld);
                            variationGroupIndices.y = finalVertexGroups.Count - 1;
                        }

                        #endregion

                        bool hasMuscleGroups = muscleGroupIndices.x <= muscleGroupIndices.y;
                        bool hasFatGroups = fatGroupIndices.x <= fatGroupIndices.y;
                        bool hasVariationGroups = variationGroupIndices.x <= variationGroupIndices.y; 

                        #region Create And Insert Composite Vertex Groups

                        tempVertexGroups.Clear();

                        Vector2Int compositeStandaloneGroupIndices = indicesDefault;
                        if (compositeVertexGroups != null)
                        {
                            compositeStandaloneGroupIndices.x = tempVertexGroups.Count;
                            MorphUtils.CreateCompositeVertexGroups(compositeVertexGroups, finalVertexGroups, tempVertexGroups, defaultVertexGroupMaxWeight);
                            compositeStandaloneGroupIndices.y = tempVertexGroups.Count - 1;
                        }

                        Vector2Int compositeMuscleGroupIndices = indicesDefault;
                        if (muscleGroups != null)
                        {
                            tempCompositeGroups.Clear();
                            foreach (var group in muscleGroups)
                            {
                                if (!group.isComposite) continue;

                                var composite = group.composite;
                                if (string.IsNullOrWhiteSpace(composite.name)) composite.name = group.name;
                                tempCompositeGroups.Add(composite);
                            }

                            compositeMuscleGroupIndices.x = tempVertexGroups.Count;
                            MorphUtils.CreateCompositeVertexGroups(tempCompositeGroups, finalVertexGroups, tempVertexGroups, defaultVertexGroupMaxWeight);
                            compositeMuscleGroupIndices.y = tempVertexGroups.Count - 1;
                        }

                        Vector2Int compositeFatGroupIndices = indicesDefault;
                        if (fatGroups != null)
                        {
                            tempCompositeGroups.Clear();
                            foreach (var group in fatGroups)
                            {
                                if (!group.isComposite) continue;

                                var composite = group.composite;
                                if (string.IsNullOrWhiteSpace(composite.name)) composite.name = group.name;
                                tempCompositeGroups.Add(composite);
                            }

                            compositeFatGroupIndices.x = tempVertexGroups.Count;
                            MorphUtils.CreateCompositeVertexGroups(tempCompositeGroups, finalVertexGroups, tempVertexGroups, defaultVertexGroupMaxWeight);
                            compositeFatGroupIndices.y = tempVertexGroups.Count - 1;
                        }

                        Vector2Int compositeVariationGroupIndices = indicesDefault;
                        if (variationGroups != null)
                        {
                            tempCompositeGroups.Clear();
                            foreach (var group in variationGroups)
                            {
                                if (!group.isComposite) continue;

                                var composite = group.composite;
                                if (string.IsNullOrWhiteSpace(composite.name)) composite.name = group.name;
                                tempCompositeGroups.Add(composite);
                            }

                            compositeVariationGroupIndices.x = tempVertexGroups.Count;
                            MorphUtils.CreateCompositeVertexGroups(tempCompositeGroups, finalVertexGroups, tempVertexGroups, defaultVertexGroupMaxWeight);
                            compositeVariationGroupIndices.y = tempVertexGroups.Count - 1;
                        }

                        if (compositeStandaloneGroupIndices.x <= compositeStandaloneGroupIndices.y)
                        {
                            tempVertexGroups2.Clear();
                            for(int i = compositeStandaloneGroupIndices.x; i <= compositeStandaloneGroupIndices.y; i++)
                            {
                                tempVertexGroups2.Add(tempVertexGroups[i]);
                            }

                            int insertIndex = Mathf.Max(0, standaloneIndicesEnd + 1);
                            if (insertIndex >= finalVertexGroups.Count)
                            {
                                finalVertexGroups.AddRange(tempVertexGroups2);
                            }
                            else
                            {
                                finalVertexGroups.InsertRange(insertIndex, tempVertexGroups2);
                            }

                            int count = compositeStandaloneGroupIndices.y - compositeStandaloneGroupIndices.x + 1;
                            Vector2Int add = new Vector2Int(count, count);

                            if (hasMuscleGroups) muscleGroupIndices = muscleGroupIndices + add; else muscleGroupIndices.x = muscleGroupIndices.x + count;
                            if (hasFatGroups) fatGroupIndices = fatGroupIndices + add; else fatGroupIndices.x = fatGroupIndices.x + count;
                            if (hasVariationGroups) variationGroupIndices = variationGroupIndices + add; else variationGroupIndices.x = variationGroupIndices.x + count;
                        }
                        if (compositeMuscleGroupIndices.x <= compositeMuscleGroupIndices.y)
                        {
                            tempVertexGroups2.Clear();
                            for (int i = compositeMuscleGroupIndices.x; i <= compositeMuscleGroupIndices.y; i++)
                            {
                                tempVertexGroups2.Add(tempVertexGroups[i]);
                            }

                            int insertIndex = muscleGroupIndices.y + 1;
                            if (insertIndex >= finalVertexGroups.Count)
                            {
                                finalVertexGroups.AddRange(tempVertexGroups2);
                            }
                            else
                            {
                                finalVertexGroups.InsertRange(insertIndex, tempVertexGroups2);
                            }

                            int count = compositeMuscleGroupIndices.y - compositeMuscleGroupIndices.x + 1;
                            if (!hasMuscleGroups) muscleGroupIndices = new Vector2Int(muscleGroupIndices.x, muscleGroupIndices.x - 1);
                            muscleGroupIndices.y = muscleGroupIndices.y + count;
                            Vector2Int add = new Vector2Int(count, count);
                            if (hasFatGroups) fatGroupIndices = fatGroupIndices + add; else fatGroupIndices.x = fatGroupIndices.x + count;
                            if (hasVariationGroups) variationGroupIndices = variationGroupIndices + add; else variationGroupIndices.x = variationGroupIndices.x + count;
                        }
                        if (compositeFatGroupIndices.x <= compositeFatGroupIndices.y)
                        {
                            tempVertexGroups2.Clear();
                            for (int i = compositeFatGroupIndices.x; i <= compositeFatGroupIndices.y; i++)
                            {
                                tempVertexGroups2.Add(tempVertexGroups[i]);
                            }

                            int insertIndex = fatGroupIndices.y + 1;
                            if (insertIndex >= finalVertexGroups.Count)
                            {
                                finalVertexGroups.AddRange(tempVertexGroups2);
                            }
                            else
                            {
                                finalVertexGroups.InsertRange(insertIndex, tempVertexGroups2);
                            }

                            int count = compositeFatGroupIndices.y - compositeFatGroupIndices.x + 1;
                            if (!hasFatGroups) fatGroupIndices = new Vector2Int(fatGroupIndices.x, fatGroupIndices.x - 1);
                            fatGroupIndices.y = fatGroupIndices.y + count;
                            Vector2Int add = new Vector2Int(count, count);
                            if (hasVariationGroups) variationGroupIndices = variationGroupIndices + add; else variationGroupIndices.x = variationGroupIndices.x + count;
                        }
                        if (compositeVariationGroupIndices.x <= compositeVariationGroupIndices.y)
                        {
                            tempVertexGroups2.Clear();
                            for (int i = compositeVariationGroupIndices.x; i <= compositeVariationGroupIndices.y; i++)
                            {
                                tempVertexGroups2.Add(tempVertexGroups[i]);
                            }

                            int insertIndex = variationGroupIndices.y + 1;
                            if (insertIndex >= finalVertexGroups.Count)
                            {
                                finalVertexGroups.AddRange(tempVertexGroups2);
                            }
                            else
                            {
                                finalVertexGroups.InsertRange(insertIndex, tempVertexGroups2);
                            }

                            int count = compositeVariationGroupIndices.y - compositeVariationGroupIndices.x + 1;
                            if (!hasVariationGroups) variationGroupIndices = new Vector2Int(variationGroupIndices.x, variationGroupIndices.x - 1);
                            variationGroupIndices.y = variationGroupIndices.y + count;
                        }

                        #endregion

                        #region Finalize Vertex Groups

                        MorphUtils.FinalizeVertexGroupsAsPool(finalVertexGroups, averageMuscleGroupsAsPool, normalizeMuscleGroupsAsPool, muscleGroupIndices, averageMuscleGroupsAsPoolMaxWeight, normalizeMuscleGroupsAsPoolMaxWeight);
                        MorphUtils.FinalizeVertexGroupsAsPool(finalVertexGroups, averageFatGroupsAsPool, normalizeFatGroupsAsPool, fatGroupIndices, averageFatGroupsAsPoolMaxWeight, normalizeFatGroupsAsPoolMaxWeight);
                        MorphUtils.FinalizeVertexGroupsAsPool(finalVertexGroups, averageVariationGroupsAsPool, normalizeVariationGroupsAsPool, variationGroupIndices, averageVariationGroupsAsPoolMaxWeight, normalizeVariationGroupsAsPoolMaxWeight);

                        #region Merge Vertex Groups At Seam

                        if (baseMeshIndex >= 0 && baseMeshIndex < objectIndex && seamShapes.Count > 0)
                        {
                            var baseData = outputDatas[baseMeshIndex];

                            if (baseData is CustomizableCharacterMeshV2_DATA baseDataV2)
                            {
                                tempVertexGroups.Clear();
                                baseDataV2.SerializedData.GetVertexGroups(tempVertexGroups);
                                MergeVertexGroupsAtSeam(mainMesh, baseDataV2.SerializedData.Mesh, seamShapes[0], finalVertexGroups, tempVertexGroups, nonSeamMergableBlendShapes);
                            }
                        }

                        #endregion

                        #endregion

                        #region Store Target Vertex Groups In Vertex Colors

                        if (objectSetup.vertexGroupsToVertexColorChannels != null && objectSetup.vertexGroupsToVertexColorChannels.Length > 0)
                        {
                            if (ReferenceEquals(objectSetup.mainMesh, mainMesh)) mainMesh = MeshUtils.DuplicateMesh(mainMesh);

                            Color[] vertexColors = mainMesh.colors;
                            if (vertexColors == null || vertexColors.Length <= 0) vertexColors = new Color[mainMesh.vertexCount]; 

                            bool flag = false;
                            foreach (var store in objectSetup.vertexGroupsToVertexColorChannels)
                            {
                                if (!store.groupShape.TryGetBlendShape(objectSetup.name, mainMesh, out var shape, mainVertices, mainNormals, mainTangents, mainWeld, mainTris, nearestVertexUVChannel)) continue;

                                var vg = VertexGroup.ConvertToVertexGroup(shape, true, null);
                                if (vg == null) continue;

                                if (store.onlyWriteToIndicesWithWeight) 
                                {
                                    for (int i = 0; i < vg.EntryCount; i++)
                                    {
                                        vg.GetEntry(i, out int vertexIndex, out float weight);

                                        var vColor = vertexColors[vertexIndex];

                                        if (store.targetChannel.HasFlag(RGBAChannel.R)) vColor.r = weight;
                                        if (store.targetChannel.HasFlag(RGBAChannel.G)) vColor.g = weight;
                                        if (store.targetChannel.HasFlag(RGBAChannel.B)) vColor.b = weight;
                                        if (store.targetChannel.HasFlag(RGBAChannel.A)) vColor.a = weight;

                                        vertexColors[vertexIndex] = vColor;
                                    }
                                }
                                else
                                {
                                    var weights = vg.AsLinearWeightArray(mainMesh.vertexCount);
                                    for (int i = 0; i < weights.Length; i++)
                                    {
                                        var weight = weights[i];

                                        var vColor = vertexColors[i];

                                        if (store.targetChannel.HasFlag(RGBAChannel.R)) vColor.r = weight;
                                        if (store.targetChannel.HasFlag(RGBAChannel.G)) vColor.g = weight;
                                        if (store.targetChannel.HasFlag(RGBAChannel.B)) vColor.b = weight;
                                        if (store.targetChannel.HasFlag(RGBAChannel.A)) vColor.a = weight;

                                        vertexColors[i] = vColor;
                                    }
                                }

                                flag = true;
                            }

                            if (flag) mainMesh.colors = vertexColors;
                        }

                        #endregion

                        #region Bake Textures To Vertex Colors

                        if (objectSetup.textureToVertexColorBakes != null && objectSetup.textureToVertexColorBakes.Length > 0)
                        {
                            if (ReferenceEquals(objectSetup.mainMesh, mainMesh)) mainMesh = MeshUtils.DuplicateMesh(mainMesh);

                            Color[] vertexColors = mainMesh.colors;
                            if (vertexColors == null || vertexColors.Length <= 0) vertexColors = new Color[mainMesh.vertexCount];

                            bool flag = false;
                            foreach(var bake in objectSetup.textureToVertexColorBakes)
                            {
                                if (bake.texture == null) continue;

                                List<Vector2> uvs = null;
                                if (bake.useBaseMeshGroup)
                                {
                                    if (surfaceTransferBaseMeshes == null || surfaceTransferBaseMeshes.Count <= 0)
                                    {
                                        Debug.LogError($"A texture bake for mesh {objectSetup.name} was ignored because the base mesh group was not specified!");
                                    }
                                    else
                                    {
                                        var baseMeshData = surfaceTransferBaseMeshes[0].baseMeshData; 

                                        var settings = new MorphUtils.TransferSurfaceDataSettings()
                                        {
                                            baseDataMain = baseMeshData,

                                            treatAsMeshIslands = bake.treatAsMeshIslands,

                                            transferNormals = false,

                                            transferVertexColors = false,

                                            transferBoneWeights = false,

                                            transferUVs = true,
                                            preserveExistingUVData = false,
                                            uvTransferRange = new Vector2Int((int)bake.uvChannel, (int)bake.uvChannel),
                                            uvChannelIndexTransferOffset = 0, 

                                            transferBlendShapes = false
                                        };
                                    
                                        var tempMesh = MorphUtils.TransferSurfaceData(mainMesh, true, settings, surfaceDataTransferVertexData);

                                        uvs = tempMesh.GetUVsByChannelAsList(0);
                                    }
                                } 
                                else
                                {
                                    uvs = mainMesh.GetUVsByChannelAsList(bake.uvChannel);
                                }

                                if (uvs != null && uvs.Count > 0)
                                {
                                    flag = true;

                                    for(int i = 0; i < uvs.Count; i++)
                                    {
                                        var uv = uvs[i];
                                        var vColor = vertexColors[i];

                                        var texColor = bake.texture.GetPixelBilinear(uv.x, uv.y);
                                        if (bake.targetTextureChannelsR != RGBAChannel.None)
                                        {
                                            vColor.r = texColor.GetChannel(bake.targetTextureChannelsR);
                                        }
                                        if (bake.targetTextureChannelsG != RGBAChannel.None)
                                        {
                                            vColor.g = texColor.GetChannel(bake.targetTextureChannelsG);
                                        }
                                        if (bake.targetTextureChannelsB != RGBAChannel.None)
                                        {
                                            vColor.b = texColor.GetChannel(bake.targetTextureChannelsB);
                                        }
                                        if (bake.targetTextureChannelsA != RGBAChannel.None)
                                        {
                                            vColor.a = texColor.GetChannel(bake.targetTextureChannelsA);
                                        }

                                        vertexColors[i] = vColor;
                                    }
                                }
                            }

                            if (flag) mainMesh.colors = vertexColors;
                        }

                        #endregion

                        #region Final Data Transfers

                        var existingSetup = objectSetup.existingSetup.data;
                        if (existingSetup == null && baseMeshIndex >= 0 && !objectSetup.skipSecondTransferPassFromBaseSetup)
                        {
                            var baseData = outputDatas[baseMeshIndex];

                            if (baseData is CustomizableCharacterMeshV2_DATA baseDataV2)
                            {
                                existingSetup = baseDataV2;
                            }
                        }
                        
                        if (surfaceDataTransferVertexData != null && existingSetup != null) 
                        {
                            float[] tempWeights = new float[existingSetup.SerializedData.Mesh.vertexCount];
                            foreach (var vertexGroup in finalVertexGroups)
                            {
                                if (vertexGroup == null || (objectSetup.vertexGroupsToPreserve != null && objectSetup.vertexGroupsToPreserve.Contains(vertexGroup.name))) continue; 

                                var refGroupIndex = existingSetup.IndexOfVertexGroup(vertexGroup.name, true);
                                if (refGroupIndex >= 0)
                                {
                                    var refGroup = existingSetup.SerializedData.GetVertexGroup(refGroupIndex);
                                    if (refGroup != null)
                                    {
                                        refGroup.AsLinearWeightArray(tempWeights);
                                        vertexGroup.Clear();
                                        for (int v = 0; v < surfaceDataTransferVertexData.Length; v++)
                                        {
                                            var transferData = surfaceDataTransferVertexData[v];
                                            if (transferData.closestMesh != 0 || (transferData.hasSecondaryBinding && transferData.closestSecondaryMesh != 0)) continue;

                                            float weight = (tempWeights[transferData.closestIndex0] * transferData.closestWeight0) + (tempWeights[transferData.closestIndex1] * transferData.closestWeight1) + (tempWeights[transferData.closestIndex2] * transferData.closestWeight2);
                                            if (transferData.hasSecondaryBinding)
                                            {
                                                weight += (tempWeights[transferData.closestSecondaryIndex0] * transferData.closestSecondaryWeight0) + (tempWeights[transferData.closestSecondaryIndex1] * transferData.closestSecondaryWeight1) + (tempWeights[transferData.closestSecondaryIndex2] * transferData.closestSecondaryWeight2);
                                            }
                                            if (weight != 0f) vertexGroup.SetWeight(v, weight);
                                        }
                                    }
                                }
                            }

                            if (objectSetup.copyMeshShapeDataFromExistingSetup)
                            {
                                foreach(var meshShape in finalMeshShapes)
                                {
                                    if (meshShape == null || meshShape.frames == null || (objectSetup.meshShapesToPreserve != null && objectSetup.meshShapesToPreserve.Contains(meshShape.name))) continue;

                                    var refShapeIndex = existingSetup.IndexOfShape(meshShape.name, true);
                                    if (refShapeIndex >= 0)
                                    {
                                        var refShape = existingSetup.SerializedData.GetShape(refShapeIndex);
                                        if (refShape != null && refShape.frames != null)
                                        {
                                            for (int f = 0; f < Mathf.Min(meshShape.frames.Length, refShape.frames.Length); f++)
                                            {
                                                var localFrame = meshShape.frames[f];
                                                var refFrame = refShape.frames[f];
                                                for (int v = 0; v < surfaceDataTransferVertexData.Length; v++)
                                                {
                                                    var transferData = surfaceDataTransferVertexData[v];
                                                    if (transferData.closestMesh != 0 || (transferData.hasSecondaryBinding && transferData.closestSecondaryMesh != 0)) continue;

                                                    localFrame.deltas[v] = (refFrame.deltas[transferData.closestIndex0] * transferData.closestWeight0) + (refFrame.deltas[transferData.closestIndex1] * transferData.closestWeight1) + (refFrame.deltas[transferData.closestIndex2] * transferData.closestWeight2);
                                                    if (transferData.hasSecondaryBinding)
                                                    {
                                                        localFrame.deltas[v] = localFrame.deltas[v] + ((refFrame.deltas[transferData.closestSecondaryIndex0] * transferData.closestSecondaryWeight0) + (refFrame.deltas[transferData.closestSecondaryIndex1] * transferData.closestSecondaryWeight1) + (refFrame.deltas[transferData.closestSecondaryIndex2] * transferData.closestSecondaryWeight2));
                                                    }
                                                }
                                                meshShape.frames[f] = localFrame;
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        #endregion

                        if (objectSetup.morphDataMultiplyingPrepGroups != null && objectSetup.morphDataMultiplyingPrepGroups.Length > 0)
                        {
                            foreach (var groupName in objectSetup.morphDataMultiplyingPrepGroups)
                            {
                                if (!TryFindPrepVertexGroup(groupName, out var prepGroup)) continue;

                                foreach (var meshShape in finalMeshShapes)
                                {
                                    if (meshShape == null || meshShape.frames == null) continue;
                                    for (int f = 0; f < meshShape.frames.Length; f++)
                                    {
                                        var frame = meshShape.frames[f];
                                        for (int i = 0; i < frame.deltas.Length; i++)
                                        {
                                            var weight = prepGroup.GetWeight(i);
                                            frame.deltas[i] = frame.deltas[i] * weight;
                                        }
                                        meshShape.frames[f] = frame;
                                    }
                                }
                            }
                        }

                        #region Create Final Meshes

                        void StoreRecalculatedNormalsInUV(Mesh mesh)
                        {
                            var tempMesh = MeshUtils.DuplicateMesh(mesh);
                            tempMesh.RecalculateNormals();

                            var localNormals = mesh.normals;
                            var recNormals = tempMesh.normals;

                            List<Vector4> uv = mesh.GetUVsByChannelAsListV4(objectSetup.deltaNormalsStoreUV.uvChannel);
                            if (uv == null || uv.Count < mesh.vertexCount)
                            {
                                uv = new List<Vector4>();
                                for (int b = 0; b < mesh.vertexCount; b++) uv.Add(Vector4.zero);
                            }

                            var weld = MeshDataTools.WeldVertices(mesh.vertices);
                            for (int b = 0; b < uv.Count; b++)
                            {
                                var normalDelta = Vector3.zero;

                                var merge = weld[b];
                                for (int c = 0; c < merge.indices.Count; c++)
                                {
                                    normalDelta += recNormals[merge.indices[c]] - localNormals[b]; 
                                }
                                normalDelta = normalDelta / Mathf.Max(1, merge.indices.Count);

                                if (objectSetup.deltaNormalsStoreUV.storeInYZW)
                                {
                                    uv[b] = new Vector4(uv[b].x, normalDelta.x, normalDelta.y, normalDelta.z);
                                }
                                else
                                {
                                    uv[b] = new Vector4(normalDelta.x, normalDelta.y, normalDelta.z, uv[b].w);
                                }
                            }

                            mesh.SetUVs((int)objectSetup.deltaNormalsStoreUV.uvChannel, uv);
                        }

                        Mesh outputMeshMain = null;
                        /*var */baseVertices = mainMesh.vertices;
                        var baseColors = mainMesh.colors;
                        var baseUV = useUVsToFindClosestVertex ? mainMesh.GetUVsByChannelAsList((int)nearestVertexUVChannel) : null;
                        if (objectSetup.finalUvSwizzles != null && objectSetup.finalUvSwizzles.Length > 0)
                        {
                            if (outputMeshMain == null)
                            {
                                outputMeshMain = MeshUtils.DuplicateMesh(mainMesh);
                                outputMeshMain.name = mainMesh.name;
                            }

                            outputMeshMain = MeshDataTools.UVSwizzle.ApplyTo(objectSetup.finalUvSwizzles, outputMeshMain, false); 
                        }
                        if (storeNearestVertexInUV)
                        {
                            if (outputMeshMain == null)
                            {
                                outputMeshMain = MeshUtils.DuplicateMesh(mainMesh); 
                                outputMeshMain.name = mainMesh.name;
                            }

                            List<Vector4> uv3 = outputMeshMain.GetUVsByChannelAsListV4((int)nearestVertexIndexUVChannel);
                            if (uv3 == null || uv3.Count < outputMeshMain.vertexCount)
                            {
                                uv3 = new List<Vector4>();
                                for (int b = 0; b < outputMeshMain.vertexCount; b++) uv3.Add(Vector4.zero);
                            }

                            for (int b = 0; b < uv3.Count; b++) uv3[b] = StoreIndexInUV(uv3[b], b);

                            outputMeshMain.SetUVs((int)nearestVertexIndexUVChannel, uv3);
                        }

                        if (outputMeshMain == null && !ReferenceEquals(mainMesh, objectSetup.mainMesh)) outputMeshMain = mainMesh;
                        if (outputMeshMain != null)
                        {
                            outputMeshMain.ClearBlendShapes();

                            outputMeshMain.name = mainMesh.name + "_" + objectSetup.name;
                            outputMeshes.Add(outputMeshMain);
                        }
                        else outputMeshMain = mainMesh;

                        if (objectSetup.storeRecalculatedNormalsInUV)
                        {
                            StoreRecalculatedNormalsInUV(outputMeshMain);
                            if (baseMeshIndex >= 0 && baseMeshIndex < objectIndex && seamShapes.Count > 0)
                            {
                                var baseMesh_ = meshObjects[baseMeshIndex].mainMesh;
                                var localUV_ = outputMeshMain.GetUVsByChannelV4((int)objectSetup.deltaNormalsStoreUV.uvChannel);
                                var baseUV_ = baseMesh_.GetUVsByChannelV4((int)meshObjects[baseMeshIndex].deltaNormalsStoreUV.uvChannel);  

                                var localNormals = outputMeshMain.normals;
                                var baseNormals = baseMesh_.normals;

                                // add delta normals to normals before seam merge
                                for (int i = 0; i < localNormals.Length; i++)
                                {
                                    var n = localNormals[i];
                                    var uv = localUV_[i];

                                    if (objectSetup.deltaNormalsStoreUV.storeInYZW)
                                    {
                                        uv.y = n.x + uv.y;
                                        uv.z = n.y + uv.z;
                                        uv.w = n.z + uv.w;
                                    }
                                    else
                                    {
                                        uv.x = n.x + uv.x;
                                        uv.y = n.y + uv.y;
                                        uv.z = n.z + uv.z;
                                    }

                                    localUV_[i] = uv;
                                }
                                for (int i = 0; i < baseNormals.Length; i++)
                                {
                                    var n = baseNormals[i];
                                    var uv = baseUV_[i];

                                    if (objectSetup.deltaNormalsStoreUV.storeInYZW)
                                    {
                                        uv.y = n.x + uv.y;
                                        uv.z = n.y + uv.z;
                                        uv.w = n.z + uv.w;
                                    }
                                    else
                                    {
                                        uv.x = n.x + uv.x;
                                        uv.y = n.y + uv.y;
                                        uv.z = n.z + uv.z;
                                    }

                                    baseUV_[i] = uv;
                                }

                                MergeV4AtSeam(outputMeshMain, baseMesh_, seamShapes[0], localUV_, baseUV_, objectSetup.deltaNormalsStoreUV.storeInYZW ? (XYZWChannel.Y | XYZWChannel.Z | XYZWChannel.W) : (XYZWChannel.X | XYZWChannel.Y | XYZWChannel.Z));

                                // convert back to delta normals after seam merge
                                for (int i = 0; i < localNormals.Length; i++)
                                {
                                    var n = localNormals[i];
                                    var uv = localUV_[i];

                                    if (objectSetup.deltaNormalsStoreUV.storeInYZW) 
                                    {
                                        uv.y = uv.y - n.x;
                                        uv.z = uv.z - n.y;
                                        uv.w = uv.w - n.z;
                                    }
                                    else
                                    {
                                        uv.x = uv.x - n.x;
                                        uv.y = uv.y - n.y;
                                        uv.z = uv.z - n.z;
                                    }

                                    localUV_[i] = uv;
                                }

                                outputMeshMain.SetUVs((int)objectSetup.deltaNormalsStoreUV.uvChannel, localUV_); 
                            }
                        }
                        
                        meshLODs.Clear();
                        if (objectSetup.lods != null)
                        {
                            for (int b = 0; b < objectSetup.lods.Length; b++)
                            {
                                var lod = objectSetup.lods[b];

                                Mesh lodMesh = lodMeshes[b];
                                Mesh outputMesh = null;
                                if (objectSetup.finalUvSwizzles != null && objectSetup.finalUvSwizzles.Length > 0)
                                {
                                    if (outputMesh == null)
                                    {
                                        outputMesh = MeshUtils.DuplicateMesh(lodMesh);
                                        outputMesh.name = lodMesh.name;
                                    }

                                    outputMesh = MeshDataTools.UVSwizzle.ApplyTo(objectSetup.finalUvSwizzles, outputMesh, false);
                                }
                                if (storeNearestVertexInUV)
                                {
                                    var lodVertices = lodMesh.vertices;
                                    var mergedVertices = MeshDataTools.WeldVertices(lodVertices);

                                    if (outputMesh == null)
                                    {
                                        outputMesh = MeshUtils.DuplicateMesh(lodMesh);
                                        outputMesh.name = lodMesh.name;
                                    }

                                    List<Vector4> uv3 = outputMesh.GetUVsByChannelAsListV4((int)nearestVertexIndexUVChannel);
                                    if (uv3 == null || uv3.Count < outputMesh.vertexCount)
                                    {
                                        uv3 = new List<Vector4>();
                                        for (int c = 0; c < outputMesh.vertexCount; c++) uv3.Add(Vector4.zero);
                                    }

                                    int[] nearestVertices = new int[outputMesh.vertexCount];
                                    if (useUVsToFindClosestVertex)
                                    {
                                        var lodUV = outputMesh.GetUVsByChannelAsList((int)nearestVertexUVChannel);
                                        MeshDataTools.FindClosestVerticesUV(lodUV, baseUV, nearestVertices);
                                    }
                                    else
                                    {
                                        MeshDataTools.FindClosestVertices(lodVertices, baseVertices, nearestVertices);
                                    }

                                    for (int c = 0; c < uv3.Count; c++) uv3[c] = StoreIndexInUV(uv3[c], nearestVertices[c]);
                                    if (mergedVertices != null)
                                    {
                                        for (int c = 0; c < mergedVertices.Length; c++)
                                        {
                                            var merge = mergedVertices[c];
                                            uv3[c] = uv3[merge.firstIndex];
                                        }
                                    }

                                    outputMesh.SetUVs((int)nearestVertexIndexUVChannel, uv3);

                                    if (!string.IsNullOrWhiteSpace(objectSetup.vertexMaskInstanceParent))
                                    {
                                        var mainMaskIndexUVs = mainMesh.GetUVsByChannelAsListV4((int)vertexMaskSourceIndexUVChannel);
                                        var lodMaskIndexUVs = outputMesh.GetUVsByChannelAsListV4((int)vertexMaskSourceIndexUVChannel);
                                        if (lodMaskIndexUVs == null || lodMaskIndexUVs.Count < outputMesh.vertexCount)
                                        {
                                            lodMaskIndexUVs = new List<Vector4>();
                                            for (int c = 0; c < outputMesh.vertexCount; c++) lodMaskIndexUVs.Add(Vector4.zero);
                                        }

                                        if (mainMaskIndexUVs != null && mainMaskIndexUVs.Count > 0)
                                        {
                                            for (int c = 0; c < lodMaskIndexUVs.Count; c++)
                                            {
                                                int sourceIndex = MorphUtils.FetchIndexFromUV(vertexMaskSourceIndexElement, mainMaskIndexUVs[Mathf.Clamp(nearestVertices[c], 0, mainMaskIndexUVs.Count - 1)]);
                                                lodMaskIndexUVs[c] = MorphUtils.StoreIndexInUV(vertexMaskSourceIndexElement, lodMaskIndexUVs[c], sourceIndex);
                                            }

                                            outputMesh.SetUVs((int)vertexMaskSourceIndexUVChannel, lodMaskIndexUVs);
                                        }
                                    }

                                    if ((!lodMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color) || !objectSetup.preserveLodMeshVertexColors) && (baseColors != null && baseColors.Length > 0))
                                    {
                                        Color[] copyColors = new Color[outputMesh.vertexCount];
                                        for (int c = 0; c < outputMesh.vertexCount; c++)
                                        {
                                            int baseIndex = FetchIndexFromUV(uv3[c]); 
                                            if (baseIndex < 0) continue; 

                                            copyColors[c] = baseColors[baseIndex];
                                        }
                                        outputMesh.colors = copyColors;
                                    }
                                }

                                if (outputMesh != null)
                                {
                                    outputMesh.ClearBlendShapes();

                                    if (objectSetup.solidifyThickness > 0f)
                                    {
                                        var solidifiedMesh = MeshDataTools.Solidify(outputMesh, objectSetup.solidifyThickness, 0f, true, true);
                                        solidifiedMesh.name = outputMesh.name;
                                        outputMesh = solidifiedMesh;
                                    }

                                    outputMesh.name = objectSetup.name + $"_lod{(b + 1)}";
                                    outputMesh.bounds = new Bounds() { center = boundsCenter, extents = boundsExtents };
                                    outputMeshes.Add(outputMesh);
                                }
                                else outputMesh = lodMesh;

                                if (objectSetup.storeRecalculatedNormalsInUV)
                                {
                                    StoreRecalculatedNormalsInUV(outputMesh);
                                }

                                meshLODs.Add(new MeshLOD() { mesh = outputMesh, screenRelativeTransitionHeight = lod.screenRelativeTransitionHeight });
                            }

                            meshLODs.Sort((MeshLOD lodA, MeshLOD lodB) => Math.Sign(lodB.screenRelativeTransitionHeight - lodA.screenRelativeTransitionHeight)); // descending order
                        }
                        outputMeshMain.name = objectSetup.name;
                        meshLODs.Insert(0, new MeshLOD() { mesh = outputMeshMain, screenRelativeTransitionHeight = meshLODs.Count == 0 ? 0.001f : (meshLODs[0].screenRelativeTransitionHeight < 1f ? 1f : (meshLODs[0].screenRelativeTransitionHeight + 0.1f)) });
                        
                        #endregion

                        #region Finalize Data
                        
                        PostMeshObjectSetup(objectIndex, objectSetup, meshObject);

                        #region Final Dispose

                        if (surfaceTransferBaseMeshes != null)
                        {
                            foreach (var baseMesh in surfaceTransferBaseMeshes) if (baseMesh.baseMeshData != null) baseMesh.baseMeshData.Dispose();
                            surfaceTransferBaseMeshes.Clear();
                        }

                        #endregion

                        void TrySetSerializedDataField(string name, object value)
                        {
                            try
                            {
                                serializedData.GetType().GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(serializedData, value);
                            }
                            catch (Exception e)
                            {
                                Debug.LogWarning($"Error setting serialized data field '{name}' on mesh '{objectSetup.name}': {e.Message}"); 
                            }
                        }

                        if (serializedDataV2 != null)
                        {
                            serializedDataV2.meshShapes = finalMeshShapes.ToArray();
                            serializedDataV2.vertexGroups = finalVertexGroups.ToArray();
                        }

                        TrySetSerializedDataField(nameof(serializedDataV2.standaloneGroups), new Vector2Int(0, muscleGroupIndices.x - 1));
                        TrySetSerializedDataField(nameof(serializedDataV2.muscleGroups), muscleGroupIndices);
                        TrySetSerializedDataField(nameof(serializedDataV2.fatGroups), fatGroupIndices);
                        TrySetSerializedDataField(nameof(serializedDataV2.variationGroups), variationGroupIndices);

                        TrySetSerializedDataField(nameof(serializedDataV2.midlineVertexGroup), serializedData.IndexOfVertexGroup(midlineVertexGroup));
                        TrySetSerializedDataField(nameof(serializedDataV2.bustVertexGroup), serializedData.IndexOfVertexGroup(bustVertexGroup));
                        TrySetSerializedDataField(nameof(serializedDataV2.bustNerfVertexGroup), serializedData.IndexOfVertexGroup(bustNerfVertexGroup));
                        TrySetSerializedDataField(nameof(serializedDataV2.bustSizeShape), serializedData.IndexOfShape(bustSizeShape));
                        TrySetSerializedDataField(nameof(serializedDataV2.bustSizeMuscleShape), serializedData.IndexOfShape(bustSizeMuscleShape));
                        TrySetSerializedDataField(nameof(serializedDataV2.bustShapeShape), serializedData.IndexOfShape(bustShapeShape));

                        TrySetSerializedDataField(nameof(serializedDataV2.nippleMaskVertexGroup), serializedData.IndexOfVertexGroup(nippleMaskVertexGroup));
                        TrySetSerializedDataField(nameof(serializedDataV2.genitalMaskVertexGroup), serializedData.IndexOfVertexGroup(genitalMaskVertexGroup));

                        TrySetSerializedDataField(nameof(serializedDataV2.defaultMassShapeWeight), defaultMassShapeWeight);
                        TrySetSerializedDataField(nameof(serializedDataV2.minMassShapeWeight), minMassShapeWeight);

                        TrySetSerializedDataField(nameof(serializedDataV2.vertexCount), outputMeshMain.vertexCount);

                        TrySetSerializedDataField(nameof(serializedDataV2.leftRightFlags), leftRightFlags);

                        TrySetSerializedDataField(nameof(serializedDataV2.baseBoneWeights), mainBoneWeights);
                        TrySetSerializedDataField(nameof(serializedDataV2.baseBindPose), origBindPose/*tempMatrices.ToArray()*/);

                        if (bones != null)
                        {                          
                            string[] boneNames = new string[bones.Length];
                            for (int b = 0; b < bones.Length; b++)
                            {
                                if (bones[b] != null) boneNames[b] = bones[b].name; else boneNames[b] = string.Empty;  
                            }

                            TrySetSerializedDataField(nameof(serializedDataV2.boneNames), boneNames);
                        }

                        TrySetSerializedDataField(nameof(serializedDataV2.materials), objectSetup.materials);
                        TrySetSerializedDataField(nameof(serializedDataV2.renderSets), objectSetup.renderSets);
                        TrySetSerializedDataField(nameof(serializedDataV2.boundsCenter), objectSetup.boundsCenter);
                        TrySetSerializedDataField(nameof(serializedDataV2.boundsExtents), objectSetup.boundsExtents);

                        meshLODs.Sort(CullingLODs.SortLODsDescending);
                        TrySetSerializedDataField(nameof(serializedDataV2.meshLODs), meshLODs.ToArray());

                        TrySetSerializedDataField(nameof(serializedDataV2.nearestVertexUVChannel), nearestVertexUVChannel);
                        TrySetSerializedDataField(nameof(serializedDataV2.nearestVertexIndexUVChannel), nearestVertexIndexUVChannel);
                        TrySetSerializedDataField(nameof(serializedDataV2.nearestVertexIndexElement), nearestVertexIndexElement);

                        TrySetSerializedDataField(nameof(serializedDataV2.defaultMuscleGroupConversions), basicMuscleGroupConversions == null ? null : ((ICustomizableCharacter.DefaultMuscleGroupConversion[])basicMuscleGroupConversions.Clone()));

                        TrySetSerializedDataField(nameof(serializedDataV2.flexEndPointWeight), flexEndPointWeight);
                        TrySetSerializedDataField(nameof(serializedDataV2.flexExponent), flexExponent);
                        TrySetSerializedDataField(nameof(serializedDataV2.flexNerfThreshold), flexNerfThreshold);
                        TrySetSerializedDataField(nameof(serializedDataV2.flexNerfExponent), flexNerfExponent);

                        if (serializedDataSkinned != null)
                        {
                            BlendShape CreateCombinationBlendShape(string name, int vertexCount, MeshShape meshShape, int frameIndex, float[] vertexWeights, Vector4[] indexUVs, bool[] leftRightFlags, bool useLeftRightFlags, bool isRight)
                            {
                                if (meshShape == null || vertexWeights == null) return null;

                                BlendShape shape = new BlendShape(name);
                                shape.frames = new BlendShape.Frame[1/*meshShape.FrameCount*/];
                                //for (int frameIndex = 0; frameIndex < meshShape.FrameCount; frameIndex++)
                                //{
                                    var meshShapeFrame = meshShape.frames[frameIndex];
                                    var frame = new BlendShape.Frame(shape, frameIndex, 1f/*meshShapeFrame.weight*/, new Vector3[vertexCount], new Vector3[vertexCount], new Vector3[vertexCount], false);
                                    shape.frames[0/*frameIndex*/] = frame;

                                    for (int z = 0; z < vertexCount; z++)
                                    {
                                        var ind = indexUVs == null ? z : FetchIndexFromUV(indexUVs[z]);

                                        var deltas = meshShapeFrame.deltas[ind];

                                        float vWeight = vertexWeights[ind];
                                        if (useLeftRightFlags) vWeight = leftRightFlags[ind] == isRight ? vWeight : 0f;

                                        frame.deltaVertices[z] = deltas.deltaVertex * vWeight;
                                        frame.deltaNormals[z] = deltas.deltaNormal * vWeight;
                                        frame.deltaTangents[z] = deltas.deltaTangent * vWeight;
                                    }
                                //}

                                return shape;
                            }

                            serializedDataSkinned.monoGroups = objectSetup.useMonoGroupsForSkinnedMeshRenderer;

                            serializedDataSkinned.meshShapes = new ShapeInfo[finalMeshShapes.Count];
                            for (int z = 0; z < finalMeshShapes.Count; z++)
                            {
                                var shape = finalMeshShapes[z];
                                if (shape != null)
                                {
                                    serializedDataSkinned.meshShapes[z] = shape;
                                }
                            }

                            serializedDataSkinned.vertexGroups = new VertexGroupInfo[finalVertexGroups.Count];
                            for (int z = 0; z < finalVertexGroups.Count; z++)
                            {
                                var vg = finalVertexGroups[z];
                                if (vg != null)
                                {
                                    serializedDataSkinned.vertexGroups[z] = vg;
                                }
                            }

                            float[] tempVertexWeights = new float[outputMeshMain.vertexCount];
                            foreach (var lod in meshLODs) // create the combination blend shapes
                            {
                                var mesh_ = lod.mesh;
                                var isMainMesh = ReferenceEquals(mesh_, outputMeshMain);
                                if (mesh_ == null || (!storeNearestVertexInUV && !isMainMesh)) continue;

                                var indexUVs = isMainMesh ? null : mesh_.GetUVsByChannelV4((int)nearestVertexIndexUVChannel);

                                List<BlendShape> blendShapes = new List<BlendShape>();
                                for (int a = 0; a < serializedDataSkinned.StandaloneShapesCount; a++)
                                {
                                    var standaloneShape = finalMeshShapes[serializedDataSkinned.standaloneShapes.x + a];
                                    blendShapes.Add(standaloneShape.BlendShape);
                                }

                                var massShape = serializedDataSkinned.massShape >= 0 ? finalMeshShapes[serializedDataSkinned.massShape] : null;
                                var flexShape = serializedDataSkinned.flexShape >= 0 ? finalMeshShapes[serializedDataSkinned.flexShape] : null;
                                for (int a = 0; a < serializedDataSkinned.MuscleGroupsCount; a++)
                                {
                                    var group = finalVertexGroups[a + serializedDataSkinned.muscleGroups.x];
                                    tempVertexWeights = group.AsLinearWeightArray(tempVertexWeights, true, 0);

                                    if (massShape != null)
                                    {
                                        for (int b = 0; b < massShape.FrameCount; b++)
                                        {
                                            if (serializedDataSkinned.monoGroups)
                                            {
                                                var shapeName = CustomizableCharacterUnitySkinnedMesh.GetMuscleMassBlendShapeNameForGroup(group.name, b);
                                                var shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, massShape, b, tempVertexWeights, indexUVs, leftRightFlags, false, false);
                                                if (shape != null) blendShapes.Add(shape);
                                            }
                                            else
                                            {
                                                var shapeName = CustomizableCharacterUnitySkinnedMesh.GetMuscleMassBlendShapeNameForGroupLR(group.name, b, true);
                                                var shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, massShape, b, tempVertexWeights, indexUVs, leftRightFlags, true, false);
                                                if (shape != null) blendShapes.Add(shape);

                                                shapeName = CustomizableCharacterUnitySkinnedMesh.GetMuscleMassBlendShapeNameForGroupLR(group.name, b, false);
                                                shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, massShape, b, tempVertexWeights, indexUVs, leftRightFlags, true, true);
                                                if (shape != null) blendShapes.Add(shape);
                                            }

                                        }
                                    }
                                    if (flexShape != null)
                                    {
                                        for (int b = 0; b < flexShape.FrameCount; b++)
                                        {
                                            if (serializedDataSkinned.monoGroups)
                                            {
                                                var shapeName = CustomizableCharacterUnitySkinnedMesh.GetMuscleFlexBlendShapeNameForGroup(group.name, b);
                                                var shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, flexShape, b, tempVertexWeights, indexUVs, leftRightFlags, false, false);
                                                if (shape != null) blendShapes.Add(shape);
                                            }
                                            else
                                            {
                                                var shapeName = CustomizableCharacterUnitySkinnedMesh.GetMuscleFlexBlendShapeNameForGroupLR(group.name, b, true);
                                                var shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, flexShape, b, tempVertexWeights, indexUVs, leftRightFlags, true, false);
                                                if (shape != null) blendShapes.Add(shape);

                                                shapeName = CustomizableCharacterUnitySkinnedMesh.GetMuscleFlexBlendShapeNameForGroupLR(group.name, b, false);
                                                shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, flexShape, b, tempVertexWeights, indexUVs, leftRightFlags, true, true);
                                                if (shape != null) blendShapes.Add(shape);
                                            }
                                        }
                                    }
                                }

                                var fatShape = serializedDataSkinned.fatShape >= 0 ? finalMeshShapes[serializedDataSkinned.fatShape] : null;
                                if (fatShape != null)
                                {
                                    for (int a = 0; a < serializedDataSkinned.FatGroupsCount; a++)
                                    {
                                        var group = finalVertexGroups[a + serializedDataSkinned.fatGroups.x];
                                        tempVertexWeights = group.AsLinearWeightArray(tempVertexWeights, true, 0);

                                        for (int b = 0; b < fatShape.FrameCount; b++)
                                        {
                                            var shapeName = CustomizableCharacterUnitySkinnedMesh.GetFatBlendShapeNameForGroup(group.name, b);
                                            var shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, fatShape, b, tempVertexWeights, indexUVs, leftRightFlags, false, false);
                                            if (shape != null) blendShapes.Add(shape);
                                        }
                                    }
                                }

                                for (int a = 0; a < serializedDataSkinned.VariationShapesCount; a++)
                                {
                                    var variationShapeIndex = serializedDataSkinned.variationShapes.x + a;
                                    var varShape = finalMeshShapes[variationShapeIndex];
                                    if (varShape != null)
                                    {
                                        for (int b = 0; b < serializedDataSkinned.VariationGroupsCount; b++)
                                        {
                                            var variationGroupIndex = serializedDataSkinned.variationGroups.x + b;
                                            var group = finalVertexGroups[variationGroupIndex];
                                            if (group != null)
                                            {
                                                for (int c = 0; c < varShape.FrameCount; c++)
                                                {
                                                    if (serializedDataSkinned.monoGroups)
                                                    {
                                                        var shapeName = CustomizableCharacterUnitySkinnedMesh.GetVariationBlendShapeNameForGroup(group.name, varShape.name, c);
                                                        var shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, varShape, c, tempVertexWeights, indexUVs, leftRightFlags, false, false);
                                                        if (shape != null) blendShapes.Add(shape);
                                                    }
                                                    else
                                                    {
                                                        var shapeName = CustomizableCharacterUnitySkinnedMesh.GetVariationBlendShapeNameForGroupLR(group.name, varShape.name, c, true);
                                                        var shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, varShape, c, tempVertexWeights, indexUVs, leftRightFlags, true, false);
                                                        if (shape != null) blendShapes.Add(shape);

                                                        shapeName = CustomizableCharacterUnitySkinnedMesh.GetVariationBlendShapeNameForGroupLR(group.name, varShape.name, c, false);
                                                        shape = CreateCombinationBlendShape(shapeName, mesh_.vertexCount, varShape, c, tempVertexWeights, indexUVs, leftRightFlags, true, true);
                                                        if (shape != null) blendShapes.Add(shape);
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }

                                mesh_.ClearBlendShapes();
                                foreach (var blendShape in blendShapes) blendShape.AddToMesh(mesh_);
                            }
                        }

                        if (outputData == null) 
                        { 
                            outputData = objectSetup.createAsSkinnedMeshRenderer ? CustomizableCharacterUnitySkinnedMesh_DATA.CreateInstance(dataName, serializedDataSkinned) : CustomizableCharacterMeshV2_DATA.CreateInstance(dataName, serializedDataV2);
                        }
                        else
                        {
                            var replaceData = outputData.GetType().GetMethod("ReplaceData", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                            if (replaceData != null) replaceData.Invoke(outputData, new object[] { serializedData });
                        }

                        if (objectSetup.meshShapeMaterialProperties != null && objectSetup.meshShapeMaterialProperties.Length > 0 && objectSetup.materials != null)
                        {
                            foreach (var shapeProp in objectSetup.meshShapeMaterialProperties)
                            {
                                if (string.IsNullOrWhiteSpace(shapeProp.name) || string.IsNullOrWhiteSpace(shapeProp.property)) continue;

                                int shapeIndex = serializedData.IndexOfShape(shapeProp.name);
                                if (shapeIndex < 0)
                                {
                                    Debug.LogError($"Mesh shape material property '{shapeProp.name}' could not be found on mesh '{objectSetup.name}'!");
                                    continue;
                                }

                                foreach (var mat in objectSetup.materials)
                                {
                                    if (mat == null) continue;
                                    mat.SetFloat(shapeProp.property, shapeIndex); 
                                }
                            }
                        }

                        void SetupClothBoneConfigurations()
                        {

                            if (objectSetup.clothBoneConfigurations != null && objectSetup.clothBoneConfigurations.Length > 0)
                            {
                                foreach (var config in objectSetup.clothBoneConfigurations)
                                {
                                    if (config.targetBone == null) continue;

                                    Vector3 origin = config.targetBone.position;
                                    if (objectSetup.skinnedRendererReference != null) origin = objectSetup.skinnedRendererReference.transform.InverseTransformPoint(origin);

                                    bool hasInvalidBoneBindings = (config.invalidBoneBindings != null && config.invalidBoneBindings.Length > 0) || (config.invalidSkinningBoneBindings != null && config.invalidSkinningBoneBindings.Length > 0);
                                    int nearestVertexIndex = -1;
                                    float minDist = float.MaxValue;
                                    int nearestSkinningVertexIndex = -1;
                                    float minSkinningDist = float.MaxValue;
                                    for (int i = 0; i < mainVertices.Length; i++)
                                    {
                                        bool invalid = false;
                                        if (hasInvalidBoneBindings)
                                        {
                                            var boneWeight = mainBoneWeights[i];

                                            if (boneWeight.boneWeight0 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex0, bones)) invalid=true;
                                            else if (boneWeight.boneWeight1 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex1, bones)) invalid = true;
                                            else if(boneWeight.boneWeight2 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex2, bones)) invalid = true;
                                            else if(boneWeight.boneWeight3 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex3, bones)) invalid = true;
                                            else if(boneWeight.boneWeight4 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex4, bones)) invalid = true;
                                            else if(boneWeight.boneWeight5 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex5, bones)) invalid = true;
                                            else if(boneWeight.boneWeight6 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex6, bones)) invalid = true;
                                            else if(boneWeight.boneWeight7 > 0.001f && config.IsInvalidBone(boneWeight.boneIndex7, bones)) invalid = true;
                                        }

                                        var pos = mainVertices[i];
                                        float dist = (pos - origin).sqrMagnitude;
                                        if (!invalid && dist < minDist)
                                        {
                                            minDist = dist;
                                            nearestVertexIndex = i;
                                        }

                                        if (config.useSeparateInvalidBindingsForSkinning && hasInvalidBoneBindings)
                                        {
                                            var boneWeight = mainBoneWeights[i]; 

                                            if (boneWeight.boneWeight0 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex0, bones)) continue;
                                            else if(boneWeight.boneWeight1 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex1, bones)) continue;
                                            else if(boneWeight.boneWeight2 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex2, bones)) continue;
                                            else if(boneWeight.boneWeight3 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex3, bones)) continue;
                                            else if(boneWeight.boneWeight4 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex4, bones)) continue;
                                            else if(boneWeight.boneWeight5 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex5, bones)) continue;
                                            else if(boneWeight.boneWeight6 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex6, bones)) continue;
                                            else if(boneWeight.boneWeight7 > 0.001f && config.IsInvalidSkinningBone(boneWeight.boneIndex7, bones)) continue; 

                                            if (dist < minSkinningDist)
                                            {
                                                minSkinningDist = dist;
                                                nearestSkinningVertexIndex = i;
                                            }
                                        }
                                    } 

                                    if (nearestVertexIndex < 0 && nearestSkinningVertexIndex >= 0) nearestVertexIndex = nearestSkinningVertexIndex;
                                    if (nearestVertexIndex >= 0)
                                    {
                                        var config_ = config;
                                        if (config_.targetBone == null)
                                        {
                                            config_.targetBone = outputPrefab.transform.FindDeepChild(config_.name);
                                        } 
                                        else
                                        {
                                            var path = config_.targetBone.GetPathString(true, "/", prefabRootReference.transform); 
                                            config_.targetBone = outputPrefab.transform.GetTransformByPath(path); 
                                        }

                                        if (config_.targetBone != null)
                                        {
                                            if (config_.skinningParentBone != null)
                                            {
                                                var path = config_.skinningParentBone.GetPathString(true, "/", prefabRootReference.transform);
                                                config_.skinningParentBone = outputPrefab.transform.GetTransformByPath(path); 
                                            }

                                            var clothBone = config_.targetBone.gameObject.AddOrGetComponent<Swole.Cloth.CustomizableCharacterClothBone>();
                                            clothBone.settings = config_.physicsSettings;
                                            clothBone.BindTo(characterMesh.gameObject, nearestVertexIndex, origin - mainVertices[nearestSkinningVertexIndex >= 0 ? nearestSkinningVertexIndex : nearestVertexIndex], nearestSkinningVertexIndex, config_.skinningParentBone);    
                                        }
                                    }
                                }
                            }

                        }

                        postWork.Add(SetupClothBoneConfigurations);

                        void SetupPointTrackers()
                        {
                            if (meshPointTrackers != null && meshPointTrackers.Length > 0)
                            {
                                foreach (var tracker in meshPointTrackers)
                                {
                                    if (tracker.meshName != characterMesh.name) continue;

                                    var meshTracker = new CustomizableCharacterMeshPointTracker.MeshTracker();
                                    meshTracker.name = tracker.trackerName;
                                    meshTracker.characterMeshGameObject = characterMesh.gameObject;
                                    if (tracker.points != null)
                                    {
                                        var points = new List<CustomizableCharacterMeshPointTracker.PointTracker>();
                                        for (int p = 0; p < tracker.points.Length; p++)
                                        {
                                            var pointConfig = tracker.points[p];
                                            var point = new CustomizableCharacterMeshPointTracker.PointTracker();
                                            points.Add(point);
                                            point.name = pointConfig.pointName;
                                            point.settings = pointConfig.settings;

                                            Vector3 origin = transform.TransformPoint(pointConfig.bindOrigin);
                                            if (objectSetup.skinnedRendererReference != null) origin = objectSetup.skinnedRendererReference.transform.InverseTransformPoint(origin);

                                            bool hasInvalidBoneBindings = (pointConfig.invalidBoneBindings != null && pointConfig.invalidBoneBindings.Length > 0) || (pointConfig.invalidSkinningBoneBindings != null && pointConfig.invalidSkinningBoneBindings.Length > 0);
                                            int nearestVertexIndex = -1;
                                            float minDist = float.MaxValue;
                                            int nearestSkinningVertexIndex = -1;
                                            float minSkinningDist = float.MaxValue;
                                            for (int i = 0; i < mainVertices.Length; i++)
                                            {
                                                bool invalid = false;
                                                if (hasInvalidBoneBindings)
                                                {
                                                    var boneWeight = mainBoneWeights[i];

                                                    if (boneWeight.boneWeight0 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex0, bones)) invalid = true;
                                                    else if (boneWeight.boneWeight1 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex1, bones)) invalid = true;
                                                    else if (boneWeight.boneWeight2 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex2, bones)) invalid = true;
                                                    else if (boneWeight.boneWeight3 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex3, bones)) invalid = true;
                                                    else if (boneWeight.boneWeight4 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex4, bones)) invalid = true;
                                                    else if (boneWeight.boneWeight5 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex5, bones)) invalid = true;
                                                    else if (boneWeight.boneWeight6 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex6, bones)) invalid = true;
                                                    else if (boneWeight.boneWeight7 > 0.001f && pointConfig.IsInvalidBone(boneWeight.boneIndex7, bones)) invalid = true;
                                                }

                                                var pos = mainVertices[i];
                                                float dist = (pos - origin).sqrMagnitude;
                                                if (!invalid && dist < minDist)
                                                {
                                                    minDist = dist;
                                                    nearestVertexIndex = i;
                                                }

                                                if (pointConfig.useSeparateInvalidBindingsForSkinning && hasInvalidBoneBindings)
                                                {
                                                    var boneWeight = mainBoneWeights[i];

                                                    if (boneWeight.boneWeight0 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex0, bones)) continue;
                                                    else if (boneWeight.boneWeight1 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex1, bones)) continue;
                                                    else if (boneWeight.boneWeight2 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex2, bones)) continue;
                                                    else if (boneWeight.boneWeight3 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex3, bones)) continue;
                                                    else if (boneWeight.boneWeight4 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex4, bones)) continue;
                                                    else if (boneWeight.boneWeight5 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex5, bones)) continue;
                                                    else if (boneWeight.boneWeight6 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex6, bones)) continue;
                                                    else if (boneWeight.boneWeight7 > 0.001f && pointConfig.IsInvalidSkinningBone(boneWeight.boneIndex7, bones)) continue;

                                                    if (dist < minSkinningDist)
                                                    {
                                                        minSkinningDist = dist;
                                                        nearestSkinningVertexIndex = i;
                                                    }
                                                }
                                            }

                                            if (nearestVertexIndex < 0 && nearestSkinningVertexIndex >= 0) nearestVertexIndex = nearestSkinningVertexIndex;
                                            if (nearestVertexIndex >= 0)
                                            {
                                                point.settings = pointConfig.settings;
                                                point.boundVertexIndex = nearestVertexIndex;
                                                point.boundSkinningVertexIndex = nearestSkinningVertexIndex;
                                                point.offset = origin - mainVertices[nearestSkinningVertexIndex >= 0 ? nearestSkinningVertexIndex : nearestVertexIndex];
                                            }                                           
                                        }
                                     
                                        meshTracker.points = points.ToArray();
                                        trackers.Add(meshTracker);
                                    }
                                }
                            }
                        }

                        postWork.Add(SetupPointTrackers);  
                    } 

                    outputDatas.Add(outputData);
                    
                    GameObject prefabChild = new GameObject(objectSetup.name);
                    prefabChild.transform.SetParent(outputPrefab.transform, false);

                    if (outputData is CustomizableCharacterMeshV2_DATA outputDataV2)
                    {
                        characterMesh = characterMeshV2 = prefabChild.AddComponent<CustomizableCharacterMeshV2>();
                        characterMeshV2.SetData(outputDataV2);
                    }
                    else if (outputData is CustomizableCharacterUnitySkinnedMesh_DATA outputDataSkinned)
                    {
                        characterMesh = characterMeshSkinned = prefabChild.AddComponent<CustomizableCharacterUnitySkinnedMesh>();
                        characterMeshSkinned.SetData(outputDataSkinned);
                    }
                    
                    characterMesh.SetRigRoot(outputPrefab.transform.FindDeepChildLiberal(objectSetup.rigRootName));
                    characterMesh.SetAvatar(objectSetup.avatar);
                    characterMesh.SetRigBufferID(objectSetup.rigBufferId);
                    characterMesh.SetShapeBufferID(objectSetup.shapeBufferId);
                    characterMesh.SetMorphBufferID(objectSetup.morphBufferId);
                    characterMeshes.Add(characterMesh); 

                    if (primaryMeshObject == objectIndex)
                    {
                        var heightControl = outputPrefab.gameObject.GetComponent<BipedalCharacterHeight>();
                        if (heightControl != null) heightControl.CharacterMeshV2 = characterMesh;

                        var autoFlexer = outputPrefab.gameObject.GetComponent<CharacterMuscleAutoFlexer>();
                        if (autoFlexer != null) autoFlexer.characterMeshV2 = characterMesh;

                        var animatableProperties = outputPrefab.gameObject.GetComponent<DynamicAnimationProperties>();
                        if (animatableProperties != null) characterMesh.SetAnimatablePropertiesController(animatableProperties);
                    }

                    if (objectSetup.controlGroups != null && objectSetup.controlGroups.Length > 0)
                    {
                        var controlGroupsManager = characterMesh.gameObject.AddOrGetComponent<CustomizableCharacterMeshVertexControlGroups>();
                        var groups = new CustomizableCharacterMeshVertexControlGroup[objectSetup.controlGroups.Length];
                        for(int i = 0; i <  objectSetup.controlGroups.Length; i++)
                        {
                            var config = objectSetup.controlGroups[i];
                            int subGroupCount = (config.vertexGroups == null ? 0 : config.vertexGroups.Length) + (config.oneSidedVertexGroups == null ? 0 : config.oneSidedVertexGroups.Length);
                            if (subGroupCount <= 0) continue;

                            var subGroups = new CustomizableCharacterMeshVertexControlGroup.SubGroup[subGroupCount];
                            for(int j = 0; j < subGroups.Length; j++)
                            {
                                Side side = Side.Both;
                                string displayName = null;
                                string vertexGroupName = null;
                                if (j < (config.vertexGroups == null ? 0 : config.vertexGroups.Length))
                                {
                                    side = Side.Both;
                                    displayName = vertexGroupName = config.vertexGroups[j];
                                }
                                else
                                {
                                    var vgOneSided = config.oneSidedVertexGroups[j - (config.vertexGroups == null ? 0 : config.vertexGroups.Length)]; 
                                    displayName = vgOneSided.groupName;
                                    side = vgOneSided.isLeftSide ? Side.Left : Side.Right; 
                                    vertexGroupName = vgOneSided.vertexGroupName;
                                }
                                var vertexGroupIndex = characterMesh.IndexOfVertexGroup(vertexGroupName, true);  

                                var subGroup = new CustomizableCharacterMeshVertexControlGroup.SubGroup();
                                subGroup.displayName = displayName;
                                if (vertexGroupIndex < 0) subGroup.vertexGroupName = vertexGroupName; 
                                subGroup.vertexGroupIndex = vertexGroupIndex;
                                subGroup.side = side;

                                subGroup.includeZeroWeights = config.includeZeroWeights;

                                subGroups[j] = subGroup;
                            }

                            var localControlGroup = new CustomizableCharacterMeshVertexControlGroup(config.id, subGroups, config.materialProperty, config.materialSlots == null || config.materialSlots.Length <= 0 ? null : config.materialSlots);
                            localControlGroup.clampWeights = config.clampWeights;
                            localControlGroup.weightRange = config.weightRange;
                            localControlGroup.resetWeight = config.resetWeight;
                            localControlGroup.mixOperation = config.mixOperation;
                            groups[i] = localControlGroup;

                            if (!string.IsNullOrWhiteSpace(config.parent.meshObject) && !string.IsNullOrWhiteSpace(config.parent.groupId)) 
                            {
                                void SetupControlGroupParent()
                                {
                                    CustomizableCharacterMeshBase parentMesh = null;
                                    foreach (var mesh_ in characterMeshes)
                                    {
                                        if (mesh_ == null || mesh_.name != config.parent.meshObject) continue;
                                        parentMesh = mesh_;
                                        break;
                                    }

                                    if (parentMesh != null && !ReferenceEquals(parentMesh, characterMesh)) // avoid circular references
                                    {
                                        var parentControlGroupsManager = parentMesh.GetComponent<CustomizableCharacterMeshVertexControlGroups>(); 
                                        if (parentControlGroupsManager != null && !ReferenceEquals(parentControlGroupsManager, controlGroupsManager) && parentControlGroupsManager.TryGetControlGroup(config.parent.groupId, out var parentControlGroup))
                                        {
                                            for (int j = 0; j < localControlGroup.SubGroupCount; j++)
                                            {
                                                var localSubGroup = localControlGroup.GetSubGroupUnsafe(j);
                                                if (localSubGroup == null || !parentControlGroup.TryGetSubGroup(localSubGroup.displayName, out var parentSubGroup)) continue;

                                                if (parentSubGroup.children == null) parentSubGroup.children = new CustomizableCharacterMeshVertexControlGroup.SubGroupChild[0];
                                                parentSubGroup.children = (CustomizableCharacterMeshVertexControlGroup.SubGroupChild[])parentSubGroup.children.Add(new CustomizableCharacterMeshVertexControlGroup.SubGroupChild()
                                                {
                                                    manager = controlGroupsManager,
                                                    groupId = localControlGroup.BaseID,
                                                    subGroupName = localSubGroup.displayName
                                                });
                                            }
                                        }
                                    }
                                }

                                finalWork.Add(SetupControlGroupParent); 
                            }
                        } 

                        controlGroupsManager.SetGroups(groups);

                        if (objectSetup.meshObjectsToShareControlGroups != null && objectSetup.meshObjectsToShareControlGroups.Length > 0)
                        {
                            void SetAdditionalMeshes()
                            {
                                List<CustomizableCharacterMeshBase> additionalMeshes = new List<CustomizableCharacterMeshBase>();

                                foreach(var meshName in objectSetup.meshObjectsToShareControlGroups)
                                {
                                    CustomizableCharacterMeshBase mesh = null;

                                    foreach(var mesh_ in characterMeshes)
                                    {
                                        if (mesh_ == null || mesh_.name != meshName) continue;
                                        mesh = mesh_;
                                        break;
                                    }

                                    if (mesh != null && !ReferenceEquals(mesh, characterMesh)) additionalMeshes.Add(mesh);
                                }

                                if (additionalMeshes.Count > 0)
                                {
                                    controlGroupsManager.SetAdditionalMeshes(additionalMeshes.ToArray());
                                }
                            }

                            finalWork.Add(SetAdditionalMeshes);  
                        }
                    }

                    #endregion

                    foreach (var act in postWork) act.Invoke();
                    postWork.Clear();

                } 

                for (int objectIndex = 0; objectIndex < meshObjects.Length; objectIndex++)
                {
                    var target = meshObjects[objectIndex];
                    var characterMesh = characterMeshes[objectIndex];

                    int shapeInstanceIndex = IndexOfMeshObject(target.shapesInstanceParent);
                    if (shapeInstanceIndex >= 0) characterMesh.shapesInstanceReference = characterMeshes[shapeInstanceIndex];

                    int rigInstanceIndex = IndexOfMeshObject(target.rigInstanceParent);
                    if (rigInstanceIndex >= 0) characterMesh.rigInstanceReference = characterMeshes[rigInstanceIndex]; 

                    int characterInstanceIndex = IndexOfMeshObject(target.characterInstanceParent);
                    if (characterInstanceIndex >= 0) characterMesh.characterInstanceReference = characterMeshes[characterInstanceIndex];

                    int vertexMaskInstanceIndex = IndexOfMeshObject(target.vertexMaskInstanceParent);
                    if (characterMesh is CustomizableCharacterMeshV2 characterMeshV2)
                    {
                        characterMeshV2.vertexMaskInstanceReference = vertexMaskInstanceIndex >= 0 && vertexMaskInstanceIndex != objectIndex ? characterMeshes[vertexMaskInstanceIndex] as CustomizableCharacterMeshV2 : null;
                    }

                    /*if (gc != null && target.isBreastMesh)
                    {
                        if (gc.breastMeshes == null) gc.breastMeshes = new List<CustomizableCharacterMesh>();
                        gc.breastMeshes.Add(characterMesh);
                    }*/
                }

                var characterMeshesCollection = outputPrefab.AddOrGetComponent<CustomizableCharacterMeshCollection>();
                foreach(var characterMesh in characterMeshes)
                {
                    characterMeshesCollection.AddToCollection(characterMesh.name, characterMesh);
                }

                foreach (var act in finalWork) act.Invoke();
                finalWork.Clear();
            }

            if (ikBonesToFloat != null)
            {
                Transform ikParent = prefabRoot;
                if (ikBonesParent != null)
                {
                    string path = ikBonesParent.GetPathString(true);
                    ikParent = prefabRoot.GetTransformByPath(path);
                }

                foreach (var ikBone in ikBonesToFloat)
                {
                    if (ikBone == null) continue;

                    string path = ikBone.GetPathString(true);
                    Transform instantiatedTransform = prefabRoot.GetTransformByPath(path);

                    if (instantiatedTransform != null)
                    {
                        instantiatedTransform.SetParent(ikParent, true);
                    }
                }
            }

            if (animator != null /*&& !animator.HasPreInitializedBindPose*/) animator.ReinitializeBindPose();

            if (trackerManager != null && trackers != null && trackers.Count > 0) trackerManager.AddTrackers(trackers);

            PostSetup();

            #region Asset Saving
#if UNITY_EDITOR
            // existing assets are overwritten in place so they keep their GUID (deleting and recreating them breaks every external reference)
            var replacedAssets = new Dictionary<UnityEngine.Object, UnityEngine.Object>();
            void RemapReferences(UnityEngine.Object target)
            {
                if (target == null || replacedAssets.Count <= 0) return;
                var so = new SerializedObject(target);
                var prop = so.GetIterator();
                bool changed = false;
                while (prop.Next(true))
                {
                    if (prop.propertyType != SerializedPropertyType.ObjectReference || prop.objectReferenceValue == null) continue;
                    if (replacedAssets.TryGetValue(prop.objectReferenceValue, out var replacement))
                    {
                        prop.objectReferenceValue = replacement;
                        changed = true;
                    }
                }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
            T SaveOrOverwrite<T>(T asset, string path) where T : UnityEngine.Object
            {
                if (asset is Mesh sourceMesh)
                {
                    sourceMesh.UploadMeshData(false);
                }

                var existing = AssetDatabase.LoadAssetAtPath<T>(path);
                if (existing != null && existing != asset && existing.GetType() == asset.GetType())
                {
                    string name = asset.name;
                    if (asset is Mesh srcMesh && existing is Mesh existingMesh) srcMesh.CopyMeshInto(existingMesh);
                    else EditorUtility.CopySerialized(asset, existing);
                    existing.name = name;

                    EditorUtility.SetDirty(existing);
                    AssetDatabase.SaveAssetIfDirty(existing);
                    replacedAssets[asset] = existing;
                    return existing;
                }

                if (existing != null) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(asset, path);
                return asset;
            }

            for (int m = 0; m < outputMeshes.Count; m++)
            {
                var mesh = outputMeshes[m];
                string meshSavePath = Extensions.CreateUnityAssetPathString(assetSavePath, mesh.name, ".asset");
                string fullPath = Path.Combine(new DirectoryInfo(Application.dataPath).Parent.FullName, meshSavePath);
                if (!Directory.Exists(Path.GetDirectoryName(fullPath)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                    AssetDatabase.Refresh();
                }

                if (!AssetDatabase.IsNativeAsset(mesh))
                {
                    outputMeshes[m] = SaveOrOverwrite(mesh, meshSavePath);

                    Debug.Log("Saved mesh " + mesh.name);
                }
                else
                {
                    EditorUtility.SetDirty(mesh);
                    AssetDatabase.SaveAssetIfDirty(mesh);

                    Debug.Log("Saved native mesh " + mesh.name);
                }
            }

            for (int d = 0; d < outputDatas.Count; d++)
            {
                var outputData = outputDatas[d];
                if (outputData is CustomizableCharacterMeshV2_DATA freshDataV2 && freshDataV2.SerializedData != null) freshDataV2.SerializedData.ClearPrecache(); // never carry over cached data built from a previous mesh
                string savePath = Extensions.CreateUnityAssetPathString(dataSavePath, outputData.name, ".asset");
                string fullPath = Path.Combine(new DirectoryInfo(Application.dataPath).Parent.FullName, savePath);
                if (!Directory.Exists(Path.GetDirectoryName(fullPath)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                    AssetDatabase.Refresh();
                }

                if (!AssetDatabase.IsNativeAsset(outputData))
                {
                    RemapReferences(outputData); // point at overwritten meshes before copying
                    outputData = outputDatas[d] = SaveOrOverwrite(outputData, savePath);
                }
                else
                {
                    RemapReferences(outputData);
                    EditorUtility.SetDirty(outputData);
                    AssetDatabase.SaveAssetIfDirty(outputData);
                }

                if (outputData is CustomizableCharacterMeshV2_DATA savedDataV2 && savedDataV2.SerializedData != null) savedDataV2.SerializedData.ClearPrecache(); // overwritten assets may retain stale precache arrays
                if (outputData is CustomizableCharacterMeshBase.ICustomizableCharacterMeshBaseData customizableOutputData) customizableOutputData.Precache();
            }

            if (replacedAssets.Count > 0 && outputPrefab != null)
            {
                foreach (var component in outputPrefab.GetComponentsInChildren<Component>(true))
                {
                    if (component != null) RemapReferences(component);
                }
            }

            string prefabPath = Extensions.CreateUnityAssetPathString(prefabSavePath, outputPrefab.name, ".prefab");
            string fullPrefabPath = Path.Combine(new DirectoryInfo(Application.dataPath).Parent.FullName, prefabPath);
            if (!Directory.Exists(Path.GetDirectoryName(fullPrefabPath)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullPrefabPath));
                AssetDatabase.Refresh();
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(outputPrefab, prefabPath, out bool success);
            if (success) outputPrefab = prefab; else Debug.LogError($"Failed to save prefab '{outputPrefab.name}'!"); 
#endif
            #endregion

            PostSave();

#if UNITY_EDITOR
            AssetDatabase.Refresh();
#endif
        }

        #region Extendible Methods

        protected virtual void PreSetup()
        {
        }
        protected virtual void PostSetup()
        {
        }
        protected virtual void PostSave()
        {
        }

        protected virtual void PreMeshObjectSetup(int objectIndex, MeshObject objectSetup, CustomizableCharacterMeshBase meshObject, ref Mesh mainMesh, Mesh[] lodMeshes)
        {
        }
        protected virtual void PostMeshObjectSetup(int objectIndex, MeshObject objectSetup, CustomizableCharacterMeshBase meshObject)
        {
        }

        #endregion

    }

}

#endif