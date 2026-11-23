using System.Collections.Generic;

using UnityEngine;

using Swole.API.Unity.Worlds;

namespace Swole.API.Unity.Audio
{

    /*
     * PROP AUDIO CONTROLLER - SETUP INSTRUCTIONS
     * 1. Requirements: Attach to a GameObject with a Rigidbody and at least one Collider.
     * 2. Libraries: Create SurfaceAudioLibrary assets (Assets > Create > Audio > Surface Audio Library)
     *    for Collision, Drop (optional), Prop Collision (optional), Slide (looping clips), and Roll (looping clips).
     * 3. Surface Identity:
     *    - Add SurfaceTagProvider to floors/walls/other props to define surface tags (e.g., "Wood", "Metal", "Rubber").
     *    - Optional: Add SurfaceTagProvider to THIS prop and enable 'Include Self Surface Tags' to feed its own material tags into queries.
     *    - For Terrains, tags are automatically read from TerrainLayer/Texture names (or via TerrainSurfaceTagProvider).
     * 4. Rolling Calibration: Set 'Effective Roll Radius' to match the prop's rolling radius in meters (check the cyan gizmo disc in Scene view).
     * 5. Layer Mask: Set 'Surface Mask' to include environment/prop layers and exclude triggers or self-only layers if needed.
     */

    [RequireComponent(typeof(Rigidbody))]
    public class PropAudioController : MonoBehaviour
    {
        [Header("Debug Gizmos")]
        [SerializeField] private bool showGizmos = true;
        [SerializeField] private bool showSceneLabels = true;

        private string _lastDebugTags = "None";
        private string _lastDebugClip = "None";

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!showGizmos) return;

            // 1. Draw Effective Roll Radius reference ring around the prop center
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.35f);
            UnityEditor.Handles.color = new Color(0.2f, 0.8f, 1f, 0.45f);
            UnityEditor.Handles.DrawWireDisc(transform.position, transform.right, effectiveRollRadius);
            UnityEditor.Handles.DrawWireDisc(transform.position, transform.forward, effectiveRollRadius);

            if (!Application.isPlaying) return;

            // 2. Draw active contact point, surface normal, and sample ray
            if (_hasActiveContact)
            {
                Gizmos.color = Color.green;
                Gizmos.DrawSphere(_latestContactPoint, 0.03f);

                // Surface normal (green)
                Gizmos.DrawRay(_latestContactPoint, _latestContactNormal * 0.25f);

                // Sample raycast path (yellow)
                Vector3 rayOrigin = _latestContactPoint + _latestContactNormal * 0.08f;
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(rayOrigin, rayOrigin - _latestContactNormal * sampleRayDistance);
            }

            // 3. Draw floating Scene View telemetry label
            if (showSceneLabels)
            {
                float rollVol = _rollChannel != null ? _rollChannel.TargetVolume : 0f;
                float slideVol = _slideChannel != null ? _slideChannel.TargetVolume : 0f;

                string status = _hasActiveContact ? "Grounded" : "Airborne";
                string label = $"[{status}]\n" +
                               $"Roll Vol: {rollVol:F2} | Slide Vol: {slideVol:F2}\n" +
                               $"Tags: {_lastDebugTags}\n" +
                               $"Clip: {_lastDebugClip}";

                UnityEditor.Handles.Label(transform.position + Vector3.up * (effectiveRollRadius + 0.15f), label);
            }
        }
