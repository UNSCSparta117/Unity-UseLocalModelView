using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Experimental renderer for the distance test scene. Bone matrices and
/// camera-relative ModelView matrices are composed from local transforms only.
/// Rigidbody simulation and world interaction remain owned by Unity.
/// </summary>
[DisallowMultipleComponent]
public sealed class CharacterLocalModelView : MonoBehaviour
{
    const int ShaderBoneCapacity = 128;
    const int ShaderAdditionalLightCapacity = 8;
    static readonly List<CharacterLocalModelView> ActiveInstances = new List<CharacterLocalModelView>();

    internal static IList<CharacterLocalModelView> Instances { get { return ActiveInstances; } }

    [SerializeField]
    Shader localModelViewShader;

    [SerializeField]
    Camera[] cameras = new Camera[0];

    [SerializeField]
    bool useLocalModelView = true;

    [SerializeField, Range(0.02f, 0.35f)]
    float glassFallbackAlpha = 0.12f;

    sealed class RendererEntry
    {
        public Renderer source;
        public Mesh mesh;
        public bool skinned;
        public bool authoringShader;
        public bool wasForceRenderingOff;
        public ShadowCastingMode wasShadowCastingMode;
        public Transform[] bones;
        public Matrix4x4[] bindPoses;
        public Matrix4x4[] localBoneMatrices;
        public Matrix4x4 meshToRoot = Matrix4x4.identity;
        public bool hasBlendWeights;
        public int blendWeightDimension;
        public Material[] materials;
        public Material[] authoringMaterials;
        public readonly List<ReflectionProbeBlendInfo> reflectionProbes = new List<ReflectionProbeBlendInfo>(2);
        public Texture localReflectionCube;
        public Vector4 localReflectionHdr;
        public Vector4 localReflectionBoxMin;
        public Vector4 localReflectionBoxMax;
        public Vector4 localReflectionProbePosition;
        public float localReflectionWeight;
        public Texture defaultReflectionCube;
        public Vector4 defaultReflectionHdr;
    }

    sealed class CameraBuffers
    {
        public Camera camera;
        public CommandBuffer opaque;
        public CommandBuffer transparent;
    }

    static readonly int LocalMvpId = Shader.PropertyToID("_LocalMVP");
    static readonly int LocalRelativeWorldId = Shader.PropertyToID("_LocalRelativeWorld");
    static readonly int LocalWorldNormalId = Shader.PropertyToID("_LocalWorldNormal");
    static readonly int LocalAdditionalLightCountId = Shader.PropertyToID("_LocalAdditionalLightCount");
    static readonly int LocalAdditionalLightShadowIndexId = Shader.PropertyToID("_LocalAdditionalLightShadowIndex");
    static readonly int LocalCameraWorldPositionId = Shader.PropertyToID("_LocalCameraWorldPosition");
    static readonly int LocalReflectionCubeId = Shader.PropertyToID("_LocalReflectionCube");
    static readonly int LocalReflectionHdrId = Shader.PropertyToID("_LocalReflectionHDR");
    static readonly int LocalReflectionBoxMinId = Shader.PropertyToID("_LocalReflectionBoxMin");
    static readonly int LocalReflectionBoxMaxId = Shader.PropertyToID("_LocalReflectionBoxMax");
    static readonly int LocalReflectionProbePositionId = Shader.PropertyToID("_LocalReflectionProbePosition");
    static readonly int LocalReflectionWeightId = Shader.PropertyToID("_LocalReflectionWeight");
    static readonly int DefaultReflectionCubeId = Shader.PropertyToID("_LocalDefaultReflectionCube");
    static readonly int DefaultReflectionHdrId = Shader.PropertyToID("_LocalDefaultReflectionHDR");
    static readonly int LocalProbeSHArId = Shader.PropertyToID("_LocalProbeSHAr");
    static readonly int LocalProbeSHAgId = Shader.PropertyToID("_LocalProbeSHAg");
    static readonly int LocalProbeSHAbId = Shader.PropertyToID("_LocalProbeSHAb");
    static readonly int LocalProbeSHBrId = Shader.PropertyToID("_LocalProbeSHBr");
    static readonly int LocalProbeSHBgId = Shader.PropertyToID("_LocalProbeSHBg");
    static readonly int LocalProbeSHBbId = Shader.PropertyToID("_LocalProbeSHBb");
    static readonly int LocalProbeSHCId = Shader.PropertyToID("_LocalProbeSHC");
    static readonly int LocalBoneMatricesId = Shader.PropertyToID("_LocalBoneMatrices");
    static readonly int MeshToRootId = Shader.PropertyToID("_MeshToRoot");
    static readonly int MeshToRootNormalId = Shader.PropertyToID("_MeshToRootNormal");
    static readonly int SkinningId = Shader.PropertyToID("_Skinning");
    static readonly int HasBlendWeightsId = Shader.PropertyToID("_HasBlendWeights");
    static readonly int BlendWeightDimensionId = Shader.PropertyToID("_BlendWeightDimension");
    static readonly int WorldSpaceCameraPosId = Shader.PropertyToID("_WorldSpaceCameraPos");
    static readonly int LocalAdditionalLightPositionId = Shader.PropertyToID("_LocalAdditionalLightPosition");
    static readonly int LocalAdditionalLightColorId = Shader.PropertyToID("_LocalAdditionalLightColor");
    static readonly int LocalAdditionalLightAttenuationId = Shader.PropertyToID("_LocalAdditionalLightAttenuation");
    static readonly int LocalAdditionalLightSpotDirectionId = Shader.PropertyToID("_LocalAdditionalLightSpotDirection");

