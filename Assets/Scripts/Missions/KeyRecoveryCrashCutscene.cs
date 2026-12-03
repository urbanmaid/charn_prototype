using System.Collections.Generic;
using Charm.Mechanism.Missions;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Opening scene of the key recovery stage. It first follows the toxic gas line from the valve on the tower to the yard,
/// then a formation of three fleeing helicopters is shot down and scatters the recovery boxes, two from each; the
/// camera stays with the leader, which falls onto the supply pipe in the yard and tears it open;
/// the gas escapes from the broken network, which is why shutting the central valve stops it.
/// It runs once per save slot with the game clock stopped; holding Esc (or the pad's Start) skips it.
/// </summary>
[DisallowMultipleComponent]
public sealed class KeyRecoveryCrashCutscene : MonoBehaviour
{
    // Story times are measured from the end of the opening look at the network.
    private const float Intro = 1.8f, LaunchTime = 1.35f, HitTime = 2.2f, ChainTime = 2.65f, BoxTime = 3f, BoxFlight = 2.6f,
        FallStart = 3.4f, ScatterEnd = 3.9f, PopTime = 4.4f, CrashShot = 4.7f, ContactTime = 6f, ImpactTime = 6.35f,
        BladeShot = 8.8f, BladeFlight = 9f, BladeImpact = 9.35f, SpreadShot = 10.9f, ValveShot = 12.3f, Length = 14.8f;
    // The missile comes out of the sky from behind the fleeing aircraft.
    private static readonly Vector3 MissileStart = new Vector3(22, 42, -19), MissileCurve = new Vector3(78, 29, 1);
    // Formation speed in metres per second, and the pull on falling cargo (gentler than gravity, so it can be followed).
    private const float Cruise = 23f, CargoFall = 17f;
    // The leader's last metres: in from above the containers, into the drop pipe, then down beside it.
    private static readonly Vector3 PipeContact = new Vector3(138.3f, 1.7f, 45f),
        WreckRest = new Vector3(136.6f, .3f, 45.9f);
    private static readonly Vector3 FlightStart = new Vector3(74.5f, 36, -.7f), HitPoint = new Vector3(118, 33, 24),
        FallControl = new Vector3(144, 31, 41), ImpactPoint = new Vector3(136.6f, 1.2f, 45.9f), TankPoint = new Vector3(150.75f, 1.5f, 97.2f),
        BladeStart = new Vector3(138f, 9f, 94f), ValvePoint = new Vector3(141.25f, 10.45f, 107.65f);

    /// <summary>Seconds into the scene; negative while nothing is playing.</summary>
    public static float Elapsed { get; private set; } = -1;
    /// <summary>True while the scene owns the Esc key, so the pause menu must leave it alone.</summary>
    public static bool BlocksPause => inputOwner != null;
    private const float SkipHold = 1.4f;
    private float skipProgress;
    private Texture2D skipRing;
    private static KeyRecoveryCrashCutscene inputOwner;
    private string saveId;
    private PauseUIController pause;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession() { inputOwner = null; Elapsed = -1; }

    private KeyRecoveryFuelControl control;
    private Camera view, gameCamera;
    private int gameCullingMask;
    private Transform heli, topRotor, tailRotor, blade, stage;
    private Transform bladeRest, missile;
    private ParticleSystem[] missileTrail;
    private Wingman[] wing;

    /// <summary>An escort flying beside the leader on the same heading, with its own missile and two boxes.</summary>
    private sealed class Wingman
    {
        public string[] cargo;
        public Vector3 offset;
        public float hitTime, yaw;
        public bool launched, struck;
        public int site;
        public float crashTime;
        public Vector3 struckAt;
        public Transform body, topRotor, tailRotor, missile;
        public ParticleSystem[] trails, missileTrail;
    }

    private static Vector3 Heading
    {
        get { Vector3 way = HitPoint - FlightStart; way.y = 0; return way.normalized; }
    }
    private Vector3 missileAim;
    private bool launched, chained, scattered;
    private readonly List<Box> boxes = new List<Box>();

    private sealed class Box
    {
        public Transform source, flying;
        public Wingman carrier;
        public string id;
        public Vector3 start, velocity, target, spin;
        public float launchTime, duration, side;
        public bool launched, landed;
        public ParticleSystem trail, glow;
        public readonly List<Renderer> hidden = new List<Renderer>();
    }
    private AudioSource rotorAudio, effectAudio;
    private AudioClip rotorClip, blastClip;
    private Light flash;
    private float flashPeak;
    private ParticleSystem[] trails;
    private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    private readonly List<Renderer> hiddenWreck = new List<Renderer>();
    private readonly List<Renderer> hiddenBlade = new List<Renderer>();
    private readonly List<(ParticleSystem system, float start)> pendingGas = new List<(ParticleSystem, float)>();
    private readonly List<Object> owned = new List<Object>();
    private float readySince = -1, waitingSince, blackAlpha = 1, shake, heliYaw;
    private int smoothFrames, beat;
    private bool playing;

    private void Awake()
    {
        control = GetComponent<KeyRecoveryFuelControl>();
        if (BlocksPause || !control || !control.LeakActive || !control.CrashSite) { Destroy(this); return; }
        if (StageSaveSession.HasSelection)
        {
            if (!StageSaveSession.TryReadSlot(out var slot, out string error))
            {
                Debug.LogWarning(error, this);
                Destroy(this);
                return;
            }
            if (slot.keyRecoveryIntroSeen) { Destroy(this); return; }
            saveId = slot.saveId;
        }
        // The opening black screen owns the same input as playback.
        inputOwner = this;
        pause = FindAnyObjectByType<PauseUIController>();
        stage = new GameObject("Crash cutscene").transform;
        stage.SetParent(transform, false);
        waitingSince = Time.unscaledTime;
    }

    private void Update()
    {
        if (inputOwner != this || !control) return;
        if (!playing) { WaitForStage(); return; }
        Time.timeScale = 0;
        // The gauge fills while the key stays down and drains when it is let go.
        bool holding = (Keyboard.current != null && Keyboard.current.escapeKey.isPressed) ||
            (Gamepad.current != null && Gamepad.current.startButton.isPressed);
        float held = Mathf.Min(Time.unscaledDeltaTime, .1f);
        skipProgress = Mathf.Clamp01(skipProgress + (holding ? held : -held * 2) / SkipHold);
        if (skipProgress >= 1) { Finish(); return; }
        // A stalled or unfocused frame must not eat part of the scene.
        float step = Application.isFocused || Application.runInBackground ? Mathf.Min(Time.unscaledDeltaTime, .05f) : 0;
        Elapsed += step;
        Animate(Elapsed - Intro, step);
        if (Elapsed >= Intro + Length) Finish();
    }

