using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class GoalBeaconSFX : MonoBehaviour
{
    public static GoalBeaconSFX instance;
    public List<MissionGoalBeacon> beacons = new();
    [Header("Radar scan SFX")]
    [SerializeField] AudioClip beaconClip;
    [SerializeField] AudioSource audioSource;
    [SerializeField, Range(0f, 1f)] float radarPingVolume = .35f;

    public void PlayRadarPing()
    {
        if (isActiveAndEnabled && audioSource && audioSource.isActiveAndEnabled && beaconClip)
            audioSource.PlayOneShot(beaconClip, radarPingVolume);
    }

    private void Awake()
    {
        instance = this;
    }

    private void OnEnable()
    {
        UpdateCurrentBeacons();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // Also supports explicit refreshes from mission initialization.
    public void UpdateCurrentBeacons()
    {
        beacons = FindObjectsByType<MissionGoalBeacon>()
            .Where(beacon => beacon.isActiveAndEnabled).ToList();
    }

    public void RegisterBeacon(MissionGoalBeacon beacon)
    {
        if (beacon == null || !beacon.isActiveAndEnabled) return;
        beacons ??= new List<MissionGoalBeacon>();
        if (!beacons.Contains(beacon)) beacons.Add(beacon);
    }

    public void UnregisterBeacon(MissionGoalBeacon beacon)
    {
        beacons?.Remove(beacon);
    }
}
