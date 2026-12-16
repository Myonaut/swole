using System;
using System.Collections.Generic;

using UnityEngine;

namespace Swole
{

    [Serializable]
    public class ThumbnailLight
    {
        public string name = "Light";
        public bool enabled = true;
        public LightType type = LightType.Directional;
        [Tooltip("Position relative to the center of the subject.")]
        public Vector3 position = new Vector3(1f, 2f, 2f);
        [Tooltip("If true, the position and range are in units of the subject's bounding radius, so the same lights work for a ring and a tree.")]
        public bool scaleWithSubject = true;
        [Tooltip("If true, the light is rotated to point at the center of the subject. Otherwise 'rotation' is used.")]
        public bool aimAtSubject = true;
        [Tooltip("Euler angles, used when 'aimAtSubject' is off.")]
        public Vector3 rotation;
        public Color color = Color.white;
        public float intensity = 1f;
        [Tooltip("Point and spot lights only.")]
        public float range = 10f;
        [Range(1f, 179f), Tooltip("Spot lights only.")]
        public float spotAngle = 45f;
        public LightShadows shadows = LightShadows.None;
    }

    /// <summary>
    /// Everything that controls how a thumbnail image is rendered. Used by <see cref="ThumbnailRenderer"/>.
    /// </summary>
    [Serializable]
    public class ThumbnailSettings
    {
        public enum MaterialMode
        {
            /// <summary>Materials are rendered as they are, except those that rely on runtime data (e.g. molded clothing), which are rendered through temporary standalone copies.</summary>
            Auto,
            /// <summary>Materials are always rendered as they are.</summary>
            Original,
            /// <summary>Every material is rendered through a temporary copy that uses the standalone shader (matching properties are copied).</summary>
            StandaloneCopy
        }

        [Header("Image")]
        [Min(16)]
        public int width = 256;
        [Min(16)]
        public int height = 256;
        [Range(1, 4), Tooltip("The image is rendered this many times larger and scaled down for smoother edges.")]
        public int supersampling = 2;
        public bool transparentBackground = true;
        public Color backgroundColor = new Color(0.15f, 0.15f, 0.15f, 1f);

        [Header("Subject")]
        [Tooltip("Rotation of the subject in degrees. Applied before the camera frames it.")]
        public Vector3 subjectRotation;
        [Tooltip("Scales the subject in the image, around its center. At 1 the subject is fitted to the frame (see padding).")]
        public Vector3 subjectScale = Vector3.one;

        [Header("Camera")]
        [Tooltip("x = yaw around the subject (0 looks at the side facing +Z), y = pitch (positive looks down at the subject).")]
        public Vector2 viewAngles = new Vector2(25f, 10f);
        [Range(1f, 90f)]
        public float fieldOfView = 20f;
        public bool orthographic;
        [Min(0.1f), Tooltip("Scales the framing distance. 1 fits the subject's bounding sphere exactly.")]
        public float padding = 1.1f;
        [Tooltip("Moves the point the camera looks at, in units of the subject's bounding radius.")]
        public Vector3 framingOffset;

        [Header("Lights")]
        public List<ThumbnailLight> lights = new List<ThumbnailLight>()
        {
            new ThumbnailLight() { name = "Key", position = new Vector3(1.5f, 2f, 2.5f), intensity = 1.2f },
            new ThumbnailLight() { name = "Fill", position = new Vector3(-2f, 0.5f, 1.5f), intensity = 0.5f, color = new Color(0.8f, 0.88f, 1f, 1f) },
            new ThumbnailLight() { name = "Rim", position = new Vector3(0f, 1.5f, -2.5f), intensity = 0.8f }
        };
        public bool overrideAmbient = true;
        public Color ambientColor = new Color(0.25f, 0.25f, 0.25f, 1f);

        [Header("Materials")]
        public MaterialMode materials = MaterialMode.Auto;
        [Tooltip("Shader used for standalone material copies. Defaults to URP Lit.")]
        public Shader standaloneShader;

        [Header("Stage")]
        [Tooltip("Optional prefab spawned with the subject (backdrop, floor, extra lights). It is not used for framing.")]
        public GameObject environmentPrefab;
        [Range(0, 31), Tooltip("Layer the thumbnail is rendered on. Nothing else in the scene should use it.")]
        public int renderLayer = 31;
    }

    /// <summary>
    /// A shared, reusable set of thumbnail settings (e.g. one for props, one for trees, one for clothing).
    /// </summary>
    [CreateAssetMenu(fileName = "ThumbnailProfile", menuName = "Swole/Thumbnails/Thumbnail Profile")]
    public class ThumbnailProfile : ScriptableObject
    {
        public ThumbnailSettings settings = new ThumbnailSettings();
    }

}
