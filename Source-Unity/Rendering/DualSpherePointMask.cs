#if UNITY_2017_1_OR_NEWER

using System;
using System.Collections;
using System.Collections.Generic;

using UnityEngine;

using Unity.Mathematics;
using Swole.API;

namespace Swole.Rendering
{

    /// <summary>
    /// Given two end points and accompanying values, can determine if a point should be masked and/or pulled towards the given pull points. Useful for masking points that should be "under" an object, such as a hat.
    /// </summary>
    [ExecuteAlways]
    public class DualSpherePointMask : MonoBehaviour, ICustomUpdatableBehaviour
    {
        public const int MaxMasks = 16;

        public enum MaskMode
        {
            Mask = 0,
            Exclude = 1,
            Override = 2,
            Add = 3,
            Multiply = 4,
            Subtract = 5
        }

        public enum InfluenceShape
        {
            Capsule = 0,
            Spheres = 1,
            Box = 2
        }

        [Serializable]
        public class MaskData
        {
            [Tooltip("Optional label to help organize masks in the Inspector.")]
            public string name = "Mask";

            [Tooltip("All masks are evaluated strictly in list order; each one only affects the result accumulated by the masks above it.\nMask: Stacks (max) with the current result.\nExclude: Reduces the current result (protects from earlier masks).\nOverride: Replaces the current result with this mask's effect (scaled by its clip/pull end blends), weighted by Blend and influence.\nAdd: Adds to the current result.\nMultiply: Scales the current result by this mask's value.\nSubtract: Subtracts from the current result.")]
            public MaskMode mode = MaskMode.Mask;

            [Tooltip("If true, the pull channel uses Pull Mode instead of Mode (Mode then only applies to clipping).")]
            public bool separatePullMode = false;

            [Tooltip("Blend operation for the pull channel when Separate Pull Mode is enabled.")]
            public MaskMode pullMode = MaskMode.Mask;

            public MaskMode ClipMode => mode;
            public MaskMode PullMode => separatePullMode ? pullMode : mode;

            [Tooltip("Overall strength multiplier for this mask (0 = off, 1 = full effect).")]
            [Range(0f, 1f)]
            public float blend = 1f;

            [Tooltip("Shifts where the transition occurs between Point A and Point B (-1 = completes at A, 0 = full length, +1 = holds A until B).")]
            [Range(-0.99f, 0.99f)]
            public float segmentBias = 0f;

            [Tooltip("Curve exponent controlling how sharply values transition from Point A to Point B (1 = linear, >1 = holds A longer, <1 = transitions earlier).")]
            public float segmentExponent = 1f;

            [Tooltip("Applies a smooth S-curve (zero slope at both ends) to the transition between Point A and Point B.")]
            public bool segmentSmoothstep = false;

            [Tooltip("Additional segment bias applied only to clip values, on top of the shared segment curve.")]
            [Range(-0.99f, 0.99f)]
            public float clipSegmentBias = 0f;

            [Tooltip("Additional segment exponent applied only to clip values, on top of the shared segment curve.")]
            public float clipSegmentExponent = 1f;

            [Tooltip("Additional segment bias applied only to pull values, on top of the shared segment curve.")]
            [Range(-0.99f, 0.99f)]
            public float pullSegmentBias = 0f;

            [Tooltip("Additional segment exponent applied only to pull values, on top of the shared segment curve.")]
            public float pullSegmentExponent = 1f;

            [Header("Influence")]
            [Tooltip("If true, this mask only affects vertices inside its influence shape, fading out over the feather distance.")]
            public bool useInfluenceRadius = false;

            [Tooltip("Capsule: radius around the A-B axis.\nSpheres: union of a sphere around Point A and a sphere around Point B.\nBox: oriented box (uses Influence Feather A as feather).")]
            public InfluenceShape influenceShape = InfluenceShape.Capsule;

            [Tooltip("Influence radius at Point A (Capsule/Spheres).")]
            public float influenceRadiusA = 1f;

            [Tooltip("Influence radius at Point B (Capsule/Spheres).")]
            public float influenceRadiusB = 1f;

            [Tooltip("Feather distance inward from the influence edge at Point A (0 = hard edge). Used as the box feather for Box shape.")]
            public float influenceFeatherA = 0f;

            [Tooltip("Feather distance inward from the influence edge at Point B (0 = hard edge).")]
            public float influenceFeatherB = 0f;

            [Tooltip("Local center of the influence box (Box shape).")]
            public Vector3 influenceBoxCenter = Vector3.zero;

            [Tooltip("Local size of the influence box (Box shape).")]
            public Vector3 influenceBoxSize = Vector3.one;

            [Tooltip("Local rotation of the influence box (Box shape).")]
            public Vector3 influenceBoxRotation = Vector3.zero;

            [Tooltip("If true, caches transformed points and skips matrix math every frame. Call MarkDirty() if moved via script.")]
            public bool isStatic = false;

            [Tooltip("If true, evaluates coordinates in the target renderer's local Object Space instead of World Space.")]
            public bool isObjectSpace = false;

            [Tooltip("If true, evaluates local mask coordinates relative to transform.parent instead of this component's own transform.")]
            public bool isParentRelative = false;

            [Tooltip("If true, the mask shape/influence is evaluated against the unskinned (reshaped, pre-skinning) vertex using this mask's geometry as it is when the character is in its reset/bind pose. Pull targets still use the animated mask, so vertices are pulled toward where the mask currently is.")]
            public bool evaluateInBindPose = false;

            [Tooltip("Default (false): Vertices OUTSIDE Clip Max are 100% hidden, fading to 0% inside Clip Min.\nInverted (true): Vertices INSIDE Clip Min are 100% hidden, fading to 0% outside Clip Max.")]
            public bool invertClip = false;

            [Tooltip("Default (false): Vertices OUTSIDE Pull Max are pulled at 100% strength, fading to 0% inside Pull Min.\nInverted (true): Vertices INSIDE Pull Min are pulled at 100% strength, fading to 0% outside Pull Max.")]
            public bool invertPull = false;

            [Header("Point A")]
            [Tooltip("Local start position of the capsule.")]
            public Vector3 pointA;

            [Tooltip("Hide (clip) strength multiplier at Point A (0 = no hiding at A, 1 = full hiding at A). Multiplied by overall Blend.")]
            [Range(0f, 1f)]
            public float clipBlendA = 1f;

            [Tooltip("Inner hide radius at Point A. Default: 0% hidden inside this sphere. Inverted: 100% hidden inside this sphere.")]
            public float clipRadiusMinA = 0.5f;

            [Tooltip("Outer hide radius at Point A. Default: 100% hidden outside this sphere. Inverted: 0% hidden outside this sphere.")]
            public float clipRadiusMaxA = 1f;

            [Tooltip("Falloff curve between Clip Radius Min and Max at Point A (1 = linear, >1 = sharper edge, <1 = softer edge).")]
            public float clipExponentA = 1f;

            [Tooltip("Inverts clipping at Point A. The global Invert Clip toggle flips this.")]
            public bool invertClipA = false;

            [Tooltip("Pull strength multiplier at Point A (0 = no pulling at A, 1 = full pulling at A). Multiplied by overall Blend.")]
            [Range(0f, 1f)]
            public float pullBlendA = 1f;

            [Tooltip("Local offset from Point A that vertices are pulled toward. Ignored in Exclude mode.")]
            public Vector3 pullOriginA;

            [Tooltip("Inner pull radius at Point A. Default: 0% pulled inside this sphere. Inverted: 100% pulled inside this sphere.")]
            public float pullRadiusMinA = 1.5f;

