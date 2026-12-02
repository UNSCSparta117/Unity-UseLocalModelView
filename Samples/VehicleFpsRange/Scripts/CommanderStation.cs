using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Buttoned gunnery and the exposed commander. Look, hatch, rifle pose, recoil and
/// the two-bone arm all stay on local transforms. Hitscan itself is a world ray.
/// </summary>
public sealed class CommanderStation : MonoBehaviour
{
    public Transform tankRoot;
    public Transform turret;
    public Transform barrelPivot;
    public Transform buttonedAnchor;
    public Transform cupola;
    public Transform pitch;
    public Transform hatchLid;
    public Transform rifleAnchor;
    public Transform grip;
    public Transform upper;
    public Transform lower;
    public Transform hand;
    public Transform pole;
    public Transform cannonMuzzle;
    public Transform rifleMuzzle;
    public Transform muzzleFlash;
    public Transform fpsRoot;
    public Camera viewCamera;
    public Shader unlitShader;
    public Shader litShader;

    public bool Exposed { get; private set; }

    static readonly Vector3 HipAnchor = new Vector3(0.16f, -0.14f, 0.28f);
    static readonly Vector3 AdsAnchor = new Vector3(0f, -0.062f, 0.1f);

    const float ObserverDistance = 7.6f;
    static readonly Vector3 ObserverTarget = new Vector3(0f, 1.55f, 0.5f);

    bool observerView;
    float observerYaw = -54f;
    float observerElevation = 18f;
    float turretYaw;
    float barrelPitch;
    float cupolaYaw;
    float lookPitch = 8f;
    float hatch;
    float ads;
    float recoil;
    float rifleCooldown;
    float cannonCooldown;
    float reloadTimer;
    int ammo = 30;
    bool cursorLocked = true;
    string lastHit = "尚无命中";
    Material tracerMaterial;
    Material impactMaterial;

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        SetFpsVisible(false);
        if (muzzleFlash != null)
        {
            muzzleFlash.gameObject.SetActive(false);
        }