    // Starts behind a black screen once the stage is ready and frames arrive steadily.
    private void WaitForStage()
    {
        if (pause && pause.IsPaused) return;
        float waited = Time.unscaledTime - waitingSince;
        var initializer = FindAnyObjectByType<StageSceneInitializer>();
        if (!initializer || !initializer.IsStageInitialized) { if (waited > 30) Finish(); return; }
        var resume = FindAnyObjectByType<StageResumeCoordinator>();
        if (resume)
        {
            var state = resume.State;
            if (state == StageResumeCoordinator.RecoveryState.Restoring) { readySince = -1; return; }
            if (state != StageResumeCoordinator.RecoveryState.Playing &&
                state != StageResumeCoordinator.RecoveryState.Waiting) { Finish(); return; }
            if (state == StageResumeCoordinator.RecoveryState.Waiting && waited < 3) return;
        }
        if (readySince < 0) readySince = Time.unscaledTime;
        smoothFrames = Time.unscaledDeltaTime < .12f ? smoothFrames + 1 : 0;
        float settled = Time.unscaledTime - readySince;
        if ((settled > 1.5f && smoothFrames > 20) || settled > 10) Begin();
    }

    private void Begin()
    {
        gameCamera = Camera.main;
        var flying = Resources.Load<GameObject>("MissionProps/KeyRecoveryFlyingHeli");
        if (!gameCamera || !flying) { Finish(); return; }
        playing = true; Elapsed = 0;

        view = new GameObject("Cutscene camera").AddComponent<Camera>();
        view.transform.SetParent(stage, false);
        view.CopyFrom(gameCamera);
        view.depth = gameCamera.depth + 20; view.rect = new Rect(0, 0, 1, 1); view.farClipPlane = Mathf.Max(600, gameCamera.farClipPlane);
        view.GetUniversalAdditionalCameraData().renderPostProcessing =
            gameCamera.GetUniversalAdditionalCameraData().renderPostProcessing;
        gameCullingMask = gameCamera.cullingMask; gameCamera.cullingMask = 0;

        GameplayCursor.SetUIOpen(this, true);
        Time.timeScale = 0;
        foreach (var canvas in FindObjectsByType<Canvas>())
            if (canvas.enabled && canvas.isRootCanvas && canvas.renderMode != RenderMode.WorldSpace)
            {
                canvas.enabled = false; hiddenCanvases.Add(canvas);
            }

        foreach (var renderer in control.CrashSite.GetComponentsInChildren<Renderer>())
            if (renderer.enabled) { renderer.enabled = false; hiddenWreck.Add(renderer); }
        if (control.YardPlug) control.YardPlug.SetActive(true);
        if (control.BreakPlug) control.BreakPlug.SetActive(true);
        PrepareBoxes();
        bladeRest = control.TowerLane ? control.TowerLane.transform.Find("Thrown rotor blade") : null;
        if (bladeRest)
            foreach (var renderer in bladeRest.GetComponentsInChildren<Renderer>()) { renderer.enabled = false; hiddenBlade.Add(renderer); }
        PrepareGas();

        heli = Instantiate(flying, FlightStart, Quaternion.identity, stage).transform;
        foreach (var part in heli.GetComponentsInChildren<Transform>())
        {
            if (part.name == "Top_Rotor") topRotor = part;
            if (part.name == "Back_Rotor") tailRotor = part;
        }
        Vector3 forward = Heading, right = Vector3.Cross(Vector3.up, forward);
        wing = new[]
        {
            new Wingman { cargo = new[] { "key_goal_04", "key_goal_06" }, offset = -forward * 12 - right * 20 + Vector3.up * 1.5f,
                hitTime = HitTime - .25f, crashTime = 4.4f, site = 0 },
            new Wingman { cargo = new[] { "key_goal_02", "key_goal_03" }, offset = -forward * 16 + right * 20 + Vector3.down * 2f,
                hitTime = HitTime - .5f, crashTime = 4f, site = 1 },
        };
        foreach (var smoke in control.EscortSmoke) if (smoke) smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        foreach (var wreck in control.EscortWrecks) if (wreck) wreck.SetActive(false);
        foreach (var mate in wing)
        {
            mate.body = Instantiate(flying, FlightStart + mate.offset, Quaternion.identity, stage).transform;
            foreach (var part in mate.body.GetComponentsInChildren<Transform>())
            {
                if (part.name == "Top_Rotor") mate.topRotor = part;
                if (part.name == "Back_Rotor") mate.tailRotor = part;
            }
        }
        // Each box rides in an escort or, if neither carries it, in the leader.
        foreach (var box in boxes)
            foreach (var mate in wing)
                if (System.Array.IndexOf(mate.cargo, box.id) >= 0) box.carrier = mate;
        flash = new GameObject("Blast light").AddComponent<Light>();
        flash.transform.SetParent(stage, false); flash.type = LightType.Point; flash.color = new Color(1, .62f, .25f);
        flash.range = 45; flash.intensity = 0; flash.shadows = LightShadows.None;
        rotorClip = Noise("Rotor chop", 1.0f, (t, n) => n * Mathf.Pow(Mathf.Max(0, Mathf.Sin(2 * Mathf.PI * 11 * t)), 6) * .9f, .12f);
        blastClip = Noise("Blast", 1.8f, (t, n) => n * Mathf.Exp(-t * 2.6f) * Mathf.Clamp01(t * 200) +
            Mathf.Sin(2 * Mathf.PI * 46 * t) * Mathf.Exp(-t * 4) * .5f, .08f);
        rotorAudio = Speaker(); rotorAudio.clip = rotorClip; rotorAudio.loop = true; rotorAudio.volume = .55f; rotorAudio.Play();
        effectAudio = Speaker();
        Animate(-Intro, 0);
    }

