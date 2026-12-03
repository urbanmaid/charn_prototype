using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Night dressing for the key recovery base: red obstruction lamps on tower, tank and hangar roofs, low deck lamps on
/// the helideck, a dim red lamp over hut end walls and light under the existing flood poles. Every fixture is fixed to
/// a surface found on the structure itself; where there is no surface, nothing is placed. Day stages are untouched.
/// </summary>
[DisallowMultipleComponent]
public sealed class KeyRecoveryNightLights : MonoBehaviour
{
    private static readonly Color Red = new Color(1f, .09f, .04f), Amber = new Color(1f, .6f, .18f), White = new Color(.92f, .9f, .82f);

    private sealed class Lamp
    {
        public Light light;
        public Renderer lens;
        public float intensity, period, phase;
    }

    private readonly List<Lamp> lamps = new List<Lamp>();
    private readonly List<Object> owned = new List<Object>();
    private readonly Dictionary<Color, Material> lenses = new Dictionary<Color, Material>();
    private Material housing;
    private Transform root;
    private float giveUp;

    private void Start() => giveUp = Time.unscaledTime + 10;

    private void Update()
    {
        if (!root)
        {
            // The stage decides between day and night in its own Start.
            var time = FindAnyObjectByType<StageTimeOfDay>();
            if (time && time.NightLightingActive) Build();
            else if (Time.unscaledTime > giveUp) enabled = false;
            return;
        }
        foreach (var lamp in lamps)
        {
            if (lamp.period <= 0) continue;
            // Obstruction lamps breathe slowly: mostly lit, dipping once per cycle.
            float level = Mathf.SmoothStep(.12f, 1, Mathf.Clamp01(Mathf.Sin((Time.unscaledTime / lamp.period + lamp.phase) * Mathf.PI * 2) * 1.6f + .8f));
            if (lamp.light) lamp.light.intensity = lamp.intensity * level;
            if (lamp.lens) lamp.lens.enabled = level > .3f;
        }
    }

    private void Build()
    {
        root = new GameObject("Night base lights").transform; root.SetParent(transform, false);
        Physics.SyncTransforms();
        int index = 0;
        foreach (var (name, bounds, item) in Structures())
        {
            index++;
            Vector3 centre = bounds.center;
            bool alongX = bounds.size.x > bounds.size.z;
            Vector3 axis = alongX ? Vector3.right : Vector3.forward;
            float half = alongX ? bounds.extents.x : bounds.extents.z;
            if (name.Contains("Watchtower"))
                OnRoof(item, bounds, centre, Red, 11, 2.6f, 2.6f, index * .37f);
            else if (name.Contains("FuelSilo_Combined"))
                // One placed object holds a pair of large tanks, one at each end.
                foreach (float side in new[] { -.45f, .45f })
                    OnRoof(item, bounds, centre + Vector3.forward * (side * bounds.extents.z), Red, 12, 3f, 3.2f, index * .29f + side);
            else if (name.Contains("Hangar"))
                foreach (float side in new[] { -.88f, .88f })
                    OnRoof(item, bounds, centre + axis * (side * half), Red, 8, 2f, 3.2f, index * .21f);
            else if (name.Contains("Helideck"))
                for (int i = 0; i < 8; i++)
                {
                    float angle = i * Mathf.PI / 4 + Mathf.PI / 8;
                    var at = centre + new Vector3(Mathf.Sin(angle) * bounds.extents.x * .62f, 0, Mathf.Cos(angle) * bounds.extents.z * .62f);
                    OnRoof(item, bounds, at, Amber, 2.2f, .9f, 0, 0);
                }
            else if (name.Contains("FloodLight"))
                Flood(item, bounds);
            else if (name.Contains("SM_Building"))
                OnEndWall(item, bounds, axis, half);
        }
        Debug.Log($"Night base lights: {lamps.Count} lamps");
    }

    // A squat fixture standing on the highest surface of this structure under the given spot.
    private void OnRoof(Transform item, Bounds bounds, Vector3 spot, Color color, float range, float intensity, float period, float phase)
    {
        var from = new Vector3(spot.x, bounds.max.y + 2, spot.z);
        if (!Surface(item, from, Vector3.down, bounds.size.y + 3, out var hit) || hit.normal.y < .35f) return;
        if (hit.point.y < bounds.max.y - 2.2f) return;
        Fixture(hit.point, Quaternion.FromToRotation(Vector3.up, hit.normal), color, range, intensity, period, phase);
    }

