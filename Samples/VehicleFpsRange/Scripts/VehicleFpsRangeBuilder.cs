using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds a tank-and-rifle range whose origin sits at 16 km on both horizontal axes.
/// The vehicle, commander and rifle stay under CharacterLocalModelView. The ground
/// and targets stay on the ordinary URP world path.
/// </summary>
[DefaultExecutionOrder(-200)]
public sealed class VehicleFpsRangeBuilder : MonoBehaviour
{
    public static readonly Vector3 RangeOrigin = new Vector3(16000f, 0f, 16000f);

    [SerializeField]
    Shader localViewShader;

    [SerializeField]
    Shader litShader;

    [SerializeField]
    Shader redDotShader;

    [SerializeField]
    Shader unlitShader;

    [SerializeField]
    UniversalRenderPipelineAsset rangeRenderPipeline;

    [SerializeField, Tooltip("Add a dedicated close-up self-shadow map for the tank.")]
    bool useLocalSelfShadowMap;

    RenderPipelineAsset previousRenderPipeline;
    int previousQualityLevel;
    bool appliedRangePipeline;
    bool built;

    void Awake()
    {
        if (built || GameObject.Find("RangeAnchor") != null)
        {
            return;
        }

        Build();
        built = true;
    }

    void OnEnable()
    {
        if (rangeRenderPipeline == null || !Application.isPlaying)
        {
            return;
        }

        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        ApplyPipelineForScene(SceneManager.GetActiveScene());
    }

