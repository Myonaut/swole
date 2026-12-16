#ifndef CUSTOMIZABLE_CHARACTER
#define CUSTOMIZABLE_CHARACTER

#include "CustomMeshSkinning.hlsl"

#pragma target 4.5

struct MuscleData
{

    float4 valuesLeft;
    float4 valuesRight;

};

struct VertexGroupInfluence
{
	
    float4 indicesA;
    float4 indicesB;

    float4 weightsA;
    float4 weightsB;

};

struct DeltaData
{

    float3 positionDelta;
    float3 normalDelta;
    float3 tangentDelta;

};

void CalculateVeinNerf_float(float4 muscleData, float4 fatData, out float veinNerf)
{
    veinNerf = 1.0 - (saturate(max(muscleData.x, 0.08)) * (1.0 - saturate(pow(fatData.x, 0.5)))); 
}

#ifdef CUSTOM_SKINNING
#ifdef SHADERGRAPH_PREVIEW

void BuildPhysiqueData_float(int characterID, int vertexIndex, int vertexCount, float2 mainUV, float3 inPosition, out float4 muscleData, out float4 fatData, out float midlineWeight, out float2 maskingLR)
{

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	midlineWeight = 0;
	maskingLR = float2(1,1);

}

void BuildPhysique_float(int shapesID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float bustNerfFactor, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	alpha = 1;
	midlineWeight = 0;

}

void SkinOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float bustNerfFactor, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;
	skinningMatrix = float4x4(1,0,0,0,
								0,1,0,0,
								0,0,1,0,
								0,0,0,1);

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);

	alpha = 1;
	midlineWeight = 0;

}

void SkinWithBreastShapesOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float baseBustFactor, float bustNerfFactor, float bustMaxMass, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;
	skinningMatrix = float4x4(1,0,0,0,
							0,1,0,0,
							0,0,1,0,
							0,0,0,1);

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);

	alpha = 1;
	midlineWeight = 0;

}

void CalculateBustFactors_float(int vertexIndex, int vertexCount, float bustMix, out float bustFactor, out float bustNerfFactor)
{
    bustFactor = 1.0;
	bustNerfFactor = 1.0;
}

void SkinBreastsOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;
	skinningMatrix = float4x4(1,0,0,0,
							0,1,0,0,
							0,0,1,0,
							0,0,0,1);

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	bustFactor = 0;
	bustNerfFactor = 0; 

	alpha = 1;
	midlineWeight = 0;

}
void SkinBreastsWithBreastShapesOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, float bustMaxMass, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;
	skinningMatrix = float4x4(1,0,0,0,
							0,1,0,0,
							0,0,1,0,
							0,0,0,1);

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	bustFactor = 0;
	bustNerfFactor = 0; 

	alpha = 1;
	midlineWeight = 0;

}


void SkinTorsoOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;
	skinningMatrix = float4x4(1,0,0,0,
							0,1,0,0,
							0,0,1,0,
							0,0,0,1);

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	bustFactor = 0;
	bustNerfFactor = 0;

	alpha = 1;
	midlineWeight = 0;

}
void SkinTorsoWithBreastShapesOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, float bustMaxMass, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;
	skinningMatrix = float4x4(1,0,0,0,
							0,1,0,0,
							0,0,1,0,
							0,0,0,1);

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	bustFactor = 0;
	bustNerfFactor = 0;

	alpha = 1;
	midlineWeight = 0;

}

void SkinPreCalculated_float(int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float bustNerfFactor, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);

	alpha = 1;
	midlineWeight = 0;

}

void SkinPreCalculatedBreasts_float(int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	bustFactor = 0;
	bustNerfFactor = 0; 

	alpha = 1;
	midlineWeight = 0;

}


void SkinPreCalculatedTorso_float(int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	bustFactor = 0;
	bustNerfFactor = 0;

	alpha = 1;
	midlineWeight = 0;

}

void SkinPreCalculatedVeins_float(int shrinkShapeIndex, int growShapeIndex, int flattenShapeIndex, int varicoseShapeIndex, float4 vertexColors, int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	muscleData = float4(0,0,0,0);
	fatData = float4(0,0,0,0);
	bustFactor = 0;
	bustNerfFactor = 0;

	alpha = 1;
	midlineWeight = 0;

}

void CalculateLeftRightMaskingFromFlag_float(bool isRightSide, float midlineWeight, out float2 maskingLR)
{
	maskingLR = float2(0,0);
}

void SampleVertexGroup_float(int groupIndex, int vertexIndex, int vertexCount, out float weight)
{
	weight = 0;
}
void SampleStandaloneVertexGroup_float(int groupIndex, int vertexIndex, int vertexCount, out float weight)
{
	weight = 0;
}
void SampleMuscleGroup_float(int muscleGroupIndex, int vertexIndex, int vertexCount, out float weight)
{
	weight = 0;
}
void SampleFatGroup_float(int fatGroupIndex, int vertexIndex, int vertexCount, out float weight)
{
	weight = 0;
}
void SampleVariationGroup_float(int variationGroupIndex, int vertexIndex, int vertexCount, out float weight)
{
	weight = 0;
}
void SampleMidlineVertexGroup_float(int vertexIndex, int vertexCount, out float weight)
{
	weight = 0;
}

void SampleVertexColorDelta_float(int deltaIndex, int vertexIndex, int vertexCount, out float4 delta)
{
	delta = float4(0,0,0,0); 
}

