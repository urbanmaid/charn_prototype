using System;
using UnityEngine;

[Serializable]
public abstract class GadgetUseAction
{
    /// <summary>Reusable utility actions can keep their gadget after a successful activation.</summary>
    public virtual bool ConsumeAfterUse => true;

    protected abstract bool OnExecute(
        GameObject target);

    public bool Execute(GameObject target)
    {
        return OnExecute(target);
    }
}
public enum GadgetType
{
    Heal,
    Shield,
    Buff,
    EnemyDebuff,
    Damage,
    Interaction
}