    // A dim lamp bolted to the end wall, above head height, on whichever end has a wall to hold it.
    private void OnEndWall(Transform item, Bounds bounds, Vector3 axis, float half)
    {
        foreach (float side in new[] { -1f, 1f })
        {
            var from = bounds.center + axis * (side * (half + 2));
            from.y = bounds.min.y + Mathf.Min(2.55f, bounds.size.y * .72f);
            if (!Surface(item, from, -axis * side, 3.5f, out var hit) || Mathf.Abs(hit.normal.y) > .35f) continue;
            Fixture(hit.point, Quaternion.FromToRotation(Vector3.up, hit.normal), Red, 3.6f, 1.5f, 0, 0);
            return;
        }
    }

    private static bool Surface(Transform item, Vector3 from, Vector3 direction, float distance, out RaycastHit found)
    {
        found = default; float nearest = float.MaxValue;
        foreach (var hit in Physics.RaycastAll(from, direction, distance, ~LayerMask.GetMask("Ignore Raycast"), QueryTriggerInteraction.Ignore))
            if (hit.distance < nearest && hit.transform.IsChildOf(item)) { nearest = hit.distance; found = hit; }
        return nearest < float.MaxValue;
    }

    // The outermost placed object of each kind, with the space its meshes take up.
    private IEnumerable<(string, Bounds, Transform)> Structures()
    {
        string[] kinds = { "Watchtower", "FuelSilo", "Hangar", "Helideck", "FloodLight", "SM_Building" };
        var stack = new Stack<Transform>();
        foreach (Transform child in transform) stack.Push(child);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            if (item == root) continue;
            bool wanted = false;
            foreach (var kind in kinds) if (item.name.Contains(kind)) wanted = true;
            var renderers = wanted ? item.GetComponentsInChildren<MeshRenderer>() : null;
            if (renderers == null || renderers.Length == 0)
            {
                foreach (Transform child in item) stack.Push(child);
                continue;
            }
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            // A folder that happens to carry the name is not a structure: look inside it instead.
            if ((bounds.size.x > 70 || bounds.size.z > 70) && !item.name.Contains("FuelSilo_Combined"))
            {
                foreach (Transform child in item) stack.Push(child);
                continue;
            }
            yield return (item.name, bounds, item);
        }
    }

    // Dark base, small coloured lens; "up" points out of the surface it is fixed to.
    private void Fixture(Vector3 surface, Quaternion up, Color color, float range, float intensity, float period, float phase)
    {
        var holder = new GameObject("Base lamp").transform; holder.SetParent(root, false); holder.SetPositionAndRotation(surface, up);
        if (!housing)
        {
            housing = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { color = new Color(.07f, .075f, .07f) };
            owned.Add(housing);
        }
        Shape(holder, PrimitiveType.Cylinder, new Vector3(0, .045f, 0), new Vector3(.19f, .045f, .19f), housing);
        var lens = Shape(holder, PrimitiveType.Sphere, new Vector3(0, .1f, 0), new Vector3(.13f, .11f, .13f), Lens(color));
        var light = new GameObject("light").AddComponent<Light>();
        light.transform.SetParent(holder, false); light.transform.localPosition = new Vector3(0, .32f, 0);
        light.type = LightType.Point; light.color = color; light.range = range; light.intensity = intensity; light.shadows = LightShadows.None;
        lamps.Add(new Lamp { light = light, lens = lens, intensity = intensity, period = period, phase = phase });
    }

    // Only light: the pole model already shows its lamp heads.
    private void Flood(Transform pole, Bounds bounds)
    {
        var holder = new GameObject("Flood light").transform; holder.SetParent(root, false);
        holder.SetPositionAndRotation(new Vector3(bounds.center.x, bounds.max.y - .5f, bounds.center.z),
            Quaternion.LookRotation(Vector3.down + pole.forward * .25f));
        var light = holder.gameObject.AddComponent<Light>();
        light.type = LightType.Spot; light.color = White; light.range = Mathf.Max(12, bounds.size.y * 2f); light.spotAngle = 85;
        light.innerSpotAngle = 35; light.intensity = 38; light.shadows = LightShadows.None;
        lamps.Add(new Lamp { light = light, intensity = 38 });
    }

    private Material Lens(Color color)
    {
        if (lenses.TryGetValue(color, out var made)) return made;
        made = KeyRecoveryFuelControl.CreateGlowMaterial(color * .92f);
        owned.Add(made);
        return lenses[color] = made;
    }

    private static Renderer Shape(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
    {
        var item = GameObject.CreatePrimitive(type);
        var collider = item.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
        item.transform.SetParent(parent, false); item.transform.localPosition = position; item.transform.localScale = scale;
        var renderer = item.GetComponent<Renderer>();
        renderer.sharedMaterial = material; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        return renderer;
    }

    private void OnDestroy()
    {
        foreach (var item in owned) if (item) Destroy(item);
        if (root) Destroy(root.gameObject);
    }
}