    void OnDisable()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        RestoreRenderPipeline();
    }

    void OnActiveSceneChanged(Scene previousScene, Scene activeScene)
    {
        ApplyPipelineForScene(activeScene);
    }

    void ApplyPipelineForScene(Scene activeScene)
    {
        if (activeScene != gameObject.scene)
        {
            RestoreRenderPipeline();
            return;
        }

        if (appliedRangePipeline || QualitySettings.renderPipeline == rangeRenderPipeline)
        {
            return;
        }

        // URP 14 reads soft-shadow support from the active pipeline, not the camera.
        previousRenderPipeline = QualitySettings.renderPipeline;
        previousQualityLevel = QualitySettings.GetQualityLevel();
        QualitySettings.renderPipeline = rangeRenderPipeline;
        appliedRangePipeline = true;
    }

    void RestoreRenderPipeline()
    {
        if (appliedRangePipeline && QualitySettings.GetQualityLevel() == previousQualityLevel &&
            QualitySettings.renderPipeline == rangeRenderPipeline)
        {
            QualitySettings.renderPipeline = previousRenderPipeline;
        }

        appliedRangePipeline = false;
        previousRenderPipeline = null;
    }

    public void Build()
    {
        Shader lit = litShader != null ? litShader : Shader.Find("Universal Render Pipeline/Lit");
        Shader redDot = redDotShader != null ? redDotShader : Shader.Find("OperationMaverick/RangeRedDot");
        Shader unlit = unlitShader != null ? unlitShader : Shader.Find("Universal Render Pipeline/Unlit");
        if (lit == null || redDot == null)
        {
            Debug.LogError("Vehicle FPS range is missing the URP Lit shader or the red-dot shader.", this);
            return;
        }

        // The standalone sample also runs with Unity's default layer configuration.
        int playerLayer = Mathf.Max(0, LayerMask.NameToLayer("Player"));
        int groundLayer = Mathf.Max(0, LayerMask.NameToLayer("Ground"));
        int objectLayer = Mathf.Max(0, LayerMask.NameToLayer("Object"));

        RenderSettings.fog = false;
        Light sun = FindSceneLight();
        if (sun != null)
        {
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.96f, 0.9f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        }

        Material groundMaterial = Lit(lit, new Color(0.34f, 0.36f, 0.28f), 0f, 0.08f);
        Material bermMaterial = Lit(lit, new Color(0.42f, 0.38f, 0.28f), 0f, 0.05f);
        Material plateMaterial = Lit(lit, new Color(0.82f, 0.84f, 0.8f), 0.05f, 0.35f);
        Material bullseyeMaterial = Lit(lit, new Color(0.08f, 0.08f, 0.08f), 0f, 0.2f);
        Material hullMaterial = Lit(lit, new Color(0.24f, 0.28f, 0.18f), 0.2f, 0.28f);
        Material turretMaterial = Lit(lit, new Color(0.3f, 0.33f, 0.22f), 0.25f, 0.32f);
        Material rubberMaterial = Lit(lit, new Color(0.08f, 0.08f, 0.07f), 0f, 0.15f);
        Material steelMaterial = Lit(lit, new Color(0.45f, 0.46f, 0.44f), 0.75f, 0.55f);
        Material sleeveMaterial = Lit(lit, new Color(0.22f, 0.24f, 0.16f), 0.05f, 0.22f);
        Material skinMaterial = Lit(lit, new Color(0.55f, 0.4f, 0.32f), 0f, 0.25f);
        Material sightMaterial = Lit(lit, new Color(0.02f, 0.02f, 0.02f), 0.4f, 0.45f);
        Material flashMaterial = Lit(lit, Color.black, 0f, 0.5f);
        flashMaterial.EnableKeyword("_EMISSION");
        flashMaterial.SetColor("_EmissionColor", new Color(1f, 0.75f, 0.3f) * 6f);
        Material reticleMaterial = new Material(redDot);
        reticleMaterial.name = "Red Dot";

        Transform anchor = new GameObject("RangeAnchor").transform;
        anchor.SetPositionAndRotation(RangeOrigin, Quaternion.identity);

        Box("RangeGround", anchor, new Vector3(0f, -0.08f, 0f), new Vector3(800f, 0.16f, 800f), groundMaterial, false);
        GameObject floor = new GameObject("RangeFloor");
        floor.layer = groundLayer;
        floor.transform.SetParent(anchor, false);
        BoxCollider floorCollider = floor.AddComponent<BoxCollider>();
        floorCollider.center = new Vector3(0f, -20f, 0f);
        floorCollider.size = new Vector3(800f, 40f, 800f);

        Box("CoverWall", anchor, new Vector3(-8f, 0.55f, 14f), new Vector3(7f, 1.1f, 0.45f), bermMaterial, true).layer = groundLayer;
        Box("BermLeft", anchor, new Vector3(-22f, 1.1f, 80f), new Vector3(8f, 2.2f, 140f), bermMaterial, true).layer = groundLayer;
        Box("BermRight", anchor, new Vector3(22f, 1.1f, 80f), new Vector3(8f, 2.2f, 140f), bermMaterial, true).layer = groundLayer;

        CreatePlate(anchor, "步枪近靶", new Vector3(3.2f, 0.65f, 8f), new Vector3(0.55f, 1.1f, 0.08f), plateMaterial, bullseyeMaterial, objectLayer, false);
        CreatePlate(anchor, "步枪靶 25m", new Vector3(-5f, 0.75f, 25f), new Vector3(0.7f, 1.3f, 0.08f), plateMaterial, bullseyeMaterial, objectLayer, false);
        CreatePlate(anchor, "步枪靶 60m", new Vector3(4f, 0.9f, 60f), new Vector3(0.9f, 1.5f, 0.1f), plateMaterial, bullseyeMaterial, objectLayer, false);
        GameObject moving = CreatePlate(anchor, "移动靶 45m", new Vector3(0f, 1f, 45f), new Vector3(1.1f, 1.7f, 0.1f), plateMaterial, bullseyeMaterial, objectLayer, true);
        moving.AddComponent<RangeMover>().amplitude = 8f;
        CreatePlate(anchor, "坦克靶 150m", new Vector3(0f, 1.1f, 150f), new Vector3(2.4f, 1.8f, 0.16f), plateMaterial, bullseyeMaterial, objectLayer, false);
        CreatePlate(anchor, "坦克靶 400m", new Vector3(8f, 1.6f, 400f), new Vector3(4.5f, 2.6f, 0.25f), plateMaterial, bullseyeMaterial, objectLayer, false);

        GameObject tankObject = new GameObject("Tank");
        // Wire up the runtime components before Awake and OnEnable.
        tankObject.SetActive(false);
        tankObject.layer = playerLayer;
        Transform tank = tankObject.transform;
        tank.SetPositionAndRotation(RangeOrigin + new Vector3(0f, -0.09f, 0f), Quaternion.identity);

        Transform turret = new GameObject("TurretPivot").transform;
        turret.SetParent(tank, false);
        Transform barrelPivot = new GameObject("BarrelPivot").transform;
        barrelPivot.SetParent(turret, false);
        barrelPivot.localPosition = new Vector3(0f, 1.78f, 0.85f);
        Transform cupola = new GameObject("Cupola").transform;
        cupola.SetParent(turret, false);
        cupola.localPosition = new Vector3(0f, 2.17f, -0.2f);
        Transform pitch = new GameObject("CommanderPitch").transform;
        pitch.SetParent(cupola, false);
        // The open-hatch eye, arms and rifle share a pivot above the rim and lid.
        pitch.localPosition = new Vector3(0f, 0.72f, 0f);
        Transform buttonedAnchor = new GameObject("ButtonedSight").transform;
        buttonedAnchor.SetParent(barrelPivot, false);
        buttonedAnchor.localPosition = new Vector3(0f, 0.78f, -0.05f);

        BuildTankVisuals(tank, turret, barrelPivot, cupola, hullMaterial, turretMaterial, rubberMaterial, steelMaterial, out Transform muzzle);

        Camera camera = FindSceneCamera();
        if (camera == null)
        {
            GameObject cameraObject = new GameObject("RangeCamera");
            camera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
        }

        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 4000f;
        camera.fieldOfView = 55f;
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.transform.SetParent(buttonedAnchor, false);
        camera.transform.localPosition = Vector3.zero;
        camera.transform.localRotation = Quaternion.identity;
        AudioListener listener = camera.GetComponent<AudioListener>();
        if (listener == null)
        {
            camera.gameObject.AddComponent<AudioListener>();
        }

        Transform rifleAnchor = new GameObject("RifleAnchor").transform;
        rifleAnchor.SetParent(pitch, false);
        Transform rifle = new GameObject("Rifle").transform;
        rifle.SetParent(rifleAnchor, false);
        BuildRifle(rifle, steelMaterial, sightMaterial, rubberMaterial, reticleMaterial, flashMaterial, out Transform grip, out Transform rifleMuzzle, out Transform flash);

        Transform upper = new GameObject("UpperArm").transform;
        upper.SetParent(pitch, false);
        upper.localPosition = new Vector3(0.16f, -0.16f, 0.02f);
        Transform lower = new GameObject("LowerArm").transform;
        lower.SetParent(upper, false);
        lower.localPosition = new Vector3(0f, 0f, 0.25f);
        Transform hand = new GameObject("Hand").transform;
        hand.SetParent(lower, false);
        hand.localPosition = new Vector3(0f, 0f, 0.23f);
        Transform pole = new GameObject("ElbowPole").transform;
        pole.SetParent(pitch, false);
        pole.localPosition = new Vector3(0.34f, -0.38f, 0.18f);

        Box("Glove", hand, new Vector3(0f, -0.02f, 0.03f), new Vector3(0.07f, 0.08f, 0.1f), skinMaterial, false);
        Box("Torso", pitch, new Vector3(0f, -0.42f, -0.02f), new Vector3(0.42f, 0.48f, 0.24f), sleeveMaterial, false);
        CreateSleeve(pitch, upper, lower, sleeveMaterial);

        GameObject lampObject = new GameObject("Headlight");
        lampObject.transform.SetParent(tank, false);
        lampObject.transform.localPosition = new Vector3(0f, 0.85f, 3.15f);
        Light lamp = lampObject.AddComponent<Light>();
        lamp.type = LightType.Spot;
        lamp.range = 36f;
        lamp.spotAngle = 58f;
        lamp.intensity = 28f;
        lamp.color = new Color(1f, 0.93f, 0.78f);
        lamp.shadows = LightShadows.None;

        BoxCollider body = tank.gameObject.AddComponent<BoxCollider>();
        body.center = new Vector3(0f, 0.7f, 0f);
        body.size = new Vector3(3.2f, 1.22f, 6.5f);
        Rigidbody rigidbody = tank.gameObject.AddComponent<Rigidbody>();
        rigidbody.mass = 28000f;
        rigidbody.drag = 0.35f;
        rigidbody.angularDrag = 8f;
        rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rigidbody.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        rigidbody.centerOfMass = new Vector3(0f, 0.35f, 0.1f);
        tankObject.AddComponent<TankDriver>();
        CommanderStation station = tank.gameObject.AddComponent<CommanderStation>();
        station.tankRoot = tank;
        station.turret = turret;
        station.barrelPivot = barrelPivot;
        station.buttonedAnchor = buttonedAnchor;
        station.cupola = cupola;
        station.pitch = pitch;
        station.hatchLid = cupola.Find("HatchLid");
        station.rifleAnchor = rifleAnchor;
        station.grip = grip;
        station.upper = upper;
        station.lower = lower;
        station.hand = hand;
        station.pole = pole;
        station.cannonMuzzle = muzzle;
        station.rifleMuzzle = rifleMuzzle;
        station.muzzleFlash = flash;
        station.viewCamera = camera;
        station.fpsRoot = pitch;
        station.unlitShader = unlit;
        station.litShader = lit;

        CharacterLocalModelView localView = tank.gameObject.AddComponent<CharacterLocalModelView>();
        localView.SetCameras(new[] { camera });
        localView.SetUseLocalSelfShadowMap(useLocalSelfShadowMap);
        localView.SetLocalSelfShadowFiltering(true);
        tankObject.SetActive(true);

        built = true;
    }

    void BuildTankVisuals(
        Transform tank,
        Transform turret,
        Transform barrelPivot,
        Transform cupola,
        Material hullMaterial,
        Material turretMaterial,
        Material rubberMaterial,
        Material steelMaterial,
        out Transform muzzle)
    {
        Box("Hull", tank, new Vector3(0f, 0.78f, 0f), new Vector3(2.15f, 0.85f, 6.3f), hullMaterial, false);
        Box("Glacis", tank, new Vector3(0f, 0.95f, 2.55f), new Vector3(2.05f, 0.38f, 1.3f), hullMaterial, false);
        Box("TrackLeft", tank, new Vector3(-1.35f, 0.48f, 0f), new Vector3(0.48f, 0.78f, 6.5f), rubberMaterial, false);
        Box("TrackRight", tank, new Vector3(1.35f, 0.48f, 0f), new Vector3(0.48f, 0.78f, 6.5f), rubberMaterial, false);
        for (int i = 0; i < 6; i++)
        {
            float z = -2.15f + i * 0.86f;
            Cylinder("WheelL" + i, tank, new Vector3(-1.35f, 0.42f, z), new Vector3(0.42f, 0.12f, 0.42f), Quaternion.Euler(0f, 0f, 90f), rubberMaterial);
            Cylinder("WheelR" + i, tank, new Vector3(1.35f, 0.42f, z), new Vector3(0.42f, 0.12f, 0.42f), Quaternion.Euler(0f, 0f, 90f), rubberMaterial);
        }

        // Bury both caps in the hull and turret to keep their joint closed at every yaw.
        Cylinder("TurretBearing", turret, new Vector3(0f, 1.32f, 0f), new Vector3(2f, 0.14f, 2f), Quaternion.identity, hullMaterial);
        Box("Turret", turret, new Vector3(0f, 1.72f, -0.25f), new Vector3(2.15f, 0.58f, 2.7f), turretMaterial, false);
        Box("TurretCheek", turret, new Vector3(0f, 1.95f, -0.55f), new Vector3(1.5f, 0.28f, 1.5f), turretMaterial, false);
        Cylinder("Barrel", barrelPivot, new Vector3(0f, 0f, 2.15f), new Vector3(0.14f, 2.15f, 0.14f), Quaternion.Euler(90f, 0f, 0f), steelMaterial);
        Cylinder("FumeExtractor", barrelPivot, new Vector3(0f, 0f, 1.35f), new Vector3(0.2f, 0.28f, 0.2f), Quaternion.Euler(90f, 0f, 0f), steelMaterial);
        muzzle = new GameObject("CannonMuzzle").transform;
        muzzle.SetParent(barrelPivot, false);
        muzzle.localPosition = new Vector3(0f, 0f, 4.3f);

        const float rimWidth = 0.06f;
        const float opening = 0.60f;
        float edge = (opening + rimWidth) * 0.5f;
        Vector3 side = new Vector3(rimWidth, 0.16f, opening + 2f * rimWidth);
        Vector3 end = new Vector3(opening, 0.16f, rimWidth);
        Box("RimLeft", cupola, Vector3.left * edge, side, turretMaterial, false);
        Box("RimRight", cupola, Vector3.right * edge, side, turretMaterial, false);
        Box("RimFront", cupola, Vector3.forward * edge, end, turretMaterial, false);
        Box("RimRear", cupola, Vector3.back * edge, end, turretMaterial, false);
        Transform hatch = new GameObject("HatchLid").transform;
        hatch.SetParent(cupola, false);
        hatch.localPosition = new Vector3(0f, 0.085f, -0.32f);
        Box("Lid", hatch, new Vector3(0f, 0.02f, 0.32f), new Vector3(0.64f, 0.05f, 0.64f), turretMaterial, false);
    }

    void BuildRifle(
        Transform rifle,
        Material steel,
        Material sightBody,
        Material rubber,
        Material reticle,
        Material flash,
        out Transform grip,
        out Transform muzzle,
        out Transform flashTransform)
    {
        Box("Receiver", rifle, new Vector3(0f, 0f, 0.08f), new Vector3(0.045f, 0.07f, 0.28f), steel, false);
        Box("Handguard", rifle, new Vector3(0f, -0.01f, 0.32f), new Vector3(0.04f, 0.045f, 0.26f), rubber, false);
        Cylinder("Barrel", rifle, new Vector3(0f, 0.02f, 0.58f), new Vector3(0.018f, 0.22f, 0.018f), Quaternion.Euler(90f, 0f, 0f), steel);
        Box("Stock", rifle, new Vector3(0f, -0.01f, -0.12f), new Vector3(0.04f, 0.08f, 0.16f), rubber, false);
        Box("Magazine", rifle, new Vector3(0f, -0.07f, 0.04f), new Vector3(0.03f, 0.1f, 0.07f), steel, false);
        const float sightY = 0.062f;
        const float sightZ = 0.24f;
        const float openingX = 0.016f;
        const float openingY = 0.012f;
        const float bar = 0.0035f;
        Box("SightLeft", rifle, new Vector3(-openingX, sightY, sightZ), new Vector3(bar, openingY * 2f + bar, 0.01f), sightBody, false);
        Box("SightRight", rifle, new Vector3(openingX, sightY, sightZ), new Vector3(bar, openingY * 2f + bar, 0.01f), sightBody, false);
        Box("SightTop", rifle, new Vector3(0f, sightY + openingY, sightZ), new Vector3(openingX * 2f, bar, 0.01f), sightBody, false);
        Box("SightBottom", rifle, new Vector3(0f, sightY - openingY, sightZ), new Vector3(openingX * 2f, bar, 0.01f), sightBody, false);
        GameObject glass = GameObject.CreatePrimitive(PrimitiveType.Quad);
        glass.name = "RedDot";
        glass.transform.SetParent(rifle, false);
        glass.transform.localPosition = new Vector3(0f, sightY, sightZ - 0.004f);
        glass.transform.localRotation = Quaternion.identity;
        glass.transform.localScale = new Vector3(openingX * 1.7f, openingY * 1.7f, 1f);
        Renderer glassRenderer = glass.GetComponent<Renderer>();
        glassRenderer.sharedMaterial = reticle;
        glassRenderer.shadowCastingMode = ShadowCastingMode.Off;
        StripCollider(glass);

        grip = new GameObject("GripGoal").transform;
        grip.SetParent(rifle, false);
        grip.localPosition = new Vector3(0f, -0.045f, 0.02f);
        muzzle = new GameObject("RifleMuzzle").transform;
        muzzle.SetParent(rifle, false);
        muzzle.localPosition = new Vector3(0f, 0.02f, 0.8f);
        flashTransform = Box("MuzzleFlash", rifle, new Vector3(0f, 0.02f, 0.84f), new Vector3(0.06f, 0.06f, 0.08f), flash, false).transform;
        flashTransform.gameObject.SetActive(false);
    }

    void CreateSleeve(Transform pitch, Transform upper, Transform lower, Material material)
    {
        Vector3 shoulder = upper.localPosition;
        Mesh mesh = new Mesh();
        mesh.name = "CommanderSleeve";
        Vector3 min = shoulder + new Vector3(-0.035f, -0.035f, 0.08f);
        Vector3 max = shoulder + new Vector3(0.035f, 0.035f, 0.48f);
        Vector3[] vertices =
        {
            new Vector3(min.x, min.y, min.z), new Vector3(max.x, min.y, min.z), new Vector3(max.x, max.y, min.z), new Vector3(min.x, max.y, min.z),
            new Vector3(min.x, min.y, max.z), new Vector3(max.x, min.y, max.z), new Vector3(max.x, max.y, max.z), new Vector3(min.x, max.y, max.z)
        };
        int[] triangles =
        {
            0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7,
            0, 1, 5, 0, 5, 4, 3, 6, 2, 3, 7, 6,
            1, 2, 6, 1, 6, 5, 0, 4, 7, 0, 7, 3
        };
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.uv = new Vector2[vertices.Length];
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        var bonesPerVertex = new NativeArray<byte>(vertices.Length, Allocator.Temp);
        var weights = new NativeArray<BoneWeight1>(vertices.Length * 2, Allocator.Temp);
        for (int i = 0; i < vertices.Length; i++)
        {
            float along = Mathf.InverseLerp(min.z, max.z, vertices[i].z);
            bonesPerVertex[i] = 2;
            weights[i * 2] = new BoneWeight1 { boneIndex = 0, weight = 1f - along };
            weights[i * 2 + 1] = new BoneWeight1 { boneIndex = 1, weight = along };
        }

        mesh.SetBoneWeights(bonesPerVertex, weights);
        bonesPerVertex.Dispose();
        weights.Dispose();
        if (!mesh.HasVertexAttribute(VertexAttribute.BlendIndices))
        {
            Destroy(mesh);
            return;
        }

        Matrix4x4 upperToMesh;
        Matrix4x4 lowerToMesh;
        if (!LocalSpacePose.TryBuildLocalToRoot(pitch, upper, out upperToMesh) ||
            !LocalSpacePose.TryBuildLocalToRoot(pitch, lower, out lowerToMesh))
        {
            Destroy(mesh);
            return;
        }

        mesh.bindposes = new[] { upperToMesh.inverse, lowerToMesh.inverse };
        GameObject sleeveObject = new GameObject("Sleeve");
        sleeveObject.transform.SetParent(pitch, false);
        SkinnedMeshRenderer renderer = sleeveObject.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = mesh;
        renderer.sharedMaterial = material;
        renderer.bones = new[] { upper, lower };
        renderer.rootBone = upper;
        renderer.localBounds = mesh.bounds;
        renderer.updateWhenOffscreen = true;
    }

    static GameObject CreatePlate(
        Transform anchor,
        string name,
        Vector3 localPosition,
        Vector3 size,
        Material plateMaterial,
        Material bullseyeMaterial,
        int layer,
        bool kinematic)
    {
        GameObject plate = Box(name, anchor, localPosition, size, plateMaterial, true);
        plate.layer = layer;
        if (kinematic)
        {
            Rigidbody body = plate.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        }

        Vector3 markPosition = new Vector3(0f, 0f, -0.5f - 0.01f / size.z);
        Vector3 markSize = new Vector3(0.28f, 0.22f, 0.02f / size.z);
        Box(name + " 环", plate.transform, markPosition, markSize, bullseyeMaterial, false);
        return plate;
    }

    static GameObject Box(string name, Transform parent, Vector3 localPosition, Vector3 localScale, Material material, bool keepCollider)
    {
        return Primitive(PrimitiveType.Cube, name, parent, localPosition, localScale, Quaternion.identity, material, keepCollider);
    }

    static GameObject Cylinder(string name, Transform parent, Vector3 localPosition, Vector3 localScale, Quaternion localRotation, Material material)
    {
        return Primitive(PrimitiveType.Cylinder, name, parent, localPosition, localScale, localRotation, material, false);
    }

    static GameObject Primitive(
        PrimitiveType type,
        string name,
        Transform parent,
        Vector3 localPosition,
        Vector3 localScale,
        Quaternion localRotation,
        Material material,
        bool keepCollider)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = localRotation;
        go.transform.localScale = localScale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        if (!keepCollider)
        {
            StripCollider(go);
        }

        return go;
    }

    static Material Lit(Shader shader, Color color, float metallic, float smoothness)
    {
        Material material = new Material(shader);
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        return material;
    }

    static void StripCollider(GameObject go)
    {
        Collider collider = go.GetComponent<Collider>();
        if (collider != null)
        {
            DestroyImmediate(collider);
        }
    }

    Camera FindSceneCamera()
    {
        GameObject[] roots = gameObject.scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Camera camera = roots[i].GetComponentInChildren<Camera>(true);
            if (camera != null)
            {
                return camera;
            }
        }

        return null;
    }

    Light FindSceneLight()
    {
        GameObject[] roots = gameObject.scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Light light = roots[i].GetComponentInChildren<Light>(true);
            if (light != null && light.type == LightType.Directional)
            {
                return light;
            }
        }

        return null;
    }
}

[RequireComponent(typeof(Rigidbody))]
public sealed class RangeMover : MonoBehaviour
{
    public float amplitude = 8f;
    public float speed = 0.65f;

    Rigidbody body;
    Vector3 origin;
    float startTime;

    void Start()
    {
        body = GetComponent<Rigidbody>();
        origin = body.position;
        startTime = Time.fixedTime;
    }

    void FixedUpdate()
    {
        Vector3 position = origin;
        position.x += Mathf.Sin((Time.fixedTime - startTime) * speed) * amplitude;
        body.MovePosition(position);
    }
}

public sealed class RangeLifetime : MonoBehaviour
{
    public float seconds = 1f;

    void Start()
    {
        Destroy(gameObject, seconds);
    }
}