            [Tooltip("Outer pull radius at Point A. Default: 100% pulled outside this sphere. Inverted: 0% pulled outside this sphere.")]
            public float pullRadiusMaxA = 2f;

            [Tooltip("Falloff curve between Pull Radius Min and Max at Point A (1 = linear, >1 = sharper edge, <1 = softer edge).")]
            public float pullExponentA = 1f;

            [Tooltip("Inverts pulling at Point A. The global Invert Pull toggle flips this.")]
            public bool invertPullA = false;

            [Header("Point B")]
            [Tooltip("Local end position of the capsule.")]
            public Vector3 pointB = Vector3.up;

            [Tooltip("Hide (clip) strength multiplier at Point B (0 = no hiding at B, 1 = full hiding at B). Multiplied by overall Blend.")]
            [Range(0f, 1f)]
            public float clipBlendB = 1f;

            [Tooltip("Inner hide radius at Point B. Default: 0% hidden inside this sphere. Inverted: 100% hidden inside this sphere.")]
            public float clipRadiusMinB = 0.5f;

            [Tooltip("Outer hide radius at Point B. Default: 100% hidden outside this sphere. Inverted: 0% hidden outside this sphere.")]
            public float clipRadiusMaxB = 1f;

            [Tooltip("Falloff curve between Clip Radius Min and Max at Point B (1 = linear, >1 = sharper edge, <1 = softer edge).")]
            public float clipExponentB = 1f;

            [Tooltip("Inverts clipping at Point B. The global Invert Clip toggle flips this.")]
            public bool invertClipB = false;

            [Tooltip("Pull strength multiplier at Point B (0 = no pulling at B, 1 = full pulling at B). Multiplied by overall Blend.")]
            [Range(0f, 1f)]
            public float pullBlendB = 1f;

            [Tooltip("Local offset from Point B that vertices are pulled toward. Ignored in Exclude mode.")]
            public Vector3 pullOriginB;

            [Tooltip("Inner pull radius at Point B. Default: 0% pulled inside this sphere. Inverted: 100% pulled inside this sphere.")]
            public float pullRadiusMinB = 1.5f;

            [Tooltip("Outer pull radius at Point B. Default: 100% pulled outside this sphere. Inverted: 0% pulled outside this sphere.")]
            public float pullRadiusMaxB = 2f;

            [Tooltip("Falloff curve between Pull Radius Min and Max at Point B (1 = linear, >1 = sharper edge, <1 = softer edge).")]
            public float pullExponentB = 1f;

            [Tooltip("Radius of the pull target sphere at Point A. Vertices are pulled onto this sphere's surface instead of to its center; vertices already inside are not moved. 0 = pull to a point.")]
            [Min(0f)]
            public float pullTargetRadiusA = 0f;

            [Tooltip("Radius of the pull target sphere at Point B. Vertices are pulled onto this sphere's surface instead of to its center; vertices already inside are not moved. 0 = pull to a point.")]
            [Min(0f)]
            public float pullTargetRadiusB = 0f;

            [Tooltip("Inverts pulling at Point B. The global Invert Pull toggle flips this.")]
            public bool invertPullB = false;

            public bool EffectiveInvertClipA => invertClip != invertClipA;
            public bool EffectiveInvertClipB => invertClip != invertClipB;
            public bool EffectiveInvertPullA => invertPull != invertPullA;
            public bool EffectiveInvertPullB => invertPull != invertPullB;

            [NonSerialized] private bool isCached;
            [NonSerialized] internal Vector4 cachedPointA;
            [NonSerialized] internal Vector4 cachedPointB;
            [NonSerialized] internal Vector4 cachedPullA;
            [NonSerialized] internal Vector4 cachedPullB;
            [NonSerialized] internal Vector4 cachedRadiiA;
            [NonSerialized] internal Vector4 cachedRadiiB;
            [NonSerialized] internal Vector4 cachedExponents;
            [NonSerialized] internal Vector4 cachedBlends;
            [NonSerialized] internal Vector4 cachedSegmentCurves;
            [NonSerialized] internal Vector4 cachedInfluence;
            [NonSerialized] internal Vector4 cachedBoxCenter;
            [NonSerialized] internal Vector4 cachedBoxAxisX;
            [NonSerialized] internal Vector4 cachedBoxAxisY;
            [NonSerialized] internal Vector4 cachedBoxAxisZ;

            // World-space geometry captured while the animator is in its reset pose
            [NonSerialized] internal bool hasBindGeometry;
            [NonSerialized] internal Vector3 bindPointA, bindPointB, bindBoxCenter, bindBoxAxisX, bindBoxAxisY, bindBoxAxisZ;

            internal void UpdateBindGeometry(Transform t)
            {
                if (!evaluateInBindPose || isObjectSpace)
                {
                    hasBindGeometry = false;
                    return;
                }

                bindPointA = GetEvalPointA(t);
                bindPointB = GetEvalPointB(t);
                GetEvalInfluenceBox(t, out bindBoxCenter, out bindBoxAxisX, out bindBoxAxisY, out bindBoxAxisZ);
                hasBindGeometry = true;
            }

            public void GetEvalInfluenceBox(Transform t, out Vector3 center, out Vector3 axisX, out Vector3 axisY, out Vector3 axisZ)
            {
                Quaternion rot = Quaternion.Euler(influenceBoxRotation);
                Vector3 half = influenceBoxSize * 0.5f;
                center = influenceBoxCenter;
                axisX = rot * new Vector3(half.x, 0f, 0f);
                axisY = rot * new Vector3(0f, half.y, 0f);
                axisZ = rot * new Vector3(0f, 0f, half.z);
                if (isObjectSpace) return;

                Transform refT = GetReferenceTransform(t);
                center = refT.TransformPoint(center);
                axisX = refT.TransformVector(axisX);
                axisY = refT.TransformVector(axisY);
                axisZ = refT.TransformVector(axisZ);
            }

            private static float BoxSDF(Vector3 p, Vector3 center, Vector3 ax, Vector3 ay, Vector3 az)
            {
                Vector3 local = p - center;
                Vector3 he = new Vector3(ax.magnitude, ay.magnitude, az.magnitude);
                Vector3 proj = new Vector3(
                    Vector3.Dot(local, ax / Mathf.Max(he.x, 1e-5f)),
                    Vector3.Dot(local, ay / Mathf.Max(he.y, 1e-5f)),
                    Vector3.Dot(local, az / Mathf.Max(he.z, 1e-5f)));
                Vector3 q = new Vector3(Mathf.Abs(proj.x) - he.x, Mathf.Abs(proj.y) - he.y, Mathf.Abs(proj.z) - he.z);
                Vector3 qPos = Vector3.Max(q, Vector3.zero);
                return qPos.magnitude + Mathf.Min(Mathf.Max(q.x, Mathf.Max(q.y, q.z)), 0f);
            }

            private static float InfluenceFromSDF(float sdf, float feather)
            {
                if (feather > 1e-4f) return 1f - math.smoothstep(-feather, 0f, sdf);
                return sdf <= 0f ? 1f : 0f;
            }

            public void MarkDirty() => isCached = false;

            private Transform GetReferenceTransform(Transform t) => (isParentRelative && t.parent != null) ? t.parent : t;

            public Vector3 GetEvalPointA(Transform t)
            {
                if (isObjectSpace) return pointA;
                return GetReferenceTransform(t).TransformPoint(pointA);
            }

            public Vector3 GetEvalPointB(Transform t)
            {
                if (isObjectSpace) return pointB;
                return GetReferenceTransform(t).TransformPoint(pointB);
            }

