using System;
using UnityEngine;

/// <summary>
/// Effect Data of ingame running, applied to player or other character
/// </summary>
[CreateAssetMenu(fileName = "UnitIconEffectStorage", menuName = "Scriptable Objects/UnitIconEffectStorage")]
public class IngameEffectIconStorage : ScriptableObject
{
    [Header("Icon List")]
    //[ArrayElementTitle("Icon List")]
    public IngameEffectIcon[] iconArray;
}

[Serializable]
public class IngameEffectIcon
{
    // Stable icon key; no effect instance needs to survive a domain reload.
    public string effectTypeName;
    // Retained only to migrate previously authored assets without losing mappings.
    [SerializeReference, HideInInspector] public IngameEffectData behavior;
    public Sprite sprite;
    public Color color;

    public bool Matches(IngameEffectData effect)
    {
        if (effect == null) return false;
        string key = string.IsNullOrEmpty(effectTypeName) ? behavior?.GetType().FullName : effectTypeName;
        if (key == "IEAttackMagazine") key = nameof(IEAttackMagazineCapacity);
        return effect.GetType().FullName == key;
    }
}