#endif


        [Header("Surface Libraries")]
        [Tooltip("Used for general side/angled impacts against the environment.")]
        [SerializeField] private SurfaceAudioLibrary collisionLibrary;
        [Tooltip("Used when landing vertically on a surface (falls back to Collision Library if null).")]
        [SerializeField] private SurfaceAudioLibrary dropLibrary;
        [Tooltip("Used when hitting another dynamic prop (falls back to Collision Library if null).")]
        [SerializeField] private SurfaceAudioLibrary propCollisionLibrary;
        [Tooltip("Looping clips for scraping/sliding across surfaces.")]
        [SerializeField] private SurfaceAudioLibrary slideLibrary;
        [Tooltip("Looping clips for rolling (driven by angular velocity).")]
        [SerializeField] private SurfaceAudioLibrary rollLibrary;

        [Header("Surface Sampling")]
        [SerializeField] private LayerMask surfaceMask = ~0;
        [SerializeField] private float sampleRayDistance = 0.35f;
        [SerializeField] private float surfaceResampleInterval = 0.15f;
        [Range(0.01f, 1f)]
        [SerializeField] private float terrainWeightThreshold = 0.3f;
        [Tooltip("If true, includes tags from a SurfaceTagProvider on THIS prop when querying libraries.")]
        [SerializeField] private bool includeSelfSurfaceTags = false;

        [Header("Prop-on-Prop Filtering")]
        [Tooltip("Prevents both props from playing an impact clip simultaneously when they collide.")]
        [SerializeField] private bool preventDoublePropImpacts = true;

        [Header("Impact & Drop Settings")]
        [SerializeField] private float minImpactSpeed = 0.6f;
        [SerializeField] private float maxImpactSpeed = 10f;
        [Range(0f, 1f)]
        [SerializeField] private float dropNormalThreshold = 0.65f;
        [SerializeField] private float impactCooldown = 0.08f;
        [SerializeField] private AnimationCurve impactVolumeCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [SerializeField] private Vector2 impactPitchRange = new Vector2(0.92f, 1.08f);

        [Header("Sliding Settings")]
        [SerializeField] private float minSlideSpeed = 0.25f;
        [SerializeField] private float maxSlideSpeed = 6f;
        [SerializeField] private AnimationCurve slideVolumeCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        [SerializeField] private AnimationCurve slidePitchCurve = AnimationCurve.Linear(0f, 0.85f, 1f, 1.2f);

        [Header("Rolling Settings")]
        [SerializeField] private float minAngularSpeed = 1.5f;
        [SerializeField] private float maxAngularSpeed = 20f;
        [SerializeField] private float effectiveRollRadius = 0.2f;
        [SerializeField] private AnimationCurve rollVolumeCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        [SerializeField] private AnimationCurve rollPitchCurve = AnimationCurve.Linear(0f, 0.8f, 1f, 1.3f);

        [Header("Audio Smoothing")]
        [SerializeField] private float volumeFadeSpeed = 12f;
        [SerializeField] private float surfaceCrossfadeSpeed = 8f;
        [SerializeField] private float spatialBlend = 1f;

        private Rigidbody _rb;
        private SurfaceTagProvider _selfTagProvider;

        private AudioSource _impactSource;
        private SurfaceAudioLoopChannel _slideChannel;
        private SurfaceAudioLoopChannel _rollChannel;

        private float _lastImpactTime;
        private float _lastContactTime;
        private float _nextSampleTime;
        private Vector3 _latestContactPoint;
        private Vector3 _latestContactNormal;
        private bool _hasActiveContact;

        private static readonly List<string> _combinedTagBuffer = new List<string>(24);
        private const float ContactTimeout = 0.08f;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _selfTagProvider = GetComponentInParent<SurfaceTagProvider>();

            _impactSource = gameObject.AddComponent<AudioSource>();
            _impactSource.playOnAwake = false;
            _impactSource.spatialBlend = spatialBlend;

            _slideChannel = new SurfaceAudioLoopChannel(gameObject, "SlideAudio", spatialBlend);
            _rollChannel = new SurfaceAudioLoopChannel(gameObject, "RollAudio", spatialBlend);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.contactCount == 0) return;

            ContactPoint contact = collision.GetContact(0);
            _latestContactPoint = contact.point;
            _latestContactNormal = contact.normal;
            _lastContactTime = Time.time;
            _hasActiveContact = true;

            if (Time.time - _lastImpactTime < impactCooldown) return;

            float impactSpeed = collision.relativeVelocity.magnitude;
            if (impactSpeed < minImpactSpeed) return;

            // Check if we collided with another dynamic prop
            PropAudioController otherProp = collision.collider.GetComponentInParent<PropAudioController>();
            if (otherProp != null && preventDoublePropImpacts)
            {
                // Only the prop with the higher InstanceID emits the impact audio to prevent double-triggering
                if (GetInstanceID() < otherProp.GetInstanceID()) return;
            }

            // Select the appropriate library (Prop-on-Prop -> Drop -> General Collision)
            SurfaceAudioLibrary activeLib;
            if (otherProp != null && propCollisionLibrary != null)
            {
                activeLib = propCollisionLibrary;
            }
            else
            {
                bool isDrop = Vector3.Dot(contact.normal, Vector3.up) >= dropNormalThreshold;
                activeLib = (isDrop && dropLibrary != null) ? dropLibrary : collisionLibrary;
            }

            if (activeLib == null) return;

            Vector3 rayOrigin = contact.point + contact.normal * 0.08f;
            Vector3 rayDir = -contact.normal;

            AudioClip clip = SampleWithOptionalSelfTags(activeLib, rayOrigin, rayDir);

            if (clip != null)
            {
                float intensity = Mathf.InverseLerp(minImpactSpeed, maxImpactSpeed, impactSpeed);
                float volume = Mathf.Clamp01(impactVolumeCurve.Evaluate(intensity));
                float pitch = Mathf.Lerp(impactPitchRange.x, impactPitchRange.y, Random.value) * Mathf.Lerp(0.95f, 1.05f, intensity);

                _impactSource.pitch = pitch;
                _impactSource.PlayOneShot(clip, volume);
                _lastImpactTime = Time.time;
            }
        }

        private void OnCollisionStay(Collision collision)
        {
            if (collision.contactCount == 0) return;

            Vector3 avgPoint = Vector3.zero;
            Vector3 avgNormal = Vector3.zero;
            int count = collision.contactCount;

            for (int i = 0; i < count; i++)
            {
                ContactPoint cp = collision.GetContact(i);
                avgPoint += cp.point;
                avgNormal += cp.normal;
            }

            _latestContactPoint = avgPoint / count;
            _latestContactNormal = (avgNormal / count).normalized;
            _lastContactTime = Time.time;
            _hasActiveContact = true;
        }

        private void FixedUpdate()
        {
            if (_hasActiveContact && Time.time - _lastContactTime > ContactTimeout)
            {
                _hasActiveContact = false;
            }

            if (!_hasActiveContact)
            {
                _slideChannel.TargetVolume = 0f;
                _rollChannel.TargetVolume = 0f;
                return;
            }

            float angularSpeed = _rb.angularVelocity.magnitude;
            float rollIntensity = 0f;

            if (rollLibrary != null && angularSpeed >= minAngularSpeed)
            {
                rollIntensity = Mathf.Clamp01(Mathf.InverseLerp(minAngularSpeed, maxAngularSpeed, angularSpeed));
            }

            Vector3 pointVelocity = _rb.GetPointVelocity(_latestContactPoint);
            Vector3 tangentialVelocity = Vector3.ProjectOnPlane(pointVelocity, _latestContactNormal);
            float rawSlideSpeed = tangentialVelocity.magnitude;

            float expectedRollLinearSpeed = angularSpeed * effectiveRollRadius;
            float pureSlideSpeed = Mathf.Max(0f, rawSlideSpeed - expectedRollLinearSpeed * 0.75f);
            float slideIntensity = 0f;

            if (slideLibrary != null && pureSlideSpeed >= minSlideSpeed)
            {
                slideIntensity = Mathf.Clamp01(Mathf.InverseLerp(minSlideSpeed, maxSlideSpeed, pureSlideSpeed));
            }

            _rollChannel.TargetVolume = Mathf.Clamp01(rollVolumeCurve.Evaluate(rollIntensity));
            _rollChannel.TargetPitch = rollPitchCurve.Evaluate(rollIntensity);

            _slideChannel.TargetVolume = Mathf.Clamp01(slideVolumeCurve.Evaluate(slideIntensity));
            _slideChannel.TargetPitch = slidePitchCurve.Evaluate(slideIntensity);

            if ((rollIntensity > 0.01f || slideIntensity > 0.01f) && Time.time >= _nextSampleTime)
            {
                _nextSampleTime = Time.time + surfaceResampleInterval;
                SampleContinuousSurfaces(rollIntensity > 0.01f, slideIntensity > 0.01f);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _slideChannel.UpdateAudio(dt, volumeFadeSpeed, surfaceCrossfadeSpeed);
            _rollChannel.UpdateAudio(dt, volumeFadeSpeed, surfaceCrossfadeSpeed);
        }

        private void SampleContinuousSurfaces(bool isRolling, bool isSliding)
        {
            Vector3 rayOrigin = _latestContactPoint + _latestContactNormal * 0.08f;
            Vector3 rayDir = -_latestContactNormal;

            if (isRolling && rollLibrary != null)
            {
                AudioClip rollClip = SampleWithOptionalSelfTags(rollLibrary, rayOrigin, rayDir);
                if (rollClip != null)
                {
                    _rollChannel.SwapClip(rollClip);
                }
            }

            if (isSliding && slideLibrary != null)
            {
                AudioClip slideClip = SampleWithOptionalSelfTags(slideLibrary, rayOrigin, rayDir);
                if (slideClip != null)
                {
                    _slideChannel.SwapClip(slideClip);
                }
            }
        }

        private AudioClip SampleWithOptionalSelfTags(SurfaceAudioLibrary targetLibrary, Vector3 origin, Vector3 direction)
        {
            if (Physics.Raycast(origin, direction.normalized, out RaycastHit hit, sampleRayDistance, surfaceMask, QueryTriggerInteraction.Ignore))
            {
                SurfaceAudioSampler.GatherSurfaceTags(hit, _combinedTagBuffer, terrainWeightThreshold);

                if (includeSelfSurfaceTags && _selfTagProvider != null && _selfTagProvider.tags != null)
                {
                    _combinedTagBuffer.AddRange(_selfTagProvider.tags);
                }

                AudioClip resolvedClip = targetLibrary.GetClip(_combinedTagBuffer);

#if UNITY_EDITOR
                _lastDebugTags = _combinedTagBuffer.Count > 0 ? string.Join(", ", _combinedTagBuffer) : "None";
                _lastDebugClip = resolvedClip != null ? resolvedClip.name : "None";
#endif
                return resolvedClip;
            }

            return null;
        }
    }

}