void SampleCustomizationGroups_float(int vertexIndex, int vertexCount, float2 mainUV, float midlineWeight, 
	out float faceLeft, out float faceRight, 
	out float headLeft, out float headRight, 
	out float neckLeft, out float neckRight, 
	out float chestLeft, out float chestRight,
	out float backLeft, out float backRight,
	out float torsoLeft, out float torsoRight,
	out float armsLeft, out float armsRight,
	out float handsLeft, out float handsRight,
	out float legsLeft, out float legsRight,
	out float feetLeft, out float feetRight) 
{
	faceLeft = 0; faceRight = 0;
	headLeft = 0; headRight = 0;
	neckLeft = 0; neckRight = 0;
	chestLeft = 0; chestRight = 0;
	backLeft = 0; backRight = 0;
	torsoLeft = 0; torsoRight = 0;
	armsLeft = 0; armsRight = 0;
	handsLeft = 0; handsRight = 0;
	legsLeft = 0; legsRight = 0;
	feetLeft = 0; feetRight = 0;
}

#endif

#ifndef SHADERGRAPH_PREVIEW

uniform int _MidlineVertexGroupIndex;
uniform int _BustVertexGroupIndex;
uniform int _BustNerfVertexGroupIndex;
uniform int _NippleMaskVertexGroupIndex;
uniform int _GenitalMaskVertexGroupIndex;

uniform int _VariationGroupCount;

uniform int _FatMuscleBlendShapeIndex;
uniform float2 _FatMuscleBlendWeightRange;

uniform float _DefaultShapeMuscleWeight;
uniform float _MinMassShapeWeight;
uniform float _FlexEndPointWeight;
uniform float _FlexEXP;
uniform float _FlexNerfThreshold;
uniform float _FlexNerfEXP;

uniform int2 _RangeVertexGroups;
uniform int2 _RangeMuscleGroups;
uniform int2 _RangeFatGroups;
uniform int2 _RangeVariationGroups;

uniform int _MuscleMassShapeIndex;
uniform int _FlexShapeIndex;
uniform int _FatShapeIndex;

uniform int2 _RangeVariationShapes;

uniform int _BustSizeShapeIndex;
uniform int _BustSizeMuscularShapeIndex;

uniform float _PulseMassThreshold;
uniform float _PulseMassAdd;
uniform float _PulseMassAddMax;
uniform float _PulseRate;

#if defined(UNITY_COMPILER_HLSL) || defined(SHADER_API_D3D11) || defined(SHADER_API_D3D12) || defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)
	StructuredBuffer<float> _VertexGroups;

	StructuredBuffer<MuscleData> _ControlMuscleGroups;
	StructuredBuffer<float4> _ControlFatGroups; 

	StructuredBuffer<float2> _ControlVariationShapes;
	StructuredBuffer<int> _VariationGroups;

	StructuredBuffer<VertexGroupInfluence> _MuscleGroupInfluences;
	StructuredBuffer<VertexGroupInfluence> _FatGroupInfluences;
	StructuredBuffer<DeltaData> _PerVertexDeltaData;

	StructuredBuffer<float4> _VertexColorDeltas;

	//#ifdef USE_LEFTRIGHT_BUFFER
	StructuredBuffer<bool> _LeftRightFlags;
	//#endif
#else
    // Safe fallback layout for Vulkan and Metal cross-compilation
	uniform StructuredBuffer<float> _VertexGroups;

	uniform StructuredBuffer<MuscleData> _ControlMuscleGroups;
	uniform StructuredBuffer<float4> _ControlFatGroups;

	uniform StructuredBuffer<float2> _ControlVariationShapes;
	uniform StructuredBuffer<int> _VariationGroups;

	uniform StructuredBuffer<VertexGroupInfluence> _MuscleGroupInfluences;
	uniform StructuredBuffer<VertexGroupInfluence> _FatGroupInfluences;
	uniform StructuredBuffer<DeltaData> _PerVertexDeltaData;

	uniform StructuredBuffer<float4> _VertexColorDeltas;

	//#ifdef USE_LEFTRIGHT_BUFFER
	uniform StructuredBuffer<bool> _LeftRightFlags;
	//#endif
#endif



void CalculateLeftRightMaskingFromFlag_float(bool isRightSide, float midlineWeight, out float2 maskingLR)
{
	float mid = midlineWeight * 0.5;

	float maskLeft = 1.0;
	float maskRight = 1.0;
	if (isRightSide) 
	{		
		maskLeft = mid;
		maskRight = 1.0 - mid;
	} 
	else 
	{
		maskLeft = 1.0 - mid;
		maskRight = mid;
	}

	//float maskTotal = maskLeft + maskRight;
	//if (maskTotal > 1.0) 
	//{
	//	maskLeft = maskLeft / maskTotal;
	//	maskRight = maskRight / maskTotal;
	//}

	maskingLR = float2(maskLeft, maskRight);
}

#ifdef USE_LEFTRIGHT_BUFFER
void CalculateLeftRightMasking_float(int vertexIndex, float midlineWeight, out float2 maskingLR) 
#elif USE_LEFTRIGHT_UV
void CalculateLeftRightMasking_float(float2 uv, float midlineWeight, out float2 maskingLR)
#else
void CalculateLeftRightMasking_float(float3 initialVertexPosition, float midlineWeight, out float2 maskingLR)
#endif
{
	#ifdef USE_LEFTRIGHT_BUFFER
	bool isRightSide = _LeftRightFlags[vertexIndex];
	#elif USE_LEFTRIGHT_UV
	bool isRightSide = uv.x > 0.5;
	#else
	bool isRightSide = initialVertexPosition.x > 0;
	#endif

	CalculateLeftRightMaskingFromFlag_float(isRightSide, midlineWeight, maskingLR);
}