            public Vector3 GetEvalPullOriginA(Transform t)
            {
                if (isObjectSpace) return pointA + pullOriginA;
                return GetReferenceTransform(t).TransformPoint(pointA + pullOriginA);
            }

            public Vector3 GetEvalPullOriginB(Transform t)
            {
                if (isObjectSpace) return pointB + pullOriginB;
                return GetReferenceTransform(t).TransformPoint(pointB + pullOriginB);
            }

            private static float ApplyBias(float t, float bias, float exponent)
            {
                float clampedBias = Mathf.Clamp(bias, -0.99f, 0.99f);
                t = clampedBias >= 0f
                    ? math.saturate((t - clampedBias) / (1f - clampedBias))
                    : math.saturate(t / (1f + clampedBias));
                return math.pow(t, exponent <= 0f ? 1f : exponent);
            }

            public float EvaluateClipSegmentCurve(float segT) => ApplyBias(segT, clipSegmentBias, clipSegmentExponent);
            public float EvaluatePullSegmentCurve(float segT) => ApplyBias(segT, pullSegmentBias, pullSegmentExponent);

            public float EvaluateSegmentCurve(float rawSegT)
            {
                float t = ApplyBias(rawSegT, segmentBias, segmentExponent);

                if (segmentSmoothstep)
                {
                    t = math.smoothstep(0f, 1f, t);
                }
                return t;
            }

            public void UpdatePackedData(Transform t)
            {
                if (isStatic && isCached && Application.isPlaying) return;

                Vector3 pA = GetEvalPointA(t);
                Vector3 pB = GetEvalPointB(t);
                Vector3 pullA = GetEvalPullOriginA(t);
                Vector3 pullB = GetEvalPullOriginB(t);

                int flags = (invertClip ? 2 : 0)
                          | (invertPull ? 4 : 0)
                          | (segmentSmoothstep ? 8 : 0)
                          | (isObjectSpace ? 16 : 0)
                          | (useInfluenceRadius ? 64 : 0)
                          | (((int)influenceShape & 3) << 7)
                          | (((int)ClipMode & 7) << 9)
                          | (((int)PullMode & 7) << 12)
                          | (EffectiveInvertClipA ? (1 << 15) : 0)
                          | (EffectiveInvertClipB ? (1 << 16) : 0)
                          | (EffectiveInvertPullA ? (1 << 17) : 0)
                          | (EffectiveInvertPullB ? (1 << 18) : 0)
                          | (evaluateInBindPose ? (1 << 19) : 0);

                float safeBias = Mathf.Clamp(segmentBias, -0.99f, 0.99f);
                float safeSegExp = segmentExponent <= 0f ? 1f : segmentExponent;

                cachedPointA = new Vector4(pA.x, pA.y, pA.z, blend);
                cachedPointB = new Vector4(pB.x, pB.y, pB.z, flags);
                cachedPullA = new Vector4(pullA.x, pullA.y, pullA.z, safeBias);
                cachedPullB = new Vector4(pullB.x, pullB.y, pullB.z, safeSegExp);

                cachedRadiiA = new Vector4(clipRadiusMinA, clipRadiusMaxA, pullRadiusMinA, pullRadiusMaxA);
                cachedRadiiB = new Vector4(clipRadiusMinB, clipRadiusMaxB, pullRadiusMinB, pullRadiusMaxB);
                cachedExponents = new Vector4(
                    clipExponentA <= 0f ? 1f : clipExponentA,
                    clipExponentB <= 0f ? 1f : clipExponentB,
                    pullExponentA <= 0f ? 1f : pullExponentA,
                    pullExponentB <= 0f ? 1f : pullExponentB
                );
                cachedBlends = new Vector4(clipBlendA, clipBlendB, pullBlendA, pullBlendB);
                cachedSegmentCurves = new Vector4(
                    Mathf.Clamp(clipSegmentBias, -0.99f, 0.99f),
                    clipSegmentExponent <= 0f ? 1f : clipSegmentExponent,
                    Mathf.Clamp(pullSegmentBias, -0.99f, 0.99f),
                    pullSegmentExponent <= 0f ? 1f : pullSegmentExponent
                );
                cachedInfluence = new Vector4(influenceRadiusA, influenceRadiusB, Mathf.Max(0f, influenceFeatherA), Mathf.Max(0f, influenceFeatherB));

                GetEvalInfluenceBox(t, out Vector3 boxC, out Vector3 boxX, out Vector3 boxY, out Vector3 boxZ);
                cachedBoxCenter = boxC;
                cachedBoxAxisX = new Vector4(boxX.x, boxX.y, boxX.z, Mathf.Max(0f, pullTargetRadiusA));
                cachedBoxAxisY = new Vector4(boxY.x, boxY.y, boxY.z, Mathf.Max(0f, pullTargetRadiusB));
                cachedBoxAxisZ = boxZ;

                isCached = true;
            }

            public void GetMaskingValues(Transform t, Vector3 evalPoint, out float segT, out float clipT, out float pullT)
            {
                GetMaskingValues(t, evalPoint, out segT, out _, out float rawClip, out float rawPull, out float clipBlend, out float pullBlend, out float influence);
                clipT = rawClip * clipBlend * influence;
                pullT = rawPull * pullBlend * influence;
            }

            public float EvaluateInfluence(Transform t, Vector3 evalPoint, Vector3 pA, Vector3 pB, float segT, float distance)
            {
                if (!useInfluenceRadius) return 1f;
                switch (influenceShape)
                {
                    case InfluenceShape.Spheres:
                        {
                            float infA = InfluenceFromSDF(Vector3.Distance(evalPoint, pA) - influenceRadiusA, Mathf.Max(0f, influenceFeatherA));
                            float infB = InfluenceFromSDF(Vector3.Distance(evalPoint, pB) - influenceRadiusB, Mathf.Max(0f, influenceFeatherB));
                            return Mathf.Max(infA, infB);
                        }
                    case InfluenceShape.Box:
                        {
                            GetEvalInfluenceBox(t, out Vector3 c, out Vector3 ax, out Vector3 ay, out Vector3 az);
                            return InfluenceFromSDF(BoxSDF(evalPoint, c, ax, ay, az), Mathf.Max(0f, influenceFeatherA));
                        }
                    default:
                        {
                            float radius = math.lerp(influenceRadiusA, influenceRadiusB, segT);
                            float feather = math.max(0f, math.lerp(influenceFeatherA, influenceFeatherB, segT));
                            return InfluenceFromSDF(distance - radius, feather);
                        }
                }
            }

            // Preserves sign so a reversed range (min > max) produces an inverted ramp instead of collapsing to 0
            private static float SafeRange(float range) => math.abs(range) < 1e-4f ? (range < 0f ? -1e-4f : 1e-4f) : range;

