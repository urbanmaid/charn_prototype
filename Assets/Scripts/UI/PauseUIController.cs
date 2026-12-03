using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Keep this root enabled; its CanvasGroup controls the pause screen visibility.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasGroup))]
[DefaultExecutionOrder(-200)]
public sealed class PauseUIController : MonoBehaviour
{
    [Header("Pause Screen")]
    [SerializeField] private CanvasGroup pauseGroup;
    [Tooltip("일시정지 중 숨길 UI입니다. 재개하면 각 UI의 기존 활성 상태를 복원합니다.")]
    [SerializeField] private GameObject[] uiToHide = new GameObject[0];

    [Header("Buttons")]
    [SerializeField] private Button resumeButton;
    [UnityEngine.Serialization.FormerlySerializedAs("statisticsButton")]
    [SerializeField] private Button manualButton;
    private PausePanels panels;
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button returnToMenuButton;
    [SerializeField] private string menuScenePath = "Assets/Scenes/Outgame/Menu.unity";

    [Header("Input")]
    [SerializeField] private InputActionReference pauseActionReference;
    private InputAction pauseAction;

    private readonly OverlayUIVisibility restUIVisibility = new OverlayUIVisibility();
    private readonly object allUIHiddenOwner = new object();
    public bool IsAllUIHidden { get; private set; }

    public OverlayUIVisibility RestUIVisibility => restUIVisibility;
    private float previousTimeScale;
    private GameObject previousSelection;
    private int lastToggleFrame = -1;
    private CursorLockMode previousCursorLock;
    private bool previousCursorVisible;

    public const string DefaultMenuScenePath = "Assets/Scenes/Outgame/Menu.unity";
    public string MenuScenePath => menuScenePath;
    private readonly HashSet<Object> timeStopOwners = new HashSet<Object>();
    public float ResumeTimeScale => timeStopOwners.Count > 0 ? previousTimeScale : Time.timeScale;
    public bool IsPaused { get; private set; }
    private static bool RecoverySuspended => FindAnyObjectByType<Charm.Mechanism.Missions.StageResumeCoordinator>() is { IsSuspended: true };

    private void Awake()
    {
        if (pauseGroup == null) pauseGroup = GetComponent<CanvasGroup>();
        SetVisible(false);
        Bind(resumeButton, ResumeGame);
        Bind(manualButton, ShowManual);
        Bind(settingsButton, ShowSettings);
        if (manualButton != null && settingsButton != null)
        {
            var label = manualButton.GetComponentInChildren<TMPro.TMP_Text>(true);
            if (label != null) label.text = "조작키 설명서";
            var parent = manualButton.GetComponentInParent<Canvas>(true);
            var prefab = Resources.Load<PausePanels>("Controls/PausePanels");
            if (parent != null && prefab != null)
                panels = Instantiate(prefab, parent.transform, false);
        }
        Bind(returnToMenuButton, ReturnToMenu);
    }

    private void OnEnable()
    {
        InputAction source = pauseActionReference != null ? pauseActionReference.action : null;
        if (source == null)
        {
            foreach (var player in FindObjectsByType<PlayerInput>())
            {
                source = player.actions != null ? player.actions.FindAction("Player/Pause", false) : null;
                if (source != null) break;
            }
        }
        if (source == null)
            source = Resources.Load<InputActionAsset>("Controls/PlayerControls")?.FindAction("Player/Pause", false);
        if (source == null)
        {
            Debug.LogError("[PauseUI] Player/Pause input action is missing.", this);
            return;
        }

        // Keep Pause independent of player/map activation so the menu can always resume.
        pauseAction = source.Clone();
        pauseAction.performed += OnPausePerformed;
        GameplayCursor.PauseAction = pauseAction;
        pauseAction.Enable();
    }

    private void OnPausePerformed(InputAction.CallbackContext context) => TogglePause();