void SampleVertexGroup_float(int groupIndex, int vertexIndex, int vertexCount, out float weight)
{
	const int groupIndexOffset = groupIndex * vertexCount;
	
	weight = _VertexGroups[groupIndexOffset + vertexIndex];
}
void SampleStandaloneVertexGroup_float(int groupIndex, int vertexIndex, int vertexCount, out float weight)
{
	weight = _VertexGroups[((groupIndex + _RangeVertexGroups.x) * vertexCount) + vertexIndex];
}
void SampleMuscleGroup_float(int muscleGroupIndex, int vertexIndex, int vertexCount, out float weight)
{
	const int vertexGroupIndexOffset = _RangeMuscleGroups.x * vertexCount;

	const int groupIndexOffset = muscleGroupIndex * vertexCount;
	const int groupBufferIndexStart = vertexGroupIndexOffset + groupIndexOffset;
	
	weight = _VertexGroups[groupBufferIndexStart + vertexIndex];
}
void SampleFatGroup_float(int fatGroupIndex, int vertexIndex, int vertexCount, out float weight)
{
	const int vertexGroupIndexOffset = _RangeFatGroups.x * vertexCount;

	const int groupIndexOffset = fatGroupIndex * vertexCount;
	const int groupBufferIndexStart = vertexGroupIndexOffset + groupIndexOffset;
	
	weight = _VertexGroups[groupBufferIndexStart + vertexIndex];
}
void SampleVariationGroup_float(int variationGroupIndex, int vertexIndex, int vertexCount, out float weight)
{
	const int vertexGroupIndexOffset = _RangeVariationGroups.x * vertexCount;

	const int groupIndexOffset = variationGroupIndex * vertexCount;
	const int groupBufferIndexStart = vertexGroupIndexOffset + groupIndexOffset;
	
	weight = _VertexGroups[groupBufferIndexStart + vertexIndex];
}
void SampleMidlineVertexGroup_float(int vertexIndex, int vertexCount, out float weight)
{
	SampleVertexGroup_float(_MidlineVertexGroupIndex, vertexIndex, vertexCount, weight);
}

void SampleVertexColorDelta_float(int deltaIndex, int vertexIndex, int vertexCount, out float4 delta)
{
	const int deltaIndexOffset = deltaIndex * vertexCount;
	
	delta = _VertexColorDeltas[deltaIndexOffset + vertexIndex]; 
}

uniform int _FaceVertexGroupIndex;
uniform int _HeadVertexGroupIndex;
uniform int _NeckVertexGroupIndex;
uniform int _ChestVertexGroupIndex;
uniform int _BackVertexGroupIndex;
uniform int _TorsoVertexGroupIndex;
uniform int _ArmsVertexGroupIndex;
uniform int _HandsVertexGroupIndex;
uniform int _LegsVertexGroupIndex;
uniform int _FeetVertexGroupIndex;

void SampleCustomizationGroups_float(int vertexIndex, int vertexCount, float maskLeft, float maskRight, 
	out float faceLeft, out float faceRight, 
	out float headLeft, out float headRight, 
	out float neckLeft, out float neckRight, 
	out float chestLeft, out float chestRight,
	out float backLeft, out float backRight,
	out float torsoLeft, out float torsoRight,
	out float armsLeft, out float armsRight,
	out float handsLeft, out float handsRight,
	out float legsLeft, out float legsRight,
	out float feetLeft, out float feetRight) 
{
	SampleVertexGroup_float(_FaceVertexGroupIndex, vertexIndex, vertexCount, faceLeft);
	faceRight = faceLeft * maskRight;
	faceLeft = faceLeft * maskLeft;

	SampleVertexGroup_float(_HeadVertexGroupIndex, vertexIndex, vertexCount, headLeft);
	headRight = headLeft * maskRight;
	headLeft = headLeft * maskLeft;

	SampleVertexGroup_float(_NeckVertexGroupIndex, vertexIndex, vertexCount, neckLeft);
	neckRight = neckLeft * maskRight;
	neckLeft = neckLeft * maskLeft;

	SampleVertexGroup_float(_ChestVertexGroupIndex, vertexIndex, vertexCount, chestLeft);
	chestRight = chestLeft * maskRight;
	chestLeft = chestLeft * maskLeft;

	SampleVertexGroup_float(_BackVertexGroupIndex, vertexIndex, vertexCount, backLeft);
	backRight = backLeft * maskRight;
	backLeft = backLeft * maskLeft;

	SampleVertexGroup_float(_TorsoVertexGroupIndex, vertexIndex, vertexCount, torsoLeft);
	torsoRight = torsoLeft * maskRight;
	torsoLeft = torsoLeft * maskLeft;

	SampleVertexGroup_float(_ArmsVertexGroupIndex, vertexIndex, vertexCount, armsLeft);
	armsRight = armsLeft * maskRight;
	armsLeft = armsLeft * maskLeft;

	SampleVertexGroup_float(_HandsVertexGroupIndex, vertexIndex, vertexCount, handsLeft);
	handsRight = handsLeft * maskRight;
	handsLeft = handsLeft * maskLeft;

	SampleVertexGroup_float(_LegsVertexGroupIndex, vertexIndex, vertexCount, legsLeft);
	legsRight = legsLeft * maskRight;
	legsLeft = legsLeft * maskLeft;

	SampleVertexGroup_float(_FeetVertexGroupIndex, vertexIndex, vertexCount, feetLeft);
	feetRight = feetLeft * maskRight;
	feetLeft = feetLeft * maskLeft;
}

