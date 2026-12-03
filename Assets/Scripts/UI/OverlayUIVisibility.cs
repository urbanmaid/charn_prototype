using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Shares suppression requests without overwriting the original UI state.</summary>
public sealed class OverlayUIVisibility
{
    private sealed class State
    {
        public readonly HashSet<object> Owners = new HashSet<object>();
        public bool Enabled;
    }

    private readonly Dictionary<Object, State> states = new Dictionary<Object, State>();

    public void Hide(object owner, GameObject target)
    {
        if (owner == null || target == null) return;
        var canvases = target.GetComponentsInChildren<Canvas>(true);
        if (canvases.Length == 0)
        {
            Suppress(owner, target);
            return;
        }
        foreach (var canvas in canvases) Suppress(owner, canvas);
        foreach (var raycaster in target.GetComponentsInChildren<GraphicRaycaster>(true))
            Suppress(owner, raycaster);
    }

    public void HideCanvas(object owner, Canvas canvas)
    {
        if (owner == null || canvas == null) return;
        Suppress(owner, canvas);
        foreach (var raycaster in canvas.GetComponents<GraphicRaycaster>())
            Suppress(owner, raycaster);
    }

    private void Suppress(object owner, Object target)
    {
        if (!states.TryGetValue(target, out var state))
        {
            state = new State
            {
                Enabled = target is Behaviour behaviour ? behaviour.enabled : ((GameObject)target).activeSelf
            };
            states.Add(target, state);
        }
        state.Owners.Add(owner);
        SetEnabled(target, false);
    }

    public void Release(object owner)
    {
        // Remove entries before restoring: SetActive can invoke other UI callbacks.
        var restore = new List<KeyValuePair<Object, State>>();
        foreach (var entry in states)
        {
            if (!entry.Value.Owners.Remove(owner) || entry.Value.Owners.Count > 0) continue;
            restore.Add(entry);
        }
        foreach (var entry in restore) states.Remove(entry.Key);
        foreach (var entry in restore)
            if (entry.Key != null) SetEnabled(entry.Key, entry.Value.Enabled);
    }

    private static void SetEnabled(Object target, bool enabled)
    {
        if (target is Behaviour behaviour) behaviour.enabled = enabled;
        else ((GameObject)target).SetActive(enabled);
    }
}