    public void ConfigureForSkillTest(Canvas screen)
    {
        if (screen == null) return;
        // Awake hid the serialized wrapper. Reset it before handing visibility to
        // the Canvas group: parent alpha multiplies child alpha, even across canvases.
        var previousGroup = pauseGroup;
        pauseGroup = screen.GetComponent<CanvasGroup>();
        if (pauseGroup == null) pauseGroup = screen.gameObject.AddComponent<CanvasGroup>();
        if (previousGroup != null && previousGroup != pauseGroup)
        {
            previousGroup.alpha = 1f;
            previousGroup.interactable = true;
            previousGroup.blocksRaycasts = true;
        }
        screen.gameObject.SetActive(true);
        screen.enabled = true;
        screen.renderMode = RenderMode.ScreenSpaceOverlay;
        screen.sortingOrder = 200;
        if (screen.GetComponent<GraphicRaycaster>() == null) screen.gameObject.AddComponent<GraphicRaycaster>();
        var hidden = new List<GameObject>();
        foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
        {
            if (canvas == screen || screen.transform.IsChildOf(canvas.transform) ||
                canvas.gameObject.scene != gameObject.scene || !canvas.isRootCanvas ||
                canvas.transform.IsChildOf(transform) || transform.IsChildOf(canvas.transform)) continue;
            hidden.Add(canvas.gameObject);
        }
        uiToHide = hidden.ToArray();
        var background = screen.transform.Find("Image");
        if (background != null && background.TryGetComponent<Image>(out var dimmer))
        {
            dimmer.color = new Color(.015f, .025f, .045f, .72f);
            dimmer.raycastTarget = true;
        }
        var panel = screen.transform.Find("Layer_ProfileManagement") as RectTransform;
        if (panel != null)
        {
            panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.zero;
            panel.anchoredPosition = new Vector2(40, 20);
        }
        SetVisible(IsPaused);
    }

    private void OnDisable()
    {
        SetAllUIHidden(false);
        if (pauseAction != null)
        {
            if (GameplayCursor.PauseAction == pauseAction) GameplayCursor.PauseAction = null;
            pauseAction.performed -= OnPausePerformed;
            pauseAction.Disable();
            pauseAction.Dispose();
            pauseAction = null;
        }
        ResumeGame();
        restUIVisibility.Release(this);
    }

