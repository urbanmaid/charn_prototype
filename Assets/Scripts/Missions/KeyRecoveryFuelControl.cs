using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>Toxic gas from the supply network the crash broke, shut off at the central valve on the watchtower landing.</summary>
[DisallowMultipleComponent]
public sealed class KeyRecoveryFuelControl : MonoBehaviour
{
    // Measured against the gap the falling aircraft tears in the yard drop pipe, and the flat tower landing (deck y = 9.44).
    private static readonly Vector3 ControlPosition = new Vector3(141.25f, 10.45f, 107.65f);
    private static readonly Vector3 SourcePosition = new Vector3(140.45f, 2.2f, 44.7f);
    private static readonly Vector3 StairGasCenter = new Vector3(147.4f, 1.1f, 97.9f);
    private static readonly Vector3 StairGasSize = new Vector3(2.2f, 2.2f, 6.8f);
    // Concrete barriers along the east side of the stair lane; crouching against them keeps the head below the vapor.
    private const float LaneWallFaceX = 147.75f, LaneWallStartZ = 90.95f, LaneWallEndZ = 103.2f, LaneWallReach = 1.1f;
    [SerializeField, HideInInspector] private List<BoxCollider> leakVolumes = new List<BoxCollider>();
    [SerializeField, HideInInspector] private List<ParticleSystem> vapor = new List<ParticleSystem>();
    [SerializeField, HideInInspector] private List<Light> warningLights = new List<Light>();
    [SerializeField, HideInInspector] private List<Material> warningLenses = new List<Material>();
    [SerializeField, HideInInspector] private List<Material> ownedMaterials = new List<Material>();
    [SerializeField, HideInInspector] private Material statusMaterial;
    [SerializeField, HideInInspector] private TextMesh statusText;
    [SerializeField, HideInInspector] private Transform wheel;
    [SerializeField, HideInInspector] private bool leakActive = true;
    [SerializeField, HideInInspector] private float shutoffTime;
    [SerializeField, HideInInspector] private bool guidanceDiscovered;
    [SerializeField, HideInInspector] private float guidanceDiscoveredAt;
    [SerializeField, HideInInspector] private BoxCollider stairGas;
    // Gas creeping from the broken yard pipe along the ground, shaped by the buildings and cargo around it.
    [SerializeField, HideInInspector] private KeyRecoveryGasField yardGas;
    private readonly List<Mesh> gasSurfaces = new List<Mesh>();
    // Where the thrown rotor blade split the line 03 tank; the wind carries the vapor west across the barriers.
    private static readonly Vector3 TowerLeakPosition = new Vector3(150.7f, 1.5f, 97.2f);
    // The split tank bursts into one round cloud that spills over the barriers. Its own size leaves the ground by the
    // building and the stair foot clear; nothing is cut out of it.
    private static readonly Vector2 BurstCentre = new Vector2(146.6f, 98.3f);
    private static readonly Vector2 BurstRadius = new Vector2(5.6f, 3.9f);
    // The way in, west to east, ending at the south end of the lane barriers.
    private static readonly Vector3[] WayIn = { new Vector3(134.5f, .04f, 95.95f), new Vector3(141.4f, .04f, 95.9f),
        new Vector3(143.6f, .04f, 93.7f), new Vector3(146.4f, .04f, 93f) };
    private PlayerInput boundInput;
    private readonly KeyRecoveryValvePuzzle puzzle = new KeyRecoveryValvePuzzle();
    // Gameplay actions held off while the dials are open, so the same keys can turn them.
    private static readonly string[] SuspendedActions = { "Move", "Look", "Jump", "Cover", "Crouch", "Sprint", "Attack", "Aim",
        "Aim Shoulder", "Reload", "Change", "Drop", "Traverse", "Use", "Skill1", "Skill2", "GameChanger", "AccessSwap", "Scroll",
        "Previous", "Next", "SquadRegroup", "SquadSpread", "SwapPrevious", "SwapNext" };
    private readonly List<InputAction> suspended = new List<InputAction>();
    private bool calibrating;
    private float turnedSinceTick;
    // Separate sources: changing the pitch of a click must not bend a ringing ding.
    private AudioSource clickAudio, chimeAudio;
    private AudioClip dingClip, tickClip, zoneClip;
    // Outer to inner, in panel units: ring radius (middle of the band) and width of the opening.
    private static readonly float[] RingRadius = { 150, 105, 60 };
    private static readonly float[] RingGap = { 70, 55, 42 };
    private const float RingWidth = 26, HubRadius = 16;
    private static readonly Color ActiveColor = new Color(.35f, 1f, .45f);
    private static readonly Color LockedColor = new Color(.42f, .62f, .86f);
    private static readonly Color WaitingColor = new Color(.34f, .36f, .38f);
    private readonly Texture2D[] ringTextures = new Texture2D[KeyRecoveryValvePuzzle.DialCount];
    private Texture2D hubTexture;
    private InputAction interactAction;
    private GUIStyle promptStyle, guidanceStyle, valveMarkerStyle, dialTitleStyle, dialStyle;
    public bool LeakActive => leakActive;
    [SerializeField, HideInInspector] private GameObject towerLane, crashSite;
    [SerializeField, HideInInspector] private ParticleSystem crashSmoke;
    [SerializeField, HideInInspector] private GameObject breakPlug, yardPlug, coverGuides;
    // How strongly the view is affected: 1 while breathing deadly gas.
    private float gasFeel;
    private Volume gasVolume;
    private Texture2D vignette;
    [SerializeField, HideInInspector] private List<GameObject> escortWrecks = new List<GameObject>();
    [SerializeField, HideInInspector] private List<ParticleSystem> escortSmoke = new List<ParticleSystem>();
    // Open grass where the two escorts of the fleeing formation come down: below the helipad, and east of the car park.
    private static readonly Vector3[] EscortSites = { new Vector3(186f, 0, 66f), new Vector3(197f, 0, -30f) };
    public static Vector3 EscortSite(int index) => EscortSites[index];
    public IReadOnlyList<GameObject> EscortWrecks => escortWrecks;
    public IReadOnlyList<ParticleSystem> EscortSmoke => escortSmoke;
    [SerializeField, HideInInspector] private List<Transform> supplyFlow = new List<Transform>();
    [SerializeField, HideInInspector] private List<Transform> lineFlow = new List<Transform>();
    /// <summary>The piece of the raised main that the thrown blade cuts out; whole only in the opening scene.</summary>
    public GameObject BreakPlug => breakPlug;
    /// <summary>The piece of the yard main that bursts after the crash; whole only in the opening scene.</summary>
    public GameObject YardPlug => yardPlug;
    // The gas supply climbs into the valve; the single main leaves it and passes both breaks.
    private static readonly Vector3[] SupplyPath = { new Vector3(139.55f, .1f, 108.45f), new Vector3(139.55f, 9.95f, 108.45f),
        new Vector3(141.05f, 10.1f, 107.88f) };
    private static readonly Vector3[] LinePath = { new Vector3(141.3f, 9.75f, 108.05f), new Vector3(141.3f, .38f, 108.05f),
        new Vector3(141.3f, .38f, 105.8f), new Vector3(152.3f, .38f, 105.8f), new Vector3(152.3f, .38f, 100.4f), new Vector3(150.75f, .46f, 98.9f),
        new Vector3(150.75f, 1.5f, 98.5f), new Vector3(150.75f, 1.5f, 95.9f), new Vector3(150.75f, .46f, 95.5f), new Vector3(149.35f, .46f, 94.4f),
        new Vector3(149.35f, .46f, 44.7f), new Vector3(149.35f, 3.95f, 44.7f), new Vector3(140.55f, 3.95f, 44.7f),
        new Vector3(140.55f, 3f, 44.7f) };
    private const float FlowSpacing = 4.5f, FlowSpeed = 6f, DrainSpeed = 55f;
    // Used by the opening scene, which hides these until the helicopter has come down.
    public static Vector3 LeakSource => SourcePosition;
    public GameObject TowerLane => towerLane;
    public GameObject CrashSite => crashSite;
    public ParticleSystem CrashSmoke => crashSmoke;
    public IReadOnlyList<ParticleSystem> Vapor => vapor;

    public static void Install(Transform stageRoot)
    {
        if (!stageRoot || stageRoot.GetComponent<KeyRecoveryFuelControl>()) return;
        stageRoot.gameObject.AddComponent<KeyRecoveryFuelControl>().BuildWorldObjects(stageRoot);
    }

