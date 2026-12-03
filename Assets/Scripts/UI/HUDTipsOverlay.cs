using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Video;

[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasGroup))]
public class HUDTipsOverlay : MonoBehaviour
{
    [SerializeField] TextMeshProUGUI textTitle, textDesc;
    [SerializeField, Min(0.1f)] private float skipHoldDuration = 1f;
    [SerializeField] Image skipHoldDisplay;
    [SerializeField, Min(0f)] private float fadeDuration = 0.5f;

    [Header("External")]
    [SerializeField] private PauseUIController pauseUI;
    private OverlayUIVisibility restUIVisibility;
    public static HUDTipsOverlay instance;
    private VideoPlayer videoPlayer;
    private CanvasGroup cvg;
    private PlayerInput playerInput;
    private float skipHeldTime;
    private bool waitForJumpRelease;
    private bool isFading;

    public bool IsVisible { get; private set; }

    private void Awake()
    {
        Initialize();
    }

    private void Initialize()
    {
        if (cvg != null) return;
        cvg = GetComponent<CanvasGroup>();
        videoPlayer = GetComponentInChildren<VideoPlayer>(true);

        // Set video player
        if (videoPlayer != null)
        {
            videoPlayer.playOnAwake = false;
            videoPlayer.isLooping = true;
            videoPlayer.errorReceived += OnVideoError;
        }

        // Start hidden without animating or retaining pause ownership.
        HideImmediately();
    }

    private void OnEnable()
    {
        // Get pause ui when enabled
        pauseUI = FindAnyObjectByType<PauseUIController>();

        instance = this;
    }

    private void Update()
    {
        if (isFading && cvg != null)
        {
            float target = IsVisible ? 1f : 0f;
            cvg.alpha = fadeDuration <= 0f ? target :
                Mathf.MoveTowards(cvg.alpha, target, Time.unscaledDeltaTime / fadeDuration);
            if (cvg.alpha == target)
            {
                isFading = false;
                if (!IsVisible) HideImmediately();
            }
        }
        if (!IsVisible) return;

        bool jumpHeld = IsJumpHeld();
        // The tip itself stops game time; only a covering pause menu blocks dismissal.
        if ((pauseUI != null && pauseUI.IsPaused) || !Application.isFocused)
        {
            skipHeldTime = 0f;
            waitForJumpRelease = true;
            return;
        }

        // A jump already held when opening the tip must not dismiss it.
        if (waitForJumpRelease)
        {
            if (!jumpHeld) waitForJumpRelease = false;
            return;
        }

        skipHeldTime = jumpHeld ? skipHeldTime + Time.unscaledDeltaTime : 0f;
        if (skipHeldTime >= Mathf.Max(0.1f, skipHoldDuration)) HideTips();
        if(skipHoldDisplay)
        {
            skipHoldDisplay.fillAmount = skipHeldTime / skipHoldDuration;
        }
    }

    private bool IsJumpHeld()
    {
        if (playerInput == null || !playerInput.isActiveAndEnabled)
            playerInput = FindAnyObjectByType<PlayerInput>();

        var jumpAction = playerInput != null && playerInput.actions != null
            ? playerInput.actions.FindAction("Jump", false)
            : null;
        return jumpAction != null && jumpAction.enabled && jumpAction.IsPressed();
    }

    /// <summary>Shows a looping gameplay tip until dismissed or explicitly hidden.</summary>
    public void ShowTips(VideoClip targetClip, string title = null, string content = null)
    {
        Initialize();
        if (targetClip == null)
        {
            HideTips();
            return;
        }
        if (!isActiveAndEnabled) return;
        if (videoPlayer == null)
        {
            Debug.LogWarning("[HUDTipsOverlay] A child VideoPlayer is required to show tips.", this);
            return;
        }

        // Show content
        if (textTitle != null) textTitle.text = title ?? string.Empty;
        if (textDesc != null) textDesc.text = content ?? string.Empty;
        skipHeldTime = 0f;
        waitForJumpRelease = IsJumpHeld();
        SetVisible(true);
        if (skipHoldDisplay != null) skipHoldDisplay.fillAmount = 0f;
        isFading = fadeDuration > 0f && cvg.alpha < 1f;
        if (!isFading) cvg.alpha = 1f;

        // Play video
        videoPlayer.Stop();
        videoPlayer.source = VideoSource.VideoClip;
        videoPlayer.clip = targetClip;
        videoPlayer.Play();
    }

    public void HideTips()
    {
        IsVisible = false;
        skipHeldTime = 0f;
        waitForJumpRelease = false;
        if (skipHoldDisplay != null) skipHoldDisplay.fillAmount = 0f;
        if (cvg != null) cvg.interactable = false;
        if (!isActiveAndEnabled || cvg == null || fadeDuration <= 0f || cvg.alpha <= 0f)
        {
            HideImmediately();
            return;
        }
        // Keep the content, input blocking and pause until the fade-out completes.
        isFading = true;
    }

    private void HideImmediately()
    {
        isFading = false;
        if (cvg != null) cvg.alpha = 0f;
        if (skipHoldDisplay != null) skipHoldDisplay.fillAmount = 0f;
        // Reset video sequence
        skipHeldTime = 0f;
        waitForJumpRelease = false;
        SetVisible(false);
        if (videoPlayer != null)
        {
            videoPlayer.Stop();
            videoPlayer.clip = null;
        }

        // Reset content
        if (textTitle != null) textTitle.text = string.Empty;
        if (textDesc != null) textDesc.text = string.Empty;
    }

    private void SetVisible(bool visible)
    {
        IsVisible = visible;
        if (visible && restUIVisibility == null)
        {
            if (pauseUI == null) pauseUI = FindAnyObjectByType<PauseUIController>();
            if (pauseUI != null)
            {
                restUIVisibility = pauseUI.RestUIVisibility;
                pauseUI.SetRestUIVisibility(this, false);
                pauseUI.SetTimeScale(this, true);
            }
        }
        else if (!visible && restUIVisibility != null)
        {
            var visibility = restUIVisibility;
            restUIVisibility = null;
            visibility.Release(this);
            if (pauseUI != null) pauseUI.SetTimeScale(this, false);
        }
        if (cvg == null) return;
        cvg.interactable = visible;
        cvg.blocksRaycasts = visible;
    }

    private void OnVideoError(VideoPlayer source, string message)
    {
        Debug.LogWarning($"[HUDTipsOverlay] Video playback failed: {message}", this);
        HideTips();
    }

    private void OnDisable()
    {
        HideImmediately();
        if (instance == this) instance = null;
    }

    private void OnDestroy()
    {
        if (videoPlayer != null) videoPlayer.errorReceived -= OnVideoError;
        if (instance == this) instance = null;
    }
}
