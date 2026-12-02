Shader "OperationMaverick/CharacterLocalModelView"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        _MainTex ("Albedo (Legacy)", 2D) = "white" {}
        _Color ("Tint (Legacy)", Color) = (1,1,1,1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0,2)) = 1
        _MetallicGlossMap ("Metallic", 2D) = "white" {}
        _Metallic ("Metallic", Range(0,1)) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.5
        _Glossiness ("Smoothness (Legacy)", Range(0,1)) = 0.25
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0,1)) = 1
        _EmissionMap ("Emission", 2D) = "white" {}
        _EmissionColor ("Emission Color", Color) = (0,0,0,1)
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
        [HideInInspector] _LocalReceivesShadows ("Receive Shadows", Float) = 1
        [HideInInspector] _AlphaClip ("Alpha Clip", Float) = 0
        [HideInInspector] _UseMetallicMap ("Use Metallic Map", Float) = 0
        [HideInInspector] _UseOcclusionMap ("Use Occlusion Map", Float) = 0
        [HideInInspector] _UseEmissionMap ("Use Emission Map", Float) = 0
        [HideInInspector] _GlossyReflections ("Environment Reflections", Float) = 1
        [HideInInspector] _ZWrite ("Z Write", Float) = 1
        [HideInInspector] _SrcBlend ("Source Blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination Blend", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "LOCAL_SHADOW"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex shadowVert
            #pragma fragment shadowFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4x4 _MeshToRoot;
            float4x4 _LocalRelativeWorld;
            float4x4 _LocalBoneMatrices[128];
            float _Skinning;
            float _HasBlendWeights;
            float _BlendWeightDimension;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float4 blendWeights : BLENDWEIGHTS;
                float4 blendIndices : BLENDINDICES;
            };

            void SkinVertex(appdata input, out float4 rootPosition)
            {
                float4 weights = float4(1.0, 0.0, 0.0, 0.0);
                int4 indices = int4(0, 0, 0, 0);
                if (_HasBlendWeights > 0.5)
                {
                    weights = input.blendWeights;
                    indices = (int4)(input.blendIndices + 0.5);
                    if (_BlendWeightDimension < 1.5)
                    {
                        weights.yzw = 0.0;
                    }
                    else if (_BlendWeightDimension < 2.5)
                    {
                        weights.zw = 0.0;
                    }
                    else if (_BlendWeightDimension < 3.5)
                    {
                        weights.w = 0.0;
                    }

                    weights /= max(dot(weights, float4(1.0, 1.0, 1.0, 1.0)), 0.00001);
                }

                rootPosition =
                    mul(_LocalBoneMatrices[indices.x], input.vertex) * weights.x +
                    mul(_LocalBoneMatrices[indices.y], input.vertex) * weights.y +
                    mul(_LocalBoneMatrices[indices.z], input.vertex) * weights.z +
                    mul(_LocalBoneMatrices[indices.w], input.vertex) * weights.w;
            }

            float4 shadowVert(appdata input) : SV_POSITION
            {
                float4 rootPosition;
                if (_Skinning > 0.5)
                {
                    SkinVertex(input, rootPosition);
                }
                else
                {
                    rootPosition = mul(_MeshToRoot, input.vertex);
                }

                float3 relative = mul(_LocalRelativeWorld, rootPosition).xyz;
                float4 positionCS = mul(UNITY_MATRIX_VP, float4(relative, 1.0));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return positionCS;
            }

            half4 shadowFrag() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "LOCAL_MV"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Back
            ZWrite [_ZWrite]
            Blend [_SrcBlend] [_DstBlend]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap);
            SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_OcclusionMap);
            SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_EmissionMap);
            SAMPLER(sampler_EmissionMap);
            TEXTURECUBE(_LocalReflectionCube);
            SAMPLER(sampler_LocalReflectionCube);
            TEXTURECUBE(_LocalDefaultReflectionCube);
            SAMPLER(sampler_LocalDefaultReflectionCube);
            TEXTURE2D_SHADOW(_LocalSelfShadowMap);
            SAMPLER_CMP(sampler_LocalSelfShadowMap);

            float4 _BaseMap_ST;
            float4 _BumpMap_ST;
            float4 _BaseColor;
            float _BumpScale;
            float _Metallic;
            float _Smoothness;
            float _OcclusionStrength;
            float4 _EmissionColor;
            float _Cutoff;
            float _AlphaClip;
            float _UseMetallicMap;
            float _UseOcclusionMap;
            float _UseEmissionMap;
            float _GlossyReflections;

            float4x4 _LocalMVP;
            float4x4 _LocalRelativeWorld;
            float4x4 _LocalWorldNormal;
            float4x4 _MeshToRoot;
            float4x4 _MeshToRootNormal;
            float4x4 _LocalBoneMatrices[128];
            float _Skinning;
            float3 _LocalCameraWorldPosition;
            float _LocalAdditionalLightCount;
            float4 _LocalAdditionalLightPosition[8];
            float4 _LocalAdditionalLightColor[8];
            float4 _LocalAdditionalLightAttenuation[8];
            float4 _LocalAdditionalLightSpotDirection[8];
            float4 _LocalAdditionalLightShadowIndex[8];
            float4 _LocalReflectionHDR;
            float4 _LocalReflectionBoxMin;
            float4 _LocalReflectionBoxMax;
            float4 _LocalReflectionProbePosition;
            float _LocalReflectionWeight;
            float4 _LocalDefaultReflectionHDR;
            float4 _LocalProbeSHAr;
            float4 _LocalProbeSHAg;
            float4 _LocalProbeSHAb;
            float4 _LocalProbeSHBr;
            float4 _LocalProbeSHBg;
            float4 _LocalProbeSHBb;
            float4 _LocalProbeSHC;
            float _HasBlendWeights;
            float _BlendWeightDimension;
            float _LocalMainShadowCascadeCount;
            float _LocalReceivesShadows;
            float4x4 _LocalSelfShadowMatrix;
            float _LocalSelfShadowEnabled;
            float _LocalSelfShadowNormalBias;
            float4 _LocalSelfShadowFilter; // xy: soft shadow texel size, z: strength, w: opt-in

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float4 blendWeights : BLENDWEIGHTS;
                float4 blendIndices : BLENDINDICES;
            };

            struct v2f
            {
                float4 position : SV_POSITION;
                float3 positionRWS : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 tangent : TEXCOORD2;
                float3 bitangent : TEXCOORD3;
                float2 uv : TEXCOORD4;
                float2 normalUv : TEXCOORD5;
                float fogFactor : TEXCOORD6;
            };

            void SkinVertex(
                appdata input,
                out float4 rootPosition,
                out float3 rootNormal,
                out float3 rootTangent)
            {
                float4 weights = float4(1.0, 0.0, 0.0, 0.0);
                int4 indices = int4(0, 0, 0, 0);

                if (_Skinning > 0.5 && _HasBlendWeights > 0.5)
                {
                    weights = input.blendWeights;
                    indices = (int4)(input.blendIndices + 0.5);
                    if (_BlendWeightDimension < 1.5)
                    {
                        weights.yzw = 0.0;
                    }
                    else if (_BlendWeightDimension < 2.5)
                    {
                        weights.zw = 0.0;
                    }
                    else if (_BlendWeightDimension < 3.5)
                    {
                        weights.w = 0.0;
                    }

                    weights /= max(dot(weights, float4(1.0, 1.0, 1.0, 1.0)), 0.00001);
                }

                float4x4 bone0 = _LocalBoneMatrices[indices.x];
                float4x4 bone1 = _LocalBoneMatrices[indices.y];
                float4x4 bone2 = _LocalBoneMatrices[indices.z];
                float4x4 bone3 = _LocalBoneMatrices[indices.w];

                rootPosition =
                    mul(bone0, input.vertex) * weights.x +
                    mul(bone1, input.vertex) * weights.y +
                    mul(bone2, input.vertex) * weights.z +
                    mul(bone3, input.vertex) * weights.w;
                rootNormal =
                    mul((float3x3)bone0, input.normal) * weights.x +
                    mul((float3x3)bone1, input.normal) * weights.y +
                    mul((float3x3)bone2, input.normal) * weights.z +
                    mul((float3x3)bone3, input.normal) * weights.w;
                rootTangent =
                    mul((float3x3)bone0, input.tangent.xyz) * weights.x +
                    mul((float3x3)bone1, input.tangent.xyz) * weights.y +
                    mul((float3x3)bone2, input.tangent.xyz) * weights.z +
                    mul((float3x3)bone3, input.tangent.xyz) * weights.w;
            }

            v2f vert(appdata input)
            {
                v2f output;
                float4 rootPosition;
                float3 rootNormal;
                float3 rootTangent;
                if (_Skinning > 0.5)
                {
                    SkinVertex(input, rootPosition, rootNormal, rootTangent);
                }
                else
                {
                    rootPosition = mul(_MeshToRoot, input.vertex);
                    rootNormal = mul((float3x3)_MeshToRootNormal, input.normal);
                    rootTangent = mul((float3x3)_MeshToRootNormal, input.tangent.xyz);
                }

                output.position = mul(_LocalMVP, rootPosition);
                output.positionRWS = mul(_LocalRelativeWorld, rootPosition).xyz;
                output.normal = normalize(mul((float3x3)_LocalWorldNormal, rootNormal));
                output.tangent = normalize(mul((float3x3)_LocalWorldNormal, rootTangent));
                output.bitangent = normalize(cross(output.normal, output.tangent) * input.tangent.w);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalUv = TRANSFORM_TEX(input.uv, _BumpMap);
                output.fogFactor = ComputeFogFactor(output.position.z);
                return output;
            }

            half SampleLocalAdditionalLightShadow(int additionalLightIndex, float3 positionRWS, float3 lightDirectionRWS)
            {
                #if defined(ADDITIONAL_LIGHT_CALCULATE_SHADOWS)
                    half4 shadowParams = GetAdditionalLightShadowParams(additionalLightIndex);
                    int shadowSliceIndex = (int)shadowParams.w;
                    if (shadowSliceIndex < 0)
                    {
                        return 1.0h;
                    }

                    if (shadowParams.z > 0.5h)
                    {
                        shadowSliceIndex += CubeMapFaceID(-lightDirectionRWS);
                    }

                    #if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
                        float4x4 worldToShadow = _AdditionalLightsWorldToShadow_SSBO[shadowSliceIndex];
                    #else
                        float4x4 worldToShadow = _AdditionalLightsWorldToShadow[shadowSliceIndex];
                    #endif

                    float4x4 cameraOffset = float4x4(
                        float4(1.0, 0.0, 0.0, _LocalCameraWorldPosition.x),
                        float4(0.0, 1.0, 0.0, _LocalCameraWorldPosition.y),
                        float4(0.0, 0.0, 1.0, _LocalCameraWorldPosition.z),
                        float4(0.0, 0.0, 0.0, 1.0));
                    worldToShadow = mul(worldToShadow, cameraOffset);
                    float4 shadowCoord = mul(worldToShadow, float4(positionRWS, 1.0));
                    ShadowSamplingData samplingData = GetAdditionalLightShadowSamplingData(additionalLightIndex);
                    half shadowAttenuation = SampleShadowmap(
                        TEXTURE2D_ARGS(_AdditionalLightsShadowmapTexture, sampler_LinearClampCompare),
                        shadowCoord,
                        samplingData,
                        shadowParams,
                        true);
                    float distanceToCameraSquared = dot(positionRWS, positionRWS);
                    half shadowFade = saturate(
                        distanceToCameraSquared * _AdditionalShadowFadeParams.x +
                        _AdditionalShadowFadeParams.y);
                    return lerp(shadowAttenuation, 1.0h, shadowFade);
                #else
                    return 1.0h;
                #endif
            }

            Light GetLocalAdditionalLight(int index, float3 positionRWS)
            {
                float4 lightPositionWS = _LocalAdditionalLightPosition[index];
                half3 color = _LocalAdditionalLightColor[index].rgb;
                half4 distanceAndSpotAttenuation = _LocalAdditionalLightAttenuation[index];
                half4 spotDirection = _LocalAdditionalLightSpotDirection[index];
                float3 lightVector = lightPositionWS.xyz - positionRWS * lightPositionWS.w;
                float distanceSqr = max(dot(lightVector, lightVector), HALF_MIN);
                half3 lightDirection = half3(lightVector * rsqrt(distanceSqr));
                float attenuation = DistanceAttenuation(distanceSqr, distanceAndSpotAttenuation.xy) *
                    AngleAttenuation(spotDirection.xyz, lightDirection, distanceAndSpotAttenuation.zw);

                Light light;
                light.direction = lightDirection;
                light.distanceAttenuation = attenuation;
                light.shadowAttenuation = 1.0;
                light.color = color;
                light.layerMask = 0;

                int shadowLightIndex = (int)_LocalAdditionalLightShadowIndex[index].x;
                if (_LocalReceivesShadows > 0.5 && shadowLightIndex >= 0)
                {
                    light.shadowAttenuation = SampleLocalAdditionalLightShadow(shadowLightIndex, positionRWS, lightDirection);
                }

                return light;
            }

            float3 BoxProjectLocalReflection(float3 reflectionDirection, float3 positionRWS)
            {
                if (_LocalReflectionProbePosition.w < 0.5)
                {
                    return reflectionDirection;
                }

                float3 normalizedDirection = normalize(reflectionDirection);
                float3 rayToMax = (_LocalReflectionBoxMax.xyz - positionRWS) / normalizedDirection;
                float3 rayToMin = (_LocalReflectionBoxMin.xyz - positionRWS) / normalizedDirection;
                float3 rayToBox = normalizedDirection > 0.0 ? rayToMax : rayToMin;
                float distanceToBox = min(min(rayToBox.x, rayToBox.y), rayToBox.z);
                return positionRWS - _LocalReflectionProbePosition.xyz + normalizedDirection * distanceToBox;
            }

            float3 SampleReflectionCube(TEXTURECUBE_PARAM(cube, cubeSampler), float3 direction, float4 hdr, float roughness)
            {
                float mip = PerceptualRoughnessToMipmapLevel(saturate(roughness));
                half4 encodedReflection = SAMPLE_TEXTURECUBE_LOD(cube, cubeSampler, direction, mip);
                return DecodeHDREnvironment(encodedReflection, hdr);
            }

            float3 EvaluateLocalSH(float3 normal)
            {
                float4 normal4 = float4(normal, 1.0);
                float4 quadraticTerms = normal4.xyzz * normal4.yzzx;
                float3 firstOrder = float3(
                    dot(_LocalProbeSHAr, normal4),
                    dot(_LocalProbeSHAg, normal4),
                    dot(_LocalProbeSHAb, normal4));
                float3 secondOrder = float3(
                    dot(_LocalProbeSHBr, quadraticTerms),
                    dot(_LocalProbeSHBg, quadraticTerms),
                    dot(_LocalProbeSHBb, quadraticTerms)) +
                    _LocalProbeSHC.rgb * (normal.x * normal.x - normal.y * normal.y);
                return max(firstOrder + secondOrder, 0.0);
            }

            half SampleSceneShadow(float3 positionRWS)
            {
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    if (_LocalMainShadowCascadeCount > 0.0)
                    {
                        // The pass rebases both the atlas matrices and the cascade spheres.
                        // Sample the atlas even in screen-space mode: its depth prepass
                        // may contain the background instead of this manually drawn mesh.
                        int cascade = _LocalMainShadowCascadeCount > 1.0 ? (int)ComputeCascadeIndex(positionRWS) : 0;
                        float4 coord = mul(_MainLightWorldToShadow[cascade], float4(positionRWS, 1.0));
                        half visibility = SampleShadowmap(TEXTURE2D_ARGS(_MainLightShadowmapTexture, sampler_LinearClampCompare),
                            coord, GetMainLightShadowSamplingData(), GetMainLightShadowParams(), false);
                        return lerp(visibility, 1.0h, GetMainLightShadowFade(positionRWS));
                    }
                #endif
                return 1.0h;
            }

            half SampleSelfShadow(float3 positionRWS, float3 normalWS, float3 geometricNormalWS)
            {
                if (_LocalSelfShadowEnabled < 0.5)
                {
                    return 1.0h;
                }

                bool useFiltering = _LocalSelfShadowFilter.w > 0.5;
                float3 biasNormal = useFiltering ? SafeNormalize(geometricNormalWS) : normalWS;
                float3 biased = positionRWS + biasNormal * _LocalSelfShadowNormalBias;
                float4 coord = mul(_LocalSelfShadowMatrix, float4(biased, 1.0));
                coord.xyz /= max(coord.w, 1e-5);
                if (any(coord.xy < 0.0) || any(coord.xy > 1.0) || coord.z < 0.0 || coord.z > 1.0)
                {
                    return 1.0h;
                }

                UNITY_BRANCH
                if (!useFiltering)
                {
                    return SAMPLE_TEXTURE2D_SHADOW(_LocalSelfShadowMap, sampler_LocalSelfShadowMap, coord.xyz);
                }

                half visibility;
                UNITY_BRANCH
                if (_LocalSelfShadowFilter.x > 0.0)
                {
                    visibility = 0.0h;
                    [unroll]
                    for (int y = -1; y <= 1; y++)
                    {
                        [unroll]
                        for (int x = -1; x <= 1; x++)
                        {
                            float2 offset = float2(x, y) * _LocalSelfShadowFilter.xy;
                            half weight = (2 - abs(x)) * (2 - abs(y));
                            visibility += weight * SAMPLE_TEXTURE2D_SHADOW(
                                _LocalSelfShadowMap, sampler_LocalSelfShadowMap,
                                float3(coord.xy + offset, coord.z));
                        }
                    }
                    visibility *= 1.0h / 16.0h;
                }
                else
                {
                    visibility = SAMPLE_TEXTURE2D_SHADOW(_LocalSelfShadowMap, sampler_LocalSelfShadowMap, coord.xyz);
                }

                return lerp(1.0h, visibility, saturate(_LocalSelfShadowFilter.z));
            }

            half4 frag(v2f input) : SV_Target
            {
                float4 albedoSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                float3 tangentNormal = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.normalUv),
                    _BumpScale);
                float3 normalWS = normalize(
                    input.tangent * tangentNormal.x +
                    input.bitangent * tangentNormal.y +
                    input.normal * tangentNormal.z);
                float3 viewDirectionWS = normalize(-input.positionRWS);

                half metallic = _Metallic;
                half smoothness = _Smoothness;
                if (_UseMetallicMap > 0.5)
                {
                    half4 metallicSample = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                    metallic = metallicSample.r;
                    smoothness *= metallicSample.a;
                }

                half occlusion = 1.0h;
                if (_UseOcclusionMap > 0.5)
                {
                    occlusion = lerp(1.0h, SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv).g, _OcclusionStrength);
                }

                half3 emission = _EmissionColor.rgb;
                if (_UseEmissionMap > 0.5)
                {
                    emission *= SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb;
                }

                if (_AlphaClip > 0.5 && albedoSample.a < _Cutoff)
                {
                    clip(-1);
                }

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedoSample.rgb;
                surface.metallic = metallic;
                surface.smoothness = smoothness;
                surface.normalTS = tangentNormal;
                surface.occlusion = occlusion;
                surface.emission = emission;
                surface.alpha = albedoSample.a;

                Light mainLight = GetMainLight();
                if (_LocalReceivesShadows > 0.5)
                {
                    // The vehicle also casts into URP's atlas. Combine visibility once at overlaps.
                    mainLight.shadowAttenuation = min(SampleSceneShadow(input.positionRWS),
                        SampleSelfShadow(input.positionRWS, normalWS, input.normal));
                }

                float3 reflectionDirection = reflect(-viewDirectionWS, normalWS);
                float3 localReflectionDirection = BoxProjectLocalReflection(reflectionDirection, input.positionRWS);
                float3 localReflection = SampleReflectionCube(
                    TEXTURECUBE_ARGS(_LocalReflectionCube, sampler_LocalReflectionCube),
                    localReflectionDirection,
                    _LocalReflectionHDR,
                    1.0 - smoothness);
                float3 defaultReflection = SampleReflectionCube(
                    TEXTURECUBE_ARGS(_LocalDefaultReflectionCube, sampler_LocalDefaultReflectionCube),
                    reflectionDirection,
                    _LocalDefaultReflectionHDR,
                    1.0 - smoothness);
                half3 environmentReflection = lerp(defaultReflection, localReflection, saturate(_LocalReflectionWeight));

                BRDFData brdfData;
                InitializeBRDFData(surface, brdfData);
                half fresnelTerm = Pow4(1.0h - saturate(dot(normalWS, viewDirectionWS)));
                half3 indirectSpecular = environmentReflection * saturate(_GlossyReflections);
                half3 color = EnvironmentBRDF(brdfData, EvaluateLocalSH(normalWS), indirectSpecular, fresnelTerm) * occlusion;
                color += LightingPhysicallyBased(brdfData, mainLight, normalWS, viewDirectionWS);
                [unroll]
                for (int lightIndex = 0; lightIndex < 8; lightIndex++)
                {
                    if (lightIndex >= (int)_LocalAdditionalLightCount)
                    {
                        break;
                    }

                    Light additionalLight = GetLocalAdditionalLight(lightIndex, input.positionRWS);
                    color += LightingPhysicallyBased(brdfData, additionalLight, normalWS, viewDirectionWS);
                }

                color += emission;
                color = MixFog(color, input.fogFactor);
                return half4(color, surface.alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
