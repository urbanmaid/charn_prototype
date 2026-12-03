using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Applies night lighting to the stage when night mode is switched on in the stage selection menu.</summary>
[DisallowMultipleComponent]
public sealed class StageTimeOfDay : MonoBehaviour
{
    private const string NightModeKey = "Charm.StageTimeOfDay.NightMode";

    /// <summary>The player's choice, kept between sessions. Off until switched on; read when a stage starts.</summary>
    public static bool NightModeEnabled
    {
        get => PlayerPrefs.GetInt(NightModeKey, 0) != 0;
        set
        {
            PlayerPrefs.SetInt(NightModeKey, value ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    private readonly List<LightState> lights = new List<LightState>();
    private Material originalSky, runtimeSky;
    private AmbientMode ambientMode;
    private Color ambientSky, ambientEquator, ambientGround, ambientLight, fogColor;
    private float ambientIntensity, reflectionIntensity;
    private bool applied;
    private float nextSquadLightRefresh;
    private readonly List<SquadWaistLight> squadLights = new List<SquadWaistLight>();

    public bool NightLightingActive => applied && isActiveAndEnabled;

    private void Update()
    {
        if (!applied || Time.unscaledTime < nextSquadLightRefresh) return;
        nextSquadLightRefresh = Time.unscaledTime + .75f;
        // Include inactive slots so later joins and persona swaps keep their own light.
        foreach (var player in FindObjectsByType<BasicBehaviour>(FindObjectsInactive.Include))
            AttachWaistLight(player.gameObject);
        foreach (var ally in FindObjectsByType<AllyStateController>(FindObjectsInactive.Include))
            AttachWaistLight(ally.gameObject);
    }

    private void AttachWaistLight(GameObject actor)
    {
        if (actor.scene != gameObject.scene) return;
        if (!actor.TryGetComponent<SquadWaistLight>(out var lamp))
            lamp = actor.AddComponent<SquadWaistLight>();
        lamp.SetOwner(this);
        if (!squadLights.Contains(lamp)) squadLights.Add(lamp);
    }

    private struct LightState
    {
        public Light light;
        public Color color;
        public float intensity;
        public Quaternion rotation;
    }

    private void Start()
    {
        if (!NightModeEnabled) return; // Day uses the authored stage lighting unchanged.

        originalSky = RenderSettings.skybox;
        ambientMode = RenderSettings.ambientMode;
        ambientSky = RenderSettings.ambientSkyColor;
        ambientEquator = RenderSettings.ambientEquatorColor;
        ambientGround = RenderSettings.ambientGroundColor;
        ambientLight = RenderSettings.ambientLight;
        ambientIntensity = RenderSettings.ambientIntensity;
        reflectionIntensity = RenderSettings.reflectionIntensity;
        fogColor = RenderSettings.fogColor;
        applied = true;

        foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (light.gameObject.scene != gameObject.scene || light.type != LightType.Directional) continue;
            lights.Add(new LightState { light = light, color = light.color,
                intensity = light.intensity, rotation = light.transform.rotation });
            light.color = new Color(.48f, .62f, 1f);
            light.intensity = .22f;
            light.transform.rotation = Quaternion.Euler(35f, -40f, 0f);
        }

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.09f, .13f, .24f);
        RenderSettings.ambientEquatorColor = new Color(.055f, .075f, .12f);
        RenderSettings.ambientGroundColor = new Color(.025f, .03f, .05f);
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.reflectionIntensity = .2f;
        RenderSettings.fogColor = new Color(.035f, .05f, .09f);
        if (originalSky)
        {
            runtimeSky = new Material(originalSky);
            if (runtimeSky.HasProperty("_Exposure")) runtimeSky.SetFloat("_Exposure", .12f);
            if (runtimeSky.HasProperty("_Tint")) runtimeSky.SetColor("_Tint", new Color(.12f, .18f, .32f));
            if (runtimeSky.HasProperty("_SkyTint")) runtimeSky.SetColor("_SkyTint", new Color(.015f, .025f, .07f));
            if (runtimeSky.HasProperty("_GroundColor")) runtimeSky.SetColor("_GroundColor", new Color(.015f, .02f, .035f));
            if (runtimeSky.HasProperty("_SunDisk")) runtimeSky.SetFloat("_SunDisk", 0f);
            RenderSettings.skybox = runtimeSky;
        }
        DynamicGI.UpdateEnvironment();
    }

    private void OnDestroy()
    {
        foreach (var lamp in squadLights)
            if (lamp && lamp.IsOwnedBy(this)) Destroy(lamp);
        if (!applied) return;
        foreach (var state in lights)
        {
            if (!state.light) continue;
            state.light.color = state.color;
            state.light.intensity = state.intensity;
            state.light.transform.rotation = state.rotation;
        }
        RenderSettings.skybox = originalSky;
        RenderSettings.ambientMode = ambientMode;
        RenderSettings.ambientLight = ambientLight;
        RenderSettings.ambientSkyColor = ambientSky;
        RenderSettings.ambientEquatorColor = ambientEquator;
        RenderSettings.ambientGroundColor = ambientGround;
        RenderSettings.ambientIntensity = ambientIntensity;
        RenderSettings.reflectionIntensity = reflectionIntensity;
        RenderSettings.fogColor = fogColor;
        if (runtimeSky) Destroy(runtimeSky);
    }
}