    private void BuildWorldObjects(Transform stageRoot)
    {
        var leak = new GameObject("Fuel vapor leak - route hazard");
        leak.transform.SetParent(stageRoot, false); leak.transform.position = Vector3.zero;
        // The narrow lane between the barriers is the one place whose shape is given by its walls alone.
        stairGas = AddVaporVolume(leak.transform, StairGasCenter, StairGasSize);
        yardGas = KeyRecoveryGasField.Spread(new Vector2(SourcePosition.x, SourcePosition.z), 14.5f, 6, new Vector2(-1, -.2f));
        leak.AddComponent<KeyRecoveryLeakDamage>().Configure(this);
        var metal = MakeMaterial(new Color(.18f, .21f, .22f), .55f);
        var dark = MakeMaterial(new Color(.035f, .045f, .05f), .35f);
        var yellow = MakeMaterial(new Color(.72f, .48f, .08f), .15f);
        var red = MakeMaterial(new Color(.38f, .055f, .035f), .25f);
        var pipe = new GameObject("Line 03 - broken under the wreck").transform;
        pipe.SetParent(stageRoot, false); pipe.position = SourcePosition;
        CreateVapor(pipe);
        CreateWarningBeacons(stageRoot, dark, metal, yellow);
        CreatePanel(stageRoot, metal, dark, yellow, red);
        CreateCoverGuides(stageRoot, dark);
        CreateWindsock(stageRoot, metal);
        towerLane = CreateProp(stageRoot, "MissionProps/KeyRecoveryStairLane");
        crashSite = CreateProp(stageRoot, "MissionProps/KeyRecoveryCrashSite");
        var network = CreateProp(stageRoot, "MissionProps/KeyRecoveryGasNetwork");
        var plug = network ? network.transform.Find("Gas supply break plug") : null;
        if (plug) { breakPlug = plug.gameObject; breakPlug.SetActive(false); }
        var yard = network ? network.transform.Find("Gas supply yard plug") : null;
        if (yard) { yardPlug = yard.gameObject; yardPlug.SetActive(false); }
        CreateFlow(stageRoot);
        crashSmoke = CreateCrashSmoke(stageRoot, new Vector3(136.2f, 2.1f, 47.2f), ownedMaterials);
        for (int i = 0; i < EscortSites.Length; i++) CreateEscortWreck(stageRoot, EscortSites[i], i == 0 ? 55f : -110f);
        if (Application.isPlaying) gameObject.AddComponent<KeyRecoveryNightLights>();
        if (Application.isPlaying) gameObject.AddComponent<KeyRecoveryCrashCutscene>();
    }

    // The tower lane and the crash site are prefabs built from project assets; edit them to move pieces.
    private static GameObject CreateProp(Transform stageRoot, string path)
    {
        var prop = Resources.Load<GameObject>(path);
        if (prop) return Instantiate(prop, stageRoot);
        Debug.LogError("Key recovery prop is missing: " + path, stageRoot);
        return null;
    }

    // An escort wreck reuses the airframe pieces of the yard crash, turned and set on the ground at its own site.
    private void CreateEscortWreck(Transform stageRoot, Vector3 site, float heading)
    {
        if (!crashSite) return;
        Physics.SyncTransforms();
        if (Physics.Raycast(site + Vector3.up * 80, Vector3.down, out var hit, 160, ~LayerMask.GetMask("Ignore Raycast"), QueryTriggerInteraction.Ignore))
            site.y = hit.point.y;
        var wreck = new GameObject("Escort wreck").transform;
        wreck.SetParent(stageRoot, false); wreck.position = site;
        var centre = new Vector3(136.6f, 0, 45.9f);
        Quaternion turn = Quaternion.Euler(0, heading, 0);
        foreach (Transform piece in crashSite.transform)
        {
            bool airframe = piece.name == "Crashed cabin" || piece.name == "Torn rotor hub" || piece.name == "Broken tail boom" ||
                piece.name == "Snapped blade" || piece.name == "Airframe fragment" || piece.name == "Scorch mark";
            Vector3 offset = piece.position - centre;
            if (!airframe || new Vector2(offset.x, offset.z).magnitude > 7.5f) continue;
            var copy = Instantiate(piece.gameObject, wreck);
            copy.name = piece.name;
            copy.transform.SetPositionAndRotation(site + turn * offset, turn * piece.rotation);
        }
        escortWrecks.Add(wreck.gameObject);
        escortSmoke.Add(CreateCrashSmoke(wreck, site + new Vector3(0, 2.1f, 1), ownedMaterials));
    }

