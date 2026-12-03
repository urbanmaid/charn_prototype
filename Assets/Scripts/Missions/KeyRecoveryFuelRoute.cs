using System.Collections.Generic;
using Charm.Mechanism.Missions;
using UnityEngine;

/// <summary>Moves one recovery box to the crash site inside the contaminated yard.</summary>
[DisallowMultipleComponent]
public sealed class KeyRecoveryFuelRoute : MonoBehaviour
{
    public static readonly Vector3 StoragePosition = new Vector3(137.2f, .05f, 39.1f);
    public static Vector2 StoragePositionXZ => new Vector2(StoragePosition.x, StoragePosition.z);
    [SerializeField, HideInInspector] private StageRoutePoint key;
    [SerializeField, HideInInspector] private Vector3 originalPosition;
    [SerializeField, HideInInspector] private float originalRadius;
    [SerializeField, HideInInspector] private BoxCollider pickupTrigger;
    [SerializeField, HideInInspector] private Vector3 originalTriggerSize, originalTriggerCenter;

    public static void Install(Transform stage, IReadOnlyList<GameObject> missionObjects)
    {
        if (!stage || stage.GetComponent<KeyRecoveryFuelRoute>()) return;
        StageRoutePoint target = null;
        foreach (var root in missionObjects)
        {
            if (!root) continue;
            foreach (var point in root.GetComponentsInChildren<StageRoutePoint>(true))
                if (point.Id == "key_goal_05" && point.ObjectiveType == MissionObjectiveType.CollectItems) target = point;
        }
        if (!target) return;
        var route = stage.gameObject.AddComponent<KeyRecoveryFuelRoute>();
        route.key = target; route.originalPosition = target.transform.position; route.originalRadius = target.InteractionRadius;
        target.SetPlacement(StoragePosition, 1f);
        if (target.TryGetComponent<BoxCollider>(out var trigger) && trigger.isTrigger)
        {
            route.pickupTrigger = trigger; route.originalTriggerSize = trigger.size; route.originalTriggerCenter = trigger.center;
            Vector3 scale = target.transform.lossyScale;
            trigger.center = new Vector3(0, 1 / Mathf.Abs(scale.y), 0);
            trigger.size = new Vector3(2 / Mathf.Abs(scale.x), 2 / Mathf.Abs(scale.y), 2 / Mathf.Abs(scale.z));
        }
    }

    // The key cannot be taken out of the cloud: the valve has to be closed first.
    private void Update()
    {
        if (!key) return;
        var control = GetComponent<KeyRecoveryFuelControl>();
        key.Locked = control && control.LeakActive;
    }

    private void OnDestroy()
    {
        if (key)
        {
            key.Locked = false;
            key.SetPlacement(originalPosition, originalRadius);
        }
        if (pickupTrigger) { pickupTrigger.size = originalTriggerSize; pickupTrigger.center = originalTriggerCenter; }
    }
}