    readonly List<RendererEntry> renderers = new List<RendererEntry>();
    readonly List<CameraBuffers> cameraBuffers = new List<CameraBuffers>();
    MaterialPropertyBlock drawProperties;

    bool initialized;
    bool appliedLocalMode;
    int lastBoneMatrixFrame = -1;

    readonly Vector4[] additionalLightPosition = new Vector4[ShaderAdditionalLightCapacity];
    readonly Vector4[] additionalLightColor = new Vector4[ShaderAdditionalLightCapacity];
    readonly Vector4[] additionalLightAttenuation = new Vector4[ShaderAdditionalLightCapacity];
    readonly Vector4[] additionalLightSpotDirection = new Vector4[ShaderAdditionalLightCapacity];
    readonly Vector4[] additionalLightShadowIndex = new Vector4[ShaderAdditionalLightCapacity];
    readonly List<SkinnedMeshRenderer> skinnedScratch = new List<SkinnedMeshRenderer>();
    readonly List<MeshRenderer> meshScratch = new List<MeshRenderer>();
    int additionalLightCount;
    int rendererSignature = int.MinValue;
    bool rendererRefreshRequested = true;
    int builtFrame = -1;
    int builtCameraId;
    int lastProbeFrame = -1;
    Vector4 probeSHAr;
    Vector4 probeSHAg;
    Vector4 probeSHAb;
    Vector4 probeSHBr;
    Vector4 probeSHBg;
    Vector4 probeSHBb;
    Vector4 probeSHC;

    void Awake()
    {
        Initialize();
    }

    void OnEnable()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        if (!Initialize())
        {
            return;
        }