        Shader unlit = unlitShader != null ? unlitShader : Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit != null)
        {
            tracerMaterial = new Material(unlit);
            tracerMaterial.SetColor("_BaseColor", new Color(1f, 0.85f, 0.35f, 1f));
            impactMaterial = new Material(unlit);
            impactMaterial.SetColor("_BaseColor", new Color(1f, 0.45f, 0.1f, 1f));
        }
    }

    void Update()
    {
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        if (keyboard == null || mouse == null || viewCamera == null)
        {
            return;
        }

        if (keyboard.escapeKey.wasPressedThisFrame)
        {
            cursorLocked = !cursorLocked;
            Cursor.lockState = cursorLocked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !cursorLocked;
        }

        if (cursorLocked && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
        {
            cursorLocked = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        if (keyboard.cKey.wasPressedThisFrame)
        {
            ToggleHatch();
        }

        if (keyboard.vKey.wasPressedThisFrame)
        {
            ToggleObserverView();
        }

        if (keyboard.rKey.wasPressedThisFrame && Exposed && reloadTimer <= 0f && ammo < 30)
        {
            reloadTimer = 1.25f;
        }

        float dt = Time.deltaTime;
        rifleCooldown -= dt;
        cannonCooldown -= dt;
        if (reloadTimer > 0f)
        {
            reloadTimer -= dt;
            if (reloadTimer <= 0f)
            {
                ammo = 30;
            }
        }
        recoil = Mathf.Lerp(recoil, 0f, 1f - Mathf.Exp(-10f * dt));
        hatch = Mathf.MoveTowards(hatch, Exposed ? 1f : 0f, dt / 0.35f);
        bool aiming = Exposed && mouse.rightButton.isPressed && cursorLocked;
        ads = Mathf.MoveTowards(ads, aiming ? 1f : 0f, dt / 0.12f);

        if (cursorLocked)
        {
            Vector2 delta = mouse.delta.ReadValue();
            if (observerView && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed))
            {
                observerYaw += delta.x * 0.2f;
                observerElevation = Mathf.Clamp(observerElevation + delta.y * 0.2f, 5f, 75f);
                UpdateObserverPose();
            }
            else
            {
                ApplyLookDelta(delta);
            }
        }

        if (turret != null)
        {
            turret.localRotation = Quaternion.Euler(0f, turretYaw, 0f);
        }

        if (barrelPivot != null)
        {
            barrelPivot.localRotation = Quaternion.Euler(-barrelPitch, 0f, 0f);
        }

        if (cupola != null)
        {
            cupola.localRotation = Quaternion.Euler(0f, cupolaYaw, 0f);
        }

        if (pitch != null)
        {
            pitch.localRotation = Quaternion.Euler(lookPitch, 0f, 0f);
        }

        if (hatchLid != null)
        {
            hatchLid.localRotation = Quaternion.Euler(-110f * hatch, 0f, 0f);
        }

        if (rifleAnchor != null)
        {
            rifleAnchor.localPosition = Vector3.Lerp(HipAnchor, AdsAnchor, ads);
            rifleAnchor.localRotation = Quaternion.Euler(-recoil, 0f, 0f);
        }

        viewCamera.fieldOfView = Exposed && !observerView ? Mathf.Lerp(60f, 42f, ads) : 55f;

        if (cursorLocked && mouse.leftButton.isPressed)
        {
            if (Exposed)
            {
                FireRifle();
            }
            else if (mouse.leftButton.wasPressedThisFrame)
            {
                FireCannon();
            }
        }
    }

    void ToggleHatch()
    {
        Exposed = !Exposed;
        if (Exposed)
        {
            cupolaYaw = 0f;
            lookPitch = 8f;
        }
        else
        {
            ads = 0f;
        }

        SetFpsVisible(Exposed);
        if (!observerView)
        {
            UpdateViewPose();
        }
    }

    void ToggleObserverView()
    {
        observerView = !observerView;
        UpdateViewPose();
    }

    void UpdateViewPose()
    {
        Transform eye = viewCamera.transform;
        if (observerView)
        {
            eye.SetParent(tankRoot, false);
            UpdateObserverPose();
        }
        else
        {
            eye.SetParent(Exposed ? pitch : buttonedAnchor, false);
            eye.localPosition = Vector3.zero;
            eye.localRotation = Quaternion.identity;
        }
    }

    void UpdateObserverPose()
    {
        Quaternion rotation = Quaternion.Euler(observerElevation, observerYaw, 0f);
        Vector3 position = ObserverTarget + rotation * (Vector3.back * ObserverDistance);
        viewCamera.transform.SetLocalPositionAndRotation(position, rotation);
    }

    void ApplyLookDelta(Vector2 delta)
    {
        if (Exposed)
        {
            cupolaYaw += delta.x * 0.07f;
            lookPitch = Mathf.Clamp(lookPitch - delta.y * 0.07f, -35f, 55f);
        }
        else
        {
            turretYaw += delta.x * 0.06f;
            barrelPitch = Mathf.Clamp(barrelPitch + delta.y * 0.045f, -6f, 18f);
        }
    }

    void LateUpdate()
    {
        if (!Exposed || tankRoot == null || upper == null || lower == null || hand == null || grip == null || pole == null)
        {
            return;
        }

        Vector3 gripLocal;
        Vector3 poleLocal;
        if (!LocalSpacePose.TryGetPosition(tankRoot, grip, out gripLocal) ||
            !LocalSpacePose.TryGetPosition(tankRoot, pole, out poleLocal))
        {
            return;
        }

        LocalSpacePose.SolveTwoBone(tankRoot, upper, lower, hand, gripLocal, poleLocal);
    }

    void FireRifle()
    {
        if (rifleCooldown > 0f || reloadTimer > 0f || ammo <= 0 || rifleMuzzle == null)
        {
            return;
        }

        ammo--;
        rifleCooldown = 0.11f;
        recoil += 1.6f;
        if (ammo == 0)
        {
            reloadTimer = 1.25f;
        }

        if (muzzleFlash != null)
        {
            StopAllCoroutines();
            StartCoroutine(Flash());
        }

        Shoot(pitch.position, pitch.forward, rifleMuzzle, 0.045f, 800f);
    }

    void FireCannon()
    {
        if (cannonCooldown > 0f || cannonMuzzle == null)
        {
            return;
        }

        cannonCooldown = 1.1f;
        barrelPitch = Mathf.Clamp(barrelPitch - 2.5f, -6f, 18f);
        Shoot(cannonMuzzle.position, cannonMuzzle.forward, cannonMuzzle, 0.4f, 1400f);
    }

    void Shoot(Vector3 origin, Vector3 direction, Transform tracerStart, float markScale, float range)
    {
        RaycastHit chosen = default;
        bool found = false;
        float nearest = range;
        RaycastHit[] hits = Physics.RaycastAll(origin, direction, range);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].transform.IsChildOf(tankRoot))
            {
                continue;
            }

            if (hits[i].distance < nearest)
            {
                nearest = hits[i].distance;
                chosen = hits[i];
                found = true;
            }
        }

        Vector3 end = origin + direction * (found ? chosen.distance : range);
        SpawnTracer(tracerStart.position, end);
        if (!found)
        {
            lastHit = "未命中";
            return;
        }

        lastHit = chosen.collider.name + "    " + chosen.distance.ToString("0.0") + " m";
        SpawnImpact(chosen, markScale);
    }

    void SpawnTracer(Vector3 from, Vector3 to)
    {
        if (tracerMaterial == null)
        {
            return;
        }

        GameObject tracer = new GameObject("Tracer");
        LineRenderer line = tracer.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.startWidth = 0.025f;
        line.endWidth = 0.008f;
        line.material = tracerMaterial;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        RangeLifetime life = tracer.AddComponent<RangeLifetime>();
        life.seconds = 0.06f;
    }

    void SpawnImpact(RaycastHit hit, float scale)
    {
        GameObject mark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        mark.name = "Impact";
        Collider collider = mark.GetComponent<Collider>();
        if (collider != null)
        {
            DestroyImmediate(collider);
        }

        if (impactMaterial != null)
        {
            mark.GetComponent<Renderer>().sharedMaterial = impactMaterial;
        }

        mark.transform.SetParent(hit.collider.transform, false);
        mark.transform.localPosition = hit.collider.transform.InverseTransformPoint(hit.point + hit.normal * 0.03f);
        mark.transform.localScale = Vector3.one * scale;
        RangeLifetime life = mark.AddComponent<RangeLifetime>();
        life.seconds = 6f;
    }

    System.Collections.IEnumerator Flash()
    {
        muzzleFlash.gameObject.SetActive(true);
        yield return new WaitForSeconds(0.04f);
        if (muzzleFlash != null)
        {
            muzzleFlash.gameObject.SetActive(false);
        }
    }

    void SetFpsVisible(bool visible)
    {
        if (fpsRoot == null)
        {
            return;
        }

        Renderer[] renderers = fpsRoot.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].enabled = visible;
        }
    }

    void OnGUI()
    {
        if (viewCamera == null || tankRoot == null)
        {
            return;
        }

        Vector3 cameraLocal = Vector3.zero;
        LocalSpacePose.TryGetPosition(tankRoot, viewCamera.transform, out cameraLocal);
        Vector3 world = tankRoot.position;
        float originDistance = new Vector2(world.x, world.z).magnitude;

        GUIStyle style = new GUIStyle(GUI.skin.label);
        style.fontSize = 16;
        style.normal.textColor = Color.white;
        style.alignment = TextAnchor.UpperLeft;
        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.DrawTexture(new Rect(16f, 16f, 560f, 250f), Texture2D.whiteTexture);
        GUI.color = Color.white;
        string pose = Exposed ? (ads > 0.6f ? "车长探身 / 红点开镜" : "车长探身 / 腰射") : "舱内 / 主炮";
        string view = observerView ? "第三人称" : "第一人称";
        string ammoText = reloadTimer > 0f ? "换弹" : ammo + " / 30";
        string text =
            "载具与 FPS 测试场\n" +
            "水平原点  X " + VehicleFpsRangeBuilder.RangeOrigin.x.ToString("0") + " m    Z " + VehicleFpsRangeBuilder.RangeOrigin.z.ToString("0") + " m\n" +
            "坦克世界坐标  " + world.x.ToString("0.00") + ",  " + world.y.ToString("0.00") + ",  " + world.z.ToString("0.00") + "\n" +
            "距世界原点  " + (originDistance / 1000f).ToString("0.00") + " km\n" +
            "相机在坦克根空间  " + cameraLocal.x.ToString("0.000") + ",  " + cameraLocal.y.ToString("0.000") + ",  " + cameraLocal.z.ToString("0.000") + " m\n" +
            "状态  " + view + " / " + pose + "      步枪 " + ammoText + "\n" +
            "上一发  " + lastHit + "\n\n" +
            "WASD 驾驶    空格刹车    鼠标转向\n" +
            "C 探身 / 缩回    V 切换视角    右键红点    左键射击    R 换弹    Esc 鼠标\n" +
            (observerView ? "车外按住 Alt 移动鼠标环绕观察，松开后控制炮塔或车长" : "探身开镜后，枪上的红点应压住屏幕中心白点");
        GUI.Label(new Rect(28f, 24f, 540f, 230f), text, style);

        if (observerView)
        {
            return;
        }

        float cx = Screen.width * 0.5f;
        float cy = Screen.height * 0.5f;
        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(cx - 1f, cy - 1f, 2f, 2f), Texture2D.whiteTexture);
        if (!Exposed)
        {
            GUI.color = new Color(0.6f, 1f, 0.55f, 0.9f);
            DrawRing(cx, cy, 28f);
        }
    }

    static void DrawRing(float cx, float cy, float radius)
    {
        const int segments = 24;
        for (int i = 0; i < segments; i++)
        {
            float angle = i / (float)segments * Mathf.PI * 2f;
            float x = cx + Mathf.Cos(angle) * radius;
            float y = cy + Mathf.Sin(angle) * radius;
            GUI.DrawTexture(new Rect(x - 1f, y - 1f, 2f, 2f), Texture2D.whiteTexture);
        }
    }
}
