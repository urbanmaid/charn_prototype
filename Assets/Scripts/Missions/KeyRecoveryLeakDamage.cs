using UnityEngine;

/// <summary>
/// Breathing the vapor hurts more the longer it lasts and makes the controlled character stagger.
/// The edge of a cloud only stings; staying in it, or walking through its heart without cover, is fatal.
/// Only the controlled character is affected.
/// </summary>
[DisallowMultipleComponent]
public sealed class KeyRecoveryLeakDamage : MonoBehaviour
{
    public const float BaseDamagePerSecond = 35f;
    public const float DamageGrowthPerSecond = 45f;
    public const float RecoveryRate = 2f;
    // Applied to the animation speed value; .35 still ran at about 5 m/s in play testing.
    public const float SpeedInVapor = .15f;
    // Legs only give way once past the thin rim.
    public const float SlowFromStrength = .35f;

    private KeyRecoveryFuelControl control;
    private MoveBehaviour slowed;
    private PlayerHealth breathing;
    private float exposure;

    public void Configure(KeyRecoveryFuelControl owner) => control = owner;

    /// <summary>Seconds of recent breathing after one physics step.</summary>
    public static float NextExposure(float current, bool inVapor, float deltaTime) =>
        inVapor ? current + deltaTime : Mathf.Max(0f, current - RecoveryRate * deltaTime);

    public static float DamagePerSecond(float exposureSeconds) =>
        BaseDamagePerSecond + DamageGrowthPerSecond * exposureSeconds;

    private void FixedUpdate()
    {
        var current = AllySquadManager.Instance ? AllySquadManager.Instance.CurrentPlayer : PlayerControlResolver.Resolve(null);
        PlayerHealth player = null;
        if (current) current.TryGetComponent(out player);
        // A new controlled character starts with clean lungs.
        if (player != breathing)
        {
            Release();
            breathing = player;
        }
        if (control == null || !control.LeakActive || player == null || player.dead)
        {
            Release();
            return;
        }
        bool sheltered = control.Sheltered(player);
        float strength = sheltered ? 0 : control.GasStrength(player.transform.position);
        bool inVapor = strength > 0;
        // Thin gas fills the lungs more slowly.
        exposure = NextExposure(exposure, inVapor, inVapor ? Time.fixedDeltaTime * strength : Time.fixedDeltaTime);
        if (!inVapor)
        {
            Restore();
            return;
        }
        if (strength < SlowFromStrength) Restore();
        else if (!slowed && player.TryGetComponent(out slowed)) slowed.AddSpeedModifier(SpeedInVapor);
        player.TakeDamage(player.transform.position, Vector3.zero, strength * DamagePerSecond(exposure) * Time.fixedDeltaTime,
            null, null, HealthManager.DamageType.Environment);
    }

    private void Restore()
    {
        if (slowed) slowed.RemoveSpeedModifier(SpeedInVapor);
        slowed = null;
    }

    private void Release()
    {
        Restore();
        exposure = 0;
    }

    private void OnDisable() => Release();
}
