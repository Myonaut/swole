using System.Collections.Generic;

using UnityEngine;

namespace Swole
{

    /// <summary>
    /// A standalone, regenerable icon. It renders an image of its own source (a prefab or a mesh) using its own settings, and other assets simply reference it.
    /// The texture and sprite are stored inside this asset and are updated in place, so everything referencing it picks up the new image.
    /// </summary>
    [CreateAssetMenu(fileName = "Thumbnail", menuName = "Swole/Thumbnails/Thumbnail")]
    public class ThumbnailAsset : ScriptableObject, ITaggable
    {
        [SerializeField]
        protected Texture2D texture;
        [SerializeField]
        protected Sprite sprite;

        #if UNITY_EDITOR
        // The source is only needed to generate the image, so it is editor only and is never pulled into a build by the thumbnail.
        [Header("Source")]
        [Tooltip("Prefab or model to render. Only its meshes and materials are drawn (highest LOD, bind pose); none of its components run.")]
        public GameObject sourcePrefab;
        [Tooltip("Used when no prefab is assigned.")]
        public Mesh sourceMesh;
        [Tooltip("Materials for the source mesh. If empty, a plain lit material is used.")]
        public Material[] sourceMaterials;
#endif

        [Header("Settings")]
        [Tooltip("Shared settings. Used unless 'overrideSettings' is on.")]
        public ThumbnailProfile profile;
        [Tooltip("If true, the settings below are used instead of the profile.")]
        public bool overrideSettings;
        public ThumbnailSettings settings = new ThumbnailSettings();

        [Header("Subject Transform")]
        [Tooltip("If true, the rotation and scale below are used for this thumbnail instead of the ones in the profile or settings. Independent of 'overrideSettings'.")]
        public bool overrideSubjectTransform;
        [Tooltip("Rotation of the subject in degrees.")]
        public Vector3 subjectRotation;
        [Tooltip("Scales the subject in the image, around its center.")]
        public Vector3 subjectScale = Vector3.one;

        [Tooltip("Optional tags, used to filter which thumbnails get regenerated.")]
        public List<string> tags = new List<string>();

        public int TagCount => tags == null ? 0 : tags.Count;
        public string GetTag(int index) => tags == null || index < 0 || index >= tags.Count ? string.Empty : tags[index];
        public bool HasTag(string tag) => Tags.Contains(tags, tag);

        public Texture2D Texture => texture;
        public Sprite Sprite => sprite;
        public bool HasImage => sprite != null;

        /// <summary>
        /// Used by the thumbnail generator. The texture and sprite should be sub-assets of this asset.
        /// </summary>
        public void SetImage(Texture2D texture, Sprite sprite)
        {
            this.texture = texture;
            this.sprite = sprite;
        }

        public static implicit operator Sprite(ThumbnailAsset thumbnail) => thumbnail == null ? null : thumbnail.sprite;
    }

}
