using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Charm.Mechanism.Missions;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Reusable short-range objective scanner for the key-recovery mission.</summary>
[DisallowMultipleComponent]
public sealed class KeyRecoveryRadar : MonoBehaviour
{
    private sealed class RadarGoalTarget
    {
        public StageRoutePoint Point;
        public Transform Goal;
    }

    private const float PingDuration = 10f;
    private const float PingCooldown = 18f;
    private const float ScanRange = 220f;
    private const string GadgetDefinition = "key_recovery_radar";
    private const string GadgetPlacement = "key_recovery_radar_pickup";

    public static KeyRecoveryRadar Instance { get; private set; }

    private StageMissionDirector director;
    private RadarGoalTarget[] goalTargets = Array.Empty<RadarGoalTarget>();
    private GameObject pickup;
    private float scanEndsAt;
    private float nextPingAt;
    public float CooldownRemaining => Mathf.Max(0f, nextPingAt - Time.time);
    public float CooldownFraction => Mathf.Clamp01(CooldownRemaining / PingCooldown);
    public Sprite Icon => radarIcon;
    private float lastPingAt;
    private InputAction interactAction;
    private float pickupHintRemaining;
    private PlayerGadgetManager pickupHintOwner;
    private GUIStyle pickupHintStyle;
    private GUIStyle pickupPromptStyle;
    private PlayerInput boundInput;
    private GUIStyle labelStyle, titleStyle, smallStyle;
    private Sprite radarIcon;
    private Transform radarModelRoot;
    private Texture2D thermalTexture;
    private readonly List<Material> modelMaterials = new();
    public static Transform HandheldModel => Instance != null ? Instance.radarModelRoot : null;

    public static void Install(Transform stageRoot, IReadOnlyList<GameObject> missionObjects, Transform startPoint)
    {
        if (stageRoot == null || stageRoot.GetComponent<KeyRecoveryRadar>() != null) return;
        StageMissionDirector mission = null;
        foreach (var root in missionObjects)
        {
            if (root == null) continue;
            mission = root.GetComponentInChildren<StageMissionDirector>(true);
            if (mission != null) break;
        }
        if (mission == null)
        {
            Debug.LogWarning("키 회수 레이더를 설치할 StageMissionDirector를 찾지 못했습니다.");
            return;
        }

        var radar = stageRoot.gameObject.AddComponent<KeyRecoveryRadar>();
        radar.director = mission;
        radar.goalTargets = mission.GetComponentsInChildren<StageRoutePoint>(true)
            .Where(point => point != null && point.ObjectiveType == MissionObjectiveType.CollectItems)
            .Select(point => new RadarGoalTarget
            {
                Point = point,
                Goal = point.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(child => string.Equals(child.name, "Goal", System.StringComparison.OrdinalIgnoreCase))
            })
            .Where(target => target.Goal != null)
            .ToArray();
        if (radar.goalTargets.Length == 0)
            Debug.LogWarning("키 회수 레이더가 이름이 Goal인 회수 오브젝트를 찾지 못했습니다.");
        radar.CreateRadarPickup(startPoint);
        radar.StartCoroutine(radar.EquipOnStageEntry());
    }

    private IEnumerator EquipOnStageEntry()
    {
        // Let persona weapons, squad inventories and checkpoint restoration finish first.
        yield return null;
        while (pickup != null && !pickup.GetComponent<Gadget>().IsConsumed)
        {
            var initializer = FindAnyObjectByType<StageSceneInitializer>();
            var resume = director != null ? director.GetComponent<StageResumeCoordinator>() : null;
            if ((initializer != null && !initializer.IsStageInitialized)
                || (StageSaveSession.HasSelection && resume != null && !resume.IsReady)
                || !GameplayCursor.AllowsGameplayInput)
            {
                yield return null;
                continue;
            }
            var player = PlayerControlResolver.Resolve(null);
            var owner = player != null ? player.GetComponent<PlayerGadgetManager>() : null;
            if (owner == null) { yield return null; continue; }
            var shoot = player.GetComponent<ShootBehaviour>();
            if (shoot != null && shoot.IsPreparingWeapons) { yield return null; continue; }
            bool ownsRadar = owner.CaptureGadgetObjects().Contains(pickup);
            if (!ownsRadar)
            {
                // A restored gadget held by another squad member must not acquire a second owner.
                if (!pickup.activeSelf) yield break;
                if (!pickup.GetComponent<Gadget>().TryPickUpBy(owner)) { yield return null; continue; }
            }
            owner.SelectGadget(pickup);
            // A weapon/persona animation may still be initializing on the first gameplay frame.
            yield return new WaitForSeconds(.35f);
            if (player == null || !player.gameObject.activeInHierarchy) continue;
            if (shoot != null && shoot.IsPreparingWeapons) continue;
            if (KeyRecoveryRadarMotion.Active(player.gameObject)) yield break;
            if (KeyRecoveryRadarMotion.Hold(player.gameObject)) yield break;
            yield return null;
        }
    }