void CalculateMuscleData_float(int instanceID, int vertexIndex, int vertexCount, float maskLeft, float maskRight, out float4 muscleData)
{

	const int muscleGroupCount = max(0, (_RangeMuscleGroups.y - _RangeMuscleGroups.x) + 1);
	const int vertexGroupIndexOffset = _RangeMuscleGroups.x * vertexCount;
	const int controlIndexOffset = instanceID * muscleGroupCount;

	muscleData = float4(0, 0, 0, 0);
	for(int muscleGroupIndex = 0; muscleGroupIndex < muscleGroupCount; muscleGroupIndex++) 
	{
		int muscleGroupIndexOffset = muscleGroupIndex * vertexCount;
		int muscleGroupBufferIndexStart = vertexGroupIndexOffset + muscleGroupIndexOffset;
		float weight = _VertexGroups[muscleGroupBufferIndexStart + vertexIndex];

		MuscleData muscleVals = _ControlMuscleGroups[controlIndexOffset + muscleGroupIndex];

		muscleData = muscleData + (((muscleVals.valuesLeft * maskLeft) + (muscleVals.valuesRight * maskRight)) * weight);
	}

	muscleData.y = (muscleData.y / (_FlexEndPointWeight <= 0 ? 1 : _FlexEndPointWeight)) * pow(saturate(muscleData.x / (_FlexNerfThreshold <= 0 ? 0.35 : _FlexNerfThreshold)), _FlexNerfEXP <= 0 ? 1 : _FlexNerfEXP); // nerf flex for smaller masses
	muscleData.y = pow(saturate(muscleData.y), _FlexEXP <= 0 ? 1 : _FlexEXP); 

#ifdef MASS_PULSE
	if (muscleData.w > 0.0001) 
	{
		float pulse = max(-_PulseMassAddMax, min(_PulseMassAddMax, (sin(_Time.y * _PulseRate) * _PulseMassAdd * muscleData.w) * saturate(muscleData.x / _PulseMassThreshold)));
		muscleData.x = muscleData.x + pulse;
		muscleData.w = pulse;
	}
#endif
}
float4 ApplyPreCalculatedMuscleData(int controlIndexOffset, int muscleGroupIndex, float influenceWeight, float4 muscleData, float maskLeft, float maskRight) 
{
	MuscleData muscleVals = _ControlMuscleGroups[controlIndexOffset + muscleGroupIndex];

	return muscleData + (((muscleVals.valuesLeft * maskLeft) + (muscleVals.valuesRight * maskRight)) * influenceWeight);
}
void CalculateMuscleDataPreCalculated_float(int instanceID, int vertexIndex, int vertexCount, float maskLeft, float maskRight, out float4 muscleData)
{

	const int muscleGroupCount = max(0, (_RangeMuscleGroups.y - _RangeMuscleGroups.x) + 1);
	const int controlIndexOffset = instanceID * muscleGroupCount;

	const VertexGroupInfluence influences = _MuscleGroupInfluences[vertexIndex];

	muscleData = float4(0, 0, 0, 0);
	
	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesA.x), influences.weightsA.x, muscleData, maskLeft, maskRight);
	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesA.y), influences.weightsA.y, muscleData, maskLeft, maskRight);
	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesA.z), influences.weightsA.z, muscleData, maskLeft, maskRight);
	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesA.w), influences.weightsA.w, muscleData, maskLeft, maskRight);

	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesB.x), influences.weightsB.x, muscleData, maskLeft, maskRight);
	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesB.y), influences.weightsB.y, muscleData, maskLeft, maskRight);
	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesB.z), influences.weightsB.z, muscleData, maskLeft, maskRight);
	muscleData = ApplyPreCalculatedMuscleData(controlIndexOffset, int(influences.indicesB.w), influences.weightsB.w, muscleData, maskLeft, maskRight);	

    muscleData.y = muscleData.y / 1.3; // temp fix for final flex shapes being too strong. The 1.3 should become a variable at some point
	muscleData.y = muscleData.y * saturate(muscleData.x / 0.35); // nerf flex for smaller masses
	
    float pumpFlx = saturate(muscleData.y / 0.7);
    float pumpFlxMul = saturate(muscleData.x / 0.5);
    float pumpFlxVaricoseMul = saturate(muscleData.x / 0.8); 
    muscleData.z = muscleData.z + (pumpFlx * 0.01) * pumpFlxMul; // add pump when flexing
    muscleData.w = muscleData.w + (pumpFlx * 0.4) * pumpFlxVaricoseMul; // add varicose when flexing
} 