    private void OnDestroy()
    {
        Unbind(resumeButton, ResumeGame);
        Unbind(manualButton, ShowManual);
        Unbind(settingsButton, ShowSettings);
        Unbind(returnToMenuButton, ReturnToMenu);
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.uKey.wasPressedThisFrame &&
            (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed))
            SetAllUIHidden(!IsAllUIHidden);

    }

    private void LateUpdate()
    {
        // Include UI spawned or activated while the global hide toggle is on.
        if (IsAllUIHidden) HideAllCanvases();
    }

    public void SetAllUIHidden(bool hidden)
    {
        IsAllUIHidden = hidden;
        if (hidden) HideAllCanvases();
        else restUIVisibility.Release(allUIHiddenOwner);
    }

    private void HideAllCanvases()
    {
        // Disable rendering and raycasts, keeping this controller and UI logic alive.
        foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            restUIVisibility.HideCanvas(allUIHiddenOwner, canvas);
    }

    public void TogglePause()
    {
        if (lastToggleFrame == Time.frameCount || !isActiveAndEnabled) return;
        lastToggleFrame = Time.frameCount;
        if (IsPaused && panels != null && panels.IsOpen) ClosePanel();
        else if (IsPaused) ResumeGame();
        else PauseGame();
    }

    public void PauseGame()
    {
        if (IsPaused || !isActiveAndEnabled || KeyRecoveryCrashCutscene.BlocksPause || RecoverySuspended) return;
        IsPaused = true;
        previousCursorLock = Cursor.lockState;
        previousCursorVisible = Cursor.visible;
        previousSelection = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;

        // Hide UI
        SetRestUIVisibility();

        // Stop Time scale
        SetTimeScale(true);

        // Set all units reset to control button-controls
        GameplayCursor.SetUIOpen(this, true);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SetVisible(true);
        if (EventSystem.current != null && resumeButton != null)
            EventSystem.current.SetSelectedGameObject(resumeButton.gameObject);
    }

    public void ResumeGame()
    {
        if (!IsPaused) return;
        if (panels != null && panels.IsOpen) ClosePanel();
        IsPaused = false;
        SetVisible(false);

        // Reset time scale
        SetTimeScale(false);

        // Set rest ui visible
        SetRestUIVisibility(true);

        // Reset all units reset to prevent control with button
        GameplayCursor.SetUIOpen(this, false);
        Cursor.lockState = RecoverySuspended ? CursorLockMode.None : previousCursorLock;
        Cursor.visible = RecoverySuspended || previousCursorVisible;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(previousSelection != null && previousSelection.activeInHierarchy
                ? previousSelection : null);
    }

    public void SetTimeScale(bool stopped)
    {
        SetTimeScale(this, stopped);
    }

    public void SetTimeScale(Object owner, bool stopped)
    {
        if (owner == null) return;
        if (stopped)
        {
            if (timeStopOwners.Contains(owner)) return;
            if (timeStopOwners.Count == 0) previousTimeScale = Time.timeScale;
            timeStopOwners.Add(owner);
            Time.timeScale = 0f;
        }
        else if (timeStopOwners.Remove(owner))
        {
            Time.timeScale = timeStopOwners.Count > 0 || RecoverySuspended ? 0f : previousTimeScale;
        }
    }

    public void ShowManual() => OpenPanel(true);
    public void ShowSettings() => OpenPanel(false);

    private void OpenPanel(bool manual)
    {
        if (!IsPaused || panels == null || panels.IsOpen) return;
        SetMenuButtonsVisible(false);
        panels.Open(manual, ClosePanel);
    }

    private void ClosePanel()
    {
        bool manual = panels.ManualIsOpen;
        panels.Close();
        SetMenuButtonsVisible(true);
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject((manual ? manualButton : settingsButton).gameObject);
    }

    private void SetMenuButtonsVisible(bool visible)
    {
        resumeButton.gameObject.SetActive(visible);
        manualButton.gameObject.SetActive(visible);
        settingsButton.gameObject.SetActive(visible);
        returnToMenuButton.gameObject.SetActive(visible);
    }

    public void ReturnToMenu()
    {
        var checkpoint = FindAnyObjectByType<Charm.Mechanism.Missions.StageResumeCoordinator>();
        if (checkpoint != null)
        {
            checkpoint.RequestMenuExit(menuScenePath, false);
            return;
        }
        LoadMenuScene(menuScenePath);
    }

    public static void LoadMenuScene(string menuScenePath)
    {
        if (!Application.CanStreamedLevelBeLoaded(menuScenePath))
        {
            Debug.LogError("[PauseUI] 메뉴 씬을 불러올 수 없습니다. Build Settings를 확인해 주세요: " + menuScenePath);
            return;
        }
        var pause = FindAnyObjectByType<PauseUIController>();
        if (pause != null) pause.ResumeGame();
        Time.timeScale = 1f;
        // The outgame scene must start with a free cursor even if the gameplay camera unloads later.
        GameplayCursor.SetCaptured(false);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SceneManager.LoadScene(menuScenePath, LoadSceneMode.Single);
    }

    public void SetRestUIVisibility()
    {
        SetRestUIVisibility(false);
    }

    public void SetRestUIVisibility(bool visible)
    {
        SetRestUIVisibility(this, visible);
    }

    public void SetRestUIVisibility(Component owner, bool visible)
    {
        if (owner == null) return;
        if (visible)
        {
            restUIVisibility.Release(owner);
            return;
        }
        if (uiToHide == null) return;
        foreach (GameObject ui in uiToHide)
        {
            // Disabling this root (or an ancestor) would also disable the Pause listener.
            if (ui == null || transform.IsChildOf(ui.transform) || ui.transform.IsChildOf(transform) ||
                (pauseGroup != null && pauseGroup.transform.IsChildOf(ui.transform))) continue;
            // A requesting overlay and its hierarchy must remain visible.
            if (owner.transform.IsChildOf(ui.transform) || ui.transform.IsChildOf(owner.transform)) continue;
            restUIVisibility.Hide(owner, ui);
        }
    }

    private void SetVisible(bool visible)
    {
        if (pauseGroup == null) return;
        pauseGroup.alpha = visible ? 1f : 0f;
        pauseGroup.interactable = visible;
        pauseGroup.blocksRaycasts = visible;
    }

    private static void Bind(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null) button.onClick.AddListener(action);
    }

    private static void Unbind(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null) button.onClick.RemoveListener(action);
    }
}
