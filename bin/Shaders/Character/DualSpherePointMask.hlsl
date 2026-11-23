#ifndef DUAL_SPHERE_POINT_MASK_INCLUDED
#define DUAL_SPHERE_POINT_MASK_INCLUDED

#define DSPM_MAX_MASKS 16

int _DSPM_Count;
float4 _DSPM_PointA[DSPM_MAX_MASKS]; // xyz = Point A, w = Blend
float4 _DSPM_PointB[DSPM_MAX_MASKS]; // xyz = Point B, w = Mode (0 = Mask, 1 = Exclude)
float4 _DSPM_PullOriginA[DSPM_MAX_MASKS]; // xyz = Pull Origin A, w = Space (0 = World, 1 = Object)
float4 _DSPM_PullOriginB[DSPM_MAX_MASKS]; // xyz = Pull Origin B, w = Invert Flags (bit 0 = invertClip, bit 1 = invertPull)
float4 _DSPM_RadiiA[DSPM_MAX_MASKS]; // x = clipMinA, y = clipMaxA, z = pullMinA, w = pullMaxA
float4 _DSPM_RadiiB[DSPM_MAX_MASKS]; // x = clipMinB, y = clipMaxB, z = pullMinB, w = pullMaxB
float4 _DSPM_Exponents[DSPM_MAX_MASKS]; // x = clipExpA, y = clipExpB, z = pullExpA, w = pullExpB
float4 _DSPM_Blends[DSPM_MAX_MASKS]; // x = clipBlendA, y = clipBlendB, z = pullBlendA, w = pullBlendB
float4 _DSPM_SegmentCurves[DSPM_MAX_MASKS]; // x = clipSegBias, y = clipSegExp, z = pullSegBias, w = pullSegExp
float4 _DSPM_Influence[DSPM_MAX_MASKS]; // x = influenceRadiusA, y = influenceRadiusB, z = influenceFeatherA, w = influenceFeatherB
float4 _DSPM_BoxCenter[DSPM_MAX_MASKS]; // xyz = influence box center (eval space)
float4 _DSPM_BoxAxisX[DSPM_MAX_MASKS]; // xyz = box X axis scaled by half extent (eval space)
float4 _DSPM_BoxAxisY[DSPM_MAX_MASKS]; // xyz = box Y axis scaled by half extent (eval space)
float4 _DSPM_BoxAxisZ[DSPM_MAX_MASKS]; // xyz = box Z axis scaled by half extent (eval space)
// _DSPM_BoxAxisX.w / _DSPM_BoxAxisY.w = pull target sphere radius at Point A / Point B
float4x4 _DSPM_BindToWorld; // maps unskinned (bind space) positions to reset-pose world space

// Flags (stored in _DSPM_PointB.w):
//   bit 1 = invertClip, bit 2 = invertPull, bit 3 = smoothstep, bit 4 = object space, bit 6 = use influence
//   bits 7-8  = influence shape (0 = Capsule, 1 = Spheres, 2 = Box)
//   bits 9-11 = clip blend mode, bits 12-14 = pull blend mode
//   bits 15-18 = effective invert (clipA, clipB, pullA, pullB); per-end toggles XOR the global invert toggles on the CPU
//   bit 19 = bind pose: shape/influence geometry is the mask's world-space placement while the animator is in its reset pose,
//            evaluated against UnskinnedPosition (object/bind space, converted internally via _DSPM_BindToWorld);
//            pull origins remain animated world space and the animated vertex is pulled toward them
// Blend modes: 0 = Stack (max), 1 = Exclude, 2 = Override, 3 = Add, 4 = Multiply, 5 = Subtract

#define DSPM_MODE_STACK 0
#define DSPM_MODE_EXCLUDE 1
#define DSPM_MODE_OVERRIDE 2
#define DSPM_MODE_ADD 3
#define DSPM_MODE_MULTIPLY 4
#define DSPM_MODE_SUBTRACT 5

#define DSPM_SHAPE_CAPSULE 0
#define DSPM_SHAPE_SPHERES 1
#define DSPM_SHAPE_BOX 2