void CalculateMuscleShapeAffectors(float4 muscleData, float4 fatData, float bustFactor, out float nerf, out float fatClamped)
{
    fatClamped = saturate(fatData.x);
    float bustNerf = 1 - saturate(bustFactor) * 0.45;
    float fatNerf = lerp(1, 0.35 * fatData.y, fatClamped);
    nerf = bustNerf * fatNerf;
}
void ApplyMuscleShapes_float(float4 muscleData, float4 fatData, float bustFactor, int vertexIndex, int vertexCount, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent)
{
	
	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

    float nerf;
    float fatSat;
    CalculateMuscleShapeAffectors(muscleData, fatData, bustFactor, nerf, fatSat);
	float massWeight = max(muscleData.x, _DefaultShapeMuscleWeight * fatSat);
	massWeight = max(_MinMassShapeWeight, massWeight);
	
    float tempFlexNerf = lerp(1, 0.5, saturate((muscleData.x - 0.25) / 1.1)); // nerf flex for big masses since high masses already look a bit flexed
    tempFlexNerf = tempFlexNerf * lerp(0.5, 1, saturate(muscleData.x / 0.4));

	ApplyMultiShape_float(_MuscleMassShapeIndex, massWeight, nerf, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);
	ApplyMultiShape_float(_FlexShapeIndex, muscleData.y, nerf * tempFlexNerf, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

}
void ApplyFlexShapes_float(float4 muscleData, float4 fatData, float bustFactor, int vertexIndex, int vertexCount, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent)
{
	
	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

    float nerf;
    float fatSat;
    CalculateMuscleShapeAffectors(muscleData, fatData, bustFactor, nerf, fatSat);
    float3 startN = outNormal;
    float3 startT = outTangent;
	
    float tempFlexNerf = lerp(1, 0.5, saturate((muscleData.x - 0.25) / 1.1)); // nerf flex for big masses since high masses already look a bit flexed
    tempFlexNerf = tempFlexNerf * lerp(0.5, 1, saturate(muscleData.x / 0.4));
	
	ApplyMultiShape_float(_FlexShapeIndex, muscleData.y, nerf * tempFlexNerf, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);
    float nM = lerp(1, 0.2, nerf);
    outNormal = lerp(startN, outNormal, nM);
    outTangent = lerp(startT, outTangent, nM); 

}


void CalculateFatData_float(int instanceID, int vertexIndex, int vertexCount, out float4 fatData)
{

	const int fatGroupCount = max(0, (_RangeFatGroups.y - _RangeFatGroups.x) + 1);
	const int vertexGroupIndexOffset = _RangeFatGroups.x * vertexCount;
	const int controlIndexOffset = instanceID * fatGroupCount;

	fatData = float4(0,0,0,0);
	for(int fatGroupIndex = 0; fatGroupIndex < fatGroupCount; fatGroupIndex++) 
	{
		int fatGroupIndexOffset = fatGroupIndex * vertexCount;
		int fatGroupBufferIndexStart = vertexGroupIndexOffset + fatGroupIndexOffset;
		float weight = _VertexGroups[fatGroupBufferIndexStart + vertexIndex];

		fatData = fatData + _ControlFatGroups[controlIndexOffset + fatGroupIndex] * weight; 
	}
}
float4 ApplyPreCalculatedFatData(int controlIndexOffset, int fatGroupIndex, float influenceWeight, float4 fatData) 
{
	return fatData + _ControlFatGroups[controlIndexOffset + fatGroupIndex] * influenceWeight; 
}
void CalculateFatDataPreCalculated_float(int instanceID, int vertexIndex, int vertexCount, out float4 fatData)
{

	const int fatGroupCount = max(0, (_RangeFatGroups.y - _RangeFatGroups.x) + 1);
	const int controlIndexOffset = instanceID * fatGroupCount;

	const VertexGroupInfluence influences = _FatGroupInfluences[vertexIndex];

	fatData = float4(0,0,0,0);

	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesA.x, influences.weightsA.x, fatData);
	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesA.y, influences.weightsA.y, fatData);
	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesA.z, influences.weightsA.z, fatData);
	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesA.w, influences.weightsA.w, fatData);

	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesB.x, influences.weightsB.x, fatData);
	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesB.y, influences.weightsB.y, fatData);
	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesB.z, influences.weightsB.z, fatData);
	fatData = ApplyPreCalculatedFatData(controlIndexOffset, influences.indicesB.w, influences.weightsB.w, fatData);	

}
void ApplyFatShapes_float(float4 fatData, float4 muscleData, float bustFactor, int vertexIndex, int vertexCount, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent)
{

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	float bustNerf = 1 - saturate(bustFactor) * 0.6;
	ApplyMultiShape_float(_FatShapeIndex, fatData.x, bustNerf, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);
	
	float fatMuscleBlend = (max(0, (fatData.x - _FatMuscleBlendWeightRange.x) / (_FatMuscleBlendWeightRange.y - _FatMuscleBlendWeightRange.x)) * saturate(muscleData.x) * saturate(fatData.y)) * saturate(1 - bustFactor); // weight muscle fat blend shape based on muscle mass, a set blend weight in fat data, and reduced by bust factor to avoid weirdness on large busts
	ApplyShapeDelta_float((_FatMuscleBlendShapeIndex * vertexCount) + vertexIndex, fatMuscleBlend, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);
}


