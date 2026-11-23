using System;
using System.Collections.Generic;

using UnityEngine;

using Swole.API.Unity.Animation;

namespace Swole.API.Unity.Audio
{

    /*
     * LIMB AUDIO CONTROLLER - SETUP INSTRUCTIONS
     * 1. Placement: Attach directly to animated/kinematic hand, foot, elbow, or knee bone Transforms (no Rigidbody or Collider needed).
     * 2. Libraries: Create SurfaceAudioLibrary assets for Impact (one-shots) and Slide (seamless loops).
     *    Tag entries with surface tags + optional directional zone tags (e.g., ["Wood", "Palm"], ["Metal", "Knuckles"], ["Gravel", "Sole"]).
     * 3. Shape Cast & Zones:
     *    - Adjust 'Limb Radius' to match the size of the hand or foot (check the orange/green wire sphere gizmo in Scene view).
     *    - Configure 'Side Zones' with local bone directions (e.g., Palm = (0,-1,0), Knuckles = (0,0,1)) and verify the blue gizmo lines point outward correctly.
     * 4. Layer Mask: Set 'Surface Mask' to hit environment and prop layers.
     *    *Important: Exclude the character's own body/ragdoll layer so limbs do not trigger false impacts against the character's own colliders.*
     */

    public class LimbAudioController : MonoBehaviour, ICustomUpdatableBehaviour
    {
        [Serializable]
        public struct LimbSideZone
        {
            [Tooltip("Tag injected when this side of the limb hits a surface (e.g., 'Palm', 'Knuckles', 'Backhand', 'Sole', 'Heel').")]
            public string zoneTag;
            [Tooltip("Direction in THIS transform's local space pointing outward from this part of the limb.")]
            public Vector3 localDirection;
        }

        [Header("Surface Libraries")]
        [Tooltip("Used when the limb strikes a surface.")]
        [SerializeField] private SurfaceAudioLibrary impactLibrary;
        [Tooltip("Used when the limb drags/slides across a surface.")]
        [SerializeField] private SurfaceAudioLibrary slideLibrary;

        [Header("Shape Cast Settings")]
        [Tooltip("Radius of the sphere used to sweep and check contact around the limb.")]
        [SerializeField] private float limbRadius = 0.08f;
        [Tooltip("Small skin buffer added to contact checks to prevent rapid grounded/airborne flickering.")]
        [SerializeField] private float contactSkinWidth = 0.02f;
        [SerializeField] private LayerMask surfaceMask = ~0;
        [Range(0.01f, 1f)]
        [SerializeField] private float terrainWeightThreshold = 0.3f;

        [Header("Directional Limb Zones")]
        [Tooltip("Maps local limb directions to tags (e.g., Palm = (0,-1,0), Knuckles = (0,0,1)).")]
        [SerializeField]
        private List<LimbSideZone> sideZones = new List<LimbSideZone>()
    {
        new LimbSideZone { zoneTag = "Palm", localDirection = Vector3.down },
        new LimbSideZone { zoneTag = "Knuckles", localDirection = Vector3.forward }
    };
        [Tooltip("Minimum dot product (0 to 1) required to apply a side zone tag.")]
        [Range(0f, 1f)]
        [SerializeField] private float minZoneAlignment = 0.5f;

        [Header("Impact Settings")]
        [SerializeField] private float minImpactSpeed = 1.2f;
        [SerializeField] private float maxImpactSpeed = 12f;
        [SerializeField] private float impactCooldown = 0.1f;
        [SerializeField] private AnimationCurve impactVolumeCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [SerializeField] private Vector2 impactPitchRange = new Vector2(0.92f, 1.08f);

        [Header("Sliding Settings")]
        [SerializeField] private float minSlideSpeed = 0.3f;
        [SerializeField] private float maxSlideSpeed = 5f;
        [SerializeField] private float surfaceResampleInterval = 0.12f;
        [SerializeField] private AnimationCurve slideVolumeCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        [SerializeField] private AnimationCurve slidePitchCurve = AnimationCurve.Linear(0f, 0.9f, 1f, 1.15f);

        [Header("Audio Smoothing")]
        [SerializeField] private float volumeFadeSpeed = 14f;
        [SerializeField] private float surfaceCrossfadeSpeed = 10f;
        [SerializeField] private float spatialBlend = 1f;

