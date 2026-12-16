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

        [System.Serializable]
        public struct CollisionCapsule
        {
            [Tooltip("The bone transform this capsule follows. If null, uses this object's transform.")]
            public Transform targetBone;

            [Tooltip("Local position offset relative to the target bone.")]
            public Vector3 positionOffset;

            [Tooltip("Local Euler rotation offset relative to the target bone.")]
            public Vector3 rotationOffset;

            [Tooltip("Total height of the capsule (including end caps).")]
            public float height;

            [Tooltip("Radius of the capsule.")]
            public float radius;
        }

        [Header("Shape Cast Settings")]
        [SerializeField]
        private CollisionCapsule[] collisionCapsules = new CollisionCapsule[]
        {
            new CollisionCapsule { height = 0.2f, radius = 0.04f }
        };

        private readonly RaycastHit[] _capsuleCastHits = new RaycastHit[12];
        private Vector3[] _prevCapsuleStarts;
        private Vector3[] _prevCapsuleEnds;

        [Tooltip("Global local position offset applied on top of every capsule's individual offset (e.g., for shoe sole thickness).")]
        [SerializeField] private Vector3 globalCapsulePositionOffset = Vector3.zero;

        [Tooltip("Global local Euler rotation offset applied on top of every capsule's individual rotation offset.")]
        [SerializeField] private Vector3 globalCapsuleRotationOffset = Vector3.zero;

        /// <summary>
        /// Sets an additional local position offset applied to all capsules (e.g., downward offset for thick shoe soles).
        /// Re-syncs previous capsule poses to prevent false velocity spikes on the frame the offset changes.
        /// </summary>
        public void SetGlobalCapsulePositionOffset(Vector3 localPositionOffset)
        {
            globalCapsulePositionOffset = localPositionOffset;
            if (_hasInitializedPosition)
            {
                SyncPreviousCapsulePoses();
            }
        }

        /// <summary>
        /// Sets an additional local Euler rotation offset applied to all capsules.
        /// Re-syncs previous capsule poses to prevent false velocity spikes on the frame the offset changes.
        /// </summary>
        public void SetGlobalCapsuleRotationOffset(Vector3 localEulerOffset)
        {
            globalCapsuleRotationOffset = localEulerOffset;
            if (_hasInitializedPosition)
            {
                SyncPreviousCapsulePoses();
            }
        }

        /// <summary>
        /// Sets both global local position and Euler rotation offsets applied to all capsules at once.
        /// Re-syncs previous capsule poses to prevent false velocity spikes on the frame the offset changes.
        /// </summary>
        public void SetGlobalCapsuleOffsets(Vector3 localPositionOffset, Vector3 localEulerOffset)
        {
            globalCapsulePositionOffset = localPositionOffset;
            globalCapsuleRotationOffset = localEulerOffset;
            if (_hasInitializedPosition)
            {
                SyncPreviousCapsulePoses();
            }
        }

        /// <summary>
        /// Resets the global capsule position and rotation offsets back to zero.
        /// Re-syncs previous capsule poses to prevent false velocity spikes on the frame the offset changes.
        /// </summary>
        public void ClearGlobalCapsuleOffsets()
        {
            globalCapsulePositionOffset = Vector3.zero;
            globalCapsuleRotationOffset = Vector3.zero;
            if (_hasInitializedPosition)
            {
                SyncPreviousCapsulePoses();
            }
        }

        [Tooltip("Number of recent frames sampled to find peak pre-impact velocity (prevents single-frame solver dampening).")]
        [Range(1, 10)]
        [SerializeField] private int velocityHistoryFrames = 4;

        private Vector3[,] _capsuleVelocityHistory;
        private int _velocityHistoryIndex;
        private int _velocityHistoryCount;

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
        [Tooltip("Range of pitch values applied to impact sounds based on normalized intensity (0-1).")]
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

        [Header("Limb Weight Modulation")]
        [Tooltip("When enabled, scales impact and slide pitch/volume based on limb/character weight.")]
        [SerializeField] private bool useWeightModulation = false;

        [Tooltip("Minimum and maximum reference weight (e.g., 50kg lean to 180kg muscular/heavy).")]
        [SerializeField] private Vector2 weightRange = new Vector2(50f, 180f);

        [Tooltip("Current weight value within weightRange. Updated at runtime via SetLimbWeight.")]
        [SerializeField] private float currentWeight = 75f;

        [Tooltip("Volume multiplier applied at [Min Weight, Max Weight].")]
        [SerializeField] private Vector2 weightVolumeMultiplier = new Vector2(0.85f, 1.35f);

        [Tooltip("Pitch multiplier applied at [Min Weight, Max Weight] (heavier = lower pitch).")]
        [SerializeField] private Vector2 weightPitchMultiplier = new Vector2(1.08f, 0.82f);

        /// <summary>
        /// Sets the raw weight (e.g., in kg) and clamps it against weightRange.
        /// </summary>
        public void SetLimbWeight(float weight)
        {
            currentWeight = weight;
        }

        /// <summary>
        /// Sets the weight using a normalized 0..1 slider (0 = min weight, 1 = max weight).
        /// </summary>
        public void SetNormalizedLimbWeight(float normalized01)
        {
            currentWeight = Mathf.Lerp(weightRange.x, weightRange.y, Mathf.Clamp01(normalized01));
        }

        private void GetWeightMultipliers(out float volumeMult, out float pitchMult)
        {
            if (!useWeightModulation)
            {
                volumeMult = 1f;
                pitchMult = 1f;
                return;
            }

            float t = Mathf.Clamp01(Mathf.InverseLerp(weightRange.x, weightRange.y, currentWeight));
            volumeMult = Mathf.Lerp(weightVolumeMultiplier.x, weightVolumeMultiplier.y, t);
            pitchMult = Mathf.Lerp(weightPitchMultiplier.x, weightPitchMultiplier.y, t);
        }


        [Header("Debug Gizmos")]
        [SerializeField] private bool showGizmos = true;
        [SerializeField] private bool showSceneLabels = true;
        [SerializeField] private bool printDebugLogs = false;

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
            SyncPreviousCapsulePoses();
            ResetVelocityHistory();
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
            float dt = Time.deltaTime;
            if (dt <= Mathf.Epsilon) return;

            if (collisionCapsules == null || collisionCapsules.Length == 0) return;

            if (!_hasInitializedPosition || _prevCapsuleStarts == null || _prevCapsuleStarts.Length != collisionCapsules.Length)
            {
                SyncPreviousCapsulePoses();
                _hasInitializedPosition = true;
                return;
            }

            EvaluateLimbContact(dt);

            _slideChannel.UpdateAudio(dt, volumeFadeSpeed, surfaceCrossfadeSpeed);
            SyncPreviousCapsulePoses();
        }

        private void ResetVelocityHistory()
        {
            int count = collisionCapsules != null ? collisionCapsules.Length : 0;
            int frames = Mathf.Max(1, velocityHistoryFrames);
            _capsuleVelocityHistory = new Vector3[count, frames];
            _velocityHistoryIndex = 0;
            _velocityHistoryCount = 0;
        }

        private void SyncPreviousCapsulePoses()
        {
            if (collisionCapsules == null) return;

            if (_prevCapsuleStarts == null || _prevCapsuleStarts.Length != collisionCapsules.Length)
            {
                _prevCapsuleStarts = new Vector3[collisionCapsules.Length];
                _prevCapsuleEnds = new Vector3[collisionCapsules.Length];
            }

            for (int i = 0; i < collisionCapsules.Length; i++)
            {
                GetCapsuleWorldEndpoints(collisionCapsules[i], out _prevCapsuleStarts[i], out _prevCapsuleEnds[i], out _);
            }
        }

        private void GetCapsuleWorldEndpoints(CollisionCapsule cap, out Vector3 point1, out Vector3 point2, out float radius)
        {
            Transform refTransform = cap.targetBone != null ? cap.targetBone : transform;

            Quaternion combinedLocalRot = Quaternion.Euler(cap.rotationOffset) * Quaternion.Euler(globalCapsuleRotationOffset);
            Quaternion worldRot = refTransform.rotation * combinedLocalRot;

            Vector3 combinedLocalPos = cap.positionOffset + globalCapsulePositionOffset;
            Vector3 worldCenter = refTransform.TransformPoint(combinedLocalPos);

            radius = Mathf.Max(0.001f, cap.radius);
            float halfSegment = Mathf.Max(0f, (cap.height * 0.5f) - radius);
            Vector3 upOffset = worldRot * (Vector3.up * halfSegment);

            point1 = worldCenter + upOffset;
            point2 = worldCenter - upOffset;
        }

        private void EvaluateLimbContact(float dt)
        {
            int capsuleCount = collisionCapsules.Length;
            int historyLength = Mathf.Max(1, velocityHistoryFrames);

            if (_capsuleVelocityHistory == null ||
                _capsuleVelocityHistory.GetLength(0) != capsuleCount ||
                _capsuleVelocityHistory.GetLength(1) != historyLength)
            {
                ResetVelocityHistory();
            }

            bool hitFound = false;
            RaycastHit activeHit = default;
            Vector3 activeVelocity = Vector3.zero;
            int activeCapsuleIndex = 0;
            float bestHitDistance = float.MaxValue;

            for (int i = 0; i < capsuleCount; i++)
            {
                GetCapsuleWorldEndpoints(collisionCapsules[i], out Vector3 currStart, out Vector3 currEnd, out float radius);
                Vector3 prevStart = _prevCapsuleStarts[i];
                Vector3 prevEnd = _prevCapsuleEnds[i];

                Vector3 prevCenter = (prevStart + prevEnd) * 0.5f;
                Vector3 currCenter = (currStart + currEnd) * 0.5f;
                Vector3 displacement = currCenter - prevCenter;
                float distance = displacement.magnitude;

                // Track fastest point on the capsule (captures rotational swing at the tips)
                Vector3 velStart = (currStart - prevStart) / dt;
                Vector3 velEnd = (currEnd - prevEnd) / dt;
                Vector3 velCenter = displacement / dt;

                Vector3 fastestPointVelocity = velCenter;
                float maxSqrMag = velCenter.sqrMagnitude;
                if (velStart.sqrMagnitude > maxSqrMag)
                {
                    fastestPointVelocity = velStart;
                    maxSqrMag = velStart.sqrMagnitude;
                }
                if (velEnd.sqrMagnitude > maxSqrMag)
                {
                    fastestPointVelocity = velEnd;
                }

                // Record into ring buffer
                _capsuleVelocityHistory[i, _velocityHistoryIndex] = fastestPointVelocity;

                // 1. Swept CapsuleCast along frame movement
                if (distance > 0.0001f)
                {
                    Vector3 sweepDir = displacement / distance;
                    if (TryCapsuleCastFiltered(prevStart, prevEnd, radius, sweepDir, distance + contactSkinWidth, out RaycastHit sweepHit))
                    {
                        if (sweepHit.distance < bestHitDistance)
                        {
                            bestHitDistance = sweepHit.distance;
                            activeHit = sweepHit;
                            activeVelocity = fastestPointVelocity;
                            activeCapsuleIndex = i;
                            hitFound = true;
                        }
                    }
                }

                // 2. Stationary/resting contact fallback if already touching a surface
                if (!hitFound && _isInContact)
                {
                    Vector3 probeOffset = _lastContactNormal * (radius * 0.5f);
                    if (TryCapsuleCastFiltered(currStart + probeOffset, currEnd + probeOffset, radius * 0.85f, -_lastContactNormal, radius + contactSkinWidth, out RaycastHit restHit))
                    {
                        if (restHit.distance < bestHitDistance)
                        {
                            bestHitDistance = restHit.distance;
                            activeHit = restHit;
                            activeVelocity = fastestPointVelocity;
                            activeCapsuleIndex = i;
                            hitFound = true;
                        }
                    }
                }
            }

            // Advance ring buffer cursor
            _velocityHistoryIndex = (_velocityHistoryIndex + 1) % historyLength;
            if (_velocityHistoryCount < historyLength)
            {
                _velocityHistoryCount++;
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

            // 3. Handle Impact on initial contact using peak approach speed across recent frames
            float approachSpeed = GetPeakApproachSpeed(activeCapsuleIndex, activeHit.normal);
            if (!_isInContact && approachSpeed >= minImpactSpeed && Time.time - _lastImpactTime >= impactCooldown)
            {
                TriggerImpact(activeHit, approachSpeed);
            }

            _isInContact = true;

            // 4. Handle Continuous Sliding along the surface tangent
            Vector3 tangentialVelocity = Vector3.ProjectOnPlane(activeVelocity, activeHit.normal);
            float slideSpeed = tangentialVelocity.magnitude;

            if (slideLibrary != null && slideSpeed >= minSlideSpeed)
            {
                GetWeightMultipliers(out float weightVolMult, out float weightPitchMult);

                float slideIntensity = Mathf.Clamp01(Mathf.InverseLerp(minSlideSpeed, maxSlideSpeed, slideSpeed));
                _slideChannel.TargetVolume = Mathf.Clamp01(slideVolumeCurve.Evaluate(slideIntensity) * weightVolMult);
                _slideChannel.TargetPitch = Mathf.Clamp(slidePitchCurve.Evaluate(slideIntensity) * weightPitchMult, 0.1f, 3f);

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

        private float GetPeakApproachSpeed(int capsuleIndex, Vector3 surfaceNormal)
        {
            float peakSpeed = 0f;
            for (int f = 0; f < _velocityHistoryCount; f++)
            {
                Vector3 sampleVel = _capsuleVelocityHistory[capsuleIndex, f];
                float approach = Vector3.Dot(-sampleVel, surfaceNormal);
                if (approach > peakSpeed)
                {
                    peakSpeed = approach;
                }
            }
            return peakSpeed;
        }

        private bool TryCapsuleCastFiltered(Vector3 point1, Vector3 point2, float radius, Vector3 direction, float maxDistance, out RaycastHit closestValidHit)
        {
            closestValidHit = default;
            int hitCount = Physics.CapsuleCastNonAlloc(point1, point2, radius, direction, _capsuleCastHits, maxDistance, surfaceMask, QueryTriggerInteraction.Ignore);

            float closestDist = float.MaxValue;
            bool found = false;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit candidate = _capsuleCastHits[i];
                if (candidate.collider == null || _ignoredColliders.Contains(candidate.collider))
                {
                    continue;
                }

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

            GetWeightMultipliers(out float weightVolMult, out float weightPitchMult);

            float intensity = Mathf.InverseLerp(minImpactSpeed, maxImpactSpeed, approachSpeed);
            float volume = Mathf.Clamp01(impactVolumeCurve.Evaluate(intensity) * weightVolMult); 
            float pitch = Mathf.Lerp(impactPitchRange.x, impactPitchRange.y, intensity)
                          * Mathf.Lerp(0.95f, 1.05f, UnityEngine.Random.value)
                          * weightPitchMult;

            _impactSource.pitch = Mathf.Clamp(pitch, 0.1f, 3f);
            _impactSource.PlayOneShot(clip, volume);
            _lastImpactTime = Time.time;

#if UNITY_EDITOR
            if (printDebugLogs) Debug.Log($"[LimbAudioController] Impact triggered on '{gameObject.name}' at {hit.point} with tags [{_lastDebugTags}] -> Clip: {_lastDebugClip}, Volume: {volume:F2}, Pitch: {pitch:F2} Intensity: {intensity:F2} ApproachSpeed: {approachSpeed:F2}");
#endif
        }

        private AudioClip QueryLibraryWithZone(SurfaceAudioLibrary targetLibrary, RaycastHit hit)
        {
            SurfaceAudioSampler.GatherSurfaceTags(hit, _tagBuffer, terrainWeightThreshold);

            // 1. Inject directional zone tag (e.g., "Palm", "Sole", "Heel")
            if (!string.IsNullOrEmpty(_activeZoneTag))
            {
                _tagBuffer.Add(_activeZoneTag);
            }

            // 2. Inject equipment tags OR fallback default tags (e.g., "Boot" vs "Barefoot")
            List<string> limbTags = _hasEquipmentOverride ? _activeEquipmentTags : defaultLimbTags;
            if (limbTags != null)
            {
                for (int i = 0; i < limbTags.Count; i++)
                {
                    if (!string.IsNullOrEmpty(limbTags[i]))
                    {
                        _tagBuffer.Add(limbTags[i]);
                    }
                }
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

        [Header("Limb Identity Tags")]
        [Tooltip("Tags injected when no equipment override is active (e.g., 'Barefoot', 'BareHand').")]
        [SerializeField] private List<string> defaultLimbTags = new List<string>() { "BareHand" };

        private readonly List<string> _activeEquipmentTags = new List<string>();
        private bool _hasEquipmentOverride;

        /// <summary>
        /// Replaces active limb tags with gear-specific tags (e.g., "LeatherGlove", "CombatBoot").
        /// Pass null or empty to revert to defaultLimbTags.
        /// </summary>
        public void SetEquipmentTags(IEnumerable<string> tags)
        {
            _activeEquipmentTags.Clear();

            if (tags != null)
            {
                foreach (string tag in tags)
                {
                    if (!string.IsNullOrWhiteSpace(tag) && !_activeEquipmentTags.Contains(tag))
                    {
                        _activeEquipmentTags.Add(tag);
                    }
                }
            }

            _hasEquipmentOverride = _activeEquipmentTags.Count > 0;
        }

        /// <summary>
        /// Convenience overload for single-tag equipment (e.g., "Sneaker", "MetalGauntlet").
        /// </summary>
        public void SetEquipmentTag(string tag)
        {
            _activeEquipmentTags.Clear();

            if (!string.IsNullOrWhiteSpace(tag))
            {
                _activeEquipmentTags.Add(tag);
                _hasEquipmentOverride = true;
            }
            else
            {
                _hasEquipmentOverride = false;
            }
        }

        /// <summary>
        /// Clears equipment tags and restores defaultLimbTags (e.g., "Barefoot").
        /// </summary>
        public void ClearEquipmentTags()
        {
            _activeEquipmentTags.Clear();
            _hasEquipmentOverride = false;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!showGizmos) return;

            float maxVisualRadius = 0.05f;

            // 1. Draw all configured Collision Capsules
            if (collisionCapsules != null)
            {
                Gizmos.color = _isInContact ? new Color(0.2f, 1f, 0.4f, 0.55f) : new Color(1f, 0.75f, 0.2f, 0.55f);

                for (int i = 0; i < collisionCapsules.Length; i++)
                {
                    CollisionCapsule cap = collisionCapsules[i];
                    GetCapsuleWorldEndpoints(cap, out Vector3 p1, out Vector3 p2, out float radius);
                    maxVisualRadius = Mathf.Max(maxVisualRadius, radius);

                    Transform refTransform = cap.targetBone != null ? cap.targetBone : transform;
                    Quaternion combinedLocalRot = Quaternion.Euler(cap.rotationOffset) * Quaternion.Euler(globalCapsuleRotationOffset);
                    Quaternion worldRot = refTransform.rotation * combinedLocalRot;

                    Gizmos.DrawWireSphere(p1, radius);
                    Gizmos.DrawWireSphere(p2, radius);

                    Vector3 forwardOffset = worldRot * (Vector3.forward * radius);
                    Vector3 rightOffset = worldRot * (Vector3.right * radius);

                    Gizmos.DrawLine(p1 + forwardOffset, p2 + forwardOffset);
                    Gizmos.DrawLine(p1 - forwardOffset, p2 - forwardOffset);
                    Gizmos.DrawLine(p1 + rightOffset, p2 + rightOffset);
                    Gizmos.DrawLine(p1 - rightOffset, p2 - rightOffset);
                }
            }

            // 2. Draw local directional zone vectors (Palm, Knuckles, Sole, etc.)
            if (sideZones != null)
            {
                for (int i = 0; i < sideZones.Count; i++)
                {
                    LimbSideZone zone = sideZones[i];
                    if (zone.localDirection.sqrMagnitude < 0.001f) continue;

                    Vector3 worldDir = transform.TransformDirection(zone.localDirection.normalized);
                    bool isActiveZone = Application.isPlaying && _isInContact && zone.zoneTag == _activeZoneTag;

                    Gizmos.color = isActiveZone ? Color.cyan : new Color(0.5f, 0.8f, 1f, 0.6f);
                    Vector3 tip = transform.position + worldDir * (maxVisualRadius + 0.08f);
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

                UnityEditor.Handles.Label(transform.position + Vector3.up * (maxVisualRadius + 0.15f), label);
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