    // Black smoke marks a wreck from across the map. It is not vapor: closing the line leaves it burning out.
    private static ParticleSystem CreateCrashSmoke(Transform parent, Vector3 position, List<Material> owned)
    {
        var material = new Material(SkillVfxFactory.GetAlphaMaterial(SkillVfxFactory.Kenney("smoke_07")));
        material.name = "Crash smoke - textured alpha"; material.SetFloat("_Cull", (float)CullMode.Off); owned.Add(material);
        var go = new GameObject("Wreck smoke column"); go.transform.SetParent(parent, false);
        go.transform.position = position;
        var ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main; main.loop = true; main.duration = 5; main.playOnAwake = false; main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(11, 15);
        main.startSize = new ParticleSystem.MinMaxCurve(1f, 1.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
        main.startSpeed = 0;
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(.025f, .023f, .02f, 1f), new Color(.11f, .1f, .09f, .9f));
        main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 200;
        var emission = ps.emission; emission.rateOverTime = 11f;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = .35f;
        var velocity = ps.velocityOverLifetime; velocity.enabled = true; velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-.75f, -.45f);
        velocity.y = new ParticleSystem.MinMaxCurve(1.3f, 1.9f);
        velocity.z = new ParticleSystem.MinMaxCurve(-.12f, .12f);
        var noise = ps.noise; noise.enabled = true; noise.strength = .25f; noise.frequency = .3f; noise.scrollSpeed = .2f;
        var size = ps.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, .6f, 1, 3.6f));
        var color = ps.colorOverLifetime; color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1f, .08f), new GradientAlphaKey(.65f, .6f), new GradientAlphaKey(0, 1) });
        color.color = fade;
        var renderer = ps.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard; renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false; renderer.maxParticleSize = .8f;
        ps.Play();
        return ps;
    }

    private BoxCollider AddVaporVolume(Transform root, Vector3 position, Vector3 size)
    {
        var go = new GameObject("Fuel vapor volume"); go.transform.SetParent(root, false); go.transform.position = position;
        // Vapor must not stop rays: cover movement, aiming and shots would treat it as a solid obstacle.
        go.layer = LayerMask.NameToLayer("Ignore Raycast");
        var box = go.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = size; leakVolumes.Add(box);
        return box;
    }

    private void CreateVapor(Transform source)
    {
        var material = new Material(SkillVfxFactory.GetAlphaMaterial(SkillVfxFactory.Kenney("smoke_04")));
        material.name = "Fuel vapor - textured alpha"; material.SetFloat("_Cull", (float)CullMode.Off); ownedMaterials.Add(material);
        CreateEmitter(source, material, "Broken line vapor jet", Vector3.zero, 34, .8f, 1.6f, .25f, .8f, -.1f, .7f, .7f, default, -.9f);
        CreateEmitter(source, material, "Dense vapor around fallen cargo",
            KeyRecoveryFuelRoute.StoragePosition + Vector3.up * .4f - source.position,
            32, 3, 4, 1.8f, 2.8f, -.06f, .65f, .58f, new Vector3(4.2f, .3f, 4.2f));
        // Yard: dense by the broken pipe and fainter the further it has crept.
        CreateSpreadClouds(source, material, "Yard gas", yardGas);
        // Tower: the wind carries the split tank's leak west. It passes over the low barriers at head height,
        // leaving a clear pocket behind them, then settles and spreads across the tower yard.
        CreateEmitter(source, material, "Tank breach jet", TowerLeakPosition - source.position,
            46, .8f, 1.5f, .35f, 1.1f, -2.4f, .35f, .95f);
        CreateEmitter(source, material, "Wind over the barriers", new Vector3(149.7f, 1.95f, 97.2f) - source.position,
            52, 1.8f, 2.4f, .8f, 1.35f, -1.9f, 0, .72f, new Vector3(.5f, .3f, 8.4f), 0);
        CreateBurstCloud(source, material);
        CreateEmitter(source, material, "Vapor boiling over the tank", new Vector3(150.4f, 2f, 97.4f) - source.position,
            9, 3f, 4.5f, 1.2f, 2.4f, -.35f, .65f, .5f, new Vector3(1.2f, .5f, 3f), 0);
        // Head-high cloud filling exactly the section that has to be crossed crouched; the air below stays clear.
        CreateEmitter(source, material, "Crouch section cloud", new Vector3(StairGasCenter.x - .35f, 1.95f, StairGasCenter.z) - source.position,
            22, 1.2f, 1.7f, .4f, .7f, -.45f, .03f, .85f, new Vector3(1.2f, .25f, StairGasSize.z), 0);
        CreateOverWallFlow(source);
    }

    // Layers from the thick heart to the faint fringe, plus loose clouds lifting off the thicker parts.
    private void CreateSpreadClouds(Transform source, Material material, string name, KeyRecoveryGasField field)
    {
        var layers = new (float from, float to, float height, float rate, float alpha, float small, float large, float low, float high)[]
        {
            (.85f, 2, .6f, .2f, .72f, 1.8f, 3.1f, 0, .22f),
            (.55f, .85f, .55f, .17f, .52f, 2f, 3.3f, 0, .2f),
            (.3f, .55f, .5f, .15f, .32f, 1.7f, 2.9f, 0, .14f),
            (0, .3f, .45f, .12f, .17f, 1.5f, 2.6f, 0, .1f),
            (.85f, 2, 2.1f, .05f, .3f, 2.2f, 4f, .1f, .55f),
            (.45f, .85f, 1.7f, .035f, .22f, 1.8f, 3.2f, .05f, .5f),
        };
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            // The opening scene releases emitters nearest the leak first, so outer layers sit further off.
            var pivot = new Vector3(source.position.x + i * 3, layer.height, source.position.z);
            var surface = field.Surface(layer.from, layer.to, pivot, out int cells);
            if (!surface) continue;
            gasSurfaces.Add(surface);
            CreateCloudLayer(source, material, name + " layer " + i, pivot, surface, layer.rate * cells, layer.alpha,
                layer.small, layer.large, layer.low, layer.high);
        }
    }

    private void CreateCloudLayer(Transform source, Material material, string name, Vector3 pivot, Mesh surface, float rate,
        float alpha, float small, float large, float low, float high)
    {
        var go = new GameObject(name); go.transform.SetParent(source, false); go.transform.position = pivot;
        var ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main; main.loop = true; main.duration = 5; main.playOnAwake = false; main.startSpeed = 0;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(small, large);
        main.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(.42f, .62f, .04f, alpha), new Color(.72f, .85f, .15f, alpha));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.CeilToInt(rate * 6) + 10;
        var emission = ps.emission; emission.rateOverTime = rate;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Mesh; shape.mesh = surface;
        shape.meshShapeType = ParticleSystemMeshShapeType.Triangle; shape.rotation = Vector3.zero; shape.randomPositionAmount = .35f;
        var velocity = ps.velocityOverLifetime; velocity.enabled = true; velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-.22f, -.04f);
        velocity.y = new ParticleSystem.MinMaxCurve(low, high);
        velocity.z = new ParticleSystem.MinMaxCurve(-.08f, .08f);
        var noise = ps.noise; noise.enabled = true; noise.strength = .2f; noise.frequency = .4f; noise.scrollSpeed = .3f;
        var spin = ps.rotationOverLifetime; spin.enabled = true; spin.z = new ParticleSystem.MinMaxCurve(-.35f, .35f);
        var growth = ps.sizeOverLifetime; growth.enabled = true;
        growth.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, .65f, 1, 1.25f));
        var color = ps.colorOverLifetime; color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .2f), new GradientAlphaKey(.65f, .65f), new GradientAlphaKey(0, 1) });
        color.color = fade;
        var renderer = ps.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard; renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false; renderer.maxParticleSize = .65f;
        vapor.Add(ps); ps.Play();
    }

    // The cloud is drawn from the same shape that does the harm. Low puffs leave the foot of the wall clear.
    private void CreateBurstCloud(Transform source, Material material)
    {
        var layers = new (string name, float from, float to, float height, float rate, float alpha, float small, float large, bool low)[]
        {
            ("Burst heart", .95f, 2, .7f, .45f, .75f, 1.6f, 2.7f, true),
            ("Burst rim", .35f, .95f, .55f, .5f, .5f, 1.1f, 1.9f, true),
            ("Burst dome", .8f, 2, 2.5f, .16f, .35f, 2f, 3.4f, false),
        };
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            // The opening scene releases tower emitters nearest the leak first.
            var pivot = new Vector3(BurstCentre.x + i * .1f, layer.height, BurstCentre.y);
            var vertices = new List<Vector3>(); var triangles = new List<int>();
            const float cell = .5f;
            float area = 0;
            for (float x = BurstCentre.x - BurstRadius.x; x < 148.8f + 4; x += cell)
                for (float z = BurstCentre.y - BurstRadius.y; z < BurstCentre.y + BurstRadius.y; z += cell)
                {
                    var at = new Vector3(x + cell * .5f, 0, z + cell * .5f);
                    // Behind the barriers the cloud rises from the burst itself.
                    bool beyond = at.x >= 148.8f && Vector2.Distance(new Vector2(at.x, at.z), new Vector2(TowerLeakPosition.x, TowerLeakPosition.z)) < 3;
                    float strength = beyond ? 1 : BurstStrength(at);
                    if (strength < layer.from || strength >= layer.to || (layer.low && at.x > 145.6f && at.x < 148.8f)) continue;
                    var middle = at - new Vector3(pivot.x, 0, pivot.z);
                    int first = vertices.Count;
                    vertices.Add(middle + new Vector3(-cell, 0, -cell) * .5f); vertices.Add(middle + new Vector3(-cell, 0, cell) * .5f);
                    vertices.Add(middle + new Vector3(cell, 0, cell) * .5f); vertices.Add(middle + new Vector3(cell, 0, -cell) * .5f);
                    triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
                    area += cell * cell;
                }
            if (vertices.Count == 0) continue;
            var mesh = new Mesh { name = layer.name };
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            gasSurfaces.Add(mesh);
            CreateCloudLayer(source, material, layer.name, pivot, mesh, layer.rate * area, layer.alpha, layer.small, layer.large, 0, .2f);
        }
    }

    private void CreateEmitter(Transform source, Material material, string name, Vector3 offset,
        float rate, float minLife, float maxLife, float minSize, float maxSize, float drift, float rise, float alpha, Vector3 area = default,
        float driftZ = 0)
    {
        var go = new GameObject(name); go.transform.SetParent(source, false); go.transform.localPosition = offset;
        var ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main; main.loop = true; main.duration = 5; main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
        main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
        main.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
        main.startSpeed = 0;
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(.43f, .58f, .06f, alpha), new Color(.7f, .8f, .18f, alpha));
        main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 110;
        var emission = ps.emission; emission.rateOverTime = rate;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = minSize * .26f;
        if (area.sqrMagnitude > 0) { shape.shapeType = ParticleSystemShapeType.Box; shape.scale = area; }
        var velocity = ps.velocityOverLifetime; velocity.enabled = true; velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(drift * 1.2f, drift * .8f);
        velocity.y = new ParticleSystem.MinMaxCurve(rise * .5f, rise * 1.5f);
        velocity.z = new ParticleSystem.MinMaxCurve(driftZ - .12f, driftZ + .12f);
        var noise = ps.noise; noise.enabled = true; noise.strength = .16f; noise.frequency = .45f; noise.scrollSpeed = .25f;
        var size = ps.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, .45f, 1, 1.8f));
        var color = ps.colorOverLifetime; color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(.8f, .15f), new GradientAlphaKey(.45f, .55f), new GradientAlphaKey(0, 1) });
        color.color = fade;
        var renderer = ps.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard; renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false; renderer.maxParticleSize = .65f;
        vapor.Add(ps); ps.Play();
    }

    // Glowing collars travel along the pipe, so it is plain which breaks the valve feeds.
    private void CreateFlow(Transform stageRoot)
    {
        var glow = Glow(new Color(.55f, 1f, .15f));
        var root = new GameObject("Gas flow indicators").transform; root.SetParent(stageRoot, false);
        foreach (var (path, list) in new[] { (SupplyPath, supplyFlow), (LinePath, lineFlow) })
            for (int i = 0; i < Mathf.FloorToInt(Length(path) / FlowSpacing); i++)
                list.Add(Part(root, "Gas flow collar", PrimitiveType.Cylinder, Vector3.zero, new Vector3(.55f, .16f, .55f), glow));
    }

    private static float Length(Vector3[] path)
    {
        float length = 0;
        for (int i = 1; i < path.Length; i++) length += Vector3.Distance(path[i - 1], path[i]);
        return length;
    }

    private static void Place(Transform item, Vector3[] path, float distance)
    {
        for (int i = 1; i < path.Length; i++)
        {
            float piece = Vector3.Distance(path[i - 1], path[i]);
            if (distance <= piece || i == path.Length - 1)
            {
                item.SetPositionAndRotation(Vector3.Lerp(path[i - 1], path[i], distance / piece),
                    Quaternion.FromToRotation(Vector3.up, path[i] - path[i - 1]));
                return;
            }
            distance -= piece;
        }
    }

    private void AnimateFlow()
    {
        float clock = KeyRecoveryCrashCutscene.Elapsed >= 0 ? Time.unscaledTime : Time.time;
        // Closing the valve empties the line from the valve outwards; the supply side stays under pressure.
        float drained = leakActive ? -1 : (Time.time - shutoffTime) * DrainSpeed;
        for (int i = 0; i < supplyFlow.Count; i++)
            if (supplyFlow[i]) Place(supplyFlow[i], SupplyPath, Mathf.Repeat(i * FlowSpacing + clock * FlowSpeed, supplyFlow.Count * FlowSpacing));
        for (int i = 0; i < lineFlow.Count; i++)
        {
            if (!lineFlow[i]) continue;
            float distance = Mathf.Repeat(i * FlowSpacing + clock * FlowSpeed, lineFlow.Count * FlowSpacing);
            Place(lineFlow[i], LinePath, distance);
            lineFlow[i].gameObject.SetActive(leakActive || distance > drained);
        }
    }

    // Marks a squad would really leave: chemical light sticks along the foot and top of the wall to crouch behind,
    // a few dropped at the edges of the section that must be crossed low, and one work lamp at the way in.
    private void CreateCoverGuides(Transform stageRoot, Material dark)
    {
        var root = new GameObject("Cover route guides").transform; root.SetParent(stageRoot, false);
        coverGuides = root.gameObject;
        // Blue-white, so the markers are never mistaken for the gas.
        var cool = Glow(new Color(.5f, .8f, 1f));
        var orange = Glow(new Color(1f, .5f, .14f));
        var random = new System.Random(3);
        float Next(float range) => ((float)random.NextDouble() - .5f) * range;
        void Stick(Vector3 at, float heading, Material glow)
        {
            var angle = new Vector3(90, heading, 0);
            Part(root, "Light stick", PrimitiveType.Cylinder, at, new Vector3(.035f, .085f, .035f), glow, angle);
            Part(root, "Light stick cap", PrimitiveType.Cylinder, at + Quaternion.Euler(angle) * new Vector3(0, .1f, 0),
                new Vector3(.042f, .018f, .042f), dark, angle);
        }
        for (float z = LaneWallStartZ + .5f; z < LaneWallEndZ; z += 2.05f)
        {
            Stick(new Vector3(LaneWallFaceX - .13f + Next(.08f), .04f, z + Next(.7f)), Next(70), cool);
            AddLight(root, new Vector3(LaneWallFaceX - .22f, .22f, z), new Color(.45f, .72f, 1f), 1.6f, .45f);
        }
        for (float z = LaneWallStartZ + 1.3f; z < LaneWallEndZ; z += 3.05f)
            Stick(new Vector3(LaneWallFaceX + .3f, .975f, z + Next(.5f)), Next(24), cool);
        float south = StairGasCenter.z - StairGasSize.z * .5f, north = StairGasCenter.z + StairGasSize.z * .5f;
        foreach (float z in new[] { south, north })
            for (int i = 0; i < 3; i++)
                Stick(new Vector3(StairGasCenter.x - .75f + i * .55f + Next(.2f), .04f, z + Next(.25f)), 90 + Next(80), orange);
        CreateWayArrows(root);
        CreateWorkLamp(root, dark);
    }

    // Distances from the nearest arrow at which the whole trail starts to show and is fully visible.
    private const float ArrowSeenFrom = 10, ArrowClearFrom = 6.5f, ArrowSpacing = 1.4f, ArrowHeight = .5f;
    // The light runs along the trail at this many arrows a second, with a short dark pause before it starts again.
    private const float ArrowRunSpeed = 6, ArrowTail = 2.5f, ArrowPause = 3;
    [SerializeField, HideInInspector] private List<Renderer> wayArrows = new List<Renderer>();
    private Mesh chevronMesh;

    // Thick see-through ^ blocks floating level over the way in, pointing toward the entrance.
    private void CreateWayArrows(Transform root)
    {
        chevronMesh = CreateChevron(.09f);
        var shared = SkillVfxFactory.GetAlphaMaterial(Texture2D.whiteTexture);
        for (int leg = 1; leg < WayIn.Length; leg++)
        {
            Vector3 along = (WayIn[leg] - WayIn[leg - 1]).normalized;
            float length = Vector3.Distance(WayIn[leg - 1], WayIn[leg]);
            for (float d = .5f; d < length; d += ArrowSpacing)
            {
                var material = new Material(shared) { name = "Way arrow" };
                if (material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)CullMode.Back);
                ownedMaterials.Add(material);
                var arrow = new GameObject("Way arrow").transform; arrow.SetParent(root, false);
                arrow.SetPositionAndRotation(WayIn[leg - 1] + along * d + Vector3.up * ArrowHeight,
                    Quaternion.LookRotation(new Vector3(along.x, 0, along.z)));
                arrow.gameObject.AddComponent<MeshFilter>().sharedMesh = chevronMesh;
                var renderer = arrow.gameObject.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false; renderer.enabled = false;
                wayArrows.Add(renderer);
            }
        }
    }

    // A chevron prism pointing along +Z. Darker sides give it depth although the material takes no scene light.
    private static Mesh CreateChevron(float thickness)
    {
        // Clockwise seen from above.
        var outline = new[] { new Vector2(0, .3f), new Vector2(.3f, -.04f), new Vector2(.3f, -.24f), new Vector2(0, .08f),
            new Vector2(-.3f, -.24f), new Vector2(-.3f, -.04f) };
        var vertices = new List<Vector3>(); var colours = new List<Color>(); var uvs = new List<Vector2>(); var triangles = new List<int>();
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, float shade)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0) (b, c) = (c, b);
            foreach (var corner in new[] { a, b, c })
            {
                triangles.Add(vertices.Count); vertices.Add(corner); uvs.Add(Vector2.zero);
                colours.Add(new Color(shade, shade, shade, 1));
            }
        }
        Vector3 Top(int i) => new Vector3(outline[i].x, thickness * .5f, outline[i].y);
        Vector3 Bottom(int i) => new Vector3(outline[i].x, -thickness * .5f, outline[i].y);
        foreach (var t in new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 3 }, new[] { 0, 3, 4 }, new[] { 0, 4, 5 } })
        {
            Face(Top(t[0]), Top(t[1]), Top(t[2]), Vector3.up, 1);
            Face(Bottom(t[0]), Bottom(t[1]), Bottom(t[2]), Vector3.down, .35f);
        }
        for (int i = 0; i < outline.Length; i++)
        {
            int next = (i + 1) % outline.Length;
            Vector3 edge = Top(next) - Top(i), outward = Vector3.Cross(edge, Vector3.up);
            Face(Top(i), Top(next), Bottom(next), outward, .55f);
            Face(Top(i), Bottom(next), Bottom(i), outward, .55f);
        }
        var mesh = new Mesh { name = "Way chevron" };
        mesh.SetVertices(vertices); mesh.SetColors(colours); mesh.SetUVs(0, uvs); mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        return mesh;
    }

    // The trail appears as the character comes near, and lights up arrow by arrow toward the entrance.
    private void UpdateWayArrows()
    {
        var current = AllySquadManager.Instance ? AllySquadManager.Instance.CurrentPlayer : null;
        float near = 0;
        if (leakActive && current && KeyRecoveryCrashCutscene.Elapsed < 0)
            foreach (var arrow in wayArrows)
                if (arrow) near = Mathf.Max(near, Mathf.InverseLerp(ArrowSeenFrom, ArrowClearFrom,
                    Vector3.Distance(current.transform.position + Vector3.up * ArrowHeight, arrow.transform.position)));
        float head = Mathf.Repeat(Time.time * ArrowRunSpeed, wayArrows.Count + ArrowPause);
        for (int i = 0; i < wayArrows.Count; i++)
        {
            var arrow = wayArrows[i];
            if (!arrow) continue;
            arrow.enabled = near > 0;
            if (!arrow.enabled) continue;
            float behind = head - i;
            float lit = behind >= 0 && behind < ArrowTail ? 1 - behind / ArrowTail : 0;
            var colour = Color.Lerp(new Color(.85f, .33f, .02f), new Color(1f, .68f, .18f), lit);
            colour.a = near * Mathf.Lerp(.24f, .85f, lit);
            var material = arrow.sharedMaterial;
            material.color = colour;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        }
    }

    // A yellow tripod floodlight, as left by whoever watched the entrance: it reads as a lamp from every side.
    private void CreateWorkLamp(Transform root, Material dark)
    {
        var foot = new Vector3(143.1f, 0, 91.9f);
        var paint = MakeMaterial(new Color(.8f, .55f, .05f), .1f, new Color(.07f, .045f, .003f));
        var head = foot + Vector3.up * 1.28f;
        var aim = Quaternion.LookRotation(new Vector3(146.9f, .2f, 94f) - head);
        for (int i = 0; i < 3; i++)
        {
            var spread = Quaternion.Euler(0, i * 120 + 20, 0) * new Vector3(.34f, 0, 0);
            Rod(root, "Lamp tripod leg", foot + spread, foot + Vector3.up * .55f, .035f, dark);
        }
        Rod(root, "Lamp mast", foot + Vector3.up * .5f, head + Vector3.down * .16f, .045f, dark);
        Vector3 forward = aim * Vector3.forward, side = aim * Vector3.right;
        // U bracket holding the drum.
        Rod(root, "Lamp bracket", head + Vector3.down * .17f - side * .17f, head + Vector3.down * .17f + side * .17f, .03f, dark);
        Rod(root, "Lamp bracket arm", head + Vector3.down * .17f - side * .17f, head - side * .16f, .03f, dark);
        Rod(root, "Lamp bracket arm", head + Vector3.down * .17f + side * .17f, head + side * .16f, .03f, dark);
        Rod(root, "Lamp casing", head - forward * .07f, head + forward * .07f, .3f, paint);
        Part(root, "Lamp rear cap", PrimitiveType.Sphere, head - forward * .07f, new Vector3(.26f, .26f, .16f), paint, aim.eulerAngles);
        Rod(root, "Lamp rear band", head - forward * .075f, head - forward * .055f, .315f, dark);
        Part(root, "Lamp switch box", PrimitiveType.Cube, head - forward * .16f + Vector3.down * .02f, new Vector3(.11f, .08f, .05f), dark, aim.eulerAngles);
        var plug = foot + new Vector3(-.3f, .015f, -.12f);
        Rod(root, "Lamp cable", head - forward * .17f + Vector3.down * .05f, foot + Vector3.up * .45f - forward * .06f, .016f, dark);
        Rod(root, "Lamp cable", foot + Vector3.up * .45f - forward * .06f, plug, .016f, dark);
        Rod(root, "Lamp cable", plug, plug + new Vector3(-.75f, 0, -.5f), .016f, dark);
        Rod(root, "Lamp front rim", head + forward * .065f, head + forward * .09f, .33f, dark);
        Rod(root, "Lamp glass", head + forward * .088f, head + forward * .097f, .27f, Glow(new Color(1f, .88f, .66f)));
        Rod(root, "Lamp handle", head + Vector3.up * .21f - side * .08f, head + Vector3.up * .21f + side * .08f, .025f, dark);
        var beam = new GameObject("Work lamp beam").AddComponent<Light>();
        beam.transform.SetParent(root, false); beam.transform.SetPositionAndRotation(head + forward * .15f, aim);
        beam.type = LightType.Spot; beam.color = new Color(1f, .82f, .58f); beam.range = 9; beam.spotAngle = 95; beam.innerSpotAngle = 45;
        beam.intensity = 9; beam.shadows = LightShadows.None;
    }

    private static void Rod(Transform parent, string name, Vector3 from, Vector3 to, float diameter, Material material) =>
        Part(parent, name, PrimitiveType.Cylinder, (from + to) * .5f, new Vector3(diameter, Vector3.Distance(from, to) * .5f, diameter),
            material, Quaternion.FromToRotation(Vector3.up, to - from).eulerAngles);

    // The picture itself sickens in the gas: green cast, drained colour, closing edges and split colour fringes.
    private void UpdateGasView()
    {
        var current = AllySquadManager.Instance ? AllySquadManager.Instance.CurrentPlayer : PlayerControlResolver.Resolve(null);
        float target = 0;
        if (leakActive && current && KeyRecoveryCrashCutscene.Elapsed < 0 && Time.timeScale > 0 &&
            current.TryGetComponent<PlayerHealth>(out var health) && !health.dead && !Sheltered(health))
        {
            Vector3 at = health.transform.position;
            target = GasStrength(at);
        }
        gasFeel = Mathf.MoveTowards(gasFeel, target, Time.unscaledDeltaTime * 3);
        if (!gasVolume)
        {
            if (gasFeel <= 0) return;
            // Kept as an asset so a build includes the shader variants these effects need.
            var profile = Resources.Load<VolumeProfile>("MissionProps/KeyRecoveryGasScreen");
            if (!profile) return;
            var go = new GameObject("Gas exposure view"); go.transform.SetParent(transform, false);
            gasVolume = go.AddComponent<Volume>(); gasVolume.isGlobal = true; gasVolume.priority = 90; gasVolume.sharedProfile = profile;
            var camera = Camera.main;
            if (camera) camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        }
        // Deadly gas pulses with laboured breathing.
        gasVolume.weight = gasFeel * (gasFeel > .5f ? .88f + .12f * Mathf.Sin(Time.time * 5) : 1);
    }

    // Each explanation appears the first time it applies and not again; the screen effect carries the state after that.
    private const float HintSeconds = 4;
    private readonly Dictionary<string, float> hintsSeen = new Dictionary<string, float>();

    // States plainly whether the character is hurting, safe behind the wall, or in the thin edge of the cloud.
    private void DrawExposure(PlayerHealth health, float scale)
    {
        if (!leakActive || !health || health.dead) return;
        Vector3 at = health.transform.position;
        bool sheltered = Sheltered(health), deadly = !sheltered && InVapor(at);
        Color tint = deadly ? new Color(.4f, .62f, 0f) : new Color(.55f, .62f, .08f);
        if (!vignette)
        {
            vignette = new Texture2D(128, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                {
                    float r = new Vector2((x - 63.5f) / 63.5f, (y - 63.5f) / 63.5f).magnitude;
                    vignette.SetPixel(x, y, new Color(1, 1, 1, Mathf.SmoothStep(0, 1, (r - .55f) / .7f)));
                }
            vignette.Apply();
        }
        if (gasFeel > 0)
        {
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            GUI.color = new Color(tint.r, tint.g, tint.b, .025f * gasFeel);
            GUI.DrawTexture(screen, Texture2D.whiteTexture);
            GUI.color = new Color(tint.r, tint.g, tint.b, .3f * gasFeel);
            GUI.DrawTexture(screen, vignette);
            GUI.color = Color.white;
        }
        if (!sheltered && !deadly) return;
        if (sheltered) tint = new Color(.35f, .85f, 1f);
        bool edge = deadly && GasStrength(at) < .5f;
        bool atWall = stairGas && stairGas.bounds.Contains(at + Vector3.up * .8f);
        bool tooThick = deadly && !atWall && GasStrength(at) >= ShelterLimit && health.TryGetComponent<CoverBehaviour>(out var hiding) && hiding.isCovering;
        string text = tooThick ? "☠ 가스가 너무 짙어 벽 뒤에서도 버틸 수 없습니다" : edge ? "옅은 독가스 · 벽의 가스 반대편에 웅크리면 피합니다" : deadly ? (atWall ? "☠ 벽 위로 넘어오는 가스를 마시는 중 · 벽에 붙어 웅크리세요" : "☠ 치명적 독가스 흡입 중 · 지금 벗어나세요")
            : "엄폐 중 · 벽이 바람을 막아 가스가 머리 위로 넘어갑니다";
        if (!hintsSeen.TryGetValue(text, out float since)) hintsSeen[text] = since = Time.time;
        if (Time.time - since > HintSeconds) return;
        float width = Mathf.Min(640 * scale, Screen.width - 24), height = 46 * scale;
        var style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = Mathf.RoundToInt(20 * scale) };
        style.normal.textColor = edge ? new Color(1f, .78f, .3f) : deadly ? new Color(1f, .42f, .32f) : Color.Lerp(tint, Color.white, .35f);
        GUI.Box(new Rect((Screen.width - width) / 2, Screen.height * .54f, width, height), text, style);
    }

    // Thin streaks carried by the wind: they hit the wall face, leap over it and come down beyond the sheltered strip.
    private void CreateOverWallFlow(Transform source)
    {
        var go = new GameObject("Wind streaks over the wall"); go.transform.SetParent(source, false);
        go.transform.position = new Vector3(149.15f, .75f, StairGasCenter.z);
        go.transform.rotation = Quaternion.identity;
        var ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main; main.loop = true; main.duration = 4; main.playOnAwake = false; main.startSpeed = 0;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.15f, 1.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(.07f, .14f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(.72f, .85f, .22f, .85f), new Color(.88f, .95f, .45f, .65f));
        main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 220;
        var emission = ps.emission; emission.rateOverTime = 95;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(.2f, .35f, StairGasSize.z + 1.2f);
        var velocity = ps.velocityOverLifetime; velocity.enabled = true; velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Constant(0, 1, -2.7f));
        // Steeply up the wall face, level above the crouched character, then settling.
        velocity.y = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 2.1f), new Keyframe(.4f, .55f),
            new Keyframe(.65f, -.15f), new Keyframe(1, -.8f)));
        velocity.z = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Constant(0, 1, 0));
        var color = ps.colorOverLifetime; color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .15f), new GradientAlphaKey(.8f, .7f), new GradientAlphaKey(0, 1) });
        color.color = fade;
        var material = new Material(SkillVfxFactory.GetAlphaMaterial(SkillVfxFactory.Kenney("circle_05")));
        material.name = "Wind streak"; ownedMaterials.Add(material);
        var renderer = ps.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Stretch; renderer.velocityScale = .16f; renderer.lengthScale = 1.5f;
        renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        vapor.Add(ps); ps.Play();
    }

    [SerializeField, HideInInspector] private Transform windsock;

    // Points downwind, away from the leak, so the direction the gas travels can be read at the entrance.
    private void CreateWindsock(Transform stageRoot, Material metal)
    {
        var root = new GameObject("Windsock").transform; root.SetParent(stageRoot, false);
        var foot = new Vector3(150f, 0, 90.6f);
        Part(root, "Windsock mast", PrimitiveType.Cylinder, foot + Vector3.up * 1.6f, new Vector3(.07f, 1.6f, .07f), metal);
        windsock = new GameObject("Windsock cloth").transform; windsock.SetParent(root, false); windsock.position = foot + Vector3.up * 3.1f;
        var orange = MakeMaterial(new Color(.4f, .17f, .05f));
        var white = MakeMaterial(new Color(.34f, .34f, .31f));
        for (int i = 0; i < 5; i++)
        {
            float width = Mathf.Lerp(.42f, .17f, i / 4f);
            Part(windsock, "Sock band", PrimitiveType.Cylinder, new Vector3(-.17f - i * .28f, -.012f * i * i, 0),
                new Vector3(width, .14f, width), i % 2 == 0 ? orange : white, new Vector3(0, 0, 90 + i * 3));
        }
    }

    private Material Glow(Color color)
    {
        var material = CreateGlowMaterial(color);
        ownedMaterials.Add(material);
        return material;
    }

    // A Resources material keeps the shader and its opaque variant in player builds.
    // Shader.Find alone worked in the editor but returned null in the built game.
    internal static Material CreateGlowMaterial(Color color)
    {
        var template = Resources.Load<Material>("MissionProps/KeyRecoveryGlow");
        if (!template)
            throw new System.InvalidOperationException("Missing Resources material: MissionProps/KeyRecoveryGlow");
        return new Material(template) { color = color };
    }

    private static void AddLight(Transform parent, Vector3 position, Color color, float range, float intensity)
    {
        var light = new GameObject("Guide light").AddComponent<Light>();
        light.transform.SetParent(parent, false); light.transform.position = position;
        light.type = LightType.Point; light.color = color; light.range = range; light.intensity = intensity; light.shadows = LightShadows.None;
    }

    private void CreateWarningBeacons(Transform root, Material dark, Material metal, Material yellow)
    {
        for (int i = 0; i < 2; i++)
        {
            var stand = new GameObject("Portable fuel hazard marker").transform;
            stand.SetParent(root, false); stand.position = new Vector3(i == 0 ? 131.5f : 139f, .02f, 58.6f);
            Part(stand, "Weighted base", PrimitiveType.Cube, new Vector3(0, .06f, 0), new Vector3(.5f, .12f, .45f), dark);
            Part(stand, "Marker post", PrimitiveType.Cylinder, new Vector3(0, .46f, 0), new Vector3(.07f, .4f, .07f), metal);
            Part(stand, "Warning sign", PrimitiveType.Cube, new Vector3(0, .68f, -.03f), new Vector3(.52f, .32f, .035f), yellow);
            Label(stand, "TOXIC GAS", new Vector3(0, .72f, -.052f), .032f, new Color(.035f, .035f, .03f));
            Label(stand, "SHUT OFF AT TOWER", new Vector3(0, .61f, -.052f), .02f, new Color(.035f, .035f, .03f));
            Part(stand, "Beacon housing", PrimitiveType.Cylinder, new Vector3(0, .92f, 0), new Vector3(.18f, .055f, .18f), dark);
            var lens = MakeMaterial(new Color(.42f, .18f, .025f), .05f, new Color(.65f, .2f, .015f)); warningLenses.Add(lens);
            var beacon = Part(stand, "Amber warning lens", PrimitiveType.Cylinder, new Vector3(0, 1.03f, 0), new Vector3(.12f, .065f, .12f), lens);
            var light = beacon.gameObject.AddComponent<Light>(); light.color = new Color(1, .4f, .08f);
            light.range = 2.8f; light.intensity = .35f; light.shadows = LightShadows.None; warningLights.Add(light);
        }
    }

    private void CreatePanel(Transform stageRoot, Material metal, Material dark, Material yellow, Material red)
    {
        var panel = new GameObject("Fuel shutoff control - watchtower platform").transform;
        panel.SetParent(stageRoot, false); panel.position = ControlPosition;
        Part(panel, "Bolted base plate", PrimitiveType.Cube, new Vector3(0, -.97f, 0), new Vector3(.64f, .07f, .48f), dark);
        Part(panel, "Pedestal", PrimitiveType.Cube, new Vector3(0, -.57f, .03f), new Vector3(.16f, .75f, .19f), metal);
        var cabinet = Part(panel, "Isolation control cabinet", PrimitiveType.Cube, Vector3.zero, new Vector3(.76f, .67f, .3f), metal);
        cabinet.gameObject.AddComponent<BoxCollider>();
        Part(panel, "Recessed faceplate", PrimitiveType.Cube, new Vector3(0, 0, -.16f), new Vector3(.69f, .59f, .025f), dark);
        Part(panel, "Equipment tag", PrimitiveType.Cube, new Vector3(0, .22f, -.18f), new Vector3(.61f, .09f, .012f), yellow);
        Label(panel, "GAS SUPPLY MAIN", new Vector3(0, .22f, -.191f), .04f, Color.black);
        Part(panel, "Status display", PrimitiveType.Cube, new Vector3(.13f, .025f, -.185f), new Vector3(.32f, .21f, .02f), MakeMaterial(new Color(.04f, .085f, .07f)));
        statusText = Label(panel, "LEAK\nCLOSE SUPPLY", new Vector3(.13f, .025f, -.201f), .024f, new Color(.78f, .88f, .73f));
        statusMaterial = MakeMaterial(new Color(.35f, .055f, .025f), .1f, new Color(.8f, .07f, .01f));
        Part(panel, "Status LED", PrimitiveType.Sphere, new Vector3(.29f, -.19f, -.19f), new Vector3(.055f, .055f, .025f), statusMaterial);
        var wheelObject = new GameObject("Isolation valve wheel"); wheel = wheelObject.transform;
        wheel.SetParent(panel, false); wheel.localPosition = new Vector3(-.2f, -.035f, -.24f);
        var ring = wheelObject.AddComponent<LineRenderer>(); ring.useWorldSpace = false; ring.loop = true;
        ring.sharedMaterial = red; ring.widthMultiplier = .025f; ring.positionCount = 48; ring.numCornerVertices = 2;
        for (int i = 0; i < 48; i++) { float angle = i * Mathf.PI * 2 / 48; ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0) * .13f); }
        for (int i = 0; i < 3; i++) Part(wheel, "Wheel spoke", PrimitiveType.Cube, Vector3.zero, new Vector3(.24f, .017f, .02f), red, new Vector3(0, 0, i * 60));
        Part(wheel, "Wheel hub", PrimitiveType.Cylinder, Vector3.zero, new Vector3(.055f, .035f, .055f), metal, new Vector3(90, 0, 0));
        Label(panel, "CENTRAL SUPPLY VALVE", new Vector3(0, -.25f, -.19f), .027f, new Color(.65f, .68f, .66f));
    }

    private Material MakeMaterial(Color color, float metallic = 0, Color emission = default)
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")); material.color = color;
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", .28f);
        if (emission.maxColorComponent > 0) { material.EnableKeyword("_EMISSION"); material.SetColor("_EmissionColor", emission); }
        ownedMaterials.Add(material); return material;
    }

    private static Transform Part(Transform parent, string name, PrimitiveType primitive, Vector3 position, Vector3 scale, Material material, Vector3 rotation = default)
    {
        var go = GameObject.CreatePrimitive(primitive); go.name = name; go.transform.SetParent(parent, false);
        go.transform.localPosition = position; go.transform.localScale = scale; go.transform.localRotation = Quaternion.Euler(rotation);
        var collider = go.GetComponent<Collider>(); if (collider) { collider.enabled = false; Destroy(collider); }
        go.GetComponent<Renderer>().sharedMaterial = material; return go.transform;
    }

    private static TextMesh Label(Transform parent, string value, Vector3 position, float size, Color color)
    {
        var go = new GameObject(value); go.transform.SetParent(parent, false); go.transform.localPosition = position;
        var text = go.AddComponent<TextMesh>(); text.text = value; text.fontSize = 64; text.characterSize = size * .28f;
        text.anchor = TextAnchor.MiddleCenter; text.alignment = TextAlignment.Center; text.color = color;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        go.GetComponent<MeshRenderer>().sharedMaterial = text.font.material; return text;
    }

    private void Update()
    {
        UpdateGasView();
        UpdateWayArrows();
        AnimateFlow();
        if (windsock) windsock.localRotation = Quaternion.Euler(0, Mathf.Sin(Time.time * 1.7f) * 6, Mathf.Sin(Time.time * 4.3f) * 3);
        float fade = leakActive ? 1 : 1 - Mathf.Clamp01((Time.time - shutoffTime) / 2);
        float pulse = Mathf.Pow(Mathf.Max(0, Mathf.Sin(Time.time * 4.2f)), 5);
        for (int i = 0; i < warningLights.Count; i++)
        {
            if (warningLights[i]) warningLights[i].intensity = (.04f + pulse * .5f) * fade;
            if (i < warningLenses.Count && warningLenses[i]) warningLenses[i].SetColor("_EmissionColor", new Color(.85f, .23f, .015f) * (.12f + pulse) * fade);
        }
        if (!leakActive && wheel) wheel.localRotation = Quaternion.Euler(0, 0, Mathf.SmoothStep(0, 110, (Time.time - shutoffTime) / .65f) - puzzle.CurrentAngle);
        var player = AllySquadManager.Instance ? AllySquadManager.Instance.CurrentPlayer : PlayerControlResolver.Resolve(null);
        if (!player) { ClosePuzzle(); return; }
        if (leakActive && !guidanceDiscovered && GameplayCursor.AllowsGameplayInput && Time.timeScale > 0 &&
            IsNearVapor(player.transform.position, 7.5f))
        {
            guidanceDiscovered = true;
            guidanceDiscoveredAt = Time.time;
        }
        var input = player.GetComponent<PlayerInput>();
        if (input != boundInput)
        {
            ClosePuzzle();
            boundInput = input;
            interactAction = input && input.actions != null ? input.actions.FindAction("Interact", false) : null;
        }
        bool downed = player.TryGetComponent<PlayerHealth>(out var health) && health.dead;
        if (!leakActive || downed || Time.timeScale <= 0 || !GameplayCursor.AllowsGameplayInput ||
            !InControlRange(player.transform.position))
        {
            ClosePuzzle();
            return;
        }
        bool pressed = interactAction != null && interactAction.WasPressedThisFrame();
        if (!calibrating)
        {
            if (pressed) OpenPuzzle();
        }
        else if (pressed) ClosePuzzle();
        else TurnValve(ReadTurnInput(), Time.deltaTime);
    }

    private void OpenPuzzle()
    {
        if (!boundInput || boundInput.actions == null) return;
        // Locked dials stay locked if the player steps back and returns.
        if (!puzzle.Started) puzzle.Reset(new System.Random());
        foreach (var name in SuspendedActions)
        {
            var action = boundInput.actions.FindAction(name, false);
            if (action == null || !action.enabled) continue;
            action.Disable();
            suspended.Add(action);
        }
        turnedSinceTick = 0;
        calibrating = true;
    }

    private void ClosePuzzle()
    {
        if (!calibrating) return;
        calibrating = false;
        foreach (var action in suspended) action.Enable();
        suspended.Clear();
    }

    /// <summary>-1 to 1, positive turns clockwise.</summary>
    private static float ReadTurnInput()
    {
        float turn = 0;
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) turn += 1;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) turn -= 1;
        }
        var pad = Gamepad.current;
        if (pad != null)
        {
            float stick = pad.leftStick.x.ReadValue();
            if (Mathf.Abs(stick) > .2f) turn += stick;
            if (pad.dpad.right.isPressed) turn += 1;
            if (pad.dpad.left.isPressed) turn -= 1;
        }
        return Mathf.Clamp(turn, -1, 1);
    }

    // The position is found by ear only: clicks climb and quicken near it, a chime marks it,
    // two rising chimes count the hold, and the ding confirms the lock.
    private void TurnValve(float turn, float deltaTime)
    {
        bool wasAligned = puzzle.Aligned;
        int pulseBefore = (int)(puzzle.HoldProgress * 3);
        var result = puzzle.Step(turn, deltaTime);
        if (wheel) wheel.localRotation = Quaternion.Euler(0, 0, -puzzle.CurrentAngle);

        if (result != KeyRecoveryValvePuzzle.Result.None)
        {
            if (!dingClip) dingClip = CreateTone("Valve ding", 1318.5f, .9f, 5);
            bool done = result == KeyRecoveryValvePuzzle.Result.Completed;
            PlayPuzzleSound(ref chimeAudio, dingClip, .85f, done ? 1.5f : 1 + .12f * (puzzle.LockedCount - 1));
            turnedSinceTick = 0;
            if (done)
            {
                ClosePuzzle();
                ShutOffLeak();
            }
            return;
        }
        if (puzzle.Aligned)
        {
            int pulse = (int)(puzzle.HoldProgress * 3);
            if (wasAligned && pulse <= pulseBefore) return;
            if (!zoneClip) zoneClip = CreateTone("Valve in place", 880, .22f, 16);
            PlayPuzzleSound(ref chimeAudio, zoneClip, .7f, 1 + .18f * pulse);
            return;
        }
        float closeness = 1 - puzzle.Offset / 180;
        closeness *= closeness;
        turnedSinceTick += Mathf.Abs(turn) * KeyRecoveryValvePuzzle.DegreesPerSecond * deltaTime;
        if (turnedSinceTick < Mathf.Lerp(20, 5, closeness)) return;
        turnedSinceTick = 0;
        if (!tickClip) tickClip = CreateTone("Valve tick", 420, .035f, 90);
        PlayPuzzleSound(ref clickAudio, tickClip, Mathf.Lerp(.2f, .6f, closeness), Mathf.Lerp(.65f, 2.1f, closeness));
    }

    private void PlayPuzzleSound(ref AudioSource source, AudioClip clip, float volume, float pitch)
    {
        if (!source)
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
        }
        source.outputAudioMixerGroup = SkillSfx.MixerGroup;
        source.pitch = pitch;
        source.PlayOneShot(clip, volume);
    }

    // A struck-bell tone: fundamental plus an octave, with exponential decay.
    private static AudioClip CreateTone(string name, float frequency, float seconds, float decay)
    {
        const int rate = 44100;
        var samples = new float[Mathf.CeilToInt(rate * seconds)];
        for (int i = 0; i < samples.Length; i++)
        {
            float t = i / (float)rate;
            float envelope = Mathf.Exp(-t * decay) * Mathf.Clamp01(t * 600);
            samples[i] = envelope * (.6f * Mathf.Sin(2 * Mathf.PI * frequency * t) + .25f * Mathf.Sin(4 * Mathf.PI * frequency * t));
        }
        var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private static bool InControlRange(Vector3 player)
    {
        return Mathf.Abs(player.y - 9.44f) < .65f &&
            Vector2.Distance(new Vector2(player.x, player.z), new Vector2(ControlPosition.x, ControlPosition.z)) < 1.8f;
    }

    /// <summary>0 outside the deadly gas, small at its fringe, 1 deep inside. The narrow stair lane is full strength throughout.</summary>
    public float GasStrength(Vector3 position)
    {
        if (!leakActive) return 0;
        if (stairGas && stairGas.bounds.Contains(position + Vector3.up * .8f)) return 1;
        return Mathf.Max(BurstStrength(position), yardGas != null ? yardGas.Strength(position) : 0);
    }

    // 1 through most of the cloud, thinning over its outer quarter.
    private static float BurstStrength(Vector3 position)
    {
        if (position.y > 1.8f || position.y < -1.8f) return 0;
        float x = (position.x - BurstCentre.x) / BurstRadius.x, z = (position.z - BurstCentre.y) / BurstRadius.y;
        float reach = (1 - Mathf.Sqrt(x * x + z * z)) / .25f;
        return reach <= 0 ? 0 : Mathf.Lerp(.2f, 1, reach);
    }

    public bool InVapor(Vector3 position) => GasStrength(position) > 0;

    // Gas thinner than this passes over a wall; thicker gas fills the space behind it too.
    public const float ShelterLimit = .5f;
    private const float ShelterReach = 1.6f;
    private readonly RaycastHit[] shelterHits = new RaycastHit[12];

    /// <summary>
    /// One rule everywhere: in thin gas, taking cover on the far side of a wall from the leak keeps the head out of it.
    /// By the broken pipe the gas is too thick for any wall.
    /// </summary>
    public bool Sheltered(PlayerHealth player)
    {
        if (!leakActive || !player.TryGetComponent<CoverBehaviour>(out var cover) || !cover.isCovering) return false;
        Vector3 position = player.transform.position;
        if (stairGas && stairGas.bounds.Contains(position + Vector3.up * .8f)) return ShelteredOnTowerApproach(player);
        float yard = yardGas != null ? yardGas.Strength(position) : 0;
        if (yard <= 0 || yard >= ShelterLimit) return false;
        // The yard gas creeps out from the pipe.
        Vector3 upwind = SourcePosition - position;
        upwind.y = 0;
        int count = Physics.RaycastNonAlloc(position + Vector3.up * .5f, upwind.normalized, shelterHits, ShelterReach,
            ~LayerMask.GetMask("Ignore Raycast"), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!shelterHits[i].collider.GetComponentInParent<HealthManager>()) return true;
        return false;
    }

    /// <summary>The barriers along the stair lane: the way past the second break.</summary>
    public bool ShelteredOnTowerApproach(PlayerHealth player)
    {
        Vector3 position = player.transform.position;
        if (!stairGas || !stairGas.bounds.Contains(position + Vector3.up * .8f)) return false;
        if (position.x < LaneWallFaceX - LaneWallReach || position.z < LaneWallStartZ || position.z > LaneWallEndZ) return false;
        return player.TryGetComponent<CoverBehaviour>(out var cover) && cover.isCovering;
    }

    private bool IsNearVapor(Vector3 position, float distance)
    {
        if (!leakActive) return false;
        Vector3 torso = position + Vector3.up * .9f;
        if (stairGas && (stairGas.ClosestPoint(torso) - torso).sqrMagnitude <= distance * distance) return true;
        if (position.y < 2.5f && Vector2.Distance(new Vector2(position.x, position.z), BurstCentre) <= BurstRadius.x + distance) return true;
        return position.y < 2.5f && yardGas != null && yardGas.Near(position, distance);
    }

    private void ShutOffLeak()
    {
        if (!leakActive) return;
        leakActive = false; shutoffTime = Time.time;
        foreach (var volume in leakVolumes) if (volume) volume.enabled = false;
        foreach (var ps in vapor) if (ps) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (statusMaterial) { statusMaterial.color = new Color(.06f, .2f, .08f); statusMaterial.SetColor("_EmissionColor", new Color(.1f, .65f, .16f)); }
        if (statusText) statusText.text = "LINE ISOLATED\nVALVE CLOSED";
        if (coverGuides) coverGuides.SetActive(false);
    }

    private void OnGUI()
    {
        var player = AllySquadManager.Instance ? AllySquadManager.Instance.CurrentPlayer : PlayerControlResolver.Resolve(null);
        if (!player || !GameplayCursor.AllowsGameplayInput || Time.timeScale <= 0) return;
        // The dial panel replaces the objective marker while it is open.
        if (calibrating)
        {
            DrawDials();
            return;
        }
        DrawExposure(player.GetComponent<PlayerHealth>(), Mathf.Clamp(Screen.height / 1080f, .65f, 1.5f));
        DrawGuidance(player.transform.position);
        if (!leakActive || !InControlRange(player.transform.position)) return;
        if (promptStyle == null) promptStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
        float width = Mathf.Min(600, Screen.width - 24);
        promptStyle.fontSize = Mathf.Clamp(Screen.height / 48, 13, 20);
        GUI.Box(new Rect((Screen.width - width) / 2, Screen.height * .74f, width, 54), $"[{InteractKey()}] 밸브 제어반 점검", promptStyle);
    }

    private string InteractKey() => interactAction != null
        ? interactAction.GetBindingDisplayString(options: InputBinding.DisplayStringOptions.DontIncludeInteractions) : "F";

    private void DrawDials()
    {
        float unit = 1.3f * Mathf.Clamp(Mathf.Min(Screen.width / 1920f, Screen.height / 1080f), .5f, 1.5f);
        if (dialTitleStyle == null)
        {
            dialTitleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            dialStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            dialTitleStyle.normal.textColor = dialStyle.normal.textColor = Color.white;
        }
        if (!hubTexture) CreateDialTextures();
        dialTitleStyle.fontSize = Mathf.RoundToInt(22 * unit);
        dialStyle.fontSize = Mathf.RoundToInt(15 * unit);
        var panel = new Rect(Screen.width * .5f - 340 * unit, Screen.height * .5f - 270 * unit, 680 * unit, 540 * unit);
        Vector2 center = new Vector2(panel.x + 340 * unit, panel.y + 260 * unit);
        Fill(panel, new Color(.04f, .045f, .05f, .92f));
        GUI.Label(new Rect(panel.x, panel.y + 12 * unit, panel.width, 36 * unit),
            $"독가스 공급 차단 밸브  {puzzle.LockedCount} / {KeyRecoveryValvePuzzle.DialCount}", dialTitleStyle);
        Fill(new Rect(panel.x + 24 * unit, panel.y + 54 * unit, panel.width - 48 * unit, 2), Color.white);

        // Each ring has its own colour state: green is the one being turned.
        for (int i = 0; i < KeyRecoveryValvePuzzle.DialCount; i++)
        {
            GUI.color = i < puzzle.LockedCount ? LockedColor : i == puzzle.LockedCount ? ActiveColor : WaitingColor;
            float outer = (RingRadius[i] + RingWidth * .5f) * unit;
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(puzzle.Angle(i), center);
            GUI.DrawTexture(new Rect(center.x - outer, center.y - outer, outer * 2, outer * 2), ringTextures[i]);
            GUI.matrix = matrix;
        }
        GUI.color = Color.white;
        GUI.color = puzzle.Completed ? new Color(.35f, 1f, .45f) : new Color(.38f, .4f, .42f);
        GUI.DrawTexture(new Rect(center.x - HubRadius * unit, center.y - HubRadius * unit, HubRadius * 2 * unit, HubRadius * 2 * unit), hubTexture);
        GUI.color = Color.white;

        string ring = puzzle.LockedCount == 0 ? "바깥 원" : puzzle.LockedCount == 1 ? "가운데 원" : "안쪽 원";
        GUI.Label(new Rect(panel.x, panel.y + 462 * unit, panel.width, 22 * unit), $"{ring} 조정 중", dialStyle);
        GUI.Label(new Rect(panel.x, panel.y + 496 * unit, panel.width, 24 * unit),
            $"A / D · 좌 스틱으로 돌리며 소리를 듣고, 맞는 곳에서 멈추세요    [{InteractKey()}] 나가기", dialStyle);
    }

    private static void Fill(Rect rect, Color color)
    {
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    private void CreateDialTextures()
    {
        for (int i = 0; i < ringTextures.Length; i++)
        {
            float radius = RingRadius[i], outer = radius + RingWidth * .5f;
            float halfGap = RingGap[i] / radius * .5f;
            ringTextures[i] = CreateShape(512, (x, y, middle) =>
            {
                float scale = middle / outer, distance = Mathf.Sqrt(x * x + y * y);
                float band = Mathf.Clamp01(middle - distance + .5f) * Mathf.Clamp01(distance - (radius - RingWidth * .5f) * scale + .5f);
                // The opening is centred straight up; rotating the texture moves it clockwise.
                float fromGap = (Mathf.Abs(Mathf.Atan2(x, y)) - halfGap) * distance;
                return band * Mathf.Clamp01(fromGap + .5f);
            });
        }
        hubTexture = CreateShape(64, (x, y, middle) => Mathf.Clamp01(middle - Mathf.Sqrt(x * x + y * y) + .5f));
    }

    // White texture whose alpha comes from coverage(x, y, halfSize), measured from the centre with y up.
    private static Texture2D CreateShape(int size, System.Func<float, float, float, float> coverage)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        float middle = (size - 1) * .5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(coverage(x - middle, y - middle, middle) * 255));
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    private void DrawGuidance(Vector3 player)
    {
        float scale = Mathf.Clamp(Screen.height / 1080f, .65f, 1.5f);
        if (guidanceStyle == null)
        {
            guidanceStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            valveMarkerStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
        }
        guidanceStyle.fontSize = Mathf.RoundToInt(18 * scale);
        valveMarkerStyle.fontSize = Mathf.RoundToInt(17 * scale);
        guidanceStyle.normal.textColor = leakActive ? new Color(1f, .83f, .43f) : new Color(.65f, 1f, .72f);
        valveMarkerStyle.normal.textColor = new Color(1f, .83f, .43f);

        if (!leakActive)
        {
            float elapsed = Time.time - shutoffTime;
            if (elapsed < 7)
                GuidanceBanner(elapsed < 4.5f
                    ? "가스 공급 차단 완료 · 남은 가스가 걷히고 있습니다."
                    : "통로가 안전해졌습니다. 추락 지점의 상자를 회수하세요.", scale);
            return;
        }
        if (!guidanceDiscovered) return;
        if (Time.time - guidanceDiscoveredAt < 8)
            GuidanceBanner("추락한 헬기에 독가스 공급관이 파손됐습니다. 옅은 가스는 벽 뒤에 웅크려 피할 수 있지만, 짙은 가스는 버틸 수 없습니다.\n계단 입구 방호벽에 엄폐해 감시탑에 올라 중앙 밸브를 잠근 뒤 키를 회수하세요.", scale);

        var camera = Camera.main;
        if (!camera) return;
        Vector3 screen = camera.WorldToScreenPoint(ControlPosition + Vector3.up * .5f);
        Vector2 point = new Vector2(screen.x, Screen.height - screen.y);
        Vector2 center = new Vector2(Screen.width * .5f, Screen.height * .5f);
        Vector2 direction = point - center;
        if (screen.z < 0) { direction = -direction; point = center + direction; }
        float width = Mathf.Min(230 * scale, Screen.width - 24), height = 64 * scale;
        float left = width / 2 + 12, right = Screen.width - width / 2 - 12;
        float top = 80 * scale, bottom = Mathf.Min(Screen.height - 190 * scale, Screen.height * .65f - height);
        bool offscreen = screen.z <= 0 || point.x < left || point.x > right || point.y < top || point.y > bottom;
        if (offscreen)
        {
            if (direction.sqrMagnitude < .001f) direction = Vector2.down;
            float xDistance = direction.x > 0 ? right - center.x : center.x - left;
            float yDistance = direction.y > 0 ? bottom - center.y : center.y - top;
            float factor = Mathf.Min(xDistance / Mathf.Max(.001f, Mathf.Abs(direction.x)), yDistance / Mathf.Max(.001f, Mathf.Abs(direction.y)));
            point = center + direction * factor;
        }
        point.x = Mathf.Clamp(point.x, left, right); point.y = Mathf.Clamp(point.y, top, bottom);
        string arrow = "▼";
        if (offscreen) arrow = Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
            ? (direction.x > 0 ? "→" : "←") : (direction.y > 0 ? "↓" : "↑");
        float distance = Vector3.Distance(player, ControlPosition);
        bool belowTower = Vector2.Distance(new Vector2(player.x, player.z), new Vector2(ControlPosition.x, ControlPosition.z)) < 8 && player.y < 8;
        string destination = belowTower ? "감시탑 계단을 올라가세요" : "감시탑 상층 · 차단 밸브";
        GUI.Box(new Rect(point.x - width / 2, point.y - height / 2, width, height),
            $"{arrow}  {destination}\n{Mathf.CeilToInt(distance)}m", valveMarkerStyle);
    }

    private void GuidanceBanner(string text, float scale)
    {
        float width = Mathf.Min(670 * scale, Screen.width - 28);
        float height = guidanceStyle.CalcHeight(new GUIContent(text), width) + 14 * scale;
        GUI.Box(new Rect((Screen.width - width) / 2, Screen.height * .65f, width, height), text, guidanceStyle);
    }

    private void OnDisable() => ClosePuzzle();

    private void OnDestroy()
    {
        ClosePuzzle();
        if (dingClip) Destroy(dingClip);
        if (tickClip) Destroy(tickClip);
        if (zoneClip) Destroy(zoneClip);
        foreach (var texture in ringTextures) if (texture) Destroy(texture);
        if (hubTexture) Destroy(hubTexture);
        if (vignette) Destroy(vignette);
        if (chevronMesh) Destroy(chevronMesh);
        foreach (var surface in gasSurfaces) if (surface) Destroy(surface);
        foreach (var material in ownedMaterials) if (material) Destroy(material);
    }
}

