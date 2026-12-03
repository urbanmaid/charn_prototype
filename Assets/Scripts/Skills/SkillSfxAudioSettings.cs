using UnityEngine;
using UnityEngine.Audio;

// A Resources reference includes the existing mixer in builds without moving or copying it.
public sealed class SkillSfxAudioSettings : ScriptableObject
{
    [SerializeField] private AudioMixer masterMixer;

    public AudioMixerGroup ResolveSfxGroup()
    {
        if (masterMixer == null) return null;
        foreach (var group in masterMixer.FindMatchingGroups("SFX"))
            if (group.name == "SFX") return group;
        return null;
    }
}