            public void GetMaskingValues(Transform t, Vector3 evalPoint, out float clipSegT, out float pullSegT, out float rawClip, out float rawPull, out float clipBlend, out float pullBlend, out float influence)
            {
                clipSegT = 0f;
                pullSegT = 0f;
                rawClip = 0f;
                rawPull = 0f;
                clipBlend = 0f;
                pullBlend = 0f;
                influence = 0f;
                if (blend <= 0.0001f) return;

                float3 pA = GetEvalPointA(t);
                float3 pB = GetEvalPointB(t);
                float3 ab = pB - pA;
                float lenSq = math.lengthsq(ab);
                float rawSegT = lenSq > 1e-6f ? math.saturate(math.dot((float3)evalPoint - pA, ab) / lenSq) : 0f;

                float3 segPoint = math.lerp(pA, pB, rawSegT);
                float segT = EvaluateSegmentCurve(rawSegT);
                float distance = math.length((float3)evalPoint - segPoint);

                influence = EvaluateInfluence(t, evalPoint, pA, pB, segT, distance);
                if (influence <= 0f) return;

                clipSegT = EvaluateClipSegmentCurve(segT);
                pullSegT = EvaluatePullSegmentCurve(segT);

                float clipMin = math.lerp(clipRadiusMinA, clipRadiusMinB, clipSegT);
                float clipMax = math.lerp(clipRadiusMaxA, clipRadiusMaxB, clipSegT);
                float clipExp = math.lerp(clipExponentA, clipExponentB, clipSegT);

                float pullMin = math.lerp(pullRadiusMinA, pullRadiusMinB, pullSegT);
                float pullMax = math.lerp(pullRadiusMaxA, pullRadiusMaxB, pullSegT);
                float pullExp = math.lerp(pullExponentA, pullExponentB, pullSegT);

                float clipFactor = math.pow(math.saturate((distance - clipMin) / SafeRange(clipMax - clipMin)), clipExp <= 0f ? 1f : clipExp);
                float pullFactor = math.pow(math.saturate((distance - pullMin) / SafeRange(pullMax - pullMin)), pullExp <= 0f ? 1f : pullExp);

                rawClip = math.lerp(EffectiveInvertClipA ? (1f - clipFactor) : clipFactor, EffectiveInvertClipB ? (1f - clipFactor) : clipFactor, clipSegT);
                rawPull = math.lerp(EffectiveInvertPullA ? (1f - pullFactor) : pullFactor, EffectiveInvertPullB ? (1f - pullFactor) : pullFactor, pullSegT);

                clipBlend = math.lerp(clipBlendA, clipBlendB, clipSegT) * blend;
                pullBlend = math.lerp(pullBlendA, pullBlendB, pullSegT) * blend;
            }
        }

        [Serializable]
        public class RenderBinding
        {
            public Material[] materials;
            public Renderer[] renderers;

            [NonSerialized] internal DualSphereMaskTarget[] targets;
            [NonSerialized] internal int[] targetIndices;
            [NonSerialized] internal bool[] hasBindToWorld;
            [NonSerialized] internal Matrix4x4[] bindToWorld;

            internal void CaptureBindToWorld(Swole.API.Unity.Animation.CustomAnimator animator)
            {
                if (renderers == null) return;
                int n = renderers.Length;
                if (targets == null || targets.Length != n)
                {
                    targets = new DualSphereMaskTarget[n];
                    targetIndices = new int[n];
                    hasBindToWorld = new bool[n];
                    bindToWorld = new Matrix4x4[n];
                    for (int i = 0; i < n; i++)
                    {
                        var rend = renderers[i];
                        targets[i] = rend == null ? null : rend.GetComponentInParent<DualSphereMaskTarget>(true);
                        targetIndices[i] = targets[i] == null ? -1 : targets[i].IndexOfRenderer(rend);
                    }
                }
                for (int i = 0; i < n; i++)
                    hasBindToWorld[i] = targets[i] != null && targets[i].TryGetBindToWorld(targetIndices[i], animator, out bindToWorld[i]);
            }
        }

        private class TempRendererBinding
        {
            public Renderer renderer;
            public DualSphereMaskTarget target;
            public int targetIndex;
            public bool hasBindToWorld;
            public Matrix4x4 bindToWorld;

            public void CaptureBindToWorld(Swole.API.Unity.Animation.CustomAnimator animator)
            {
                hasBindToWorld = target != null && target.TryGetBindToWorld(targetIndex, animator, out bindToWorld);
            }
        }

        [Header("Settings")]
        [Tooltip("Higher priority components claim mask slots first if multiple accessories exceed 16 total masks on one material.")]
        public int priority = 0;

        [Tooltip("Automatically pushes mask updates every frame. Disable to only update manually via UpdateRendering() or static caching.")]
        public bool autoUpdateRendering = true;

        [Header("Masks (Max 16 Combined Per Material)")]
        public List<MaskData> masks = new List<MaskData>();

        [Header("Bindings")]
        [SerializeField]
        protected List<RenderBinding> renderBindings = new List<RenderBinding>();

        [Tooltip("Animator whose reset (bind) pose is used for masks with Evaluate In Bind Pose enabled. If empty, it is resolved from the bound renderers' parents.")]
        public Swole.API.Unity.Animation.CustomAnimator bindPoseAnimator;
        [NonSerialized] private Swole.API.Unity.Animation.CustomAnimator hookedAnimator;

        private bool UsesBindPose()
        {
            if (masks == null) return false;
            for (int i = 0; i < masks.Count; i++) if (masks[i].evaluateInBindPose) return true;
            return false;
        }

        private Swole.API.Unity.Animation.CustomAnimator ResolveBindPoseAnimator()
        {
            static Swole.API.Unity.Animation.CustomAnimator FromTransform(Transform t)
            {
                if (t == null) return null;
                var anim = t.GetComponentInParent<Swole.API.Unity.Animation.CustomAnimator>(true);
                if (anim != null) return anim;
                return t.root.GetComponentInChildren<Swole.API.Unity.Animation.CustomAnimator>(true);
            }

            if (renderBindings != null)
            {
                foreach (var binding in renderBindings)
                {
                    if (binding?.renderers == null) continue;
                    foreach (var rend in binding.renderers)
                    {
                        var anim = rend == null ? null : FromTransform(rend.transform);
                        if (anim != null) return anim;
                    }
                }
            }
            for (int i = 0; i < tempRenderers.Count; i++)
            {
                var rend = tempRenderers[i].renderer;
                var anim = rend == null ? null : FromTransform(rend.transform);
                if (anim != null) return anim;
            }
            return FromTransform(transform);
        }

        [NonSerialized] private bool warnedMissingBindPose;

        private void RefreshBindPoseHook()
        {
            var target = (isActiveAndEnabled && UsesBindPose()) ? (bindPoseAnimator != null ? bindPoseAnimator : (bindPoseAnimator = ResolveBindPoseAnimator())) : null;
#if UNITY_EDITOR
            if (target == null && isActiveAndEnabled && UsesBindPose() && !warnedMissingBindPose)
            {
                warnedMissingBindPose = true;
                Debug.LogWarning($"[DualSpherePointMask] '{name}' has masks set to Evaluate In Bind Pose but no CustomAnimator could be resolved. Those masks fall back to animated evaluation.", this);
            }
#endif
            if (target == hookedAnimator) return;
            if (hookedAnimator != null) hookedAnimator.PostResetPose -= OnAnimatorResetPose;
            hookedAnimator = target;
            if (hookedAnimator != null) hookedAnimator.PostResetPose += OnAnimatorResetPose;
        }

        private void OnAnimatorResetPose()
        {
            if (masks == null || hookedAnimator == null) return;
            int count = Mathf.Min(masks.Count, MaxMasks);
            for (int i = 0; i < count; i++) masks[i].UpdateBindGeometry(transform);

            if (renderBindings != null)
            {
                foreach (var binding in renderBindings) binding?.CaptureBindToWorld(hookedAnimator);
            }
            for (int i = 0; i < tempRenderers.Count; i++) tempRenderers[i].CaptureBindToWorld(hookedAnimator);
        }

        // --- Static Multi-Component Batcher ---
        private static readonly List<DualSpherePointMask> activeComponents = new List<DualSpherePointMask>();
        private static readonly Dictionary<Material, MaterialBatch> materialBatches = new Dictionary<Material, MaterialBatch>();
        private static readonly HashSet<Material> previouslyBoundMaterials = new HashSet<Material>();
        private static readonly Stack<MaterialBatch> batchPool = new Stack<MaterialBatch>();
        private static int lastFlushedFrame = -1;
        private static bool idsInitialized = false;

