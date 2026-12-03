using UnityEngine;

public class HUDArrayFSMDistNotifier : MonoBehaviour
{
    public const byte Hidden = 0;
    public const byte Gathering = 1;
    public const byte Separation = 2;

    [SerializeField] private CanvasGroup statusOnGathering, statusOnSeparation;
    private byte status = Hidden;
    private float blinkStartedAt;
    private const float BlinkPeriod = 1f;
    private const float DisplayDuration = 4f;

    private void OnEnable()
    {
        RefreshVisibility();
    }

    private void OnDisable()
    {
        ApplyAlpha(0f);
    }

    private void Update()
    {
        RefreshVisibility();
    }

    // 0: hidden, 1: gathering, 2: separation.
    public void SetStatus(byte s)
    {
        status = s == Gathering || s == Separation ? s : Hidden;
        blinkStartedAt = Time.unscaledTime;
        RefreshVisibility();
    }

    private void RefreshVisibility()
    {
        float elapsed = Time.unscaledTime - blinkStartedAt;
        if (elapsed >= DisplayDuration) status = Hidden;
        float phase = Mathf.Repeat(elapsed, BlinkPeriod);
        ApplyAlpha(isActiveAndEnabled && phase < BlinkPeriod * 0.5f ? 1f : 0f);
    }

    private void ApplyAlpha(float alpha)
    {
        if (statusOnGathering != null)
            statusOnGathering.alpha = status == Gathering ? alpha : 0f;
        if (statusOnSeparation != null)
            statusOnSeparation.alpha = status == Separation ? alpha : 0f;
    }
}