        [Header("Self-Collider Exclusion")]
        [Tooltip("Root transform of this character. All child colliders (e.g., ragdoll) will be ignored automatically.")]
        [SerializeField] private Transform characterRoot;
        [Tooltip("Additional specific colliders to ignore (e.g., held weapons or equipment).")]
        [SerializeField] private List<Collider> extraIgnoredColliders = new List<Collider>();

        private readonly HashSet<Collider> _ignoredColliders = new HashSet<Collider>();
        private readonly RaycastHit[] _sphereCastHits = new RaycastHit[12];


        [Header("Debug Gizmos")]
        [SerializeField] private bool showGizmos = true;
        [SerializeField] private bool showSceneLabels = true;

        private AudioSource _impactSource;
        private SurfaceAudioLoopChannel _slideChannel;

        private Vector3 _previousPosition;
        private bool _hasInitializedPosition;
        private bool _isInContact;
        private float _lastImpactTime;
        private float _nextSampleTime;

        private Vector3 _lastContactPoint;
        private Vector3 _lastContactNormal;
        private string _activeZoneTag = string.Empty;
        private string _lastDebugTags = "None";
        private string _lastDebugClip = "None";

        private static readonly List<string> _tagBuffer = new List<string>(16);

        private void Awake()
        {
            _impactSource = gameObject.AddComponent<AudioSource>();
            _impactSource.playOnAwake = false;
            _impactSource.spatialBlend = spatialBlend;

            _slideChannel = new SurfaceAudioLoopChannel(gameObject, "LimbSlideAudio", spatialBlend);

            RefreshIgnoredColliders();
        }

        /// <summary>
        /// Rebuilds the ignored collider lookup. Call this at runtime if ragdoll colliders or held items are dynamically added/removed.
        /// </summary>
        public void RefreshIgnoredColliders()
        {
            _ignoredColliders.Clear();

            Transform rootToScan = characterRoot != null ? characterRoot : transform.root;
            if (rootToScan != null)
            {
                Collider[] childColliders = rootToScan.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < childColliders.Length; i++)
                {
                    if (childColliders[i] != null)
                    {
                        _ignoredColliders.Add(childColliders[i]);
                    }
                }
            }

            if (extraIgnoredColliders != null)
            {
                for (int i = 0; i < extraIgnoredColliders.Count; i++)
                {
                    if (extraIgnoredColliders[i] != null)
                    {
                        _ignoredColliders.Add(extraIgnoredColliders[i]);
                    }
                }
            }
        }