        private static int idCount, idPointA, idPointB, idPullOriginA, idPullOriginB, idRadiiA, idRadiiB, idExponents, idBlends, idSegmentCurves, idInfluence, idBoxCenter, idBoxAxisX, idBoxAxisY, idBoxAxisZ, idBindToWorld;

        private class MaterialBatch
        {
            public int count;
            public Matrix4x4 bindToWorld = Matrix4x4.identity;
            public readonly Vector4[] pointA = new Vector4[MaxMasks];
            public readonly Vector4[] pointB = new Vector4[MaxMasks];
            public readonly Vector4[] pullA = new Vector4[MaxMasks];
            public readonly Vector4[] pullB = new Vector4[MaxMasks];
            public readonly Vector4[] radiiA = new Vector4[MaxMasks];
            public readonly Vector4[] radiiB = new Vector4[MaxMasks];
            public readonly Vector4[] exponents = new Vector4[MaxMasks];
            public readonly Vector4[] blends = new Vector4[MaxMasks];
            public readonly Vector4[] segmentCurves = new Vector4[MaxMasks];
            public readonly Vector4[] influence = new Vector4[MaxMasks];
            public readonly Vector4[] boxCenter = new Vector4[MaxMasks];
            public readonly Vector4[] boxAxisX = new Vector4[MaxMasks];
            public readonly Vector4[] boxAxisY = new Vector4[MaxMasks];
            public readonly Vector4[] boxAxisZ = new Vector4[MaxMasks];

            public void Clear()
            {
                count = 0;
                bindToWorld = Matrix4x4.identity;
            }

            public void AddMask(MaskData m, bool hasBindSpace)
            {
                if (count >= MaxMasks) return;
                pointA[count] = m.cachedPointA;
                pointB[count] = m.cachedPointB;
                pullA[count] = m.cachedPullA;
                pullB[count] = m.cachedPullB;
                radiiA[count] = m.cachedRadiiA;
                radiiB[count] = m.cachedRadiiB;
                exponents[count] = m.cachedExponents;
                blends[count] = m.cachedBlends;
                segmentCurves[count] = m.cachedSegmentCurves;
                influence[count] = m.cachedInfluence;
                boxCenter[count] = m.cachedBoxCenter;
                boxAxisX[count] = m.cachedBoxAxisX;
                boxAxisY[count] = m.cachedBoxAxisY;
                boxAxisZ[count] = m.cachedBoxAxisZ;

                int flags = (int)m.cachedPointB.w;
                if (m.evaluateInBindPose && hasBindSpace && m.hasBindGeometry)
                {
                    // Shape/influence geometry uses the reset-pose capture; pull origins stay animated
                    pointA[count] = new Vector4(m.bindPointA.x, m.bindPointA.y, m.bindPointA.z, m.cachedPointA.w);
                    pointB[count] = new Vector4(m.bindPointB.x, m.bindPointB.y, m.bindPointB.z, flags | (1 << 19));
                    boxCenter[count] = m.bindBoxCenter;
                    boxAxisX[count] = new Vector4(m.bindBoxAxisX.x, m.bindBoxAxisX.y, m.bindBoxAxisX.z, m.cachedBoxAxisX.w);
                    boxAxisY[count] = new Vector4(m.bindBoxAxisY.x, m.bindBoxAxisY.y, m.bindBoxAxisY.z, m.cachedBoxAxisY.w);
                    boxAxisZ[count] = m.bindBoxAxisZ;
                }
                else if ((flags & (1 << 19)) != 0)
                {
                    pointB[count].w = flags & ~(1 << 19);
                }

                count++;
            }

            public void Apply(Material mat)
            {
                mat.SetInt(idCount, count);
                mat.SetVectorArray(idPointA, pointA);
                mat.SetVectorArray(idPointB, pointB);
                mat.SetVectorArray(idPullOriginA, pullA);
                mat.SetVectorArray(idPullOriginB, pullB);
                mat.SetVectorArray(idRadiiA, radiiA);
                mat.SetVectorArray(idRadiiB, radiiB);
                mat.SetVectorArray(idExponents, exponents);
                mat.SetVectorArray(idBlends, blends);
                mat.SetVectorArray(idSegmentCurves, segmentCurves);
                mat.SetVectorArray(idInfluence, influence);
                mat.SetVectorArray(idBoxCenter, boxCenter);
                mat.SetVectorArray(idBoxAxisX, boxAxisX);
                mat.SetVectorArray(idBoxAxisY, boxAxisY);
                mat.SetVectorArray(idBoxAxisZ, boxAxisZ);
                mat.SetMatrix(idBindToWorld, bindToWorld);
            }
        }

        private static void EnsureShaderIDs()
        {
            if (idsInitialized) return;
            idCount = Shader.PropertyToID("_DSPM_Count");
            idPointA = Shader.PropertyToID("_DSPM_PointA");
            idPointB = Shader.PropertyToID("_DSPM_PointB");
            idPullOriginA = Shader.PropertyToID("_DSPM_PullOriginA");
            idPullOriginB = Shader.PropertyToID("_DSPM_PullOriginB");
            idRadiiA = Shader.PropertyToID("_DSPM_RadiiA");
            idRadiiB = Shader.PropertyToID("_DSPM_RadiiB");
            idExponents = Shader.PropertyToID("_DSPM_Exponents");
            idBlends = Shader.PropertyToID("_DSPM_Blends");
            idSegmentCurves = Shader.PropertyToID("_DSPM_SegmentCurves");
            idInfluence = Shader.PropertyToID("_DSPM_Influence");
            idBoxCenter = Shader.PropertyToID("_DSPM_BoxCenter");
            idBoxAxisX = Shader.PropertyToID("_DSPM_BoxAxisX");
            idBoxAxisY = Shader.PropertyToID("_DSPM_BoxAxisY");
            idBoxAxisZ = Shader.PropertyToID("_DSPM_BoxAxisZ");
            idBindToWorld = Shader.PropertyToID("_DSPM_BindToWorld");
            idsInitialized = true;
        }

        protected virtual void OnEnable()
        {
            if (!activeComponents.Contains(this))
            {
                activeComponents.Add(this);
                activeComponents.Sort((a, b) => b.priority.CompareTo(a.priority));
            }
            MarkAllMasksDirty();
            RefreshBindPoseHook();
            FlushAllBatches(force: true);

            DualSpherePointMaskUpdater.Register(this);
        }

        protected virtual void OnDisable()
        {
            tempMaterials.Clear();
            tempRenderers.Clear();
            activeComponents.Remove(this);
            RefreshBindPoseHook();
            FlushAllBatches(force: true);

            DualSpherePointMaskUpdater.Unregister(this); 
        }

        protected virtual void OnValidate()
        {
#if UNITY_EDITOR
            if (masks != null && masks.Count > MaxMasks)
                Debug.LogWarning($"[DualSpherePointMask] '{name}' has {masks.Count} masks; only the first {MaxMasks} are used.", this);
            warnedOverflowMaterials.Clear();
#endif
            MarkAllMasksDirty();
            if (isActiveAndEnabled)
            {
                activeComponents.Sort((a, b) => b.priority.CompareTo(a.priority));
                FlushAllBatches(force: true);
            }
        }

        public void MarkAllMasksDirty()
        {
            if (masks == null) return;
            for (int i = 0; i < masks.Count; i++)
                masks[i].MarkDirty();
        }

        public void UpdateRendering() => FlushAllBatches(force: true);

        public virtual void CustomLateUpdate()
        {
            RefreshBindPoseHook();
            if (autoUpdateRendering)
            {
                FlushAllBatches(force: false);
            } 
        }