    private void Awake()
    {
        Instance = this;
        thermalTexture = CreateThermalTexture();
    }

    private void OnDestroy()
    {
        var gadget = pickup != null ? pickup.GetComponent<Gadget>() : null;
        if (gadget != null) gadget.PickedUp -= OnRadarPickedUp;
        if (Instance == this) Instance = null;
        if (thermalTexture != null) Destroy(thermalTexture);
        foreach (var material in modelMaterials) if (material != null) Destroy(material);
    }

    private void CreateRadarPickup(Transform startPoint)
    {
        var player = PlayerControlResolver.Resolve(null);
        Vector3 forward = player != null ? Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized : Vector3.forward;
        if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
        Vector3 position = player != null ? player.transform.position : startPoint != null ? startPoint.position : Vector3.zero;
        position += forward * 1.35f;
        position.y += .18f;

        pickup = new GameObject("Key Recovery Radar - pickup");
        pickup.transform.SetParent(director.transform, true);
        pickup.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, Vector3.up));
        var id = pickup.AddComponent<StageObjectId>();
        id.SetRuntimeId(GadgetPlacement);

        var body = pickup.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        var trigger = pickup.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.radius = 1.25f;

        radarIcon = CreateRadarIcon();
        var data = ScriptableObject.CreateInstance<GadgetData>();
        data.name = "Key Recovery Radar Gadget";
        data.itemName = "탐지 레이더";
        data.description = "짧은 펄스를 보내 남은 목표물의 방향과 거리를 표시합니다.";
        data.itemIcon = radarIcon;
        data.gadgetType = GadgetActiveType.Triggered;
        data.Stackable = false;
        data.command = new RadarPingAction();

        var gadget = pickup.AddComponent<Gadget>();
        gadget.InitializeRuntimeGadget(data, data.itemName, radarIcon, GadgetDefinition,
            mayBeMissingFromOlderStageSaves: true);
        gadget.PickedUp += OnRadarPickedUp;
        CreatePickupModel(pickup.transform);
    }

    private void OnRadarPickedUp(PlayerGadgetManager owner)
    {
        pickupHintOwner = owner;
        pickupHintRemaining = 7f;
    }

    private void CreatePickupModel(Transform parent)
    {
        var model = new GameObject("Radar handheld model");
        radarModelRoot = model.transform;
        radarModelRoot.SetParent(parent, false);
        var casing = MakeModelMaterial("Radar graphite housing", new Color(.045f, .052f, .06f), .35f, .28f);
        var rubber = MakeModelMaterial("Radar rubber guards", new Color(.014f, .018f, .022f), 0f, .15f);
        var metal = MakeModelMaterial("Radar brushed fittings", new Color(.24f, .27f, .29f), .7f, .4f);
        var red = MakeModelMaterial("Radar red markings", new Color(.36f, .035f, .026f), .1f, .25f);
        var glass = MakeModelMaterial("Radar recessed display", new Color(.07f, .008f, .012f), .15f, .65f,
            new Color(.24f, .012f, .008f));
        var signal = MakeModelMaterial("Radar illuminated signals", new Color(1f, .16f, .08f), 0f, .3f,
            new Color(1.5f, .08f, .035f));

        // Keep the original top-facing screen and footprint for the pickup and hand pose.
        ModelPart("Lower protective shell", new Vector3(0, .085f, 0), new Vector3(.34f, .055f, .4f), rubber);
        ModelPart("Graphite instrument housing", new Vector3(0, .13f, 0), new Vector3(.33f, .075f, .39f), casing);
        ModelPart("Inset screen well", new Vector3(-.018f, .172f, .025f), new Vector3(.252f, .014f, .27f), rubber);
        ModelPart("Recessed red glass", new Vector3(-.018f, .181f, .025f), new Vector3(.216f, .004f, .225f), glass);
        // Raised bezel sits above the glass on all four edges.
        ModelPart("Bezel left", new Vector3(-.136f, .185f, .025f), new Vector3(.02f, .025f, .27f), metal);
        ModelPart("Bezel right", new Vector3(.1f, .185f, .025f), new Vector3(.02f, .025f, .27f), metal);
        ModelPart("Bezel upper", new Vector3(-.018f, .185f, .15f), new Vector3(.22f, .025f, .02f), casing);
        ModelPart("Bezel lower", new Vector3(-.018f, .185f, -.1f), new Vector3(.22f, .025f, .02f), casing);

        for (int i = -1; i <= 1; i++)
        {
            ModelPart("Display vertical grid", new Vector3(-.018f + i * .053f, .1835f, .025f),
                new Vector3(.0015f, .0005f, .216f), red);
            ModelPart("Display horizontal grid", new Vector3(-.018f, .1835f, .025f + i * .054f),
                new Vector3(.208f, .0005f, .0015f), red);
        }
        ModelPart("Display sweep", new Vector3(-.045f, .184f, .025f), new Vector3(.002f, .001f, .21f), signal);
        ModelPart("Goal signal one", new Vector3(.019f, .185f, .073f), new Vector3(.009f, .002f, .009f), signal);
        ModelPart("Goal signal two", new Vector3(-.073f, .185f, -.016f), new Vector3(.006f, .002f, .006f), signal);

        // An open side handle gives the device a recognizable silhouette.
        foreach (float z in new[] { -.12f, .12f })
            ModelPart("Handle mounting bracket", new Vector3(.19f, .12f, z), new Vector3(.075f, .035f, .04f), metal);
        ModelPart("Side carry grip", new Vector3(.23f, .12f, 0), new Vector3(.035f, .045f, .28f), rubber);
        for (int i = -3; i <= 3; i++)
            ModelPart("Grip rib", new Vector3(.23f, .12f, i * .032f), new Vector3(.04f, .05f, .009f), casing);

        foreach (float x in new[] { -.145f, .145f })
        foreach (float z in new[] { -.17f, .17f })
        {
            ModelPart("Corner impact guard", new Vector3(x, .134f, z), new Vector3(.047f, .09f, .054f), rubber);
            ModelPart("Recessed fastener", new Vector3(x, .181f, z), new Vector3(.013f, .003f, .013f), metal, PrimitiveType.Cylinder);
        }
        for (int i = 0; i < 3; i++)
        {
            float x = -.09f + i * .075f;
            ModelPart("Control socket", new Vector3(x, .173f, -.145f), new Vector3(.052f, .009f, .035f), rubber);
            ModelPart(i == 0 ? "Red ping button" : "Function button", new Vector3(x, .182f, -.145f),
                new Vector3(.038f, .012f, .023f), i == 0 ? red : metal);
        }
        ModelPart("Antenna collar", new Vector3(-.117f, .19f, .18f), new Vector3(.049f, .018f, .049f), metal, PrimitiveType.Cylinder);
        ModelPart("Short rubber antenna", new Vector3(-.117f, .255f, .18f), new Vector3(.032f, .05f, .032f), rubber, PrimitiveType.Cylinder);
        ModelPart("Antenna tip", new Vector3(-.117f, .307f, .18f), new Vector3(.034f, .006f, .034f), casing, PrimitiveType.Cylinder);
        ModelPart("Power indicator", new Vector3(.14f, .181f, .09f), new Vector3(.009f, .003f, .019f), signal);
        for (int i = 0; i < 4; i++)
            ModelPart("Side cooling vent", new Vector3(-.166f, .129f, -.06f + i * .035f), new Vector3(.002f, .025f, .018f), rubber);
        // Fingers cross the handle, while the knuckle row follows its long axis.
        ModelAnchor("Right grip pose", new Vector3(.23f, .154f, 0), Vector3.left, Vector3.down);
        ModelAnchor("Left support pose", new Vector3(-.125f, .043f, .015f), Vector3.right, Vector3.up);
        ModelAnchor("Screen focus", new Vector3(-.018f, .184f, .025f), Vector3.forward, Vector3.up);
    }

    private void ModelAnchor(string name, Vector3 position, Vector3 fingers, Vector3 palmNormal)
    {
        var anchor = new GameObject(name).transform;
        anchor.SetParent(radarModelRoot, false);
        anchor.localPosition = position;
        anchor.localRotation = Quaternion.LookRotation(fingers, palmNormal);
    }

    private void ModelPart(string name, Vector3 position, Vector3 scale, Material material,
        PrimitiveType shape = PrimitiveType.Cube)
    {
        var part = GameObject.CreatePrimitive(shape);
        part.name = name;
        part.transform.SetParent(radarModelRoot, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        var collider = part.GetComponent<Collider>();
        if (collider != null) collider.enabled = false;
        part.GetComponent<Renderer>().sharedMaterial = material;
    }

    private Material MakeModelMaterial(string name, Color color, float metallic, float smoothness,
        Color emission = default)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var material = new Material(shader) { name = name, color = color };
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        if (emission.maxColorComponent > 0f && material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", emission);
        }
        modelMaterials.Add(material);
        return material;
    }

    private static Sprite CreateRadarIcon()
    {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Runtime Radar Gadget Icon",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[size * size];
        Color32 signalColor = new Color32(255, 88, 60, 255);
        float center = (size - 1) * .5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x - center, dy = y - center;
            float distance = Mathf.Sqrt(dx * dx + dy * dy) / center;
            bool ring = Mathf.Abs(distance - .83f) < .055f || Mathf.Abs(distance - .48f) < .035f;
            bool axis = Mathf.Abs(dx) < 1.1f || Mathf.Abs(dy) < 1.1f;
            bool sweep = dx > 0 && dy > 0 && Mathf.Abs(dy - dx * .45f) < 1.3f;
            bool blip = (dx - 11) * (dx - 11) + (dy + 8) * (dy + 8) < 10f;
            if (distance < .9f && (ring || axis || sweep || blip))
                pixels[y * size + x] = signalColor;
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 64f);
    }

    public bool TryPing(Transform player)
    {
        if (player == null || Time.time < nextPingAt || RemainingTargets().Count == 0) return false;
        if (!KeyRecoveryRadarMotion.Play(player.gameObject, PingDuration)) return false;
        pickupHintRemaining = 0f;
        scanEndsAt = Time.time + PingDuration;
        nextPingAt = Time.time + PingCooldown;
        lastPingAt = Time.time;
        if (GoalBeaconSFX.instance) GoalBeaconSFX.instance.PlayRadarPing();
        return true;
    }

    private List<RadarGoalTarget> RemainingTargets()
    {
        var runtime = director != null && director.Controller != null ? director.Controller.Runtime : null;
        return goalTargets.Where(target => target != null && target.Point != null && target.Point.isActiveAndEnabled
            && target.Goal != null && target.Goal.gameObject.activeInHierarchy
            && (runtime == null || !runtime.Actions.WasCollected(target.Point.Id))).ToList();
    }

    private void Update()
    {
        if (Time.timeScale > 0f && pickupHintRemaining > 0f)
            pickupHintRemaining = Mathf.Max(0f, pickupHintRemaining - Time.unscaledDeltaTime);
        var player = PlayerControlResolver.Resolve(null);
        var input = player != null ? player.GetComponent<PlayerInput>() : null;
        if (input != boundInput)
        {
            boundInput = input;
            interactAction = input != null ? input.actions.FindAction("Interact", false) : null;
        }
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        // No gameplay panels over the opening scene.
        if (KeyRecoveryCrashCutscene.Elapsed >= 0) return;
        var player = PlayerControlResolver.Resolve(null);
        if (player == null) return;
        var gadgetManager = player.GetComponent<PlayerGadgetManager>();
        bool ownsRadar = pickup != null && gadgetManager != null
            && gadgetManager.CaptureGadgetObjects().Contains(pickup);
        if (ownsRadar)
        {
            // Inventory ownership outlives the held prop; the UI follows the actual hold pose.
            if (KeyRecoveryRadarMotion.Active(player.gameObject))
            {
                DrawRadar(player.transform);
                if (pickupHintRemaining > 0f && Time.timeScale > 0f) DrawPickupHint(player.GetComponent<PlayerInput>());
            }
        }
        else if (pickup != null && pickup.activeInHierarchy && Vector3.Distance(player.transform.position, pickup.transform.position) < 2.2f)
            DrawPickupPrompt();
    }

    private void DrawPickupPrompt()
    {
        var rect = new Rect(Screen.width * .35f, Screen.height * .78f, Screen.width * .3f, 42f);
        if (pickupPromptStyle == null) pickupPromptStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
        string key = interactAction != null ? interactAction.GetBindingDisplayString(group: boundInput != null ? boundInput.currentControlScheme : null) : "F";
        DrawRect(rect, new Color(.035f, .065f, .075f, .88f));
        DrawRect(new Rect(rect.x, rect.y, rect.width, 2f), new Color(.22f, .9f, .72f, .95f));
        GUI.color = new Color(.82f, 1f, .94f);
        GUI.Label(rect, $"[{key}]  목표물 레이더 획득", pickupPromptStyle);
        GUI.color = Color.white;
    }

    private void DrawPickupHint(PlayerInput input)
    {
        string useKey = HintBinding(input, pickupHintOwner != null ? pickupHintOwner.useButton : "Use");
        string traverseKey = HintBinding(input, pickupHintOwner != null ? pickupHintOwner.traverseButton : "Traverse");
        string content = "목표물 레이더를 획득했어요!\n"
            + (string.IsNullOrEmpty(useKey) ? "가젯 사용 키를 설정하면 남은 목표물을 탐지할 수 있어요."
                : $"[{useKey}] 키를 짧게 누르면 남은 목표물을 탐지할 수 있어요.");
        if (!string.IsNullOrEmpty(traverseKey))
            content += $"\n다른 가젯이 선택되어 있다면 [{traverseKey}] 키로 레이더를 선택하세요.";

        string changeKey = HintBinding(input, "Change");
        content += string.IsNullOrEmpty(changeKey) ? "\n[1] 키로 총을 다시 들 수 있어요." : $"\n[{changeKey}] 무기 전환 키나 [1] 키로 총을 다시 들 수 있어요.";

        float scale = Mathf.Clamp(Screen.height / 1080f, .7f, 1.35f);
        float width = Mathf.Min(680f * scale, Screen.width - 24f);
        var rect = new Rect((Screen.width - width) * .5f, Screen.height * .75f, width, 118f * scale);
        if (pickupHintStyle == null) pickupHintStyle = new GUIStyle(GUI.skin.label)
        { alignment = TextAnchor.MiddleCenter, wordWrap = true };
        pickupHintStyle.fontSize = Mathf.RoundToInt(17f * scale);
        var oldColor = GUI.color;
        GUI.color = Color.white;
        DrawRect(rect, new Color(.035f, .041f, .047f, .96f));
        DrawRect(new Rect(rect.x, rect.y, rect.width, 2f * scale), new Color(.88f, .2f, .16f));
        GUI.color = new Color(.98f, .9f, .85f);
        GUI.Label(new Rect(rect.x + 12f * scale, rect.y + 7f * scale,
            rect.width - 24f * scale, rect.height - 14f * scale), content, pickupHintStyle);
        GUI.color = oldColor;
    }

    private static string HintBinding(PlayerInput input, string actionName)
    {
        var action = input != null && input.actions != null ? input.actions.FindAction(actionName, false) : null;
        if (action == null) return null;
        return action.GetBindingDisplayString(InputBinding.DisplayStringOptions.DontIncludeInteractions,
            group: input.currentControlScheme);
    }

    private void DrawRadar(Transform player)
    {
        float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1920f, Screen.height / 1080f), .7f, 1.35f);
        float width = 416f * scale, height = 238f * scale;
        var panel = new Rect(Screen.width - width - 22f * scale, 145f * scale, width, height);
        if (titleStyle == null)
            titleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold, fontSize = Mathf.RoundToInt(13 * scale) };
        if (labelStyle == null)
            labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontSize = Mathf.RoundToInt(10 * scale) };
        if (smallStyle == null)
            smallStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, fontSize = Mathf.RoundToInt(10 * scale), fontStyle = FontStyle.Bold };

        DrawRect(panel, new Color(.035f, .041f, .047f, .97f));
        DrawRect(new Rect(panel.x, panel.y, width, 2f * scale), new Color(.43f, .12f, .13f, .98f));
        DrawRect(new Rect(panel.x + 2f * scale, panel.y + 2f * scale, width - 4f * scale, 1f * scale), new Color(.3f, .32f, .34f, .9f));
        DrawRect(new Rect(panel.x, panel.y + height - 2f * scale, width, 2f * scale), new Color(.012f, .014f, .017f, .98f));
        for (int i = 0; i < 4; i++)
        {
            float sx = (i & 1) == 0 ? panel.x + 4f * scale : panel.xMax - 7f * scale;
            float sy = i < 2 ? panel.y + 5f * scale : panel.yMax - 8f * scale;
            DrawRect(new Rect(sx, sy, 3f * scale, 3f * scale), new Color(.34f, .35f, .36f, .9f));
        }
        var screen = new Rect(panel.x + 8f * scale, panel.y + 7f * scale, width - 16f * scale, height - 14f * scale);
        DrawRect(screen, new Color(.006f, .008f, .01f, 1f));
        DrawRect(new Rect(screen.x + 7f * scale, screen.y + 7f * scale, screen.width - 14f * scale, 1f * scale), new Color(.3f, .31f, .32f, .72f));

        var oldColor = GUI.color;
        var header = new Rect(screen.x + 12f * scale, screen.y + 7f * scale, screen.width - 24f * scale, 16f * scale);
        GUI.color = new Color(.96f, .83f, .79f, 1f);
        GUI.Label(header, "RADER  //  GOAL SENSOR", titleStyle);
        bool scanning = Time.time < scanEndsAt;
        bool ready = Time.time >= nextPingAt;
        float cooldownLeft = CooldownRemaining;
        GUI.color = scanning ? new Color(1f, .32f, .23f) : ready ? new Color(.9f, .83f, .78f) : new Color(1f, .59f, .3f);
        string status = scanning ? $"탐지 중   ·   재사용 {Mathf.CeilToInt(cooldownLeft)}초" : ready ? "READY  //  G PING" : $"재사용 {Mathf.CeilToInt(cooldownLeft)}초";
        GUI.Label(new Rect(screen.x + 12f * scale, screen.y + 23f * scale, screen.width - 24f * scale, 15f * scale), status, smallStyle);
        float progress = ready ? 1f : 1f - cooldownLeft / PingCooldown;
        var chargeBar = new Rect(screen.x + 12f * scale, screen.y + 40f * scale, screen.width - 24f * scale, 2f * scale);
        DrawRect(chargeBar, new Color(.18f, .13f, .13f, 1f));
        DrawRect(new Rect(chargeBar.x, chargeBar.y, chargeBar.width * Mathf.Clamp01(progress), chargeBar.height), new Color(.88f, .2f, .16f, 1f));

        var viewport = new Rect(screen.x + 12f * scale, screen.y + 51f * scale, 267f * scale, 145f * scale);
        var listRect = new Rect(viewport.xMax + 9f * scale, viewport.y, screen.xMax - 12f * scale - (viewport.xMax + 9f * scale), viewport.height);
        DrawRect(viewport, Color.black);
        GUI.color = Color.white;
        if (thermalTexture != null) GUI.DrawTexture(viewport, thermalTexture, ScaleMode.StretchToFill);
        DrawRect(viewport, new Color(.12f, .005f, .012f, .20f));
        DrawRect(listRect, new Color(.012f, .014f, .016f, .94f));
        DrawRect(new Rect(listRect.x, listRect.y, 1f * scale, listRect.height), new Color(.43f, .14f, .14f, .8f));

        for (int i = 1; i < 6; i++)
        {
            float x = Mathf.Lerp(viewport.x, viewport.xMax, i / 6f);
            DrawLine(new Vector2(x, viewport.y), new Vector2(x, viewport.yMax), new Color(.5f, .08f, .08f, .22f), 1f * scale);
        }
        for (int i = 1; i < 4; i++)
        {
            float y = Mathf.Lerp(viewport.y, viewport.yMax, i / 4f);
            DrawLine(new Vector2(viewport.x, y), new Vector2(viewport.xMax, y), new Color(.5f, .08f, .08f, .2f), 1f * scale);
        }

        Vector2 center = viewport.center;
        float radius = Mathf.Min(viewport.width, viewport.height) * .44f;
        if (scanning) DrawExpandingPulses(center, radius, scale);

        var view = player.GetComponent<BasicBehaviour>();
        Camera camera = view != null && view.playerCamera != null ? view.playerCamera.GetComponent<Camera>() : Camera.main;
        Vector3 forward = camera != null ? Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized : player.forward;
        if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
        Quaternion flatten = Quaternion.LookRotation(forward, Vector3.up);
        bool showEchoes = Time.time < nextPingAt;
        var targets = (showEchoes ? RemainingTargets() : new List<RadarGoalTarget>())
            .Select(target => new { Target = target, Offset = target.Goal.position - player.position })
            .Select(value => new { value.Target, value.Offset, Distance = value.Offset.magnitude })
            .OrderBy(value => value.Distance).ToList();

        float sweepX = Mathf.Lerp(viewport.x + 2f * scale, viewport.xMax - 2f * scale,
            Mathf.Repeat((Time.time - lastPingAt) * .55f, 1f));
        DrawRect(new Rect(sweepX - 7f * scale, viewport.y, 14f * scale, viewport.height), new Color(.96f, .08f, .09f, scanning ? .18f : .045f));
        DrawLine(new Vector2(sweepX, viewport.y), new Vector2(sweepX, viewport.yMax), new Color(1f, .3f, .24f, scanning ? .9f : .23f), 1.5f * scale);

        int listCount = Mathf.Min(5, targets.Count);
        for (int i = 0; i < targets.Count; i++)
        {
            Vector3 local = Quaternion.Inverse(flatten) * targets[i].Offset;
            Vector2 direction = new Vector2(local.x, -local.z);
            float normalized = Mathf.Min(direction.magnitude / ScanRange, 1f);
            if (direction.sqrMagnitude > .01f) direction.Normalize();
            Vector2 blip = center + new Vector2(direction.x * viewport.width * .46f, direction.y * viewport.height * .43f) * normalized;
            Color blipColor = scanning ? new Color(1f, .22f, .13f, 1f) : new Color(.85f, .22f, .16f, .78f);
            DrawRect(new Rect(blip.x - 7f * scale, blip.y - 7f * scale, 14f * scale, 14f * scale), new Color(.92f, .08f, .06f, scanning ? .2f : .08f));
            DrawLine(blip + Vector2.left * 8f * scale, blip + Vector2.right * 8f * scale, blipColor, 1f * scale);
            DrawLine(blip + Vector2.up * 8f * scale, blip + Vector2.down * 8f * scale, blipColor, 1f * scale);
            DrawRect(new Rect(blip.x - 2f * scale, blip.y - 2f * scale, 4f * scale, 4f * scale), new Color(1f, .85f, .63f, 1f));
        }

        GUI.color = new Color(.92f, .84f, .8f, 1f);
        GUI.Label(new Rect(listRect.x + 7f * scale, listRect.y + 5f * scale, listRect.width - 14f * scale, 18f * scale), "GOAL SIGNALS", labelStyle);
        DrawRect(new Rect(listRect.x + 7f * scale, listRect.y + 23f * scale, listRect.width - 14f * scale, 1f * scale), new Color(.42f, .15f, .15f, .9f));
        for (int i = 0; i < listCount; i++)
        {
            var target = targets[i];
            Vector3 local = Quaternion.Inverse(flatten) * target.Offset;
            string bearing = BearingArrow(local);
            string label = $"{GoalCode(target.Target.Point.Id)}  {bearing}  {target.Distance:0}m";
            GUI.color = scanning ? new Color(1f, .42f, .34f) : new Color(.72f, .4f, .36f);
            GUI.Label(new Rect(listRect.x + 7f * scale, listRect.y + (31f + i * 21f) * scale, listRect.width - 14f * scale, 18f * scale), label, labelStyle);
        }
        if (targets.Count > listCount)
            GUI.Label(new Rect(listRect.x + 7f * scale, listRect.y + (31f + listCount * 21f) * scale, listRect.width - 14f * scale, 18f * scale), $"+{targets.Count - listCount} GOALS", labelStyle);
        if (targets.Count == 0)
        {
            GUI.color = new Color(.72f, .62f, .58f, 1f);
            GUI.Label(new Rect(listRect.x + 7f * scale, listRect.y + 39f * scale, listRect.width - 14f * scale, 42f * scale), scanning ? "NO GOALS LEFT" : showEchoes ? "SIGNAL CLEAR" : ready ? "PRESS G TO SCAN" : "STANDBY", labelStyle);
        }
        GUI.color = new Color(.69f, .65f, .63f, .9f);
        GUI.Label(new Rect(screen.x + 12f * scale, screen.yMax - 17f * scale, screen.width - 24f * scale, 12f * scale),
            $"GOAL ONLY     RANGE {ScanRange:0}M     {targets.Count:00} CONTACTS", smallStyle);
        GUI.color = oldColor;
    }

    private static Texture2D CreateThermalTexture()
    {
        const int width = 256, height = 144;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "Pulse Goal Thermal Screen",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float u = x / (float)width, v = y / (float)height;
            float noise = Mathf.PerlinNoise(x * .047f, y * .053f);
            float heat = Mathf.Clamp01((.62f - u) * .9f + (noise - .43f) * .45f);
            bool structure = (u > .12f && u < .37f && v > .2f && v < .83f)
                || (u > .39f && u < .54f && v > .48f && v < .9f)
                || (u > .58f && u < .86f && v > .24f && v < .54f);
            if (structure) heat = Mathf.Max(heat, noise > .58f ? .72f : .12f);
            float vignette = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(.48f, .5f)) * .82f);
            heat *= vignette;
            byte r = (byte)Mathf.RoundToInt(Mathf.Lerp(7f, 238f, heat));
            byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(9f, 48f, heat * heat));
            byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(12f, 42f, heat * .7f));
            pixels[y * width + x] = new Color32(r, g, b, 255);
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private void DrawExpandingPulses(Vector2 center, float radius, float scale)
    {
        float age = Mathf.Repeat((Time.time - lastPingAt) / .95f, 1f);
        for (int i = 0; i < 3; i++)
        {
            float phase = Mathf.Repeat(age + i / 3f, 1f);
            float ringRadius = Mathf.Lerp(5f * scale, radius, phase);
            DrawRadarRing(center, ringRadius, new Color(1f, .18f, .12f, (1f - phase) * .9f));
        }
        float sweep = (Time.time - lastPingAt) * 4.3f;
        Vector2 tip = center + new Vector2(Mathf.Cos(sweep), Mathf.Sin(sweep)) * radius;
        DrawLine(center, tip, new Color(1f, .3f, .2f, .9f), 2f * scale);
    }

    private static void DrawRect(Rect rect, Color color)
    {
        var previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private static string GoalCode(string id)
    {
        if (id != null && id.Length >= 2 && int.TryParse(id.Substring(id.Length - 2), out int number))
            return "GOAL-" + number.ToString("00");
        return "GOAL";
    }

    private static string BearingArrow(Vector3 local)
    {
        float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        int octant = Mathf.RoundToInt(angle / 45f);
        return (((octant % 8) + 8) % 8) switch
        {
            0 => "↑", 1 => "↗", 2 => "→", 3 => "↘",
            4 => "↓", 5 => "↙", 6 => "←", _ => "↖"
        };
    }

    private static void DrawRadarRing(Vector2 center, float radius, Color color)
    {
        const int segments = 40;
        Vector2 previous = center + new Vector2(radius, 0);
        for (int i = 1; i <= segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            Vector2 next = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            DrawLine(previous, next, color, 1f);
            previous = next;
        }
    }

    private static void DrawLine(Vector2 from, Vector2 to, Color color, float thickness)
    {
        Vector2 delta = to - from;
        float length = delta.magnitude;
        if (length <= 0f) return;
        var oldMatrix = GUI.matrix;
        var oldColor = GUI.color;
        GUI.color = color;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, (from + to) * .5f);
        GUI.DrawTexture(new Rect((from.x + to.x - length) * .5f, (from.y + to.y - thickness) * .5f, length, thickness), Texture2D.whiteTexture);
        GUI.matrix = oldMatrix;
        GUI.color = oldColor;
    }
}
