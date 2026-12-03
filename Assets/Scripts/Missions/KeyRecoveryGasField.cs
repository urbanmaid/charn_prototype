using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where heavy gas lies after creeping from its leak along the ground: it goes round buildings and containers,
/// rolls over low cargo, passes through fences and thins with the distance travelled.
/// The same values decide the harm, the screen effect and where the cloud is drawn.
/// </summary>
[Serializable]
public sealed class KeyRecoveryGasField
{
    // Anything reaching this height turns the gas aside; lower things are simply covered by it.
    private const float WallHeight = 2.1f, WeakestStrength = .15f;

    [SerializeField] private Vector2 origin;
    [SerializeField] private int side;
    [SerializeField] private float[] strength;
    [SerializeField] private bool[] blocked;

    /// <param name="range">Metres the gas travels from the leak.</param>
    /// <param name="band">Metres at the far end of that range over which it thins out.</param>
    /// <param name="wind">Downwind direction; the gas travels further that way.</param>
    /// <param name="fade">Optional 0-1 factor by position, to keep the gas out of a place.</param>
    public static KeyRecoveryGasField Spread(Vector2 source, float range, float band, Vector2 wind, Func<Vector2, float> fade = null)
    {
        float half = Mathf.Ceil(range * 1.5f);
        var field = new KeyRecoveryGasField { origin = source - new Vector2(half, half), side = (int)half * 2 + 1 };
        int side = field.side, count = side * side;
        field.strength = new float[count]; field.blocked = new bool[count];
        Physics.SyncTransforms();
        var hits = new Collider[16];
        int mask = ~LayerMask.GetMask("Ignore Raycast");
        for (int i = 0; i < count; i++)
        {
            Vector2 at = field.Centre(i);
            // The leak itself sits among pipes and must not be walled in.
            if ((at - source).sqrMagnitude < 4) continue;
            int found = Physics.OverlapBoxNonAlloc(new Vector3(at.x, WallHeight, at.y), new Vector3(.3f, .3f, .3f), hits,
                Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
            for (int h = 0; h < found && !field.blocked[i]; h++) field.blocked[i] = Stops(hits[h]);
        }

        // Shortest way from the leak to every open cell.
        var distance = new float[count];
        for (int i = 0; i < count; i++) distance[i] = float.MaxValue;
        int start = (int)half * side + (int)half;
        distance[start] = 0;
        var open = new SortedSet<(float, int)> { (0, start) };
        wind.Normalize();
        while (open.Count > 0)
        {
            var (travelled, cell) = open.Min;
            open.Remove(open.Min);
            int x = cell % side, z = cell / side;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    int nx = x + dx, nz = z + dz;
                    if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= side || nz >= side) continue;
                    int next = nz * side + nx;
                    // No slipping diagonally between two walls that touch at a corner.
                    if (field.blocked[next] || (dx != 0 && dz != 0 && (field.blocked[z * side + nx] || field.blocked[nz * side + x]))) continue;
                    var way = new Vector2(dx, dz);
                    float total = travelled + way.magnitude * (1 - .28f * Vector2.Dot(way.normalized, wind));
                    if (total >= distance[next] || total > range * 1.6f) continue;
                    if (distance[next] < float.MaxValue) open.Remove((distance[next], next));
                    distance[next] = total;
                    open.Add((total, next));
                }
        }

        for (int i = 0; i < count; i++)
        {
            if (distance[i] == float.MaxValue) continue;
            Vector2 at = field.Centre(i);
            // Broad and fine unevenness, so the front of the cloud forms tongues and bays instead of a smooth ring.
            float uneven = (Mathf.PerlinNoise(at.x * .13f + 3.1f, at.y * .13f + 7.7f) - .5f) * .75f +
                (Mathf.PerlinNoise(at.x * .37f + 11.3f, at.y * .37f + 1.9f) - .5f) * .3f;
            float reach = range - distance[i] * (1 + uneven);
            if (reach <= 0) continue;
            float value = Mathf.Lerp(WeakestStrength, 1, Mathf.SmoothStep(0, 1, reach / band));
            if (fade != null) value *= Mathf.Clamp01(fade(at));
            field.strength[i] = value < .05f ? 0 : value;
        }
        return field;
    }

    private static bool Stops(Collider collider)
    {
        if (collider.attachedRigidbody && !collider.attachedRigidbody.isKinematic) return false;
        if (collider.GetComponentInParent<HealthManager>()) return false;
        // Chain-link fences let the gas through.
        var item = collider.transform;
        for (int depth = 0; depth < 3 && item; depth++, item = item.parent)
            if (item.name.IndexOf("fence", StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.name.IndexOf("wire", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        return true;
    }

    private Vector2 Centre(int cell) => origin + new Vector2(cell % side, cell / side);

    /// <summary>0 in clean air, 1 deep in the cloud, for a character whose feet are at the position.</summary>
    public float Strength(Vector3 position)
    {
        // The gas hugs the ground: stairs and landings above it are clear.
        if (strength == null || position.y > 1.8f || position.y < -1.8f) return 0;
        float x = position.x - origin.x, z = position.z - origin.y;
        int x0 = Mathf.FloorToInt(x), z0 = Mathf.FloorToInt(z);
        float sum = 0, weight = 0;
        for (int dx = 0; dx <= 1; dx++)
            for (int dz = 0; dz <= 1; dz++)
            {
                int cx = x0 + dx, cz = z0 + dz;
                if (cx < 0 || cz < 0 || cx >= side || cz >= side || blocked[cz * side + cx]) continue;
                float part = (1 - Mathf.Abs(x - cx)) * (1 - Mathf.Abs(z - cz));
                sum += strength[cz * side + cx] * part; weight += part;
            }
        float value = weight > 0 ? sum / weight : 0;
        return value < .05f ? 0 : value;
    }

    public bool Near(Vector3 position, float distance)
    {
        if (strength == null) return false;
        var at = new Vector2(position.x, position.z);
        for (int i = 0; i < strength.Length; i++)
            if (strength[i] > 0 && (Centre(i) - at).sqrMagnitude <= distance * distance) return true;
        return false;
    }

    /// <summary>One flat square per cell whose strength lies in the band, as an emission surface around the pivot.</summary>
    public Mesh Surface(float from, float to, Vector3 pivot, out int cells)
    {
        var vertices = new List<Vector3>(); var triangles = new List<int>();
        cells = 0;
        for (int i = 0; strength != null && i < strength.Length; i++)
        {
            if (strength[i] <= 0 || strength[i] < from || strength[i] >= to) continue;
            Vector2 at = Centre(i);
            var middle = new Vector3(at.x, pivot.y, at.y) - pivot;
            int first = vertices.Count;
            vertices.Add(middle + new Vector3(-.5f, 0, -.5f)); vertices.Add(middle + new Vector3(-.5f, 0, .5f));
            vertices.Add(middle + new Vector3(.5f, 0, .5f)); vertices.Add(middle + new Vector3(.5f, 0, -.5f));
            triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            cells++;
        }
        if (cells == 0) return null;
        var mesh = new Mesh { name = "Gas surface" };
        mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        return mesh;
    }
}