        public void CustomUpdate()
        {
        }

        public void CustomFixedUpdate()
        {
        }

        public static void FlushAllBatches(bool force)
        {
            if (!force && Application.isPlaying && lastFlushedFrame == Time.frameCount)
                return;

            lastFlushedFrame = Time.frameCount;
            EnsureShaderIDs();

            foreach (var kvp in materialBatches)
            {
                kvp.Value.Clear();
                batchPool.Push(kvp.Value);
            }
            materialBatches.Clear();

            for (int c = 0; c < activeComponents.Count; c++)
            {
                var comp = activeComponents[c];
                if (comp == null || !comp.isActiveAndEnabled || comp.masks == null)
                    continue;

                bool hasSerializedBindings = comp.renderBindings != null && comp.renderBindings.Count > 0;
                bool hasTempBindings = comp.tempMaterials.Count > 0 || comp.tempRenderers.Count > 0;
                if (!hasSerializedBindings && !hasTempBindings)
                    continue;

                int maskCount = Mathf.Min(comp.masks.Count, MaxMasks);
                if (maskCount == 0) continue;

                for (int m = 0; m < maskCount; m++)
                    comp.masks[m].UpdatePackedData(comp.transform);

                if (hasSerializedBindings)
                {
                    for (int b = 0; b < comp.renderBindings.Count; b++)
                    {
                        var binding = comp.renderBindings[b];
                        if (binding.materials != null)
                        {
                            for (int i = 0; i < binding.materials.Length; i++)
                                            comp.AddComponentMasksToMaterial(binding.materials[i], false, default, maskCount);
                                        }

                                        if (binding.renderers != null)
                                        {
                                            bool hasCaptured = binding.hasBindToWorld != null && binding.hasBindToWorld.Length == binding.renderers.Length;
                                            for (int r = 0; r < binding.renderers.Length; r++)
                                            {
                                                var rend = binding.renderers[r];
                                                if (rend == null) continue;
                                                var sharedMats = rend.sharedMaterials;
                                                if (sharedMats == null) continue;
                                                bool hasBind = hasCaptured && binding.hasBindToWorld[r];
                                                Matrix4x4 bindToWorld = hasBind ? binding.bindToWorld[r] : default;
                                                for (int i = 0; i < sharedMats.Length; i++)
                                                    comp.AddComponentMasksToMaterial(sharedMats[i], hasBind, bindToWorld, maskCount);
                                            }
                                        }
                                    }
                                }

                                foreach (var mat in comp.tempMaterials)
                                {
                                    comp.AddComponentMasksToMaterial(mat, false, default, maskCount);
                                }

                                for (int t = 0; t < comp.tempRenderers.Count; t++)
                                {
                                    var temp = comp.tempRenderers[t];
                                    if (temp.renderer == null) continue;
                                    var sharedMats = temp.renderer.sharedMaterials;
                                    if (sharedMats == null) continue;
                                    for (int i = 0; i < sharedMats.Length; i++)
                                        comp.AddComponentMasksToMaterial(sharedMats[i], temp.hasBindToWorld, temp.bindToWorld, maskCount);
                                }
            }

            // Clear count on materials that previously had masks but now have 0
            foreach (var oldMat in previouslyBoundMaterials)
            {
                if (oldMat != null && !materialBatches.ContainsKey(oldMat))
                    oldMat.SetInt(idCount, 0);
            }
            previouslyBoundMaterials.Clear();

            foreach (var kvp in materialBatches)
            {
                if (kvp.Key == null) continue;
                kvp.Value.Apply(kvp.Key);
                previouslyBoundMaterials.Add(kvp.Key);
            }
        }

        private void AddComponentMasksToMaterial(Material mat, bool hasBindToWorld, Matrix4x4 bindToWorld, int maskCount)
        {
            if (mat == null) return;
            var compMasks = masks;
            if (!materialBatches.TryGetValue(mat, out var batch))
            {
                batch = batchPool.Count > 0 ? batchPool.Pop() : new MaterialBatch();
                batch.Clear();
                materialBatches[mat] = batch;
            }

            // Bind-pose masks require a captured mesh-to-world matrix for this renderer; otherwise they evaluate animated
            bool hasBindSpace = hookedAnimator != null && hasBindToWorld;
            if (hasBindSpace) batch.bindToWorld = bindToWorld;

            for (int i = 0; i < maskCount; i++)
            {
                if (compMasks[i].blend <= 0.0001f) continue;
                if (batch.count >= MaxMasks)
                {
#if UNITY_EDITOR
                    WarnMaskOverflow(mat);
#endif
                    break;
                }
                batch.AddMask(compMasks[i], hasBindSpace);
            }
        }

#if UNITY_EDITOR
        private static readonly HashSet<Material> warnedOverflowMaterials = new HashSet<Material>();

        private static void WarnMaskOverflow(Material mat)
        {
            if (mat == null || !warnedOverflowMaterials.Add(mat)) return;
            Debug.LogWarning($"[DualSpherePointMask] Material '{mat.name}' exceeds the {MaxMasks} mask limit. Remaining masks are dropped, which can change the ordered result. Raise priority on important components or reduce mask count.", mat);
        }
#endif

        private static float ApplyChannel(MaskMode mode, ref float state, float value, float strength, float weight)
        {
            float coverage = strength * weight;
            float v = value * coverage;
            switch (mode)
            {
                case MaskMode.Exclude:
                    state *= 1f - Mathf.Clamp01(v);
                    return 0f;
                case MaskMode.Override:
                    state = Mathf.Lerp(state, value * strength, Mathf.Clamp01(weight));
                    return -1f;
                case MaskMode.Add:
                    state = Mathf.Clamp01(state + v);
                    return v;
                case MaskMode.Multiply:
                    state *= Mathf.Lerp(1f, value, Mathf.Clamp01(coverage));
                    return 0f;
                case MaskMode.Subtract:
                    state = Mathf.Clamp01(state - v);
                    return 0f;
                default:
                    state = Mathf.Max(state, v);
                    return v;
            }
        }

        public void GetCombinedMaskingResult(Vector3 worldPoint, out float maxMasking, out float maxPullBlend, out Vector3 newWorldPoint)
        {
            int count = Mathf.Min(masks.Count, MaxMasks);

            maxMasking = 0f;
            maxPullBlend = 0f;
            Vector3 weightedPullOffset = Vector3.zero;
            float totalPullWeight = 0f;

            for (int i = 0; i < count; i++)
            {
                var m = masks[i];

                Transform refT = (m.isParentRelative && transform.parent != null) ? transform.parent : transform;
                Vector3 evalPt = m.isObjectSpace ? refT.InverseTransformPoint(worldPoint) : worldPoint;
                m.GetMaskingValues(transform, evalPt, out _, out float pullSegT, out float rawClip, out float rawPull, out float clipBlend, out float pullBlend, out float influence);
                if (influence <= 0f) continue;

                float weight = m.blend * influence;
                float clipStrength = clipBlend / m.blend;
                float pullStrength = pullBlend / m.blend;

                ApplyChannel(m.ClipMode, ref maxMasking, rawClip, clipStrength, weight);

                float pullWeight = ApplyChannel(m.PullMode, ref maxPullBlend, rawPull, pullStrength, weight);
                if (pullWeight == 0f) continue;

                Vector3 target = Vector3.Lerp(m.GetEvalPullOriginA(transform), m.GetEvalPullOriginB(transform), pullSegT);
                if (m.isObjectSpace) target = refT.TransformPoint(target);
                float targetRadius = Mathf.Lerp(m.pullTargetRadiusA, m.pullTargetRadiusB, pullSegT);
                Vector3 fromTarget = worldPoint - target;
                float fromDist = fromTarget.magnitude;
                Vector3 offset = fromDist > targetRadius ? -fromTarget * (1f - targetRadius / fromDist) : Vector3.zero;

                if (pullWeight < 0f)
                {
                    float c = Mathf.Clamp01(weight);
                    float pullValue = rawPull * pullStrength;
                    weightedPullOffset = Vector3.Lerp(weightedPullOffset, offset * pullValue, c);
                    totalPullWeight = Mathf.Lerp(totalPullWeight, pullValue, c);
                }
                else if (pullWeight > 0.0001f)
                {
                    weightedPullOffset += offset * pullWeight;
                    totalPullWeight += pullWeight;
                }
            }

            if (totalPullWeight > 0.0001f && maxPullBlend > 0.0001f)
            {
                newWorldPoint = worldPoint + (weightedPullOffset / totalPullWeight) * maxPullBlend;
            }
            else
            {
                newWorldPoint = worldPoint;
            }
        }