/// <summary>
/// Three nested rings aligned outer to inner, each to its own hidden position: turn there and wait until it locks.
/// Plain state with no scene dependencies.
/// </summary>
public sealed class KeyRecoveryValvePuzzle
{
    public enum Result { None, Locked, Completed }

    public const int DialCount = 3;
    public const float DegreesPerSecond = 90f;
    public const float ToleranceDegrees = 12f;
    public const float HoldSeconds = 1.2f;
    // Pushes lighter than this count as resting, so stick drift does not block the lock.
    private const float RestingInput = .25f;
    private const float MinimumStartOffset = 90f;
    // Positions sit about a third of a turn apart, varied by up to this much.
    private const float TargetJitter = 25f;

    private readonly float[] angles = new float[DialCount];
    private readonly float[] targets = new float[DialCount];
    private float held;

    public bool Started { get; private set; }
    public int LockedCount { get; private set; }
    public bool Completed => LockedCount == DialCount;
    public float Angle(int dial) => angles[dial];
    public float Target(int dial) => targets[dial];
    /// <summary>Degrees between the active ring and its hidden position, 0 to 180.</summary>
    public float Offset => Started && !Completed ? Distance(angles[LockedCount], targets[LockedCount]) : 0;
    /// <summary>0 to 1 while the active ring rests on its marker.</summary>
    public float HoldProgress => Completed ? 0 : System.Math.Min(1, held / HoldSeconds);
    public float CurrentAngle => angles[System.Math.Min(LockedCount, DialCount - 1)];
    public bool Aligned => Started && !Completed && Offset <= ToleranceDegrees;

