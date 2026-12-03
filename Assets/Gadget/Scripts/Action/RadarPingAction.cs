using UnityEngine;

[System.Serializable]
public sealed class RadarPingAction : GadgetUseAction
{
    public override bool ConsumeAfterUse => false;

    protected override bool OnExecute(GameObject target)
    {
        return target != null && KeyRecoveryRadar.Instance != null
            && KeyRecoveryRadar.Instance.TryPing(target.transform);
    }
}
