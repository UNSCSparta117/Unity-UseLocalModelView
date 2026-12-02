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
    const int MaxShadowCascades = 4;
    const float RendererCheckInterval = 0.5f;
    const int SelfShadowResolution = 1024;
    static readonly List<CharacterLocalModelView> ActiveInstances = new List<CharacterLocalModelView>();

    internal static IList<CharacterLocalModelView> Instances { get { return ActiveInstances; } }

    [SerializeField]
    Shader localModelViewShader;

    [SerializeField]
    Camera[] cameras = new Camera[0];

    [SerializeField]
    bool useLocalModelView = true;

    [SerializeField, Tooltip("Render an additional close-up self-shadow map alongside the URP main-light atlas.")]
    bool useLocalSelfShadowMap = true;

    [SerializeField, Tooltip("Restrict the additional self-shadow map to these view cameras. An empty list enables it for every registered view.")]
    Camera[] localSelfShadowCameras = new Camera[0];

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

        public bool IsActive => source != null && mesh != null && source.enabled &&
            source.gameObject.activeInHierarchy && !wasForceRenderingOff;
        public bool CanDrawColor => IsActive && wasShadowCastingMode != ShadowCastingMode.ShadowsOnly;
    }

    sealed class CameraBuffers
    {
        public Camera camera;
        public CommandBuffer opaque;
        public CommandBuffer transparent;
        public CommandBuffer shadow;
        public RenderTexture shadowMap;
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
    static readonly int MainLightWorldToShadowId = Shader.PropertyToID("_MainLightWorldToShadow");
    static readonly int CascadeSphere0Id = Shader.PropertyToID("_CascadeShadowSplitSpheres0");
    static readonly int CascadeSphere1Id = Shader.PropertyToID("_CascadeShadowSplitSpheres1");
    static readonly int CascadeSphere2Id = Shader.PropertyToID("_CascadeShadowSplitSpheres2");
    static readonly int CascadeSphere3Id = Shader.PropertyToID("_CascadeShadowSplitSpheres3");
    static readonly int LocalMainShadowCascadeCountId = Shader.PropertyToID("_LocalMainShadowCascadeCount");
    static readonly int LocalReceivesShadowsId = Shader.PropertyToID("_LocalReceivesShadows");
    static readonly int LocalSelfShadowMapId = Shader.PropertyToID("_LocalSelfShadowMap");
    static readonly int LocalSelfShadowMatrixId = Shader.PropertyToID("_LocalSelfShadowMatrix");
    static readonly int LocalSelfShadowEnabledId = Shader.PropertyToID("_LocalSelfShadowEnabled");
    static readonly int LocalSelfShadowNormalBiasId = Shader.PropertyToID("_LocalSelfShadowNormalBias");
    static readonly int LocalSelfShadowFilterId = Shader.PropertyToID("_LocalSelfShadowFilter");

    readonly List<RendererEntry> renderers = new List<RendererEntry>();
    readonly List<CameraBuffers> cameraBuffers = new List<CameraBuffers>();
    readonly Matrix4x4[] worldShadowMatrices = new Matrix4x4[MaxShadowCascades + 1];
    readonly Matrix4x4[] relativeShadowMatrices = new Matrix4x4[MaxShadowCascades + 1];
    readonly Vector4[] worldCascadeSpheres = new Vector4[MaxShadowCascades];
    readonly Vector4[] relativeCascadeSpheres = new Vector4[MaxShadowCascades];
    MaterialPropertyBlock drawProperties;
    Material selfShadowMaterial;
    Matrix4x4 selfShadowMatrix = Matrix4x4.identity;
    float selfShadowNormalBias;
    bool selfShadowActive;
    bool mainShadowReady;
    bool restoreUrpTargets;
    int mainShadowCascadeCount;
    Vector3 selfShadowRay = Vector3.down;
    bool hasSelfShadowLight;
    bool filterLocalSelfShadows;
    bool selfShadowSoft;
    float selfShadowStrength;
    RTHandle urpColorTarget;
    RTHandle urpDepthTarget;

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
    float nextRendererCheck;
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

    void OnEnable()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        if (GraphicsSettings.currentRenderPipeline == null)
        {
            Camera.onPreCull += HandleCameraPreCull;
        }
        if (!ActiveInstances.Contains(this))
        {
            ActiveInstances.Add(this);
        }
        MarkRenderersDirty();
        UpdateRendererState();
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
        UpdateRendererState();
    }

    void OnTransformChildrenChanged()
    {
        MarkRenderersDirty();
    }

    void UpdateRendererState()
    {
        bool wantsLocalMode = useLocalModelView &&
            (GraphicsSettings.currentRenderPipeline == null || CharacterLocalModelViewRendererFeature.IsAvailable);
        if (!wantsLocalMode)
        {
            if (appliedLocalMode)
            {
                RestoreOriginalRendererState();
                DetachCameraBuffers();
                MarkRenderersDirty();
            }
            return;
        }

        // Equipment code can request an immediate refresh. Poll less often for unreported nested changes.
        if (rendererRefreshRequested || Time.unscaledTime >= nextRendererCheck)
        {
            bool refreshRequested = rendererRefreshRequested;
            rendererRefreshRequested = false;
            nextRendererCheck = Time.unscaledTime + RendererCheckInterval;
            if (!Initialize())
            {
                return;
            }

            int signature = CollectRendererSignature();
            if (refreshRequested || signature != rendererSignature)
            {
                rendererSignature = signature;
                RefreshRenderers();
            }
        }

        if (!appliedLocalMode && renderers.Count > 0)
        {
            CreateCameraBuffers();
            if (cameraBuffers.Count > 0)
            {
                ApplyRendererMode();
            }
        }
    }

    public void MarkRenderersDirty()
    {
        rendererRefreshRequested = true;
    }

    /// <summary>
    /// Uses the main light's softness and strength when sampling local self-shadows.
    /// </summary>
    public void SetLocalSelfShadowFiltering(bool enabled)
    {
        filterLocalSelfShadows = enabled;
    }

    public void SetUseLocalSelfShadowMap(bool enabled)
    {
        useLocalSelfShadowMap = enabled;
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
        RestoreOriginalRendererState();
        MarkRenderersDirty();
        if (isActiveAndEnabled)
        {
            UpdateRendererState();
        }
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

        initialized = true;
        return true;
    }

    void RefreshRenderers()
    {
        RestoreOriginalRendererState();
        ReleaseRendererMaterials();
        renderers.Clear();

        ClearCameraBuffers();
        builtFrame = -1;
        lastBoneMatrixFrame = -1;
        if (!ValidateSkinnedRenderers(skinnedScratch))
        {
            return;
        }

        for (int i = 0; i < skinnedScratch.Count; i++)
        {
            AddSkinnedRenderer(skinnedScratch[i]);
        }

        for (int i = 0; i < meshScratch.Count; i++)
        {
            AddRigidRenderer(meshScratch[i]);
        }
    }

    int CollectRendererSignature()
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
        bool receiveShadows = !source.IsKeywordEnabled("_RECEIVE_SHADOWS_OFF") &&
            (!source.HasProperty("_ReceiveShadows") || source.GetFloat("_ReceiveShadows") > 0.5f);
        destination.SetFloat(LocalReceivesShadowsId, receiveShadows ? 1f : 0f);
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
            buffers.shadow = new CommandBuffer();
            buffers.shadow.name = "Character Local ModelView Self Shadow";
            buffers.opaque = new CommandBuffer();
            buffers.opaque.name = "Character Local ModelView Opaque";
            buffers.transparent = new CommandBuffer();
            buffers.transparent.name = "Character Local ModelView Transparent";
            if (GraphicsSettings.currentRenderPipeline == null)
            {
                camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, buffers.shadow);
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
                buffers.camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, buffers.shadow);
                buffers.camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, buffers.opaque);
                buffers.camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, buffers.transparent);
            }

            buffers.shadow.Release();
            buffers.opaque.Release();
            buffers.transparent.Release();
            ReleaseShadowMap(buffers);
        }

        cameraBuffers.Clear();
    }

    void ApplyRendererMode()
    {
        for (int i = 0; i < renderers.Count; i++)
        {
            RendererEntry entry = renderers[i];
            if (entry.source == null)
            {
                continue;
            }

            entry.wasForceRenderingOff = entry.source.forceRenderingOff;
            entry.wasShadowCastingMode = entry.source.shadowCastingMode;
            if (entry.wasShadowCastingMode == ShadowCastingMode.Off)
            {
                // Off disables shadow casting only. Suppress the original color draw as well.
                entry.source.forceRenderingOff = true;
            }
            else
            {
                entry.source.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
        }

        appliedLocalMode = true;
    }

    void RestoreOriginalRendererState()
    {
        if (!appliedLocalMode)
        {
            return;
        }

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
        selfShadowActive = false;
        builtFrame = -1;
    }

    internal bool RendersCamera(Camera camera)
    {
        return appliedLocalMode && FindBuffers(camera) != null;
    }

    void HandleCameraPreCull(Camera camera)
    {
        if (!RendersCamera(camera))
        {
            return;
        }

        additionalLightCount = 0;
        mainShadowReady = false;
        restoreUrpTargets = false;
        CaptureBuiltinSelfShadowLight();
        BuildCameraDrawBuffers(camera, null, camera.worldToCameraMatrix, camera.projectionMatrix);
    }

    internal void PrepareCameraForRender(Camera camera, ref RenderingData renderingData)
    {
        if (!RendersCamera(camera))
        {
            return;
        }

        if (builtFrame == Time.frameCount && builtCameraId == camera.GetInstanceID())
        {
            return;
        }

        mainShadowReady = false;
        restoreUrpTargets = true;
        urpColorTarget = renderingData.cameraData.renderer.cameraColorTargetHandle;
        urpDepthTarget = renderingData.cameraData.renderer.cameraDepthTargetHandle;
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

        CaptureUrpSelfShadowLight(ref renderingData);
        mainShadowReady = TryBuildMainShadowConstants(ref renderingData, cameraPosition);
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

        buffers.shadow.Clear();
        buffers.opaque.Clear();
        buffers.transparent.Clear();
        selfShadowActive = false;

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
            if (!entry.CanDrawColor)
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
        if ((opaquePbr || transparentPbr) && UsesLocalSelfShadowMap(camera))
        {
            BuildSelfShadowBuffer(buffers, camera, localToRelativeWorld, relativeOrigin, restoreView, restoreProjection);
        }
        else if (buffers.shadowMap != null)
        {
            ReleaseShadowMap(buffers);
        }

        if (opaqueDraw && mainShadowReady)
        {
            PushMainLightShadowGlobals(buffers.opaque, true);
        }

        if (transparentDraw && mainShadowReady)
        {
            PushMainLightShadowGlobals(buffers.transparent, true);
        }

        if (opaqueAuthoring)
        {
            BeginRelativeCamera(buffers.opaque, relativeView, restoreProjection);
        }

        if (transparentAuthoring)
        {
            BeginRelativeCamera(buffers.transparent, relativeView, restoreProjection);
        }

        if (opaquePbr)
        {
            BindShadowGlobals(buffers.opaque, buffers.shadowMap);
        }

        if (transparentPbr)
        {
            BindShadowGlobals(buffers.transparent, buffers.shadowMap);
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
            if (!entry.CanDrawColor)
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
                if (!entry.source.receiveShadows)
                {
                    drawProperties.SetFloat(LocalReceivesShadowsId, 0f);
                }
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

        if (opaqueDraw && mainShadowReady)
        {
            PushMainLightShadowGlobals(buffers.opaque, false);
        }

        if (transparentDraw && mainShadowReady)
        {
            PushMainLightShadowGlobals(buffers.transparent, false);
        }
    }

    void CaptureBuiltinSelfShadowLight()
    {
        hasSelfShadowLight = false;
        Light sun = RenderSettings.sun;
        if (sun == null || sun.type != LightType.Directional || sun.shadows == LightShadows.None)
        {
            return;
        }

        SetSelfShadowLight(sun, sun.transform.forward);
    }

    void CaptureUrpSelfShadowLight(ref RenderingData renderingData)
    {
        hasSelfShadowLight = false;
        int lightIndex = renderingData.lightData.mainLightIndex;
        if (lightIndex < 0 || lightIndex >= renderingData.lightData.visibleLights.Length)
        {
            return;
        }

        VisibleLight visibleLight = renderingData.lightData.visibleLights[lightIndex];
        Light light = visibleLight.light;
        if (visibleLight.lightType != LightType.Directional || light == null || light.shadows == LightShadows.None)
        {
            return;
        }

        SetSelfShadowLight(light, visibleLight.localToWorldMatrix.GetColumn(2));
    }

    void SetSelfShadowLight(Light light, Vector3 ray)
    {
        if (ray.sqrMagnitude < 1e-6f)
        {
            return;
        }

        selfShadowRay = ray.normalized;
        hasSelfShadowLight = true;
        selfShadowSoft = light.shadows == LightShadows.Soft;
        selfShadowStrength = light.shadowStrength;
    }

    bool TryBuildMainShadowConstants(ref RenderingData renderingData, Vector3 cameraPosition)
    {
        mainShadowCascadeCount = 0;
        if (!renderingData.shadowData.supportsMainLightShadows)
        {
            return false;
        }

        int lightIndex = renderingData.lightData.mainLightIndex;
        if (lightIndex < 0 || lightIndex >= renderingData.lightData.visibleLights.Length)
        {
            return false;
        }

        VisibleLight visibleLight = renderingData.lightData.visibleLights[lightIndex];
        Light light = visibleLight.light;
        if (light == null || light.shadows == LightShadows.None || visibleLight.lightType != LightType.Directional)
        {
            return false;
        }

        Bounds ignoredBounds;
        if (!renderingData.cullResults.GetShadowCasterBounds(lightIndex, out ignoredBounds))
        {
            return false;
        }

        int shadowmapWidth = renderingData.shadowData.mainLightShadowmapWidth;
        int shadowmapHeight = renderingData.shadowData.mainLightShadowmapHeight;
        int cascadeCount = renderingData.shadowData.mainLightShadowCascadesCount;
        if (shadowmapWidth <= 0 || shadowmapHeight <= 0 || cascadeCount <= 0)
        {
            return false;
        }

        cascadeCount = Mathf.Min(cascadeCount, MaxShadowCascades);
        int renderTargetHeight = cascadeCount == 2 ? shadowmapHeight >> 1 : shadowmapHeight;
        int shadowResolution = ShadowUtils.GetMaxTileResolutionInAtlas(shadowmapWidth, shadowmapHeight, cascadeCount);
        Matrix4x4 cameraOffset = Matrix4x4.Translate(cameraPosition);
        for (int cascadeIndex = 0; cascadeIndex < MaxShadowCascades; cascadeIndex++)
        {
            worldCascadeSpheres[cascadeIndex] = Vector4.zero;
            relativeCascadeSpheres[cascadeIndex] = Vector4.zero;
        }

        for (int cascadeIndex = 0; cascadeIndex < cascadeCount; cascadeIndex++)
        {
            Vector4 splitDistance;
            ShadowSliceData slice;
            bool success = ShadowUtils.ExtractDirectionalLightMatrix(
                ref renderingData.cullResults,
                ref renderingData.shadowData,
                lightIndex,
                cascadeIndex,
                shadowmapWidth,
                renderTargetHeight,
                shadowResolution,
                light.shadowNearPlane,
                out splitDistance,
                out slice);
            if (!success)
            {
                return false;
            }

            worldShadowMatrices[cascadeIndex] = slice.shadowTransform;
            relativeShadowMatrices[cascadeIndex] = slice.shadowTransform * cameraOffset;
            worldCascadeSpheres[cascadeIndex] = splitDistance;
            splitDistance.x -= cameraPosition.x;
            splitDistance.y -= cameraPosition.y;
            splitDistance.z -= cameraPosition.z;
            relativeCascadeSpheres[cascadeIndex] = splitDistance;
        }

        Matrix4x4 noOpShadowMatrix = Matrix4x4.zero;
        noOpShadowMatrix.m22 = SystemInfo.usesReversedZBuffer ? 1f : 0f;
        for (int cascadeIndex = cascadeCount; cascadeIndex <= MaxShadowCascades; cascadeIndex++)
        {
            worldShadowMatrices[cascadeIndex] = noOpShadowMatrix;
            relativeShadowMatrices[cascadeIndex] = noOpShadowMatrix;
        }

        mainShadowCascadeCount = cascadeCount;
        return true;
    }

    void PushMainLightShadowGlobals(CommandBuffer buffer, bool cameraRelative)
    {
        buffer.SetGlobalMatrixArray(MainLightWorldToShadowId, cameraRelative ? relativeShadowMatrices : worldShadowMatrices);
        if (mainShadowCascadeCount <= 1)
        {
            return;
        }

        Vector4[] spheres = cameraRelative ? relativeCascadeSpheres : worldCascadeSpheres;
        buffer.SetGlobalVector(CascadeSphere0Id, spheres[0]);
        buffer.SetGlobalVector(CascadeSphere1Id, spheres[1]);
        buffer.SetGlobalVector(CascadeSphere2Id, spheres[2]);
        buffer.SetGlobalVector(CascadeSphere3Id, spheres[3]);
    }

    void BindShadowGlobals(CommandBuffer buffer, RenderTexture shadowMap)
    {
        buffer.SetGlobalFloat(LocalMainShadowCascadeCountId, mainShadowReady ? mainShadowCascadeCount : 0);
        buffer.SetGlobalFloat(LocalSelfShadowEnabledId, selfShadowActive ? 1f : 0f);
        if (!selfShadowActive || shadowMap == null)
        {
            return;
        }

        buffer.SetGlobalTexture(LocalSelfShadowMapId, shadowMap);
        buffer.SetGlobalMatrix(LocalSelfShadowMatrixId, selfShadowMatrix);
        buffer.SetGlobalFloat(LocalSelfShadowNormalBiasId, selfShadowNormalBias);

        bool softFilter = filterLocalSelfShadows && selfShadowSoft;
        buffer.SetGlobalVector(LocalSelfShadowFilterId, new Vector4(
            softFilter ? 1f / shadowMap.width : 0f,
            softFilter ? 1f / shadowMap.height : 0f,
            selfShadowStrength,
            filterLocalSelfShadows ? 1f : 0f));
    }

    bool UsesLocalSelfShadowMap(Camera camera)
    {
        return useLocalSelfShadowMap &&
            (localSelfShadowCameras == null || localSelfShadowCameras.Length == 0 ||
             System.Array.IndexOf(localSelfShadowCameras, camera) >= 0);
    }

    void BuildSelfShadowBuffer(
        CameraBuffers buffers,
        Camera camera,
        Matrix4x4 localToRelativeWorld,
        Vector3 relativeOrigin,
        Matrix4x4 restoreView,
        Matrix4x4 restoreProjection)
    {
        selfShadowActive = false;
        if (!hasSelfShadowLight || !EnsureSelfShadowMap(buffers))
        {
            return;
        }

        if (selfShadowMaterial == null)
        {
            selfShadowMaterial = new Material(localModelViewShader);
            selfShadowMaterial.name = "Local ModelView Self Shadow";
            selfShadowMaterial.hideFlags = HideFlags.HideAndDontSave;
        }

        int shadowPass = selfShadowMaterial.FindPass("LOCAL_SHADOW");
        if (shadowPass < 0)
        {
            return;
        }

        float radius = Mathf.Max(1f, EstimateLocalRadius());
        float extent = radius * 1.1f;
        float lightDistance = extent * 2f;
        float nearPlane = Mathf.Max(0.05f, lightDistance - extent * 1.25f);
        float farPlane = lightDistance + extent * 1.25f;
        Vector3 ray = selfShadowRay;
        Vector3 up = Mathf.Abs(Vector3.Dot(ray, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
        Vector3 lightPosition = relativeOrigin - ray * lightDistance;
        Matrix4x4 lightToWorld = Matrix4x4.TRS(lightPosition, Quaternion.LookRotation(ray, up), Vector3.one);
        Matrix4x4 lightView = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * lightToWorld.inverse;
        Matrix4x4 ortho = Matrix4x4.Ortho(-extent, extent, -extent, extent, nearPlane, farPlane);
        selfShadowMatrix = LocalShadowTransform(ortho, lightView);
        selfShadowNormalBias = extent * 4f / SelfShadowResolution;

        CommandBuffer buffer = buffers.shadow;
        buffer.SetRenderTarget(buffers.shadowMap);
        buffer.SetViewport(new Rect(0f, 0f, SelfShadowResolution, SelfShadowResolution));
        buffer.ClearRenderTarget(true, false, Color.black, 1f);
        buffer.SetViewProjectionMatrices(lightView, ortho);
        buffer.SetGlobalDepthBias(1f, 2.5f);
        buffer.SetGlobalMatrix(LocalRelativeWorldId, localToRelativeWorld);
        bool drew = DrawSelfShadowCasters(buffer, localToRelativeWorld, shadowPass);
        buffer.SetGlobalDepthBias(0f, 0f);
        RestoreCameraTargets(buffer, camera, restoreView, restoreProjection);
        if (!drew)
        {
            buffer.Clear();
            return;
        }

        selfShadowActive = true;
    }

    bool DrawSelfShadowCasters(CommandBuffer buffer, Matrix4x4 localToRelativeWorld, int shadowPass)
    {
        bool drew = false;
        for (int rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
        {
            RendererEntry entry = renderers[rendererIndex];
            if (!entry.IsActive)
            {
                continue;
            }

            if (entry.source.shadowCastingMode == ShadowCastingMode.Off)
            {
                continue;
            }

            int subMeshCount = entry.mesh.subMeshCount;
            for (int subMeshIndex = 0; subMeshIndex < subMeshCount; subMeshIndex++)
            {
                if (!CastsSelfShadow(entry, subMeshIndex))
                {
                    continue;
                }

                drawProperties.Clear();
                drawProperties.SetMatrix(LocalRelativeWorldId, localToRelativeWorld);
                drawProperties.SetMatrix(MeshToRootId, entry.skinned ? Matrix4x4.identity : entry.meshToRoot);
                drawProperties.SetFloat(SkinningId, entry.skinned ? 1f : 0f);
                drawProperties.SetFloat(HasBlendWeightsId, entry.hasBlendWeights ? 1f : 0f);
                drawProperties.SetFloat(BlendWeightDimensionId, entry.blendWeightDimension);
                if (entry.skinned && entry.localBoneMatrices != null)
                {
                    drawProperties.SetMatrixArray(LocalBoneMatricesId, entry.localBoneMatrices);
                }

                buffer.DrawMesh(entry.mesh, Matrix4x4.identity, selfShadowMaterial, subMeshIndex, shadowPass, drawProperties);
                drew = true;
            }
        }

        return drew;
    }

    static bool CastsSelfShadow(RendererEntry entry, int subMeshIndex)
    {
        Material material = MaterialAt(entry.materials, subMeshIndex);
        if (material != null && material.renderQueue < (int)RenderQueue.Transparent)
        {
            return true;
        }

        Material authoringMaterial = MaterialAt(entry.authoringMaterials, subMeshIndex);
        return authoringMaterial != null && authoringMaterial.renderQueue < (int)RenderQueue.Transparent;
    }

    float EstimateLocalRadius()
    {
        float radius = 1f;
        for (int rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
        {
            RendererEntry entry = renderers[rendererIndex];
            if (!entry.IsActive)
            {
                continue;
            }

            Bounds bounds = entry.mesh.bounds;
            SkinnedMeshRenderer skinned = entry.source as SkinnedMeshRenderer;
            if (skinned != null)
            {
                bounds = skinned.localBounds;
            }

            Matrix4x4 toRoot = entry.meshToRoot;
            if (entry.skinned)
            {
                Matrix4x4 rendererToRoot;
                toRoot = TryBuildLocalToRoot(entry.source.transform, out rendererToRoot)
                    ? rendererToRoot
                    : Matrix4x4.identity;
            }

            Vector3 center = toRoot.MultiplyPoint3x4(bounds.center);
            float reach = center.magnitude
                + toRoot.MultiplyVector(new Vector3(bounds.extents.x, 0f, 0f)).magnitude
                + toRoot.MultiplyVector(new Vector3(0f, bounds.extents.y, 0f)).magnitude
                + toRoot.MultiplyVector(new Vector3(0f, 0f, bounds.extents.z)).magnitude;
            if (reach > radius)
            {
                radius = reach;
            }
        }

        return radius;
    }

    static Matrix4x4 LocalShadowTransform(Matrix4x4 projection, Matrix4x4 view)
    {
        if (SystemInfo.usesReversedZBuffer)
        {
            projection.m20 = -projection.m20;
            projection.m21 = -projection.m21;
            projection.m22 = -projection.m22;
            projection.m23 = -projection.m23;
        }

        Matrix4x4 worldToShadow = projection * view;
        Matrix4x4 textureScaleAndBias = Matrix4x4.identity;
        textureScaleAndBias.m00 = 0.5f;
        textureScaleAndBias.m11 = 0.5f;
        textureScaleAndBias.m22 = 0.5f;
        textureScaleAndBias.m03 = 0.5f;
        textureScaleAndBias.m13 = 0.5f;
        textureScaleAndBias.m23 = 0.5f;
        return textureScaleAndBias * worldToShadow;
    }

    void RestoreCameraTargets(CommandBuffer buffer, Camera camera, Matrix4x4 restoreView, Matrix4x4 restoreProjection)
    {
        if (restoreUrpTargets && urpColorTarget != null && urpDepthTarget != null)
        {
            CoreUtils.SetRenderTarget(buffer, urpColorTarget, urpDepthTarget, ClearFlag.None, Color.black);
        }
        else if (restoreUrpTargets && urpColorTarget != null)
        {
            CoreUtils.SetRenderTarget(buffer, urpColorTarget, ClearFlag.None, Color.black);
        }
        else
        {
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            buffer.SetViewport(camera.pixelRect);
        }

        buffer.SetViewProjectionMatrices(restoreView, restoreProjection);
    }

    bool EnsureSelfShadowMap(CameraBuffers buffers)
    {
        if (buffers.shadowMap != null)
        {
            return true;
        }

        if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Shadowmap))
        {
            return false;
        }

        RenderTextureDescriptor descriptor = new RenderTextureDescriptor(
            SelfShadowResolution,
            SelfShadowResolution,
            RenderTextureFormat.Shadowmap,
            16);
        descriptor.shadowSamplingMode = ShadowSamplingMode.CompareDepths;
        descriptor.msaaSamples = 1;
        RenderTexture shadowMap = new RenderTexture(descriptor);
        shadowMap.name = "Local ModelView Self Shadow";
        shadowMap.hideFlags = HideFlags.HideAndDontSave;
        shadowMap.filterMode = FilterMode.Bilinear;
        shadowMap.wrapMode = TextureWrapMode.Clamp;
        shadowMap.Create();
        if (!shadowMap.IsCreated())
        {
            Destroy(shadowMap);
            return false;
        }

        buffers.shadowMap = shadowMap;
        return true;
    }

    void ReleaseShadowMap(CameraBuffers buffers)
    {
        if (buffers.shadowMap == null)
        {
            return;
        }

        buffers.shadowMap.Release();
        Destroy(buffers.shadowMap);
        buffers.shadowMap = null;
    }

    void ReleaseSelfShadowResources()
    {
        for (int i = 0; i < cameraBuffers.Count; i++)
        {
            ReleaseShadowMap(cameraBuffers[i]);
        }

        if (selfShadowMaterial != null)
        {
            Destroy(selfShadowMaterial);
            selfShadowMaterial = null;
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

    internal CommandBuffer GetSelfShadowBuffer(Camera camera)
    {
        CameraBuffers buffers = FindBuffers(camera);
        if (buffers == null || !appliedLocalMode)
        {
            return null;
        }

        return buffers.shadow;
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
            cameraBuffers[i].shadow.Clear();
            cameraBuffers[i].opaque.Clear();
            cameraBuffers[i].transparent.Clear();
        }
    }

    void ReleaseAssets()
    {
        ReleaseRendererMaterials();
        ReleaseSelfShadowResources();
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