        CreateCameraBuffers();
        if (GraphicsSettings.currentRenderPipeline == null)
        {
            Camera.onPreCull += HandleCameraPreCull;
        }
        if (!ActiveInstances.Contains(this))
        {
            ActiveInstances.Add(this);
        }
        ApplyRendererMode();
    }

    void OnDisable()
    {
        Camera.onPreCull -= HandleCameraPreCull;
        ActiveInstances.Remove(this);
        DetachCameraBuffers();
        RestoreOriginalRendererState();
    }

    void OnDestroy()
    {
        ReleaseAssets();
    }

    void LateUpdate()
    {
        if (rendererRefreshRequested || RendererSignatureChanged())
        {
            RefreshRenderers();
        }

        bool wantsLocalMode = useLocalModelView &&
            (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null ||
             CharacterLocalModelViewRendererFeature.IsAvailable);
        if (wantsLocalMode != appliedLocalMode)
        {
            ApplyRendererMode();
        }
    }

    public void MarkRenderersDirty()
    {
        rendererRefreshRequested = true;
    }

    public void SetCameras(Camera[] viewCameras)
    {
        cameras = viewCameras ?? new Camera[0];
        loggedMissingCameras = false;
        builtFrame = -1;
        if (!initialized)
        {
            return;
        }

        DetachCameraBuffers();
        CreateCameraBuffers();
    }

    bool Initialize()
    {
        if (initialized)
        {
            return true;
        }

        if (drawProperties == null)
        {
            drawProperties = new MaterialPropertyBlock();
        }

        if (localModelViewShader == null)
        {
            localModelViewShader = Shader.Find("OperationMaverick/CharacterLocalModelView");
        }

        if (localModelViewShader == null)
        {
            Debug.LogError("Local ModelView shader was not found. The original aircraft renderers will remain enabled.", this);
            return false;
        }

        if (!RefreshRenderers())
        {
            return false;
        }

        CreateCameraBuffers();
        initialized = true;
        return true;
    }

    bool RefreshRenderers()
    {
        RestoreOriginalRendererState();
        ReleaseRendererMaterials();
        renderers.Clear();

        GetComponentsInChildren(true, skinnedScratch);
        GetComponentsInChildren(true, meshScratch);
        if (!ValidateSkinnedRenderers(skinnedScratch))
        {
            rendererRefreshRequested = false;
            rendererSignature = ComputeRendererSignature();
            return false;
        }

        for (int i = 0; i < skinnedScratch.Count; i++)
        {
            AddSkinnedRenderer(skinnedScratch[i]);
        }

        for (int i = 0; i < meshScratch.Count; i++)
        {
            AddRigidRenderer(meshScratch[i]);
        }

        rendererSignature = ComputeRendererSignature();
        rendererRefreshRequested = false;
        builtFrame = -1;
        ApplyRendererMode();
        return true;
    }

    bool RendererSignatureChanged()
    {
        return ComputeRendererSignature() != rendererSignature;
    }

    int ComputeRendererSignature()
    {
        GetComponentsInChildren(true, skinnedScratch);
        GetComponentsInChildren(true, meshScratch);
        int signature = skinnedScratch.Count * 397 ^ meshScratch.Count;
        for (int i = 0; i < skinnedScratch.Count; i++)
        {
            SkinnedMeshRenderer renderer = skinnedScratch[i];
            if (renderer == null)
            {
                continue;
            }

            signature = signature * 31 + renderer.GetInstanceID();
        }

        for (int i = 0; i < meshScratch.Count; i++)
        {
            MeshRenderer renderer = meshScratch[i];
            if (renderer == null)
            {
                continue;
            }

            signature = signature * 31 + renderer.GetInstanceID();
        }

        return signature;
    }

    void AddSkinnedRenderer(SkinnedMeshRenderer source)
    {
        if (source == null || source.sharedMesh == null)
        {
            return;
        }

        RendererEntry entry = CreateEntry(source, source.sharedMesh, true, false);
        entry.bones = source.bones;
        entry.bindPoses = entry.mesh.bindposes;
        entry.localBoneMatrices = new Matrix4x4[ShaderBoneCapacity];
        entry.hasBlendWeights = entry.mesh.HasVertexAttribute(VertexAttribute.BlendWeight);
        entry.blendWeightDimension = entry.hasBlendWeights
            ? Mathf.Min(4, entry.mesh.GetVertexAttributeDimension(VertexAttribute.BlendWeight))
            : 0;
        CreateReplacementMaterials(source, entry);
        renderers.Add(entry);
    }

    void AddRigidRenderer(MeshRenderer source)
    {
        if (source == null || source.GetComponent<CanvasRenderer>() != null)
        {
            return;
        }

        MeshFilter filter = source.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null)
        {
            return;
        }

        Matrix4x4 ignored;
        if (!TryBuildLocalToRoot(source.transform, out ignored))
        {
            return;
        }

        bool anyTakenOver = false;
        Material[] sharedMaterials = source.sharedMaterials;
        var routes = new MaterialRoute[sharedMaterials.Length];
        for (int i = 0; i < sharedMaterials.Length; i++)
        {
            routes[i] = ClassifyMaterial(sharedMaterials[i]);
            if (routes[i] != MaterialRoute.Skip)
            {
                anyTakenOver = true;
            }
        }

        if (!anyTakenOver)
        {
            return;
        }

        RendererEntry entry = CreateEntry(source, filter.sharedMesh, false, false);
        entry.materials = new Material[sharedMaterials.Length];
        entry.authoringMaterials = new Material[sharedMaterials.Length];
        for (int i = 0; i < sharedMaterials.Length; i++)
        {
            Material sourceMaterial = sharedMaterials[i];
            if (sourceMaterial == null || routes[i] == MaterialRoute.Skip)
            {
                if (routes[i] == MaterialRoute.Skip && sourceMaterial != null)
                {
                    entry.authoringMaterials[i] = sourceMaterial;
                    entry.authoringShader = true;
                }

                continue;
            }

            if (routes[i] == MaterialRoute.KeepAuthoring)
            {
                entry.authoringMaterials[i] = sourceMaterial;
                entry.authoringShader = true;
                continue;
            }

            Material drawMaterial = new Material(localModelViewShader);
            drawMaterial.name = sourceMaterial.name + " (Local ModelView)";
            drawMaterial.hideFlags = HideFlags.HideAndDontSave;
            CopyMaterialProperties(sourceMaterial, drawMaterial);
            entry.materials[i] = drawMaterial;
        }

        renderers.Add(entry);
    }

    enum MaterialRoute
    {
        Skip,
        ReplaceWithPbr,
        KeepAuthoring
    }

    static MaterialRoute ClassifyMaterial(Material material)
    {
        if (material == null || material.shader == null)
        {
            return MaterialRoute.Skip;
        }

        string shaderName = material.shader.name;
        if (shaderName.StartsWith("TextMeshPro") ||
            shaderName.StartsWith("UI/") ||
            shaderName.StartsWith("Sprites/") ||
            shaderName.StartsWith("Hidden/"))
        {
            return MaterialRoute.Skip;
        }

        if (shaderName.StartsWith("Universal Render Pipeline/Lit") ||
            shaderName.StartsWith("Universal Render Pipeline/Simple Lit") ||
            shaderName.StartsWith("Universal Render Pipeline/Baked Lit") ||
            shaderName.StartsWith("Universal Render Pipeline/Complex Lit") ||
            shaderName == "Standard" ||
            shaderName.StartsWith("OperationMaverick/CharacterLocalModelView"))
        {
            return MaterialRoute.ReplaceWithPbr;
        }

        return MaterialRoute.KeepAuthoring;
    }

    RendererEntry CreateEntry(Renderer source, Mesh mesh, bool skinned, bool authoringShader)
    {
        RendererEntry entry = new RendererEntry();
        entry.source = source;
        entry.mesh = mesh;
        entry.skinned = skinned;
        entry.authoringShader = authoringShader;
        entry.wasForceRenderingOff = source.forceRenderingOff;
        entry.wasShadowCastingMode = source.shadowCastingMode;
        entry.meshToRoot = Matrix4x4.identity;
        return entry;
    }

    void CreateReplacementMaterials(Renderer source, RendererEntry entry)
    {
        Material[] sourceMaterials = source.sharedMaterials;
        entry.materials = new Material[sourceMaterials.Length];
        for (int materialIndex = 0; materialIndex < sourceMaterials.Length; materialIndex++)
        {
            Material sourceMaterial = sourceMaterials[materialIndex];
            if (sourceMaterial == null)
            {
                continue;
            }

            Material drawMaterial = new Material(localModelViewShader);
            drawMaterial.name = sourceMaterial.name + " (Local ModelView)";
            drawMaterial.hideFlags = HideFlags.HideAndDontSave;
            CopyMaterialProperties(sourceMaterial, drawMaterial);
            entry.materials[materialIndex] = drawMaterial;
        }
    }

    bool ValidateSkinnedRenderers(List<SkinnedMeshRenderer> foundRenderers)
    {
        if (foundRenderers == null || foundRenderers.Count == 0)
        {
            return true;
        }

        for (int rendererIndex = 0; rendererIndex < foundRenderers.Count; rendererIndex++)
        {
            SkinnedMeshRenderer source = foundRenderers[rendererIndex];
            if (source == null || source.sharedMesh == null)
            {
                continue;
            }

            Mesh mesh = source.sharedMesh;
            Transform[] bones = source.bones;
            Matrix4x4[] bindPoses = mesh.bindposes;
            if (bones == null || bindPoses == null || bones.Length != bindPoses.Length ||
                bones.Length == 0 || bones.Length > ShaderBoneCapacity)
            {
                Debug.LogError("Local ModelView requires 1 to " + ShaderBoneCapacity + " bones on " + source.name + ".", source);
                return false;
            }

            if (!mesh.HasVertexAttribute(VertexAttribute.BlendIndices))
            {
                Debug.LogError("Local ModelView requires BlendIndices on " + source.name + ".", source);
                return false;
            }

            for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
            {
                Matrix4x4 ignored;
                if (!TryBuildLocalToRoot(bones[boneIndex], out ignored))
                {
                    Debug.LogError("Every skinned bone must remain below the character root for local skinning.", source);
                    return false;
                }
            }
        }

        return true;
    }

    void CopyMaterialProperties(Material source, Material destination)
    {
        if (source.HasProperty("_BaseMap"))
        {
            CopyTexture(source, destination, "_BaseMap", "_BaseMap");
        }
        else
        {
            CopyTexture(source, destination, "_MainTex", "_BaseMap");
        }

        CopyTexture(source, destination, "_BumpMap");
        CopyTexture(source, destination, "_MetallicGlossMap");
        CopyTexture(source, destination, "_OcclusionMap");
        CopyTexture(source, destination, "_EmissionMap");

        string colorProperty = source.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
        if (source.HasProperty(colorProperty))
        {
            Color color = source.GetColor(colorProperty);
            if (source.renderQueue >= (int)RenderQueue.Transparent && color.a <= 0.01f)
            {
                color = new Color(0.72f, 0.84f, 0.92f, glassFallbackAlpha);
            }

            destination.SetColor("_BaseColor", color);
        }

        CopyFloat(source, destination, "_BumpScale");
        CopyFloat(source, destination, "_Metallic");
        if (source.HasProperty("_Smoothness"))
        {
            destination.SetFloat("_Smoothness", source.GetFloat("_Smoothness"));
        }
        else if (source.HasProperty("_Glossiness"))
        {
            destination.SetFloat("_Smoothness", source.GetFloat("_Glossiness"));
        }

        CopyFloat(source, destination, "_OcclusionStrength");
        CopyFloat(source, destination, "_Cutoff");
        CopyFloat(source, destination, "_GlossyReflections");
        bool emissionEnabled = source.IsKeywordEnabled("_EMISSION");
        if (emissionEnabled && source.HasProperty("_EmissionColor"))
        {
            destination.SetColor("_EmissionColor", source.GetColor("_EmissionColor"));
        }
        else
        {
            destination.SetColor("_EmissionColor", Color.black);
        }

        destination.SetFloat("_UseMetallicMap", source.HasProperty("_MetallicGlossMap") && source.GetTexture("_MetallicGlossMap") != null ? 1f : 0f);
        destination.SetFloat("_UseOcclusionMap", source.HasProperty("_OcclusionMap") && source.GetTexture("_OcclusionMap") != null ? 1f : 0f);
        destination.SetFloat("_UseEmissionMap", emissionEnabled && source.HasProperty("_EmissionMap") && source.GetTexture("_EmissionMap") != null ? 1f : 0f);
        destination.SetFloat("_AlphaClip", source.IsKeywordEnabled("_ALPHATEST_ON") ? 1f : 0f);

        bool transparent = source.renderQueue >= (int)RenderQueue.Transparent;
        destination.renderQueue = source.renderQueue;
        destination.SetInt("_ZWrite", transparent ? 0 : 1);
        destination.SetInt("_SrcBlend", transparent ? (int)BlendMode.SrcAlpha : (int)BlendMode.One);
        destination.SetInt("_DstBlend", transparent ? (int)BlendMode.OneMinusSrcAlpha : (int)BlendMode.Zero);
    }

    static void CopyTexture(Material source, Material destination, string property)
    {
        if (!source.HasProperty(property) || !destination.HasProperty(property))
        {
            return;
        }

        Texture sourceTexture = source.GetTexture(property);
        if (sourceTexture == null)
        {
            return;
        }

        destination.SetTexture(property, sourceTexture);
        destination.SetTextureScale(property, source.GetTextureScale(property));
        destination.SetTextureOffset(property, source.GetTextureOffset(property));
    }

    static void CopyTexture(Material source, Material destination, string sourceProperty, string destinationProperty)
    {
        if (!source.HasProperty(sourceProperty) || !destination.HasProperty(destinationProperty))
        {
            return;
        }

        Texture sourceTexture = source.GetTexture(sourceProperty);
        if (sourceTexture == null)
        {
            return;
        }

        destination.SetTexture(destinationProperty, sourceTexture);
        destination.SetTextureScale(destinationProperty, source.GetTextureScale(sourceProperty));
        destination.SetTextureOffset(destinationProperty, source.GetTextureOffset(sourceProperty));
    }

    static void CopyFloat(Material source, Material destination, string property)
    {
        if (source.HasProperty(property) && destination.HasProperty(property))
        {
            destination.SetFloat(property, source.GetFloat(property));
        }
    }

    bool loggedMissingCameras;

    void CreateCameraBuffers()
    {
        if (cameras == null || cameras.Length == 0)
        {
            if (!loggedMissingCameras)
            {
                Debug.LogWarning("CharacterLocalModelView has no cameras assigned. Assign the view cameras on the component.", this);
                loggedMissingCameras = true;
            }

            return;
        }

        for (int i = 0; i < cameras.Length; i++)
        {
            Camera camera = cameras[i];
            if (camera == null || FindBuffers(camera) != null)
            {
                continue;
            }

            CameraBuffers buffers = new CameraBuffers();
            buffers.camera = camera;
            buffers.opaque = new CommandBuffer();
            buffers.opaque.name = "Character Local ModelView Opaque";
            buffers.transparent = new CommandBuffer();
            buffers.transparent.name = "Character Local ModelView Transparent";
            if (GraphicsSettings.currentRenderPipeline == null)
            {
                camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, buffers.opaque);
                camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, buffers.transparent);
            }
            cameraBuffers.Add(buffers);
        }
    }

    CameraBuffers FindBuffers(Camera camera)
    {
        for (int i = 0; i < cameraBuffers.Count; i++)
        {
            if (cameraBuffers[i].camera == camera)
            {
                return cameraBuffers[i];
            }
        }

        return null;
    }

    void DetachCameraBuffers()
    {
        for (int i = 0; i < cameraBuffers.Count; i++)
        {
            CameraBuffers buffers = cameraBuffers[i];
            if (buffers.camera != null)
            {
                buffers.camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, buffers.opaque);
                buffers.camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, buffers.transparent);
            }

            buffers.opaque.Release();
            buffers.transparent.Release();
        }

        cameraBuffers.Clear();
    }

    void ApplyRendererMode()
    {
        if (!initialized)
        {
            return;
        }

        appliedLocalMode = useLocalModelView &&
            (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null ||
             CharacterLocalModelViewRendererFeature.IsAvailable);
        for (int i = 0; i < renderers.Count; i++)
        {
            RendererEntry entry = renderers[i];
            if (entry.source != null)
            {
                if (appliedLocalMode)
                {
                    entry.source.forceRenderingOff = false;
                    entry.source.shadowCastingMode = entry.wasShadowCastingMode == ShadowCastingMode.Off
                        ? ShadowCastingMode.Off
                        : ShadowCastingMode.ShadowsOnly;
                }
                else
                {
                    entry.source.forceRenderingOff = entry.wasForceRenderingOff;
                    entry.source.shadowCastingMode = entry.wasShadowCastingMode;
                }
            }
        }

        if (!appliedLocalMode)
        {
            ClearCameraBuffers();
        }
    }

    void RestoreOriginalRendererState()
    {
        for (int i = 0; i < renderers.Count; i++)
        {
            RendererEntry entry = renderers[i];
            if (entry.source != null)
            {
                entry.source.forceRenderingOff = entry.wasForceRenderingOff;
                entry.source.shadowCastingMode = entry.wasShadowCastingMode;
            }
        }

        appliedLocalMode = false;
    }

    void HandleCameraPreCull(Camera camera)
    {
        additionalLightCount = 0;
        BuildCameraDrawBuffers(camera, null, camera.worldToCameraMatrix, camera.projectionMatrix);
    }

    internal void PrepareCameraForRender(Camera camera, ref RenderingData renderingData)
    {
        if (FindBuffers(camera) == null)
        {
            return;
        }

        if (builtFrame == Time.frameCount && builtCameraId == camera.GetInstanceID())
        {
            return;
        }

        additionalLightCount = 0;
        var visibleLights = renderingData.lightData.visibleLights;
        Vector3 cameraPosition = camera.transform.position;

        int urpAdditionalLightIndex = 0;
        for (int lightIndex = 0; lightIndex < visibleLights.Length; lightIndex++)
        {
            if (lightIndex == renderingData.lightData.mainLightIndex)
            {
                continue;
            }

            int currentAdditionalIndex = urpAdditionalLightIndex++;
            if (additionalLightCount >= ShaderAdditionalLightCapacity)
            {
                continue;
            }

            Vector4 lightPosition;
            Vector4 lightColor;
            Vector4 lightAttenuation;
            Vector4 lightSpotDirection;
            Vector4 lightOcclusion;
            UniversalRenderPipeline.InitializeLightConstants_Common(
                visibleLights,
                lightIndex,
                out lightPosition,
                out lightColor,
                out lightAttenuation,
                out lightSpotDirection,
                out lightOcclusion);
            if (lightPosition.w > 0.5f)
            {
                lightPosition.x -= cameraPosition.x;
                lightPosition.y -= cameraPosition.y;
                lightPosition.z -= cameraPosition.z;
            }

            int slot = additionalLightCount++;
            additionalLightPosition[slot] = lightPosition;
            additionalLightColor[slot] = lightColor;
            additionalLightAttenuation[slot] = lightAttenuation;
            additionalLightSpotDirection[slot] = lightSpotDirection;
            VisibleLight visibleLight = visibleLights[lightIndex];
            additionalLightShadowIndex[slot] = new Vector4(
                visibleLight.light != null && visibleLight.light.shadows != LightShadows.None
                    ? currentAdditionalIndex
                    : -1f,
                0f,
                0f,
                0f);
        }

        BuildCameraDrawBuffers(
            camera,
            renderingData.cameraData.IsCameraProjectionMatrixFlipped(),
            renderingData.cameraData.GetViewMatrix(),
            renderingData.cameraData.GetProjectionMatrix());
        builtFrame = Time.frameCount;
        builtCameraId = camera.GetInstanceID();
    }

    void BuildCameraDrawBuffers(Camera camera, bool? projectionFlipped, Matrix4x4 restoreView, Matrix4x4 restoreProjection)
    {
        CameraBuffers buffers = FindBuffers(camera);
        if (buffers == null)
        {
            return;
        }

        UpdateLightProbeCoefficients();

        buffers.opaque.Clear();
        buffers.transparent.Clear();

        if (!useLocalModelView || !Initialize())
        {
            ApplyRendererMode();
            return;
        }

        if (useLocalModelView != appliedLocalMode)
        {
            ApplyRendererMode();
        }

        if (lastBoneMatrixFrame != Time.frameCount)
        {
            if (!UpdateLocalBoneMatrices())
            {
                return;
            }
            lastBoneMatrixFrame = Time.frameCount;
        }

        Matrix4x4 cameraToRoot;
        if (!TryBuildLocalToRoot(camera.transform, out cameraToRoot))
        {
            Debug.LogWarning("Local ModelView skipped a camera that is not a child of the aircraft root.", camera);
            return;
        }

        Matrix4x4 cameraSpaceFlip = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
        Matrix4x4 rootToCamera = cameraSpaceFlip * cameraToRoot.inverse;
        bool renderIntoTexture = projectionFlipped ?? (camera.targetTexture != null || Application.isEditor);
        Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(restoreProjection, renderIntoTexture);
        Matrix4x4 localMvp = gpuProjection * rootToCamera;
        Vector3 cameraInRoot = cameraToRoot.GetColumn(3);
        Matrix4x4 worldFromRoot = transform.localToWorldMatrix;
        Vector3 relativeOrigin = worldFromRoot.MultiplyVector(-cameraInRoot);
        Matrix4x4 localToRelativeWorld = worldFromRoot;
        localToRelativeWorld.SetColumn(3, new Vector4(relativeOrigin.x, relativeOrigin.y, relativeOrigin.z, 1f));
        Matrix4x4 relativeView = restoreView;
        relativeView.SetColumn(3, new Vector4(0f, 0f, 0f, 1f));
        Vector3 cameraPosition = camera.transform.position;
        Matrix4x4 relativeWorldNormals = localToRelativeWorld.inverse.transpose;
        bool opaquePbr = false;
        bool transparentPbr = false;
        bool opaqueAuthoring = false;
        bool transparentAuthoring = false;
        for (int rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
        {
            RendererEntry entry = renderers[rendererIndex];
            if (entry.source == null || entry.mesh == null || !entry.source.enabled || !entry.source.gameObject.activeInHierarchy)
            {
                continue;
            }

            int subMeshCount = entry.mesh.subMeshCount;
            for (int subMeshIndex = 0; subMeshIndex < subMeshCount; subMeshIndex++)
            {
                Material authoringMaterial = MaterialAt(entry.authoringMaterials, subMeshIndex);
                if (authoringMaterial != null)
                {
                    if (authoringMaterial.renderQueue >= (int)RenderQueue.Transparent)
                    {
                        transparentAuthoring = true;
                    }
                    else
                    {
                        opaqueAuthoring = true;
                    }

                    continue;
                }

                Material material = MaterialAt(entry.materials, subMeshIndex);
                if (material == null)
                {
                    continue;
                }

                if (material.renderQueue >= (int)RenderQueue.Transparent)
                {
                    transparentPbr = true;
                }
                else
                {
                    opaquePbr = true;
                }
            }
        }

        bool opaqueDraw = opaquePbr || opaqueAuthoring;
        bool transparentDraw = transparentPbr || transparentAuthoring;
        if (opaqueAuthoring)
        {
            BeginRelativeCamera(buffers.opaque, relativeView, restoreProjection);
        }

        if (transparentAuthoring)
        {
            BeginRelativeCamera(buffers.transparent, relativeView, restoreProjection);
        }

        if (opaqueDraw)
        {
            buffers.opaque.SetGlobalVector(WorldSpaceCameraPosId, Vector4.zero);
        }

        if (transparentDraw)
        {
            buffers.transparent.SetGlobalVector(WorldSpaceCameraPosId, Vector4.zero);
        }

        for (int rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
        {
            RendererEntry entry = renderers[rendererIndex];
            if (entry.source == null || entry.mesh == null || !entry.source.enabled || !entry.source.gameObject.activeInHierarchy)
            {
                continue;
            }

            UpdateReflectionProbe(entry, cameraPosition);
            int subMeshCount = entry.mesh.subMeshCount;
            for (int subMeshIndex = 0; subMeshIndex < subMeshCount; subMeshIndex++)
            {
                Material authoringMaterial = MaterialAt(entry.authoringMaterials, subMeshIndex);
                if (authoringMaterial != null)
                {
                    DrawAuthoringSubmesh(entry, buffers, worldFromRoot, cameraInRoot, subMeshIndex, authoringMaterial);
                    continue;
                }

                Material material = MaterialAt(entry.materials, subMeshIndex);
                if (material == null)
                {
                    continue;
                }

                drawProperties.Clear();
                drawProperties.SetMatrix(LocalMvpId, localMvp);
                drawProperties.SetMatrix(MeshToRootId, entry.skinned ? Matrix4x4.identity : entry.meshToRoot);
                drawProperties.SetMatrix(MeshToRootNormalId, entry.skinned ? Matrix4x4.identity : entry.meshToRoot.inverse.transpose);
                drawProperties.SetFloat(SkinningId, entry.skinned ? 1f : 0f);
                drawProperties.SetMatrix(LocalRelativeWorldId, localToRelativeWorld);
                drawProperties.SetMatrix(LocalWorldNormalId, relativeWorldNormals);
                drawProperties.SetFloat(LocalAdditionalLightCountId, additionalLightCount);
                drawProperties.SetVectorArray(LocalAdditionalLightPositionId, additionalLightPosition);
                drawProperties.SetVectorArray(LocalAdditionalLightColorId, additionalLightColor);
                drawProperties.SetVectorArray(LocalAdditionalLightAttenuationId, additionalLightAttenuation);
                drawProperties.SetVectorArray(LocalAdditionalLightSpotDirectionId, additionalLightSpotDirection);
                drawProperties.SetVectorArray(LocalAdditionalLightShadowIndexId, additionalLightShadowIndex);
                drawProperties.SetVector(LocalCameraWorldPositionId, cameraPosition);
                drawProperties.SetTexture(LocalReflectionCubeId, entry.localReflectionCube);
                drawProperties.SetVector(LocalReflectionHdrId, entry.localReflectionHdr);
                drawProperties.SetVector(LocalReflectionBoxMinId, entry.localReflectionBoxMin);
                drawProperties.SetVector(LocalReflectionBoxMaxId, entry.localReflectionBoxMax);
                drawProperties.SetVector(LocalReflectionProbePositionId, entry.localReflectionProbePosition);
                drawProperties.SetFloat(LocalReflectionWeightId, entry.localReflectionWeight);
                drawProperties.SetTexture(DefaultReflectionCubeId, entry.defaultReflectionCube);
                drawProperties.SetVector(DefaultReflectionHdrId, entry.defaultReflectionHdr);
                drawProperties.SetVector(LocalProbeSHArId, probeSHAr);
                drawProperties.SetVector(LocalProbeSHAgId, probeSHAg);
                drawProperties.SetVector(LocalProbeSHAbId, probeSHAb);
                drawProperties.SetVector(LocalProbeSHBrId, probeSHBr);
                drawProperties.SetVector(LocalProbeSHBgId, probeSHBg);
                drawProperties.SetVector(LocalProbeSHBbId, probeSHBb);
                drawProperties.SetVector(LocalProbeSHCId, probeSHC);
                if (entry.skinned)
                {
                    drawProperties.SetMatrixArray(LocalBoneMatricesId, entry.localBoneMatrices);
                }

                drawProperties.SetFloat(HasBlendWeightsId, entry.hasBlendWeights ? 1f : 0f);
                drawProperties.SetFloat(BlendWeightDimensionId, entry.blendWeightDimension);

                CommandBuffer commandBuffer =
                    material.renderQueue >= (int)RenderQueue.Transparent
                        ? buffers.transparent
                        : buffers.opaque;

                int shaderPass = material.FindPass("LOCAL_MV");
                if (shaderPass >= 0)
                {
                    commandBuffer.DrawMesh(
                        entry.mesh,
                        Matrix4x4.identity,
                        material,
                        subMeshIndex,
                        shaderPass,
                        drawProperties);
                }
            }
        }

        Vector4 restoredCameraPosition = camera.transform.position;
        if (opaqueDraw)
        {
            buffers.opaque.SetGlobalVector(WorldSpaceCameraPosId, restoredCameraPosition);
        }

        if (transparentDraw)
        {
            buffers.transparent.SetGlobalVector(WorldSpaceCameraPosId, restoredCameraPosition);
        }

        if (opaqueAuthoring)
        {
            EndRelativeCamera(buffers.opaque, restoreView, restoreProjection);
        }

        if (transparentAuthoring)
        {
            EndRelativeCamera(buffers.transparent, restoreView, restoreProjection);
        }
    }

    static Material MaterialAt(Material[] materials, int index)
    {
        if (materials == null || index < 0 || index >= materials.Length)
        {
            return null;
        }

        return materials[index];
    }

    static void BeginRelativeCamera(CommandBuffer buffer, Matrix4x4 relativeView, Matrix4x4 projection)
    {
        buffer.SetViewProjectionMatrices(relativeView, projection);
    }

    static void EndRelativeCamera(CommandBuffer buffer, Matrix4x4 restoreView, Matrix4x4 projection)
    {
        buffer.SetViewProjectionMatrices(restoreView, projection);
    }

    static void DrawAuthoringSubmesh(
        RendererEntry entry,
        CameraBuffers buffers,
        Matrix4x4 worldFromRoot,
        Vector3 cameraInRoot,
        int subMeshIndex,
        Material material)
    {
        Vector3 meshInRoot = entry.meshToRoot.GetColumn(3);
        Vector3 relativePosition = worldFromRoot.MultiplyVector(meshInRoot - cameraInRoot);
        Matrix4x4 worldMatrix = entry.source.localToWorldMatrix;
        worldMatrix.SetColumn(3, new Vector4(relativePosition.x, relativePosition.y, relativePosition.z, 1f));
        CommandBuffer commandBuffer =
            material.renderQueue >= (int)RenderQueue.Transparent
                ? buffers.transparent
                : buffers.opaque;
        commandBuffer.DrawMesh(
            entry.mesh,
            worldMatrix,
            material,
            subMeshIndex,
            FindAuthoringPass(material));
    }

    static int FindAuthoringPass(Material material)
    {
        int pass = material.FindPass("UniversalForward");
        if (pass < 0)
        {
            pass = material.FindPass("ForwardBase");
        }

        if (pass < 0)
        {
            pass = material.FindPass("SRPDefaultUnlit");
        }

        return pass < 0 ? 0 : pass;
    }

    void UpdateReflectionProbe(RendererEntry entry, Vector3 cameraPosition)
    {
        entry.localReflectionCube = ReflectionProbe.defaultTexture;
        entry.localReflectionHdr = ReflectionProbe.defaultTextureHDRDecodeValues;
        entry.localReflectionBoxMin = Vector4.zero;
        entry.localReflectionBoxMax = Vector4.zero;
        entry.localReflectionProbePosition = Vector4.zero;
        entry.localReflectionWeight = 0f;
        entry.defaultReflectionCube = ReflectionProbe.defaultTexture;
        entry.defaultReflectionHdr = ReflectionProbe.defaultTextureHDRDecodeValues;

        if (entry.source == null || entry.source.reflectionProbeUsage == ReflectionProbeUsage.Off)
        {
            return;
        }

        entry.reflectionProbes.Clear();
        entry.source.GetClosestReflectionProbes(entry.reflectionProbes);
        if (entry.reflectionProbes.Count == 0)
        {
            return;
        }

        ReflectionProbeBlendInfo closest = entry.reflectionProbes[0];
        ReflectionProbe probe = closest.probe;
        if (probe == null || probe.texture == null)
        {
            return;
        }

        entry.localReflectionCube = probe.texture;
        entry.localReflectionHdr = probe.textureHDRDecodeValues;
        entry.localReflectionWeight = Mathf.Clamp01(closest.weight);

        Bounds worldBounds = probe.bounds;
        Vector3 relativeProbeCenter = worldBounds.center - cameraPosition;
        Vector3 relativeBoxMin = worldBounds.min - cameraPosition;
        Vector3 relativeBoxMax = worldBounds.max - cameraPosition;
        entry.localReflectionBoxMin = new Vector4(relativeBoxMin.x, relativeBoxMin.y, relativeBoxMin.z, 0f);
        entry.localReflectionBoxMax = new Vector4(relativeBoxMax.x, relativeBoxMax.y, relativeBoxMax.z, 0f);
        entry.localReflectionProbePosition = new Vector4(
            relativeProbeCenter.x,
            relativeProbeCenter.y,
            relativeProbeCenter.z,
            probe.boxProjection ? 1f : 0f);
    }

    void UpdateLightProbeCoefficients()
    {
        if (lastProbeFrame == Time.frameCount)
        {
            return;
        }

        SphericalHarmonicsL2 probe;
        LightProbes.GetInterpolatedProbe(transform.position, null, out probe);
        probeSHAr = new Vector4(probe[0, 3], probe[0, 1], probe[0, 2], probe[0, 0] - probe[0, 6]);
        probeSHAg = new Vector4(probe[1, 3], probe[1, 1], probe[1, 2], probe[1, 0] - probe[1, 6]);
        probeSHAb = new Vector4(probe[2, 3], probe[2, 1], probe[2, 2], probe[2, 0] - probe[2, 6]);
        probeSHBr = new Vector4(probe[0, 4], probe[0, 5], 3f * probe[0, 6], probe[0, 7]);
        probeSHBg = new Vector4(probe[1, 4], probe[1, 5], 3f * probe[1, 6], probe[1, 7]);
        probeSHBb = new Vector4(probe[2, 4], probe[2, 5], 3f * probe[2, 6], probe[2, 7]);
        probeSHC = new Vector4(probe[0, 8], probe[1, 8], probe[2, 8], 0f);
        lastProbeFrame = Time.frameCount;
    }

    internal CommandBuffer GetCameraBuffer(Camera camera, bool transparent)
    {
        CameraBuffers buffers = FindBuffers(camera);
        if (buffers == null || !appliedLocalMode)
        {
            return null;
        }
        return transparent ? buffers.transparent : buffers.opaque;
    }

    bool UpdateLocalBoneMatrices()
    {
        for (int rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
        {
            RendererEntry entry = renderers[rendererIndex];
            if (!entry.skinned)
            {
                Matrix4x4 meshToRoot;
                if (entry.source != null && TryBuildLocalToRoot(entry.source.transform, out meshToRoot))
                {
                    entry.meshToRoot = meshToRoot;
                }

                continue;
            }

            if (entry.bones == null || entry.localBoneMatrices == null)
            {
                continue;
            }

            int boneCount = Mathf.Min(entry.bones.Length, entry.localBoneMatrices.Length);
            for (int boneIndex = 0; boneIndex < boneCount; boneIndex++)
            {
                Matrix4x4 boneToRoot;
                if (!TryBuildLocalToRoot(entry.bones[boneIndex], out boneToRoot))
                {
                    Debug.LogError("A local skinning bone left the character root hierarchy.", entry.source);
                    return false;
                }

                entry.localBoneMatrices[boneIndex] = boneToRoot * entry.bindPoses[boneIndex];
            }
        }

        return true;
    }

    bool TryBuildLocalToRoot(Transform target, out Matrix4x4 localToRoot)
    {
        localToRoot = Matrix4x4.identity;
        Transform current = target;

        while (current != null && current != transform)
        {
            Matrix4x4 childToParent = Matrix4x4.TRS(
                current.localPosition,
                current.localRotation,
                current.localScale);
            localToRoot = childToParent * localToRoot;
            current = current.parent;
        }

        return current == transform;
    }

    void ClearCameraBuffers()
    {
        for (int i = 0; i < cameraBuffers.Count; i++)
        {
            cameraBuffers[i].opaque.Clear();
            cameraBuffers[i].transparent.Clear();
        }
    }

    void ReleaseAssets()
    {
        ReleaseRendererMaterials();
        renderers.Clear();
        initialized = false;
    }

    void ReleaseRendererMaterials()
    {
        for (int i = 0; i < renderers.Count; i++)
        {
            RendererEntry entry = renderers[i];
            if (entry.materials == null)
            {
                continue;
            }

            for (int materialIndex = 0; materialIndex < entry.materials.Length; materialIndex++)
            {
                if (entry.materials[materialIndex] != null)
                {
                    Destroy(entry.materials[materialIndex]);
                }
            }
        }
    }
}