    public void Reset(System.Random random)
    {
        // Different marker for every ring, in a random order around the dial.
        double first = random.NextDouble() * 360;
        int turn = random.Next(2) == 0 ? 1 : -1;
        for (int i = 0; i < DialCount; i++)
        {
            float jitter = (float)(random.NextDouble() * 2 - 1) * TargetJitter;
            targets[i] = Wrap((float)first + turn * i * 360f / DialCount + jitter);
            // Each opening starts well away from its own marker, on either side.
            angles[i] = Wrap(targets[i] + MinimumStartOffset + (float)(random.NextDouble() * (360 - 2 * MinimumStartOffset)));
        }
        LockedCount = 0;
        held = 0;
        Started = true;
    }

    /// <param name="turn">-1 to 1, positive turns clockwise.</param>
    public Result Step(float turn, float deltaTime)
    {
        if (!Started || Completed || deltaTime <= 0) return Result.None;
        bool resting = System.Math.Abs(turn) < RestingInput;
        if (!resting)
            angles[LockedCount] = Wrap(angles[LockedCount] + System.Math.Max(-1, System.Math.Min(1, turn)) * DegreesPerSecond * deltaTime);
        // Sweeping past is not enough: the needle has to rest inside the window.
        held = resting && Aligned ? held + deltaTime : 0;
        if (held < HoldSeconds) return Result.None;
        angles[LockedCount] = targets[LockedCount];
        LockedCount++;
        held = 0;
        return Completed ? Result.Completed : Result.Locked;
    }

    private static float Wrap(float angle) => (angle % 360 + 360) % 360;

    private static float Distance(float a, float b)
    {
        float difference = System.Math.Abs(Wrap(a) - Wrap(b));
        return System.Math.Min(difference, 360 - difference);
    }
}