// Preserves sign so a reversed range (min > max) produces an inverted ramp instead of collapsing to 0
float DSPMSafeRange(float range)
{
    return (abs(range) < 1e-4) ? (range < 0.0 ? -1e-4 : 1e-4) : range;
}

float DSPMInfluenceFromSDF(float sdf, float feather)
{
    return (feather > 1e-4)
        ? 1.0 - smoothstep(-feather, 0.0, sdf)
        : (sdf <= 0.0 ? 1.0 : 0.0);
}

float DSPMBoxSDF(int index, float3 evalPos)
{
    float3 local = evalPos - _DSPM_BoxCenter[index].xyz;
    float3 ax = _DSPM_BoxAxisX[index].xyz;
    float3 ay = _DSPM_BoxAxisY[index].xyz;
    float3 az = _DSPM_BoxAxisZ[index].xyz;
    float3 he = float3(length(ax), length(ay), length(az));
    float3 safeHe = max(he, 1e-5);
    float3 proj = float3(dot(local, ax / safeHe.x), dot(local, ay / safeHe.y), dot(local, az / safeHe.z));
    float3 q = abs(proj) - he;
    return length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0);
}

float ApplyDSPMBias(float t, float bias, float segExp)
{
    float clampedBias = clamp(bias, -0.99, 0.99);
    t = (clampedBias >= 0.0)
        ? saturate((t - clampedBias) / (1.0 - clampedBias))
        : saturate(t / (1.0 + clampedBias));
    return pow(t, max(segExp, 1e-4));
}

float EvaluateDSPMSegmentCurve(float rawSegT, float bias, float segExp, bool useSmoothstep)
{
    float t = ApplyDSPMBias(rawSegT, bias, segExp);
    if (useSmoothstep)
    {
        t = smoothstep(0.0, 1.0, t);
    }
    return t;
}

// Outputs:
//   rawClip / rawPull   = shape factors (0-1) before any blending
//   clipBlend / pullBlend = overall blend * per-end blend along the segment
//   influence           = optional influence radius falloff (1 when disabled)
void EvaluateSingleDSPM(
    int index,
    float3 evalPos,
    out float clipSegT,
    out float pullSegT,
    out float rawClip,
    out float rawPull,
    out float clipBlend,
    out float pullBlend,
    out float influence)
{
    clipSegT = 0.0;
    pullSegT = 0.0;
    rawClip = 0.0;
    rawPull = 0.0;
    clipBlend = 0.0;
    pullBlend = 0.0;
    influence = 0.0;

    float blend = _DSPM_PointA[index].w;
    if (blend <= 0.0001)
        return;

    int flags = (int) round(_DSPM_PointB[index].w);
    bool invertClipA = (flags & (1 << 15)) != 0;
    bool invertClipB = (flags & (1 << 16)) != 0;
    bool invertPullA = (flags & (1 << 17)) != 0;
    bool invertPullB = (flags & (1 << 18)) != 0;
    bool useSmoothstep = (flags & 8) != 0;
    bool useInfluence = (flags & 64) != 0;

    float3 pA = _DSPM_PointA[index].xyz;
    float3 pB = _DSPM_PointB[index].xyz;
    float3 ab = pB - pA;
    float lenSq = dot(ab, ab);
    float rawSegT = (lenSq > 1e-6) ? saturate(dot(evalPos - pA, ab) / lenSq) : 0.0;

    float3 segPoint = lerp(pA, pB, rawSegT);
    float dist = length(evalPos - segPoint);

    float bias = _DSPM_PullOriginA[index].w;
    float segExp = _DSPM_PullOriginB[index].w;
    float segT = EvaluateDSPMSegmentCurve(rawSegT, bias, segExp, useSmoothstep);

    influence = 1.0;
    if (useInfluence)
    {
        float4 inf = _DSPM_Influence[index];
        int shape = (flags >> 7) & 3;
        if (shape == DSPM_SHAPE_SPHERES)
        {
            float infA = DSPMInfluenceFromSDF(length(evalPos - pA) - inf.x, max(inf.z, 0.0));
            float infB = DSPMInfluenceFromSDF(length(evalPos - pB) - inf.y, max(inf.w, 0.0));
            influence = max(infA, infB);
        }
        else if (shape == DSPM_SHAPE_BOX)
        {
            influence = DSPMInfluenceFromSDF(DSPMBoxSDF(index, evalPos), max(inf.z, 0.0));
        }
        else
        {
            float infRadius = lerp(inf.x, inf.y, segT);
            float infFeather = max(lerp(inf.z, inf.w, segT), 0.0);
            influence = DSPMInfluenceFromSDF(dist - infRadius, infFeather);
        }
        if (influence <= 0.0)
            return;
    }

    float4 segCurves = _DSPM_SegmentCurves[index];
    clipSegT = ApplyDSPMBias(segT, segCurves.x, segCurves.y);
    pullSegT = ApplyDSPMBias(segT, segCurves.z, segCurves.w);

    float4 radA = _DSPM_RadiiA[index];
    float4 radB = _DSPM_RadiiB[index];
    float4 expAB = _DSPM_Exponents[index];

    float clipMin = lerp(radA.x, radB.x, clipSegT);
    float clipMax = lerp(radA.y, radB.y, clipSegT);
    float clipExp = lerp(expAB.x, expAB.y, clipSegT);

    float pullMin = lerp(radA.z, radB.z, pullSegT);
    float pullMax = lerp(radA.w, radB.w, pullSegT);
    float pullExp = lerp(expAB.z, expAB.w, pullSegT);

    float clipNorm = saturate((dist - clipMin) / DSPMSafeRange(clipMax - clipMin));
    float pullNorm = saturate((dist - pullMin) / DSPMSafeRange(pullMax - pullMin));

    float clipFactor = pow(clipNorm, clipExp);
    float pullFactor = pow(pullNorm, pullExp);

    rawClip = lerp(invertClipA ? (1.0 - clipFactor) : clipFactor, invertClipB ? (1.0 - clipFactor) : clipFactor, clipSegT);
    rawPull = lerp(invertPullA ? (1.0 - pullFactor) : pullFactor, invertPullB ? (1.0 - pullFactor) : pullFactor, pullSegT);

    float4 endBlends = _DSPM_Blends[index];
    clipBlend = lerp(endBlends.x, endBlends.y, clipSegT) * blend;
    pullBlend = lerp(endBlends.z, endBlends.w, pullSegT) * blend;
}