        [NonSerialized]
        private readonly HashSet<Material> tempMaterials = new HashSet<Material>();
        [NonSerialized]
        private readonly List<TempRendererBinding> tempRenderers = new List<TempRendererBinding>();

        private int IndexOfTempRenderer(Renderer rend)
        {
            for (int i = 0; i < tempRenderers.Count; i++) if (tempRenderers[i].renderer == rend) return i;
            return -1;
        }

        public void AddTemporaryMaterial(Material mat, bool updateImmediately = true)
        {
            if (mat == null) return;
            if (tempMaterials.Add(mat) && updateImmediately)
            {
                FlushAllBatches(force: true);
            }
        }

        public void RemoveTemporaryMaterial(Material mat, bool updateImmediately = true)
        {
            if (mat == null) return;
            if (tempMaterials.Remove(mat) && updateImmediately)
            {
                FlushAllBatches(force: true);
            }
        }

        public void AddTemporaryRenderer(Renderer rend, bool updateImmediately = true) => AddTemporaryRenderer(rend, null, updateImmediately);

        /// <param name="target">The DualSphereMaskTarget owning the renderer; resolved from the renderer's parents if null.</param>
        public void AddTemporaryRenderer(Renderer rend, DualSphereMaskTarget target, bool updateImmediately = true)
        {
            if (rend == null || IndexOfTempRenderer(rend) >= 0) return;
#if UNITY_EDITOR
            Debug.Log("Adding temporary renderer: " + rend.name + " to DualSpherePointMask: " + name);
#endif
            if (target == null) target = rend.GetComponentInParent<DualSphereMaskTarget>(true);
            tempRenderers.Add(new TempRendererBinding
            {
                renderer = rend,
                target = target,
                targetIndex = target == null ? -1 : target.IndexOfRenderer(rend)
            });
            if (updateImmediately) FlushAllBatches(force: true);
        }

        public void RemoveTemporaryRenderer(Renderer rend, bool updateImmediately = true)
        {
            if (rend == null) return;
#if UNITY_EDITOR
            Debug.Log("Removing temporary renderer: " + rend.name + " from DualSpherePointMask: " + name); 
#endif
            int index = IndexOfTempRenderer(rend);
            if (index < 0) return;
            tempRenderers.RemoveAt(index);
            if (updateImmediately) FlushAllBatches(force: true);
        }

        public void ClearTemporaryBindings(bool updateImmediately = true)
        {
            bool hadItems = tempMaterials.Count > 0 || tempRenderers.Count > 0;
            tempMaterials.Clear();
            tempRenderers.Clear();

            if (hadItems && updateImmediately)
            {
                FlushAllBatches(force: true);
            }
        }


#if UNITY_EDITOR
        [Header("Editor Debug")]
        [SerializeField] protected bool showDebugPoint = false;
        [SerializeField] protected Vector3 debugPoint;

        protected void OnDrawGizmosSelected()
        {
            if (masks == null) return;

            int count = Mathf.Min(masks.Count, MaxMasks);
            for (int mIdx = 0; mIdx < count; mIdx++)
            {
                var m = masks[mIdx];
                if (m.blend <= 0.001f) continue;

                Transform refT = (m.isParentRelative && transform.parent != null) ? transform.parent : transform;

                bool isExclude = m.mode == MaskMode.Exclude || m.mode == MaskMode.Subtract;
                float b = m.blend;

                float pullOpA = b * m.pullBlendA;
                float pullOpB = b * m.pullBlendB;
                float clipOpA = b * m.clipBlendA;
                float clipOpB = b * m.clipBlendB;

                Color clipSolidBase = isExclude ? new Color(0.2f, 0.95f, 0.35f) : new Color(1f, 0.2f, 0.2f);
                Color clipSoftBase = isExclude ? new Color(0.6f, 1f, 0.3f) : new Color(1f, 0.55f, 0.2f);
                Color pullSolidBase = isExclude ? new Color(0.15f, 0.85f, 0.75f) : new Color(0.2f, 0.55f, 1f);
                Color pullSoftBase = isExclude ? new Color(0.45f, 0.95f, 0.9f) : new Color(0.35f, 0.8f, 1f);

                Vector3 pA = refT.TransformPoint(m.pointA);
                Vector3 pB = refT.TransformPoint(m.pointB);

                Vector3 offset = pB - pA;
                Vector3 dir = offset.sqrMagnitude > 1e-6f ? offset.normalized : Vector3.up;
                Vector3 ortho = Vector3.Cross(dir, Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up).normalized;

                if (pullOpA > 0.001f || pullOpB > 0.001f)
                {
                    if (m.invertPull)
                    {
                        DrawCapsuleWire(m, pA, pB, dir, ortho, m.pullRadiusMaxA, m.pullRadiusMaxB, pullSoftBase, 0.28f * pullOpA, 0.28f * pullOpB, 6);
                        DrawCapsuleSolid(m, pA, pB, dir, ortho, m.pullRadiusMinA, m.pullRadiusMinB, pullSolidBase, pullOpA, pullOpB);
                    }
                    else
                    {
                        DrawCapsuleSolid(m, pA, pB, dir, ortho, m.pullRadiusMaxA, m.pullRadiusMaxB, pullSolidBase, 0.75f * pullOpA, 0.75f * pullOpB);
                        DrawCapsuleWire(m, pA, pB, dir, ortho, m.pullRadiusMinA, m.pullRadiusMinB, pullSoftBase, 0.55f * pullOpA, 0.55f * pullOpB, 4);
                    }
                }

                if (clipOpA > 0.001f || clipOpB > 0.001f)
                {
                    if (m.invertClip)
                    {
                        DrawCapsuleWire(m, pA, pB, dir, ortho, m.clipRadiusMaxA, m.clipRadiusMaxB, clipSoftBase, 0.4f * clipOpA, 0.4f * clipOpB, 6);
                        DrawCapsuleSolid(m, pA, pB, dir, ortho, m.clipRadiusMinA, m.clipRadiusMinB, clipSolidBase, 1.2f * clipOpA, 1.2f * clipOpB);
                    }
                    else
                    {
                        DrawCapsuleSolid(m, pA, pB, dir, ortho, m.clipRadiusMaxA, m.clipRadiusMaxB, clipSolidBase, 0.95f * clipOpA, 0.95f * clipOpB);
                        DrawCapsuleWire(m, pA, pB, dir, ortho, m.clipRadiusMinA, m.clipRadiusMinB, clipSoftBase, 0.7f * clipOpA, 0.7f * clipOpB, 4);
                    }
                }

                Gizmos.color = WithAlpha(Color.white, 0.85f * b);
                Gizmos.DrawLine(pA, pB);

                if (m.useInfluenceRadius)
                    DrawInfluenceGizmo(m, refT, pA, pB, dir, ortho, b);

                if (!isExclude)
                {
                    Color targetBase = new Color(1f, 0.85f, 0.1f);
                    if (pullOpA > 0.001f)
                    {
                        Vector3 pullA = refT.TransformPoint(m.pointA + m.pullOriginA);
                        Gizmos.color = WithAlpha(targetBase, 0.9f * pullOpA);
                        Gizmos.DrawLine(pA, pullA);
                        Gizmos.DrawSphere(pullA, 0.035f);
                    }
                    if (pullOpB > 0.001f)
                    {
                        Vector3 pullB = refT.TransformPoint(m.pointB + m.pullOriginB);
                        Gizmos.color = WithAlpha(targetBase, 0.9f * pullOpB);
                        Gizmos.DrawLine(pB, pullB);
                        Gizmos.DrawSphere(pullB, 0.035f);
                    }
                }
            }

            if (showDebugPoint)
            {
                Vector3 wDebug = transform.TransformPoint(debugPoint);
                GetCombinedMaskingResult(wDebug, out float masking, out _, out Vector3 newDebugPoint);
                Gizmos.color = Color.green;
                Gizmos.DrawSphere(wDebug, 0.04f);
                Gizmos.color = Color.LerpUnclamped(Color.green, Color.magenta, masking);
                Gizmos.DrawLine(wDebug, newDebugPoint);
                Gizmos.DrawWireSphere(newDebugPoint, 0.05f);
            }
        }