    private void PrepareGas()
    {
        var yard = new List<ParticleSystem>(); var tower = new List<ParticleSystem>();
        foreach (var system in control.Vapor)
        {
            if (!system) continue;
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            (system.transform.position.z > 70 ? tower : yard).Add(system);
        }
        Vector3 source = KeyRecoveryFuelControl.LeakSource;
        yard.Sort((a, b) => (a.transform.position - source).sqrMagnitude.CompareTo((b.transform.position - source).sqrMagnitude));
        // The cloud creeps outwards from the ruptured pipe, then from the split tank.
        for (int i = 0; i < yard.Count; i++)
            pendingGas.Add((yard[i], ContactTime + .15f + 4.8f * i / Mathf.Max(1, yard.Count - 1)));
        for (int i = 0; i < tower.Count; i++)
            pendingGas.Add((tower[i], BladeImpact + .1f + .28f * i));
        if (control.CrashSmoke) control.CrashSmoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    private void Animate(float time, float step)
    {
        for (int i = pendingGas.Count - 1; i >= 0; i--)
        {
            if (time < pendingGas[i].start) continue;
            var main = pendingGas[i].system.main; main.useUnscaledTime = true;
            pendingGas[i].system.Play(); pendingGas.RemoveAt(i);
        }

        if (heli)
        {
            foreach (var renderer in heli.GetComponentsInChildren<Renderer>()) renderer.enabled = time >= 0;
            FlyHelicopter(Mathf.Max(0, time), time >= 0 ? step : 0);
        }
        if (!launched && time >= LaunchTime) { launched = true; LaunchMissile(); }
        FlyMissile(time);
        FlyWing(time, step);
        if (beat == 0 && time >= HitTime) { beat = 1; MidAirBlast(); }
        if (!chained && time >= ChainTime) { chained = true; SecondBlast(heli.position + heli.forward * 2); }
        if (!scattered && time >= BoxTime) { scattered = true; Scatter(); }
        if (beat == 1 && time >= PopTime) { beat = 2; SecondBlast(heli.position); }
        if (beat == 2 && time >= ContactTime) { beat = 3; RupturePipe(); }
        if (beat == 3 && time >= ImpactTime) { beat = 4; Impact(); }
        if (beat == 4 && time >= BladeImpact) { beat = 5; BladeHit(); }
        MoveBoxes(time, step);

        if (blade && bladeRest)
        {
            float u = Mathf.InverseLerp(BladeFlight, BladeImpact, time);
            foreach (var renderer in blade.GetComponentsInChildren<Renderer>()) renderer.enabled = time >= BladeShot;
            if (time >= BladeImpact) { Destroy(blade.gameObject); blade = null; }
            else
            {
                blade.position = Vector3.Lerp(BladeStart, bladeRest.position, u * u * .5f + u * .5f) + Vector3.up * Mathf.Sin(u * Mathf.PI) * .6f;
                blade.rotation = Quaternion.AngleAxis((1 - u) * 1300f, new Vector3(1, .2f, .35f)) * bladeRest.rotation;
            }
        }

        flashPeak = Mathf.MoveTowards(flashPeak, 0, step * 26);
        flash.intensity = flashPeak;
        shake = Mathf.MoveTowards(shake, 0, step * .9f);
        FrameShot(time);
        if (rotorAudio) rotorAudio.volume = time < 0 ? 0 : time < HitTime ? .55f : Mathf.Lerp(.5f, 0, Mathf.InverseLerp(HitTime, ImpactTime, time));
        // Fade in on the network, dip to black before the flight, fade out on the valve.
        float seen = time + Intro;
        blackAlpha = seen < .4f ? 1 - seen / .4f : time < 0 ? Mathf.InverseLerp(-.45f, 0, time) :
            time < .45f ? 1 - time / .45f : Mathf.InverseLerp(Length - .7f, Length, time);
    }

    private static Vector3 FlightPoint(float time) =>
        Vector3.Lerp(FlightStart, HitPoint, time / HitTime) + Vector3.up * Mathf.Sin(time * 3f) * .25f;

    private static Quaternion Cruising(float yaw, float time, float beat) =>
        Quaternion.Euler(11 + Mathf.Sin(time * 1.7f + beat) * 1.5f, yaw + Mathf.Sin(time * .9f + beat * 2) * 1.2f, Mathf.Sin(time * 1.3f + beat) * 3);

    // Where the leader is this long after the hit: leaving at cruise speed, easing off and sinking.
    private static Vector3 Drift(float since) =>
        FlightPoint(HitTime) + Heading * (Cruise * .9f * (1 - Mathf.Exp(-since / .9f))) + Vector3.down * 1.5f * since * since;

    // A tightening corkscrew from where control is lost to the drop pipe, gathering speed on the way down.
    private static Vector3 Spiral(float progress)
    {
        float u = Mathf.Pow(Mathf.Clamp01(progress), 1.25f), v = 1 - u;
        Vector3 start = Drift(FallStart - HitTime);
        Vector3 path = v * v * v * start + 3 * v * v * u * new Vector3(148, 24, 42) + 3 * v * u * u * new Vector3(139, 17, 45)
            + u * u * u * PipeContact;
        // The circle opens gently and has closed again at the moment of contact.
        float radius = 6.5f * Mathf.SmoothStep(0, 1, u * 4) * v, angle = u * Mathf.PI * 2 * 2.5f;
        return path + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
    }

    private void FlyHelicopter(float time, float step)
    {
        if (time < HitTime)
        {
            heli.position = FlightPoint(time);
            heliYaw = Quaternion.LookRotation(Heading).eulerAngles.y;
            heli.rotation = Cruising(heliYaw, time, 0);
        }
        else if (time < FallStart)
        {
            // Momentum carries the stricken aircraft on while it slows, rolls and starts to spin.
            float since = time - HitTime;
            heli.position = Drift(since);
            float loss = Mathf.SmoothStep(0, 1, since / (FallStart - HitTime));
            heliYaw += step * 300 * loss * loss;
            heli.rotation = Quaternion.Euler(10 + Mathf.Sin(since * 7) * 9 * loss, heliYaw, Mathf.Sin(since * 9) * 7 * loss + 18 * loss);
        }
        else if (time < ContactTime)
        {
            heli.position = Spiral(Mathf.InverseLerp(FallStart, ContactTime, time));
            heliYaw += step * Mathf.Lerp(330, 620, Mathf.InverseLerp(FallStart, ContactTime, time));
            heli.rotation = Quaternion.Euler(Mathf.Lerp(8, 24, Mathf.InverseLerp(FallStart, ContactTime, time)) + Mathf.Sin(time * 8) * 9,
                heliYaw, 24 + Mathf.Sin(time * 11) * 9);
        }
        else
        {
            float u = Mathf.InverseLerp(ContactTime, ImpactTime, time);
            heli.position = Vector3.Lerp(PipeContact, WreckRest, u);
            heli.rotation = Quaternion.Slerp(heli.rotation, Quaternion.Euler(4, 150, 18), step * 7);
        }
        if (topRotor) topRotor.Rotate(Vector3.up, step * (time < HitTime ? 1900 : Mathf.Lerp(1500, 500, (time - HitTime) / 3)), Space.Self);
        if (tailRotor) tailRotor.Rotate(Vector3.right, step * 2300, Space.Self);
        if (trails != null)
            foreach (var trail in trails) if (trail) trail.transform.position = heli.position + heli.up * 1.4f - heli.forward * 1.5f;
    }

    // The escorts hold formation until their own missile arrives, then fall away on the same heading.
    private void FlyWing(float time, float step)
    {
        foreach (var mate in wing)
        {
            float launch = mate.hitTime - (HitTime - LaunchTime);
            Vector3 aim = FlightPoint(mate.hitTime) + mate.offset + Vector3.up * 1.8f;
            if (!mate.launched && time >= launch)
            {
                mate.launched = true;
                mate.missile = BuildMissile(MissileStart + mate.offset);
                mate.missileTrail = MissileTrails(mate.missile.position);
            }
            if (mate.missile)
            {
                float u = Mathf.Pow(Mathf.InverseLerp(launch, mate.hitTime, time), 1.4f), v = Mathf.Pow(Mathf.InverseLerp(launch, mate.hitTime, time + .02f), 1.4f);
                Vector3 from = MissileStart + mate.offset, curve = MissileCurve + mate.offset;
                Vector3 at = Vector3.Lerp(Vector3.Lerp(from, curve, u), Vector3.Lerp(curve, aim, u), u);
                Vector3 way = Vector3.Lerp(Vector3.Lerp(from, curve, v), Vector3.Lerp(curve, aim, v), v) - at;
                if (way.sqrMagnitude < .0001f) way = Heading;
                mate.missile.SetPositionAndRotation(at, Quaternion.FromToRotation(Vector3.up, way));
                foreach (var trail in mate.missileTrail) if (trail) trail.transform.position = at - way.normalized * 1.5f;
            }
            if (!mate.body) continue;
            foreach (var renderer in mate.body.GetComponentsInChildren<Renderer>()) renderer.enabled = time >= 0;
            if (!mate.struck && time >= mate.hitTime) { mate.struck = true; StrikeWingman(mate); }
            float since = time - mate.hitTime;
            if (since < 0)
            {
                float beat = mate.offset.x;
                mate.body.position = FlightPoint(Mathf.Max(0, time)) + mate.offset + Vector3.up * Mathf.Sin(time * 2.3f + beat) * .5f;
                mate.yaw = Quaternion.LookRotation(Heading).eulerAngles.y;
                mate.body.rotation = Cruising(mate.yaw, time, beat);
            }
            else
            {
                // Out of formation: it keeps its speed at first, then arcs down to where its wreck will lie.
                float u = Mathf.InverseLerp(mate.hitTime, mate.crashTime, time);
                Vector3 end = control.EscortWrecks.Count > mate.site ? control.EscortWrecks[mate.site].transform.position + Vector3.up
                    : KeyRecoveryFuelControl.EscortSite(mate.site);
                Vector3 momentum = mate.struckAt + Heading * (Cruise * (mate.crashTime - mate.hitTime) * .5f);
                Vector3 a = Vector3.Lerp(mate.struckAt, momentum, u), b = Vector3.Lerp(momentum, end, u);
                mate.body.position = Vector3.Lerp(a, b, u);
                float loss = Mathf.SmoothStep(0, 1, since / 2);
                mate.yaw += step * 220 * loss;
                mate.body.rotation = Quaternion.Euler(11 + 16 * loss, mate.yaw, 26 * loss + Mathf.Sin(since * 8) * 6 * loss);
            }
            if (mate.topRotor) mate.topRotor.Rotate(Vector3.up, step * (since < 0 ? 1900 : 900), Space.Self);
            if (mate.tailRotor) mate.tailRotor.Rotate(Vector3.right, step * 2300, Space.Self);
            if (mate.trails != null) foreach (var trail in mate.trails) if (trail) trail.transform.position = mate.body.position + Vector3.up * 1.4f;
            if (time >= mate.crashTime) CrashWingman(mate);
        }
    }

    private void CrashWingman(Wingman mate)
    {
        Vector3 at = mate.body.position;
        Burst("Escort impact", at, "flame_05", true, new Color(1, .7f, .2f), new Color(1, .28f, .04f), 60, 10, 2f, 5f, .9f, 2f);
        Burst("Escort dust", at, "smoke_08", false, new Color(.34f, .3f, .24f, .75f), new Color(.5f, .45f, .36f, .6f), 45, 7, 2.5f, 5.5f, 3f, 0);
        if (control.EscortWrecks.Count > mate.site)
        {
            control.EscortWrecks[mate.site].SetActive(true);
            var smoke = control.EscortSmoke[mate.site];
            var main = smoke.main; main.useUnscaledTime = true; main.prewarm = false;
            smoke.Play();
        }
        if (mate.trails != null) foreach (var trail in mate.trails) if (trail) trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Destroy(mate.body.gameObject); mate.body = null;
        Play(blastClip, .45f, .8f);
    }

    private void StrikeWingman(Wingman mate)
    {
        mate.struckAt = mate.body.position;
        if (mate.missile) Destroy(mate.missile.gameObject);
        foreach (var trail in mate.missileTrail) if (trail) trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Vector3 tail = mate.body.position - mate.body.forward * 3.5f + Vector3.up * 2;
        Burst("Escort fire", tail, "flame_05", true, new Color(1, .72f, .22f), new Color(1, .3f, .05f), 60, 9, 1.8f, 4.2f, .9f, 1.5f);
        Burst("Escort flash", tail, "flare_01", true, new Color(1, .95f, .75f), new Color(1, .75f, .4f), 3, .2f, 8, 12, .28f, 0);
        Burst("Escort smoke", tail, "smoke_07", false, new Color(.08f, .07f, .06f), new Color(.2f, .18f, .16f), 40, 5, 2f, 4f, 3f, -.3f);
        mate.trails = new[]
        {
            Trail("Escort smoke trail", "smoke_07", false, new Color(.03f, .028f, .025f), new Color(.14f, .12f, .1f), 40, 1.1f, 2.2f, 3.5f),
            Trail("Escort fire trail", "flame_06", true, new Color(1, .65f, .18f), new Color(1, .32f, .05f), 40, .8f, 1.7f, .45f),
        };
        foreach (var trail in mate.trails) trail.transform.position = mate.body.position;
        shake = Mathf.Max(shake, .55f);
        LaunchBoxes(mate);
        Play(blastClip, .7f, 1.15f);
    }

    private void MidAirBlast()
    {
        Vector3 tail = heli.position - heli.forward * 4 + Vector3.up * 2;
        Burst("Fire burst", tail, "flame_05", true, new Color(1, .72f, .22f), new Color(1, .3f, .05f), 70, 9, 1.8f, 4.5f, .9f, 1.5f);
        Burst("Flash", tail, "flare_01", true, new Color(1, .95f, .75f), new Color(1, .75f, .4f), 4, .2f, 9, 13, .28f, 0);
        Burst("Sparks", tail, "spark_01", true, new Color(1, .85f, .4f), new Color(1, .5f, .1f), 90, 17, .3f, .9f, 1.3f, 7);
        Burst("Blast ring", tail, "circle_05", true, new Color(1, .8f, .45f, .9f), new Color(1, .55f, .2f, .6f), 3, .1f, 14, 20, .6f, 0);
        Burst("Blast smoke", tail, "smoke_07", false, new Color(.08f, .07f, .06f), new Color(.2f, .18f, .16f), 55, 6, 2.2f, 4.5f, 3.2f, -.3f);
        flashPeak = 16; shake = .85f;
        if (missile) Destroy(missile.gameObject);
        if (missileTrail != null) foreach (var trail in missileTrail) if (trail) trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        trails = new[]
        {
            Trail("Falling smoke", "smoke_07", false, new Color(.03f, .028f, .025f), new Color(.14f, .12f, .1f), 55, 1.1f, 2.4f, 4.5f),
            Trail("Falling fire", "flame_06", true, new Color(1, .65f, .18f), new Color(1, .32f, .05f), 60, .8f, 1.9f, .45f),
        };
        LaunchBoxes(null);
        Play(blastClip, 1f, 1f);
    }

    private void LaunchMissile()
    {
        missile = BuildMissile(MissileStart);
        missileAim = FlightPoint(HitTime) + Vector3.up * 1.8f;
        missileTrail = MissileTrails(MissileStart);
        Play(blastClip, .45f, 2.2f);
    }

    private Transform BuildMissile(Vector3 at)
    {
        var item = new GameObject("Missile"); item.transform.SetParent(stage, false); item.transform.position = at;
        var steel = control.YardPlug;
        var material = steel && steel.TryGetComponent<Renderer>(out var look) ? look.sharedMaterial : null;
        foreach (var (shape, position, scale) in new[] {
            (PrimitiveType.Capsule, Vector3.zero, new Vector3(.34f, 1.25f, .34f)),
            (PrimitiveType.Cube, new Vector3(0, -.95f, 0), new Vector3(.95f, .42f, .05f)),
            (PrimitiveType.Cube, new Vector3(0, -.95f, 0), new Vector3(.05f, .42f, .95f)) })
        {
            var part = GameObject.CreatePrimitive(shape);
            var collider = part.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
            part.transform.SetParent(item.transform, false);
            part.transform.localPosition = position; part.transform.localScale = scale;
            if (material) part.GetComponent<Renderer>().sharedMaterial = material;
        }
        return item.transform;
    }

    private ParticleSystem[] MissileTrails(Vector3 at)
    {
        var made = new[]
        {
            Trail("Missile flame", "flame_06", true, new Color(1, .75f, .3f), new Color(1, .4f, .08f), 90, .5f, 1.1f, .22f),
            Trail("Missile smoke", "smoke_08", false, new Color(.92f, .9f, .86f, .85f), new Color(.7f, .68f, .65f, .7f), 70, .6f, 1.2f, 2.2f),
        };
        foreach (var trail in made) trail.transform.position = at;
        return made;
    }

    private Vector3 MissilePoint(float time)
    {
        float u = Mathf.Pow(Mathf.InverseLerp(LaunchTime, HitTime, time), 1.4f);
        return Vector3.Lerp(Vector3.Lerp(MissileStart, MissileCurve, u), Vector3.Lerp(MissileCurve, missileAim, u), u);
    }

    private void FlyMissile(float time)
    {
        if (!missile) return;
        Vector3 at = MissilePoint(time), way = MissilePoint(time + .04f) - at;
        if (way.sqrMagnitude < .0001f) way = missileAim - MissileCurve;
        missile.SetPositionAndRotation(at, Quaternion.FromToRotation(Vector3.up, way));
        foreach (var trail in missileTrail) if (trail) trail.transform.position = at - way.normalized * 1.5f;
    }

    // The largest burst throws the recovery boxes clear.
    private void Scatter()
    {
        Vector3 at = heli.position + Vector3.up * 1.5f;
        Burst("Scatter fire", at, "flame_05", true, new Color(1, .74f, .25f), new Color(1, .3f, .05f), 90, 14, 2.2f, 5.5f, 1.1f, 1.5f);
        Burst("Scatter flash", at, "flare_01", true, new Color(1, .97f, .8f), new Color(1, .78f, .45f), 4, .2f, 12, 18, .35f, 0);
        Burst("Scatter sparks", at, "spark_01", true, new Color(1, .85f, .4f), new Color(1, .5f, .1f), 120, 22, .3f, 1f, 1.5f, 8);
        Burst("Scatter smoke", at, "smoke_07", false, new Color(.07f, .06f, .05f), new Color(.2f, .17f, .15f), 60, 8, 2.4f, 5f, 3.4f, -.3f);
        flashPeak = 18; shake = .9f;
        Play(blastClip, 1f, .86f);
    }

    private void SecondBlast(Vector3 at)
    {
        Burst("Second fire", at, "flame_05", true, new Color(1, .72f, .22f), new Color(1, .3f, .05f), 45, 8, 1.4f, 3.6f, .8f, 1.5f);
        Burst("Second smoke", at, "smoke_07", false, new Color(.06f, .05f, .045f), new Color(.18f, .16f, .14f), 35, 5, 1.8f, 3.6f, 2.6f, -.3f);
        Burst("Second sparks", at, "spark_01", true, new Color(1, .85f, .4f), new Color(1, .5f, .1f), 50, 14, .3f, .8f, 1.1f, 7);
        flashPeak = 8; shake = Mathf.Max(shake, .45f);
        Play(blastClip, .7f, 1.3f);
    }

    // The falling airframe strikes the drop pipe and tears it open.
    private void RupturePipe()
    {
        if (control.YardPlug) control.YardPlug.SetActive(false);
        Vector3 at = KeyRecoveryFuelControl.LeakSource;
        Burst("Strike fire", at, "flame_05", true, new Color(1, .7f, .2f), new Color(1, .28f, .04f), 45, 8, 1.2f, 3f, .6f, 2f);
        Burst("Rupture sparks", at, "spark_01", true, new Color(1, .9f, .55f), new Color(1, .55f, .12f), 110, 14, .2f, .8f, .9f, 8);
        Burst("Rupture gas", at, "smoke_04", false, new Color(.46f, .6f, .08f, 1f), new Color(.74f, .8f, .22f, .95f), 55, 6f, 1f, 2.6f, 3.2f, -.05f);
        Jet("Upper end jet", new Vector3(140.55f, 2.95f, 44.7f), new Vector3(.05f, -.35f, -1f));
        Jet("Lower end jet", new Vector3(140.55f, 1.45f, 44.7f), new Vector3(.15f, .75f, -.75f));
        flash.transform.position = at + Vector3.up;
        flashPeak = 14; shake = 1.15f;
        Play(blastClip, 1f, 1.2f);
    }

    private void Impact()
    {
        Destroy(heli.gameObject); heli = null;
        if (trails != null) foreach (var trail in trails) if (trail) trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        foreach (var renderer in hiddenWreck) if (renderer) renderer.enabled = true;
        hiddenWreck.Clear();
        Vector3 at = new Vector3(137f, 1.4f, 45.2f);
        Burst("Impact fire", at, "flame_05", true, new Color(1, .7f, .2f), new Color(1, .28f, .04f), 90, 11, 2f, 5f, .85f, 2f);
        Burst("Impact flash", at, "flare_01", true, new Color(1, .95f, .75f), new Color(1, .75f, .4f), 4, .2f, 11, 16, .3f, 0);
        Burst("Impact debris", at, "dirt_02", false, new Color(.12f, .1f, .08f), new Color(.3f, .26f, .2f), 80, 14, .4f, 1.3f, 1.6f, 9);
        Burst("Impact dust", at, "smoke_08", false, new Color(.34f, .3f, .24f, .75f), new Color(.5f, .45f, .36f, .6f), 60, 7, 2.5f, 5.5f, 3f, 0);
        if (control.CrashSmoke)
        {
            var main = control.CrashSmoke.main; main.useUnscaledTime = true; main.prewarm = false;
            control.CrashSmoke.Play();
        }
        flashPeak = 16; shake = 1f;
        Play(blastClip, 1f, .78f);
        if (bladeRest && bladeRest.TryGetComponent<MeshFilter>(out var mesh) && bladeRest.TryGetComponent<MeshRenderer>(out var look))
        {
            var item = new GameObject("Flying rotor blade");
            item.transform.SetParent(stage, false); item.transform.localScale = bladeRest.lossyScale;
            item.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
            item.AddComponent<MeshRenderer>().sharedMaterial = look.sharedMaterial;
            item.transform.position = BladeStart;
            item.GetComponent<MeshRenderer>().enabled = false;
            blade = item.transform;
        }
    }

    private void BladeHit()
    {
        foreach (var renderer in hiddenBlade) if (renderer) renderer.enabled = true;
        hiddenBlade.Clear();
        if (control.BreakPlug) control.BreakPlug.SetActive(false);
        Burst("Tank sparks", TankPoint, "spark_01", true, new Color(1, .9f, .55f), new Color(1, .55f, .12f), 80, 12, .25f, .8f, .9f, 8);
        Burst("Tank gas", TankPoint, "smoke_04", false, new Color(.46f, .6f, .08f, 1f), new Color(.74f, .8f, .22f, .95f), 90, 7f, 1.6f, 3.8f, 3.8f, .1f);
        Jet("Tank jet", TankPoint + Vector3.left * .2f, new Vector3(-.85f, .45f, -.2f));
        flashPeak = 5; flash.transform.position = TankPoint + Vector3.left; shake = .95f;
        Play(blastClip, .65f, 1.7f);
    }

    private Transform Copy(string name, Mesh mesh, Material[] materials, Transform like)
    {
        var item = new GameObject(name); item.transform.SetParent(stage, false);
        item.transform.SetPositionAndRotation(like.position, like.rotation); item.transform.localScale = like.lossyScale;
        item.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = item.AddComponent<MeshRenderer>(); renderer.sharedMaterials = materials; renderer.enabled = false;
        return item.transform;
    }

    // Gas under pressure: a narrow, fast stream out of the broken metal, so it clearly comes from the supply.
    private void Jet(string name, Vector3 at, Vector3 direction)
    {
        var system = NewSystem(name, at, "smoke_04", false);
        system.transform.rotation = Quaternion.LookRotation(direction);
        var main = system.main; main.loop = true; main.duration = 5; main.maxParticles = 220;
        main.startLifetime = new ParticleSystem.MinMaxCurve(.8f, 1.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 9f);
        main.startSize = new ParticleSystem.MinMaxCurve(.35f, .8f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(.5f, .66f, .07f, 1f), new Color(.8f, .86f, .25f, .95f));
        var emission = system.emission; emission.rateOverTime = 85;
        var shape = system.shape; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 11; shape.radius = .12f;
        var size = system.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, .45f, 1, 3.2f));
        system.Play();
    }

    // Every recovery box rides in the helicopter until the blast, then flies to the place where it will be found.
    private void PrepareBoxes()
    {
        var initializer = FindAnyObjectByType<StageSceneInitializer>();
        if (!initializer) return;
        var points = new List<StageRoutePoint>();
        foreach (var root in initializer.SpawnedMissionObjects)
        {
            if (!root) continue;
            foreach (var point in root.GetComponentsInChildren<StageRoutePoint>())
                if (point.ObjectiveType == MissionObjectiveType.CollectItems) points.Add(point);
        }
        points.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        for (int i = 0; i < points.Count; i++)
        {
            var visual = points[i].Visual ? points[i].Visual.transform : points[i].transform;
            var meshes = new List<MeshRenderer>();
            foreach (var renderer in visual.GetComponentsInChildren<MeshRenderer>())
                if (renderer.enabled && renderer.GetComponent<MeshFilter>() && !renderer.GetComponent<TextMesh>()) meshes.Add(renderer);
            Debug.Log($"Crash scene box {points[i].Id}: visual {visual.name}, {meshes.Count} meshes");
            if (meshes.Count == 0) continue;
            var bounds = meshes[0].bounds; foreach (var mesh in meshes) bounds.Encapsulate(mesh.bounds);
            var flying = new GameObject("Flying recovery box " + points[i].Id).transform;
            flying.SetParent(stage, false); flying.position = bounds.center;
            foreach (var mesh in meshes)
                Copy(mesh.name, mesh.GetComponent<MeshFilter>().sharedMesh, mesh.sharedMaterials, mesh.transform).SetParent(flying, true);
            bool yard = points[i].Id == "key_goal_05";
            boxes.Add(new Box
            {
                id = points[i].Id, source = points[i].transform, flying = flying, target = bounds.center, duration = BoxFlight + (yard ? 0 : .12f * i),
                spin = new Vector3(190 + 47 * i, 130 - 31 * i, 80 + 23 * i)
            });
        }
        HideBoxes();
    }

    // Markers can appear after the scene starts, so unlanded boxes are hidden every frame.
    private void HideBoxes()
    {
        foreach (var box in boxes)
        {
            if (box.landed || !box.source) continue;
            foreach (var renderer in box.source.GetComponentsInChildren<Renderer>())
                if (renderer.enabled) { renderer.enabled = false; box.hidden.Add(renderer); }
        }
    }

    private void LaunchBoxes(Wingman carrier)
    {
        var ship = carrier != null ? carrier.body : heli;
        if (!ship) return;
        float now = carrier != null ? carrier.hitTime : HitTime;
        Vector3 from = ship.position + Vector3.up * .8f;
        int slot = 0;
        foreach (var box in boxes)
        {
            if (box.launched || box.carrier != carrier) continue;
            box.launched = true; box.launchTime = now; box.start = from;
            box.side = slot++ == 0 ? -1 : 1;
            // One unbroken arc from the cabin door to where the box will be found.
            Vector3 fall = Vector3.down * CargoFall;
            box.velocity = (box.target - from - fall * (.5f * box.duration * box.duration)) / box.duration;
            box.trail = NewSystem("Box trail", from, "smoke_08", false);
            var main = box.trail.main; main.loop = true; main.duration = 5;
            main.startLifetime = 1.3f; main.startSpeed = 0; main.maxParticles = 300;
            main.startSize = new ParticleSystem.MinMaxCurve(.5f, .9f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(.9f, .86f, .78f, .8f), new Color(.65f, .6f, .52f, .6f));
            var emission = box.trail.emission; emission.rateOverTime = 25; emission.rateOverDistance = 1.6f;
            box.trail.Play();
            // A flare-coloured streak makes each box easy to follow; green is kept for the gas alone.
            box.glow = NewSystem("Box streak", from, "circle_05", true);
            var shine = box.glow.main; shine.loop = true; shine.duration = 5;
            shine.startLifetime = .55f; shine.startSpeed = 0; shine.maxParticles = 500;
            shine.startSize = new ParticleSystem.MinMaxCurve(.6f, 1.1f);
            shine.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, .68f, .22f, .9f), new Color(1f, .9f, .62f, .75f));
            var sparkle = box.glow.emission; sparkle.rateOverTime = 40; sparkle.rateOverDistance = 3.5f;
            var spread = box.glow.shape; spread.radius = .25f;
            box.glow.Play();
        }
    }

    private void MoveBoxes(float time, float step)
    {
        HideBoxes();
        foreach (var box in boxes)
        {
            if (!box.flying || box.landed) continue;
            foreach (var renderer in box.flying.GetComponentsInChildren<Renderer>()) renderer.enabled = box.launched;
            if (!box.launched) continue;
            float since = Mathf.Max(0, time - box.launchTime), u = Mathf.Clamp01(since / box.duration);
            since = u * box.duration;
            Vector3 sideways = Vector3.Cross(Vector3.up, Heading) * box.side * 14 * u * (1 - u) * (1 - u);
            box.flying.position = box.start + box.velocity * since + Vector3.down * (.5f * CargoFall * since * since) + sideways;
            // Tumbling hard out of the blast, settling as it nears the ground.
            box.flying.rotation = u > .93f ? Quaternion.Slerp(box.flying.rotation, Quaternion.identity, .35f)
                : box.flying.rotation * Quaternion.Euler(box.spin * (step * Mathf.Lerp(1.6f, .5f, u)));
            box.flying.localScale = Vector3.one * Mathf.Lerp(2.4f, 1, Mathf.InverseLerp(.7f, 1, u));
            if (box.trail) box.trail.transform.position = box.flying.position;
            if (box.glow) box.glow.transform.position = box.flying.position;
            if (u < 1) continue;
            Burst("Box landing", box.target, "smoke_08", false, new Color(.45f, .4f, .32f, .8f), new Color(.6f, .54f, .44f, .6f), 18, 4, .8f, 1.8f, 1.4f, 0);
            Land(box);
        }
    }

    private static void Land(Box box)
    {
        box.landed = true;
        foreach (var renderer in box.hidden) if (renderer) renderer.enabled = true;
        box.hidden.Clear();
        if (box.trail) box.trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (box.glow) box.glow.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (box.flying) Destroy(box.flying.gameObject);
    }

    private void FrameShot(float time)
    {
        Vector3 position, target; float lens;
        Vector3 aircraft = heli ? heli.position + Vector3.up * 1.2f : ImpactPoint;
        if (time < 0)
        {
            // From the valve, down the one main, to the yard: everything the valve feeds.
            float w = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-Intro, -.2f, time));
            position = Vector3.Lerp(new Vector3(160, 14, 112), new Vector3(165, 13, 82), w);
            target = Vector3.Lerp(new Vector3(142.5f, 7, 106), new Vector3(149, 1, 70), w);
            lens = 50;
        }
        else if (time < ScatterEnd)
        {
            Vector3 forward = Heading, right = Vector3.Cross(Vector3.up, forward);
            float back = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(HitTime - .2f, HitTime + 1.3f, time));
            position = aircraft + Vector3.Lerp(forward * 34 - right * 6 + Vector3.up * 8, forward * 44 - right * 10 + Vector3.up * 17, back);
            target = aircraft + Vector3.Lerp(-forward * 12 + Vector3.down * 2, -forward * 12 + Vector3.down * 9, back);
            lens = Mathf.Lerp(50, 62, back);
        }
        else if (time < CrashShot) { position = new Vector3(117, 15, 22); target = aircraft; lens = 52; }
        else if (time < BladeShot)
        {
            // One held shot: the leader comes in, strikes the pipe, and the gas pours out of the break.
            position = new Vector3(133.5f, 6.8f, 29.5f); lens = 56;
            target = Vector3.Lerp(Vector3.Lerp(new Vector3(137, 7, 45), aircraft, .65f), new Vector3(139.2f, 2.4f, 44.8f),
                Mathf.SmoothStep(0, 1, Mathf.InverseLerp(ContactTime - .6f, ContactTime + .15f, time)));
        }
        else if (time < SpreadShot) { position = new Vector3(161, 9.5f, 85); target = new Vector3(149.5f, 3.2f, 95.5f); lens = 50; }
        else if (time >= ValveShot)
        {
            float u = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(ValveShot, Length, time));
            position = Vector3.Lerp(new Vector3(134, 15.5f, 96), new Vector3(138.6f, 11.6f, 103.4f), u); target = ValvePoint; lens = 46;
        }
        else
        {
            float u = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(SpreadShot, ValveShot, time));
            position = Vector3.Lerp(new Vector3(119, 17, 27), new Vector3(75, 68, -8), u);
            target = Vector3.Lerp(new Vector3(136, 2, 45), new Vector3(155, 0, 38), u); lens = Mathf.Lerp(50, 58, u);
        }
        float jitter = shake * shake;
        position += new Vector3(Mathf.PerlinNoise(time * 31, 0) - .5f, Mathf.PerlinNoise(0, time * 37) - .5f, Mathf.PerlinNoise(time * 29, 5) - .5f) * jitter * 2.4f;
        view.transform.position = position;
        // A quick tremble of pitch, yaw and roll sells the blast even when the camera is far from it.
        Vector3 tremble = new Vector3(Mathf.PerlinNoise(time * 23, 11) - .5f, Mathf.PerlinNoise(13, time * 27) - .5f,
            Mathf.PerlinNoise(time * 19, 17) - .5f) * jitter * 7f;
        view.transform.rotation = Quaternion.LookRotation(target - position) * Quaternion.Euler(tremble);
        view.fieldOfView = lens;
        if (time >= ValveShot)
        {
            // A pulsing warning light marks where the supply is shut off.
            flash.transform.position = ValvePoint + new Vector3(-.4f, .5f, -.8f); flash.color = new Color(1, .16f, .06f); flash.range = 6;
            flash.intensity = 1.2f + Mathf.Abs(Mathf.Sin(time * 5)) * 3;
        }
        if (time >= HitTime && time < ContactTime) flash.transform.position = heli ? heli.position + Vector3.up * 3 : new Vector3(136, 5, 44);
    }

    private ParticleSystem NewSystem(string name, Vector3 position, string texture, bool additive)
    {
        var item = new GameObject(name); item.transform.SetParent(stage, false); item.transform.position = position;
        var system = item.AddComponent<ParticleSystem>(); system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main; main.playOnAwake = false; main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
        var renderer = system.GetComponent<ParticleSystemRenderer>();
        var source = SkillVfxFactory.Kenney(texture);
        renderer.sharedMaterial = additive ? SkillVfxFactory.GetAdditiveMaterial(source) : SkillVfxFactory.GetAlphaMaterial(source);
        renderer.renderMode = ParticleSystemRenderMode.Billboard; renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false; renderer.maxParticleSize = .8f;
        var color = system.colorOverLifetime; color.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .06f), new GradientAlphaKey(.7f, .6f), new GradientAlphaKey(0, 1) });
        color.color = fade;
        return system;
    }

    private void Burst(string name, Vector3 at, string texture, bool additive, Color a, Color b, int count, float speed,
        float minSize, float maxSize, float life, float fall)
    {
        var system = NewSystem(name, at, texture, additive);
        var main = system.main; main.loop = false; main.duration = life;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * .6f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * .2f, speed);
        main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
        main.startColor = new ParticleSystem.MinMaxGradient(a, b);
        main.gravityModifier = fall / 9.8f; main.maxParticles = count;
        if (Elapsed - Intro >= HitTime - .1f && Elapsed - Intro < FallStart) main.simulationSpeed = .55f;
        var emission = system.emission; emission.rateOverTime = 0;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0, (short)count) });
        var shape = system.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = .8f;
        // Particles slow quickly, so a blast billows out and then hangs in the air.
        var limit = system.limitVelocityOverLifetime; limit.enabled = true; limit.limit = Mathf.Max(.6f, speed * .12f); limit.dampen = .09f;
        var size = system.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, .55f, 1, 1.6f));
        system.Play();
    }

    private ParticleSystem Trail(string name, string texture, bool additive, Color a, Color b, float rate, float minSize, float maxSize, float life)
    {
        var system = NewSystem(name, heli ? heli.position : ImpactPoint, texture, additive);
        var main = system.main; main.loop = true; main.duration = 5;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * .7f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.2f, 1.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
        main.startColor = new ParticleSystem.MinMaxGradient(a, b);
        main.maxParticles = 400;
        var emission = system.emission; emission.rateOverTime = rate; emission.rateOverDistance = rate * .04f;
        var shape = system.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = .7f;
        var size = system.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, .6f, 1, 2.2f));
        system.Play();
        return system;
    }

    private AudioSource Speaker()
    {
        var source = stage.gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false; source.spatialBlend = 0; source.outputAudioMixerGroup = SkillSfx.MixerGroup;
        return source;
    }

    private void Play(AudioClip clip, float volume, float pitch)
    {
        effectAudio.pitch = pitch; effectAudio.PlayOneShot(clip, volume);
    }

    // Generated sound: low-passed noise shaped by the given envelope.
    private AudioClip Noise(string name, float seconds, System.Func<float, float, float> shape, float smoothing)
    {
        const int rate = 44100;
        var samples = new float[(int)(rate * seconds)];
        var random = new System.Random(name.Length);
        float low = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            low += ((float)random.NextDouble() * 2 - 1 - low) * smoothing;
            samples[i] = Mathf.Clamp(shape(i / (float)rate, low * 3), -1, 1);
        }
        var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
        clip.SetData(samples, 0); owned.Add(clip);
        return clip;
    }

    // Leaves the world exactly as the stage built it, whether the scene ran to the end, was skipped or was torn down.
    private void Restore()
    {
        foreach (var renderer in hiddenWreck) if (renderer) renderer.enabled = true;
        foreach (var renderer in hiddenBlade) if (renderer) renderer.enabled = true;
        foreach (var box in boxes) if (!box.landed) Land(box);
        if (control)
        {
            for (int i = 0; i < control.EscortWrecks.Count; i++)
            {
                if (!control.EscortWrecks[i]) continue;
                control.EscortWrecks[i].SetActive(true);
                var smoke = control.EscortSmoke[i];
                var main = smoke.main; main.useUnscaledTime = false;
                if (playing && smoke.particleCount < 40) smoke.Simulate(12, true, true);
                if (!smoke.isPlaying) smoke.Play();
            }
        }
        hiddenWreck.Clear(); hiddenBlade.Clear(); boxes.Clear();
        if (control && control.YardPlug) control.YardPlug.SetActive(false);
        if (control && control.BreakPlug) control.BreakPlug.SetActive(false);
        if (!playing) return;
        playing = false;
        Elapsed = -1;
        if (control)
        {
            foreach (var system in control.Vapor)
            {
                if (!system) continue;
                var main = system.main; main.useUnscaledTime = false;
                if (!control.LeakActive) continue;
                // After a skip the cloud is already in place rather than starting from nothing.
                if (!system.isPlaying || system.particleCount < 5) system.Simulate(6, true, true);
                system.Play();
            }
            if (control.CrashSmoke)
            {
                var main = control.CrashSmoke.main; main.useUnscaledTime = false;
                if (control.CrashSmoke.particleCount < 40) control.CrashSmoke.Simulate(12, true, true);
                control.CrashSmoke.Play();
            }
        }
        pendingGas.Clear();
        foreach (var canvas in hiddenCanvases) if (canvas) canvas.enabled = true;
        hiddenCanvases.Clear();
        if (gameCamera) gameCamera.cullingMask = gameCullingMask;
        GameplayCursor.SetUIOpen(this, false);
        var pause = FindAnyObjectByType<PauseUIController>();
        Time.timeScale = pause && pause.IsPaused ? 0 : 1;
    }

    private void Finish()
    {
        // Preparation can abort here too. Only completed or skipped playback counts.
        if (playing && saveId != null && !StageSaveSession.TryMarkKeyRecoveryIntroSeen(saveId, out string error))
            Debug.LogWarning("Could not save key recovery intro: " + error, this);
        Destroy(this);
    }

    private void OnDisable()
    {
        if (inputOwner != this) return;
        Restore();
        inputOwner = null;
    }

    private void OnDestroy()
    {
        foreach (var item in owned) if (item) Destroy(item);
        if (stage) Destroy(stage.gameObject);
    }

    private void OnGUI()
    {
        if (inputOwner != this || !control || (pause && pause.IsPaused)) return;
        GUI.depth = -1000;
        float width = Screen.width, height = Screen.height;
        if (!playing)
        {
            // Hold a black screen until the scene can start.
            if (stage) Shade(new Rect(0, 0, width, height), 1);
            return;
        }
        // Letterbox and fades only: the pictures tell the story without captions.
        float bar = height * .1f;
        Shade(new Rect(0, 0, width, bar), 1); Shade(new Rect(0, height - bar, width, bar), 1);
        if (blackAlpha > 0) Shade(new Rect(0, 0, width, height), blackAlpha);
        if (skipProgress > 0) DrawSkipGauge(width, height, bar);
    }

    // A ring that closes clockwise round the key name, shown only while the player is holding it.
    private void DrawSkipGauge(float width, float height, float bar)
    {
        float size = Mathf.Clamp(bar * .82f, 34, 110);
        var centre = new Vector2(width - size * 1.2f, height - bar * .5f);
        if (!skipRing)
        {
            skipRing = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                    skipRing.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(15.5f - Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f)))));
            skipRing.Apply(); owned.Add(skipRing);
        }
        const int dots = 48;
        float dot = size * .13f;
        var matrix = GUI.matrix;
        for (int i = 0; i < dots; i++)
        {
            float angle = i * Mathf.PI * 2 / dots;
            GUI.color = (i + 1f) / dots <= skipProgress + .001f ? Color.white : new Color(1, 1, 1, .22f);
            var at = centre + new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle)) * (size * .43f);
            GUI.DrawTexture(new Rect(at.x - dot / 2, at.y - dot / 2, dot, dot), skipRing);
        }
        GUI.matrix = matrix; GUI.color = Color.white;
        var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = Mathf.RoundToInt(size * .26f) };
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(centre.x - size / 2, centre.y - size / 2, size, size), "ESC", style);
    }

    private static void Shade(Rect rect, float alpha)
    {
        GUI.color = new Color(0, 0, 0, alpha);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = Color.white;
    }
}