// Applies one channel (clip or pull strength) of a mask onto the running state in list order.
// value = raw shape factor (0-1), strength = per-end blend, weight = master blend * influence.
// Override replaces the state with (value * strength), weighted by weight.
// Returns the weight with which this mask's pull offset should be accumulated (Stack/Add), or -1 when it should replace (Override).
float ApplyDSPMChannel(int mode, inout float state, float value, float strength, float weight)
{
    float coverage = strength * weight;
    float v = value * coverage;
    if (mode == DSPM_MODE_EXCLUDE)
    {
        state *= (1.0 - saturate(v));
        return 0.0;
    }
    if (mode == DSPM_MODE_OVERRIDE)
    {
        state = lerp(state, value * strength, saturate(weight));
        return -1.0;
    }
    if (mode == DSPM_MODE_ADD)
    {
        state = saturate(state + v);
        return v;
    }
    if (mode == DSPM_MODE_MULTIPLY)
    {
        state *= lerp(1.0, value, saturate(coverage));
        return 0.0;
    }
    if (mode == DSPM_MODE_SUBTRACT)
    {
        state = saturate(state - v);
        return 0.0;
    }
    state = max(state, v);
    return v;
}

void EvaluateDualSpherePointMasks_float(
    float3 WorldPosition,
    float3 ObjectPosition,
    float3 UnskinnedPosition,
    out float OutMasking,
    out float OutPullBlend,
    out float3 OutNewWorldPosition,
    out float3 OutNewObjectPosition)
{
    int count = min(_DSPM_Count, DSPM_MAX_MASKS);

    // All masks are evaluated strictly in list order; each one only affects the result accumulated so far.
    float masking = 0.0;
    float pullBlendState = 0.0;
    float3 weightedWorldOffset = float3(0.0, 0.0, 0.0);
    float totalPullWeight = 0.0;

    // UnskinnedPosition is in the mesh's bind space (pre-skinning); move it into reset-pose world space to match bind-pose mask geometry
    float3 unskinnedWorld = mul(_DSPM_BindToWorld, float4(UnskinnedPosition, 1.0)).xyz;

    [loop]
    for (int j = 0; j < count; j++)
    {
        int flags = (int) round(_DSPM_PointB[j].w);
        int clipMode = (flags >> 9) & 7;
        int pullMode = (flags >> 12) & 7;

        bool isObjSpace = (flags & 16) != 0;
        bool isBindPose = (flags & (1 << 19)) != 0;
        float3 evalPos = isBindPose ? unskinnedWorld : (isObjSpace ? ObjectPosition : WorldPosition);

        float clipSegT, pullSegT, rawClip, rawPull, clipBlend, pullBlend, influence;
        EvaluateSingleDSPM(j, evalPos, clipSegT, pullSegT, rawClip, rawPull, clipBlend, pullBlend, influence);
        if (influence <= 0.0)
            continue;

        float masterBlend = _DSPM_PointA[j].w;
        float weight = masterBlend * influence;
        float clipStrength = clipBlend / masterBlend;
        float pullStrength = pullBlend / masterBlend;

        ApplyDSPMChannel(clipMode, masking, rawClip, clipStrength, weight);

        float pullWeight = ApplyDSPMChannel(pullMode, pullBlendState, rawPull, pullStrength, weight);
        if (pullWeight != 0.0)
        {
            float3 pullTarget = lerp(_DSPM_PullOriginA[j].xyz, _DSPM_PullOriginB[j].xyz, pullSegT);
            float targetRadius = lerp(_DSPM_BoxAxisX[j].w, _DSPM_BoxAxisY[j].w, pullSegT);
            float3 srcPos = isBindPose ? WorldPosition : evalPos;
            float3 fromTarget = srcPos - pullTarget;
            float fromDist = length(fromTarget);
            // Pull onto the target sphere's surface; vertices already inside stay put
            float3 toSurface = (fromDist > targetRadius) ? -fromTarget * (1.0 - targetRadius / max(fromDist, 1e-5)) : float3(0.0, 0.0, 0.0);
            float3 worldOffset = (isObjSpace && !isBindPose) ? mul((float3x3) UNITY_MATRIX_M, toSurface) : toSurface;

            if (pullWeight < 0.0)
            {
                float c = saturate(weight);
                float pullValue = rawPull * pullStrength;
                weightedWorldOffset = lerp(weightedWorldOffset, worldOffset * pullValue, c);
                totalPullWeight = lerp(totalPullWeight, pullValue, c);
            }
            else if (pullWeight > 0.0001)
            {
                weightedWorldOffset += worldOffset * pullWeight;
                totalPullWeight += pullWeight;
            }
        }
    }

    OutMasking = masking;
    OutPullBlend = pullBlendState;

    if (totalPullWeight > 0.0001 && pullBlendState > 0.0001)
    {
        OutNewWorldPosition = WorldPosition + (weightedWorldOffset / totalPullWeight) * pullBlendState;
        OutNewObjectPosition = mul(UNITY_MATRIX_I_M, float4(OutNewWorldPosition, 1.0)).xyz;
    }
    else
    {
        OutNewWorldPosition = WorldPosition;
        OutNewObjectPosition = ObjectPosition;
    }
}

void EvaluateDualSpherePointMasks_half(
    half3 WorldPosition,
    half3 ObjectPosition,
    half3 UnskinnedPosition,
    out half OutMasking,
    out half OutPullBlend,
    out half3 OutNewWorldPosition,
    out half3 OutNewObjectPosition)
{
    float outMask, outPull;
    float3 outWorldPos, outObjPos;
    EvaluateDualSpherePointMasks_float((float3) WorldPosition, (float3) ObjectPosition, (float3) UnskinnedPosition, outMask, outPull, outWorldPos, outObjPos);
    OutMasking = (half) outMask;
    OutPullBlend = (half) outPull;
    OutNewWorldPosition = (half3) outWorldPos;
    OutNewObjectPosition = (half3) outObjPos;
}

#endif