        private static void DrawInfluenceGizmo(MaskData m, Transform refT, Vector3 pA, Vector3 pB, Vector3 dir, Vector3 ortho, float b)
        {
            Color outer = WithAlpha(new Color(0.85f, 0.4f, 1f), 0.9f * b);
            Color inner = WithAlpha(new Color(0.85f, 0.4f, 1f), 0.4f * b);

            switch (m.influenceShape)
            {
                case InfluenceShape.Box:
                    {
                        Matrix4x4 prev = Gizmos.matrix;
                        Gizmos.matrix = refT.localToWorldMatrix * Matrix4x4.TRS(m.influenceBoxCenter, Quaternion.Euler(m.influenceBoxRotation), Vector3.one);
                        Gizmos.color = outer;
                        Gizmos.DrawWireCube(Vector3.zero, m.influenceBoxSize);
                        float f = Mathf.Max(0f, m.influenceFeatherA) * 2f;
                        if (f > 1e-4f)
                        {
                            Gizmos.color = inner;
                            Gizmos.DrawWireCube(Vector3.zero, Vector3.Max(Vector3.zero, m.influenceBoxSize - new Vector3(f, f, f)));
                        }
                        Gizmos.matrix = prev;
                        break;
                    }
                case InfluenceShape.Spheres:
                    {
                        Gizmos.color = outer;
                        if (m.influenceRadiusA > 1e-4f) Gizmos.DrawWireSphere(pA, m.influenceRadiusA);
                        if (m.influenceRadiusB > 1e-4f) Gizmos.DrawWireSphere(pB, m.influenceRadiusB);
                        Gizmos.color = inner;
                        float iA = m.influenceRadiusA - Mathf.Max(0f, m.influenceFeatherA);
                        float iB = m.influenceRadiusB - Mathf.Max(0f, m.influenceFeatherB);
                        if (iA > 1e-4f && m.influenceFeatherA > 1e-4f) Gizmos.DrawWireSphere(pA, iA);
                        if (iB > 1e-4f && m.influenceFeatherB > 1e-4f) Gizmos.DrawWireSphere(pB, iB);
                        break;
                    }
                default:
                    {
                        DrawCapsuleWire(m, pA, pB, dir, ortho, m.influenceRadiusA, m.influenceRadiusB, outer, outer.a, outer.a, 8);
                        float iA = Mathf.Max(0f, m.influenceRadiusA - Mathf.Max(0f, m.influenceFeatherA));
                        float iB = Mathf.Max(0f, m.influenceRadiusB - Mathf.Max(0f, m.influenceFeatherB));
                        if (m.influenceFeatherA > 1e-4f || m.influenceFeatherB > 1e-4f)
                            DrawCapsuleWire(m, pA, pB, dir, ortho, iA, iB, inner, inner.a, inner.a, 4);
                        break;
                    }
            }
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            c.a = Mathf.Clamp01(alpha);
            return c;
        }

        private static void DrawCapsuleWire(MaskData m, Vector3 pA, Vector3 pB, Vector3 dir, Vector3 ortho, float rA, float rB, Color baseColor, float alphaA, float alphaB, int railCount)
        {
            if (rA <= 0.0001f && rB <= 0.0001f) return;

            if (rA > 0.0001f && alphaA > 0.001f)
            {
                Gizmos.color = WithAlpha(baseColor, alphaA);
                Gizmos.DrawWireSphere(pA, rA);
            }
            if (rB > 0.0001f && alphaB > 0.001f)
            {
                Gizmos.color = WithAlpha(baseColor, alphaB);
                Gizmos.DrawWireSphere(pB, rB);
            }

            bool isCurved = m.segmentSmoothstep || !Mathf.Approximately(m.segmentBias, 0f) || !Mathf.Approximately(m.segmentExponent, 1f);
            int steps = isCurved ? 12 : 1;

            for (int i = 0; i < railCount; i++)
            {
                float ang = (i / (float)railCount) * 360f;
                Vector3 tangent = Quaternion.AngleAxis(ang, dir) * ortho;

                float prevSegT = m.EvaluateSegmentCurve(0f);
                Vector3 prevPt = pA + tangent * Mathf.Lerp(rA, rB, prevSegT);

                for (int s = 1; s <= steps; s++)
                {
                    float rawT = s / (float)steps;
                    float segT = m.EvaluateSegmentCurve(rawT);
                    float r = Mathf.Lerp(rA, rB, segT);
                    float alpha = Mathf.Lerp(alphaA, alphaB, segT);

                    Vector3 currPt = Vector3.Lerp(pA, pB, rawT) + tangent * r;

                    if (alpha > 0.001f)
                    {
                        Gizmos.color = WithAlpha(baseColor, alpha);
                        Gizmos.DrawLine(prevPt, currPt);
                    }

                    prevPt = currPt;
                }
            }
        }

        private static void DrawCapsuleSolid(MaskData m, Vector3 pA, Vector3 pB, Vector3 dir, Vector3 ortho, float rA, float rB, Color baseColor, float opacityA, float opacityB)
        {
            if (rA <= 0.0001f && rB <= 0.0001f) return;

            if (rA > 0.0001f && opacityA > 0.001f)
            {
                Gizmos.color = WithAlpha(baseColor, 0.14f * opacityA);
                Gizmos.DrawSphere(pA, rA);
            }
            if (rB > 0.0001f && opacityB > 0.001f)
            {
                Gizmos.color = WithAlpha(baseColor, 0.14f * opacityB);
                Gizmos.DrawSphere(pB, rB);
            }

            DrawCapsuleWire(m, pA, pB, dir, ortho, rA, rB, baseColor, 0.85f * opacityA, 0.85f * opacityB, 6);
        }
#endif

    }

    public class DualSpherePointMaskUpdater : CustomBehaviourUpdater<DualSpherePointMaskUpdater, DualSpherePointMask>
    {
        public static int ExecutionPriority => Swole.Cloth.CustomizableCharacterClothBoneUpdater.ExecutionPriority + 5;

        public override int Priority => ExecutionPriority;
    }

}

#endif