void ApplyVariationShapes_float(int instanceID, int vertexIndex, int vertexCount, float maskLeft, float maskRight, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent)
{

	const int variationShapeCount = (_RangeVariationShapes.y - _RangeVariationShapes.x) + 1;
	const int controlCount = variationShapeCount * _VariationGroupCount;
	const int controlIndexOffset = instanceID * controlCount;

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	for(int variationGroupIndex = 0; variationGroupIndex < controlCount; variationGroupIndex++)
	{

		float2 controlWeightLR = _ControlVariationShapes[controlIndexOffset + variationGroupIndex]; 

		int groupIndex = _VariationGroups[variationGroupIndex / variationShapeCount];
		float weight = _VertexGroups[(groupIndex * vertexCount) + vertexIndex];

		int shapeIndex = _RangeVariationShapes.x + (variationGroupIndex % variationShapeCount); 
		int shapeIndexInBuffer = (_MeshShapeIndices[shapeIndex].x * vertexCount) + vertexIndex; // variation shapes always have a single frame, so no need to inspect the frame count (_MeshShapeIndices[shapeIndex].y)

		ApplyShapeDelta_float(shapeIndexInBuffer, controlWeightLR.x * maskLeft * weight, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);
		ApplyShapeDelta_float(shapeIndexInBuffer, controlWeightLR.y * maskRight * weight, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

	}

}

void BuildPhysiqueData_float(int characterID, int vertexIndex, int vertexCount, float2 mainUV, float3 inPosition, out float4 muscleData, out float4 fatData, out float midlineWeight, out float2 maskingLR)
{

    midlineWeight = 0;
    SampleMidlineVertexGroup_float(vertexIndex, vertexCount, midlineWeight);
    maskingLR = float2(1, 1);
#ifdef USE_LEFTRIGHT_BUFFER
	CalculateLeftRightMasking_float(vertexIndex, midlineWeight, maskingLR);
#elif USE_LEFTRIGHT_UV
	CalculateLeftRightMasking_float(mainUV, midlineWeight, maskingLR);
#else
    CalculateLeftRightMasking_float(inPosition, midlineWeight, maskingLR);
#endif

    CalculateMuscleData_float(characterID, vertexIndex, vertexCount, maskingLR.x, maskingLR.y, muscleData);

    CalculateFatData_float(characterID, vertexIndex, vertexCount, fatData);

}

void BuildPhysiqueDataPreCalculated_float(int characterID, int vertexIndex, int vertexCount, float2 mainUV, float3 inPosition, out float4 muscleData, out float4 fatData, out float midlineWeight, out float2 maskingLR)
{

    midlineWeight = 0;
    SampleMidlineVertexGroup_float(vertexIndex, vertexCount, midlineWeight);
    maskingLR = float2(1, 1);
#ifdef USE_LEFTRIGHT_BUFFER
	CalculateLeftRightMasking_float(vertexIndex, midlineWeight, maskingLR);
#elif USE_LEFTRIGHT_UV
	CalculateLeftRightMasking_float(mainUV, midlineWeight, maskingLR);
#else
    CalculateLeftRightMasking_float(inPosition, midlineWeight, maskingLR);
#endif

    CalculateMuscleDataPreCalculated_float(characterID, vertexIndex, vertexCount, maskingLR.x, maskingLR.y, muscleData);

    CalculateFatDataPreCalculated_float(characterID, vertexIndex, vertexCount, fatData);

}

void BuildPhysique_float(int shapesID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float bustNerfFactor, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	alpha = 1;

    float2 maskingLR;
    BuildPhysiqueData_float(characterID, vertexIndex, vertexCount, mainUV, inPosition, muscleData, fatData, midlineWeight, maskingLR);

	outPosition = inPosition;
	outNormal = inNormal;
	outTangent = inTangent;

	ApplyVariationShapes_float(characterID, vertexIndex, vertexCount, maskingLR.x, maskingLR.y, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

	ApplyStandaloneShapes_float(shapesID, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

	ApplyMuscleShapes_float(muscleData, fatData, bustNerfFactor, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

	ApplyFatShapes_float(fatData, muscleData, bustNerfFactor, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

	FinalizeNormalAndTangent(outNormal, outTangent, outNormal, outTangent);

}


void SkinOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float bustNerfFactor, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	BuildPhysique_float(shapesID, characterID, vertexIndex, vertexCount, mainUV, bustFactor, bustNerfFactor, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, muscleData, fatData, alpha, midlineWeight);

	SkinNoShapesOutMatrix_float(rigID, vertexIndex, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent, skinningMatrix);

}

void SkinWithBreastShapesOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float baseBustFactor, float bustFactor, float bustNerfFactor, float bustMaxMass, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	BuildPhysique_float(shapesID, characterID, vertexIndex, vertexCount, mainUV, bustFactor, bustNerfFactor, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, muscleData, fatData, alpha, midlineWeight);

	float bustMass = saturate(max(_MinMassShapeWeight, muscleData.x) / bustMaxMass); 
	ApplyMultiShape_float(_BustSizeShapeIndex, baseBustFactor, 1 - bustMass, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);
	ApplyMultiShape_float(_BustSizeMuscularShapeIndex, baseBustFactor, bustMass, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent); 

	SkinNoShapesOutMatrix_float(rigID, vertexIndex, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent, skinningMatrix);

}

void CalculateBustFactorsFromWeights(float bustVertexGroupWeight, float bustNerfVertexGroupWeight, int vertexIndex, int vertexCount, float bustMix, out float bustFactor, out float bustNerfFactor)
{
    bustFactor = bustMix * min(1, pow(bustVertexGroupWeight, 0.2));
    bustNerfFactor = bustMix * min(1, pow(bustNerfVertexGroupWeight, 0.5));
}
void CalculateBustFactorsFromWeight(float bustVertexGroupWeight, int vertexIndex, int vertexCount, float bustMix, out float bustFactor, out float bustNerfFactor)
{
    CalculateBustFactorsFromWeights(bustVertexGroupWeight, _VertexGroups[(_BustNerfVertexGroupIndex * vertexCount) + vertexIndex], vertexIndex, vertexCount, bustMix, bustFactor, bustNerfFactor);
}
void CalculateBustFactors_float(int vertexIndex, int vertexCount, float bustMix, out float bustFactor, out float bustNerfFactor)
{
    CalculateBustFactorsFromWeight(_VertexGroups[(_BustVertexGroupIndex * vertexCount) + vertexIndex], vertexIndex, vertexCount, bustMix, bustFactor, bustNerfFactor);
}

void SkinBreastsOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

    CalculateBustFactors_float(vertexIndex, vertexCount, bustMix, bustFactor, bustNerfFactor);

	SkinOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustFactor, bustNerfFactor, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, skinningMatrix, muscleData, fatData, alpha, midlineWeight);

	float nippleWeight = _VertexGroups[(_NippleMaskVertexGroupIndex * vertexCount) + vertexIndex];
	//nippleWeight = hideNipples ? (1 - nippleWeight) : nippleWeight;
	//alpha = (nippleWeight > 0 ? 1 : 0) * alpha;
	alpha = (nippleWeight > 0 ? (hideNipples ? 1 : 0) : 1) * alpha; 

}

void SkinBreastsWithBreastShapesOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, float bustMaxMass, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	float bustGroupWeight = _VertexGroups[(_BustVertexGroupIndex * vertexCount) + vertexIndex];
	float baseBustFactor = bustMix * bustGroupWeight;
	CalculateBustFactorsFromWeights(bustGroupWeight, _VertexGroups[(_BustNerfVertexGroupIndex * vertexCount) + vertexIndex], vertexIndex, vertexCount, bustMix, bustFactor, bustNerfFactor);

	SkinWithBreastShapesOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, baseBustFactor, bustFactor, bustNerfFactor, bustMaxMass, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, skinningMatrix, muscleData, fatData, alpha, midlineWeight);

	float nippleWeight = _VertexGroups[(_NippleMaskVertexGroupIndex * vertexCount) + vertexIndex];
	//nippleWeight = hideNipples ? (1 - nippleWeight) : nippleWeight;
	//alpha = (nippleWeight > 0 ? 1 : 0) * alpha;
	alpha = (nippleWeight > 0 ? (hideNipples ? 1 : 0) : 1) * alpha; 

}


void SkinTorsoOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	SkinBreastsOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustMix, hideNipples, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, skinningMatrix, muscleData, fatData, bustFactor, bustNerfFactor, alpha, midlineWeight);

	float genitalWeight = _VertexGroups[(_GenitalMaskVertexGroupIndex * vertexCount) + vertexIndex];
	alpha = (genitalWeight > 0 ? (hideGenitals ? 1 : 0) : 1) * alpha;  

}


void SkinTorsoWithBreastShapesOutMatrix_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, float bustMaxMass, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4x4 skinningMatrix, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	SkinBreastsWithBreastShapesOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustMix, hideNipples, bustMaxMass, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, skinningMatrix, muscleData, fatData, bustFactor, bustNerfFactor, alpha, midlineWeight);

	float genitalWeight = _VertexGroups[(_GenitalMaskVertexGroupIndex * vertexCount) + vertexIndex];
	alpha = (genitalWeight > 0 ? (hideGenitals ? 1 : 0) : 1) * alpha;  

}

void SkinPreCalculated_float(int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float bustNerfFactor, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{

	alpha = 1;

    float2 maskingLR;
    BuildPhysiqueDataPreCalculated_float(characterID, vertexIndex, vertexCount, mainUV, inPosition, muscleData, fatData, midlineWeight, maskingLR);

	int vertexIndexOffset = localID * vertexCount;
	int globalVertexIndex = vertexIndexOffset + vertexIndex;
	DeltaData vertexDelta = _PerVertexDeltaData[globalVertexIndex];

	outPosition = inPosition + vertexDelta.positionDelta;
	outNormal = inNormal + vertexDelta.normalDelta;
	outTangent = inTangent + vertexDelta.tangentDelta;

	ApplyStandaloneShapes_float(shapesID, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

	ApplyFlexShapes_float(muscleData, fatData, bustNerfFactor, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

    FinalizeNormalAndTangent(outNormal, outTangent, outNormal, outTangent);

	SkinNoShapes_float(rigID, vertexIndex, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent); 

}


void SkinPreCalculatedBreasts_float(int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

    CalculateBustFactors_float(vertexIndex, vertexCount, bustMix, bustFactor, bustNerfFactor);

	SkinPreCalculated_float(localID, shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustFactor, bustNerfFactor, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, muscleData, fatData, alpha, midlineWeight);

	float nippleWeight = _VertexGroups[(_NippleMaskVertexGroupIndex * vertexCount) + vertexIndex];
	//nippleWeight = hideNipples ? (1 - nippleWeight) : nippleWeight;
	//alpha = (nippleWeight > 0 ? 1 : 0) * alpha;
	alpha = (nippleWeight > 0 ? (hideNipples ? 1 : 0) : 1) * alpha; 

}


void SkinPreCalculatedTorso_float(int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{

	SkinPreCalculatedBreasts_float(localID, shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustMix, hideNipples, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, muscleData, fatData, bustFactor, bustNerfFactor, alpha, midlineWeight);

	float genitalWeight = _VertexGroups[(_GenitalMaskVertexGroupIndex * vertexCount) + vertexIndex];
	alpha = (genitalWeight > 0 ? (hideGenitals ? 1 : 0) : 1) * alpha;  

}

void SkinPreCalculatedVeins_float(int shrinkShapeIndex, int growShapeIndex, int flattenShapeIndex, int varicoseShapeIndex, float4 vertexColors, int localID, int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{
	
	//alpha = 1;

    CalculateBustFactors_float(vertexIndex, vertexCount, bustMix, bustFactor, bustNerfFactor);

    float2 maskingLR;
    BuildPhysiqueDataPreCalculated_float(characterID, vertexIndex, vertexCount, mainUV, inPosition, muscleData, fatData, midlineWeight, maskingLR); 

	int vertexIndexOffset = localID * vertexCount;
	int globalVertexIndex = vertexIndexOffset + vertexIndex;
	DeltaData vertexDelta = _PerVertexDeltaData[globalVertexIndex];

	outPosition = inPosition + vertexDelta.positionDelta;
	outNormal = inNormal + vertexDelta.normalDelta;
	outTangent = inTangent + vertexDelta.tangentDelta; 
	
    float3 startNormal = outNormal;
    float3 startTangent = outTangent;

    float currentMuscleX = muscleData.x;
    float currentMuscleY = muscleData.y;
    float currentMuscleZ = muscleData.z;
    float currentMuscleW = muscleData.w; 
	float l2 = vertexColors.r;
    float vs1 = saturate(currentMuscleZ * 4.0); // changed from / 0.25 to * 4.0
    float vs2 = saturate((currentMuscleZ - 0.25) * 4.0); // changed from / 0.25 to * 4.0
    float visibility = lerp(vs1, vs2, l2);   
	//alpha = saturate(visibility / 0.55);
    alpha = saturate(visibility * 1.81); // changed from / 0.55 to * 1.81

	float veinsShrink = ((1.0 - visibility) * 0.95); 
	float veinsShrink1M = 1.0 - veinsShrink;
	ApplySingleFrameShape_float(shrinkShapeIndex, veinsShrink, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

    float veinNerf;
    CalculateVeinNerf_float(muscleData, fatData, veinNerf);
	float veinMass = max(_DefaultShapeMuscleWeight, currentMuscleX);
	float veinsVaricose = min(1.25, currentMuscleW + (0.2 * saturate((currentMuscleX - 0.5) / 1.5)) + (0.25 * saturate(currentMuscleZ - 0.95) * saturate(currentMuscleX)));
    float veinsGrow = ((max(0, currentMuscleZ - 0.95) + lerp(0.0, 0.05, min(2.0, currentMuscleX + (saturate(currentMuscleY / 0.4) * 0.5)))) + (veinsVaricose * 0.4)) * visibility;
	ApplyMultiShape_float(growShapeIndex, veinMass, veinsGrow * veinsShrink1M, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent); 
    float3 tempNormal = outNormal;
    float3 tempTangent = outTangent;
    ApplySingleFrameShape_float(flattenShapeIndex, ((veinsGrow * -0.1) + max(veinNerf * 0.8, saturate((1.0 - alpha) / 0.3))) * veinsShrink1M, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, tempNormal, tempTangent); // ignore normal and tangent delta when flattening
	ApplyMultiShape_float(varicoseShapeIndex, veinMass, veinsVaricose * veinsShrink1M, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent); 
	 
    veinNerf = veinNerf - (max(0.0, currentMuscleY) * saturate(1.0 - fatData.x) * saturate(muscleData.x / 0.5)); // reduce and even invert vein nerf when flexing, but only when fat is low and muscle mass is high. When vein nerf is inverted, veins will be more pronounced.
    BlendShapeDelta veinNerfDelta = _MeshShapeFrameDeltas[((_MeshShapeIndices[shrinkShapeIndex].x + (_MeshShapeIndices[shrinkShapeIndex].y - 1)) * vertexCount) + vertexIndex]; 
    outNormal = SlerpNormalsShortestPath(normalize(outNormal), normalize(startNormal + veinNerfDelta.deltaNormal), veinNerf);
    outTangent = SlerpNormalsShortestPath(normalize(outTangent), normalize(startTangent + veinNerfDelta.deltaTangent), veinNerf);  
	
	ApplyStandaloneShapes_float(shapesID, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

	ApplyFlexShapes_float(muscleData, fatData, bustNerfFactor, vertexIndex, vertexCount, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);

    FinalizeNormalAndTangent(outNormal, outTangent, outNormal, outTangent);

	SkinNoShapes_float(rigID, vertexIndex, outPosition, outNormal, outTangent, outPosition, outNormal, outTangent);  

}

#endif

void Skin_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustFactor, float bustNerfFactor, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{
	float4x4 _discard;
	SkinOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustFactor, bustNerfFactor, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, _discard, muscleData, fatData, alpha, midlineWeight);
}

void SkinWithBreastShapes_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float baseBustFactor,  float bustFactor, float bustNerfFactor, float bustMaxMass, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float alpha, out float midlineWeight)
{
	float4x4 _discard;
	SkinWithBreastShapesOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, baseBustFactor, bustFactor, bustNerfFactor, bustMaxMass, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, _discard, muscleData, fatData, alpha, midlineWeight);

}

void SkinBreasts_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{
	float4x4 _discard;
	SkinBreastsOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustMix, hideNipples, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, _discard, muscleData, fatData, bustFactor, bustNerfFactor, alpha, midlineWeight);
}

void SkinBreastsWithBreastShapes_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, float bustMaxMass, bool hideNipples, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{
	float4x4 _discard;
	SkinBreastsWithBreastShapesOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustMix, bustMaxMass, hideNipples, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, _discard, muscleData, fatData, bustFactor, bustNerfFactor, alpha, midlineWeight);
}

void SkinTorso_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{
	float4x4 _discard;
	SkinTorsoOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustMix, hideNipples, hideGenitals, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, _discard, muscleData, fatData, bustFactor, bustNerfFactor, alpha, midlineWeight);
}

void SkinTorsoWithBreastShapes_float(int shapesID, int rigID, int characterID, int vertexIndex, int vertexCount, float2 mainUV, float bustMix, float bustMaxMass, bool hideNipples, bool hideGenitals, float3 inPosition, float3 inNormal, float3 inTangent, out float3 outPosition, out float3 outNormal, out float3 outTangent, out float4 muscleData, out float4 fatData, out float bustFactor, out float bustNerfFactor, out float alpha, out float midlineWeight)
{
	float4x4 _discard;
	SkinTorsoWithBreastShapesOutMatrix_float(shapesID, rigID, characterID, vertexIndex, vertexCount, mainUV, bustMix, bustMaxMass, hideNipples, hideGenitals, inPosition, inNormal, inTangent, outPosition, outNormal, outTangent, _discard, muscleData, fatData, bustFactor, bustNerfFactor, alpha, midlineWeight);
}

#endif
#endif