        /// <summary>
        /// Adds all colliders on the target object (and its children) to the runtime ignore set.
        /// Call this when grabbing/equipping a prop.
        /// </summary>
        public void IgnoreObjectColliders(GameObject target)
        {
            if (target == null) return;

            Collider[] colliders = target.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    _ignoredColliders.Add(colliders[i]);
                }
            }
        }

        /// <summary>
        /// Removes all colliders on the target object (and its children) from the runtime ignore set.
        /// Call this when dropping/throwing a prop so the limb can interact with it again.
        /// </summary>
        public void UnignoreObjectColliders(GameObject target)
        {
            if (target == null) return;

            Collider[] colliders = target.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    _ignoredColliders.Remove(colliders[i]);
                }
            }
        }

        private void OnEnable()
        {
            _previousPosition = transform.position;
            _hasInitializedPosition = true;
            _isInContact = false;

            LimbAudioControllerUpdater.Register(this);
        }

        private void OnDisable()
        {
            LimbAudioControllerUpdater.Unregister(this);
        }

        public void CustomUpdate() { }
        public void CustomFixedUpdate() { }
        public void CustomLateUpdate()
        {
            // LateUpdate runs after Animator/IK updates so transform.position reflects the final bone pose
            float dt = Time.deltaTime;
            if (dt <= Mathf.Epsilon) return;

            if (!_hasInitializedPosition)
            {
                _previousPosition = transform.position;
                _hasInitializedPosition = true;
                return;
            }

            Vector3 currentPosition = transform.position;
            Vector3 displacement = currentPosition - _previousPosition;
            float distance = displacement.magnitude;
            Vector3 velocity = displacement / dt;

            EvaluateLimbContact(currentPosition, displacement, distance, velocity);

            _slideChannel.UpdateAudio(dt, volumeFadeSpeed, surfaceCrossfadeSpeed);
            _previousPosition = currentPosition;
        }

        private void EvaluateLimbContact(Vector3 currentPos, Vector3 displacement, float distance, Vector3 velocity)
        {
            bool hitFound = false;
            RaycastHit activeHit = default;

            // 1. Swept SphereCast along frame movement, filtering out character ragdoll colliders
            if (distance > 0.0001f)
            {
                Vector3 sweepDir = displacement / distance;
                if (TrySphereCastFiltered(_previousPosition, limbRadius, sweepDir, distance + contactSkinWidth, out RaycastHit sweepHit))
                {
                    hitFound = true;
                    activeHit = sweepHit;
                }
            }

            // 2. Stationary/resting contact fallback if already touching a surface while moving slowly
            if (!hitFound && _isInContact)
            {
                Vector3 probeOrigin = currentPos + _lastContactNormal * (limbRadius * 0.5f);
                if (TrySphereCastFiltered(probeOrigin, limbRadius * 0.85f, -_lastContactNormal, limbRadius + contactSkinWidth, out RaycastHit restHit))
                {
                    hitFound = true;
                    activeHit = restHit;
                }
            }

            if (!hitFound)
            {
                _isInContact = false;
                _activeZoneTag = string.Empty;
                _slideChannel.TargetVolume = 0f;
                return;
            }

            _lastContactPoint = activeHit.point;
            _lastContactNormal = activeHit.normal;
            _activeZoneTag = ResolveLimbZoneTag(activeHit.normal);

            // 3. Handle Impact on initial contact
            float approachSpeed = Mathf.Max(0f, Vector3.Dot(-velocity, activeHit.normal));
            if (!_isInContact && approachSpeed >= minImpactSpeed && Time.time - _lastImpactTime >= impactCooldown)
            {
                TriggerImpact(activeHit, approachSpeed);
            }

            _isInContact = true;

            // 4. Handle Continuous Sliding along the surface tangent
            Vector3 tangentialVelocity = Vector3.ProjectOnPlane(velocity, activeHit.normal);
            float slideSpeed = tangentialVelocity.magnitude;

            if (slideLibrary != null && slideSpeed >= minSlideSpeed)
            {
                float slideIntensity = Mathf.Clamp01(Mathf.InverseLerp(minSlideSpeed, maxSlideSpeed, slideSpeed));
                _slideChannel.TargetVolume = Mathf.Clamp01(slideVolumeCurve.Evaluate(slideIntensity));
                _slideChannel.TargetPitch = slidePitchCurve.Evaluate(slideIntensity);

                if (Time.time >= _nextSampleTime)
                {
                    _nextSampleTime = Time.time + surfaceResampleInterval;
                    AudioClip slideClip = QueryLibraryWithZone(slideLibrary, activeHit);
                    if (slideClip != null)
                    {
                        _slideChannel.SwapClip(slideClip);
                    }
                }
            }
            else
            {
                _slideChannel.TargetVolume = 0f;
            }
        }

        private bool TrySphereCastFiltered(Vector3 origin, float radius, Vector3 direction, float maxDistance, out RaycastHit closestValidHit)
        {
            closestValidHit = default;
            int hitCount = Physics.SphereCastNonAlloc(origin, radius, direction, _sphereCastHits, maxDistance, surfaceMask, QueryTriggerInteraction.Ignore);

            float closestDist = float.MaxValue;
            bool found = false;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit candidate = _sphereCastHits[i];
                if (candidate.collider == null || _ignoredColliders.Contains(candidate.collider))
                {
                    continue;
                }

                // SphereCast reports distance == 0 when starting already overlapping a collider;
                // skip zero-distance hits with zero normals unless no cleaner hit exists
                if (candidate.distance < closestDist)
                {
                    closestDist = candidate.distance;
                    closestValidHit = candidate;
                    found = true;
                }
            }

            return found;
        }

        private void TriggerImpact(RaycastHit hit, float approachSpeed)
        {
            if (impactLibrary == null) return;

            AudioClip clip = QueryLibraryWithZone(impactLibrary, hit);
            if (clip == null) return;

            float intensity = Mathf.InverseLerp(minImpactSpeed, maxImpactSpeed, approachSpeed);
            float volume = Mathf.Clamp01(impactVolumeCurve.Evaluate(intensity));
            float pitch = Mathf.Lerp(impactPitchRange.x, impactPitchRange.y, UnityEngine.Random.value) * Mathf.Lerp(0.95f, 1.05f, intensity);

            _impactSource.pitch = pitch;
            _impactSource.PlayOneShot(clip, volume);
            _lastImpactTime = Time.time;
        }

        private AudioClip QueryLibraryWithZone(SurfaceAudioLibrary targetLibrary, RaycastHit hit)
        {
            SurfaceAudioSampler.GatherSurfaceTags(hit, _tagBuffer, terrainWeightThreshold);

            if (!string.IsNullOrEmpty(_activeZoneTag))
            {
                _tagBuffer.Add(_activeZoneTag);
            }

            AudioClip resolvedClip = targetLibrary.GetClip(_tagBuffer);

#if UNITY_EDITOR
            _lastDebugTags = _tagBuffer.Count > 0 ? string.Join(", ", _tagBuffer) : "None";
            _lastDebugClip = resolvedClip != null ? resolvedClip.name : "None";
#endif

            return resolvedClip;
        }

        private string ResolveLimbZoneTag(Vector3 hitNormal)
        {
            if (sideZones == null || sideZones.Count == 0) return string.Empty;

            // Direction from the limb center toward the surface impact point in local bone space
            Vector3 localImpactDir = transform.InverseTransformDirection(-hitNormal).normalized;

            string bestTag = string.Empty;
            float bestDot = minZoneAlignment;

            for (int i = 0; i < sideZones.Count; i++)
            {
                LimbSideZone zone = sideZones[i];
                if (string.IsNullOrWhiteSpace(zone.zoneTag) || zone.localDirection.sqrMagnitude < 0.001f) continue;

                float dot = Vector3.Dot(localImpactDir, zone.localDirection.normalized);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    bestTag = zone.zoneTag;
                }
            }

            return bestTag;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!showGizmos) return;

            // 1. Draw the Limb SphereCast radius
            Gizmos.color = _isInContact ? new Color(0.2f, 1f, 0.4f, 0.45f) : new Color(1f, 0.75f, 0.2f, 0.45f);
            Gizmos.DrawWireSphere(transform.position, limbRadius);

            // 2. Draw local directional zone vectors (Palm, Knuckles, Sole, etc.) so you can align axes visually
            if (sideZones != null)
            {
                for (int i = 0; i < sideZones.Count; i++)
                {
                    LimbSideZone zone = sideZones[i];
                    if (zone.localDirection.sqrMagnitude < 0.001f) continue;

                    Vector3 worldDir = transform.TransformDirection(zone.localDirection.normalized);
                    bool isActiveZone = Application.isPlaying && _isInContact && zone.zoneTag == _activeZoneTag;

                    Gizmos.color = isActiveZone ? Color.cyan : new Color(0.5f, 0.8f, 1f, 0.6f);
                    Vector3 tip = transform.position + worldDir * (limbRadius + 0.08f);
                    Gizmos.DrawLine(transform.position, tip);
                    UnityEditor.Handles.Label(tip, zone.zoneTag);
                }
            }

            if (!Application.isPlaying) return;

            // 3. Draw active contact point & normal
            if (_isInContact)
            {
                Gizmos.color = Color.green;
                Gizmos.DrawSphere(_lastContactPoint, 0.025f);
                Gizmos.DrawRay(_lastContactPoint, _lastContactNormal * 0.2f);
            }

            // 4. Floating Scene telemetry
            if (showSceneLabels)
            {
                float slideVol = _slideChannel != null ? _slideChannel.TargetVolume : 0f;
                string zoneDisplay = string.IsNullOrEmpty(_activeZoneTag) ? "None" : _activeZoneTag;
                string label = $"[{(_isInContact ? "Contact" : "Free")}] Zone: {zoneDisplay}\n" +
                               $"Slide Vol: {slideVol:F2}\n" +
                               $"Tags: {_lastDebugTags}\n" +
                               $"Clip: {_lastDebugClip}";

                UnityEditor.Handles.Label(transform.position + Vector3.up * (limbRadius + 0.15f), label);
            }
        }
#endif
    }

    public class LimbAudioControllerUpdater : CustomBehaviourUpdater<LimbAudioControllerUpdater, LimbAudioController>
    {

        public static int ExecutionPriority => CustomAnimatorUpdater.FinalAnimationBehaviourPriority + 50; // Run after IK/Animator updates so the limb's final pose is used for audio sampling

        public override int Priority => ExecutionPriority;

    }

}
