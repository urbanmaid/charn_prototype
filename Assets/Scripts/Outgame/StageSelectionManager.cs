using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class StageSelectionManager : MonoBehaviour, IMenuSceneUIUnit
{
    [Header("Menu Scene Camera")]
    [Tooltip("이 UI를 표시할 때 활성화할 카메라 오브젝트. 비워 두면 이전 메뉴 시점을 유지합니다.")]
    [SerializeField] private GameObject menuSceneCamera;

    public GameObject CameraObject => menuSceneCamera;
    public bool IsMenuSceneUIVisible => isActiveAndEnabled && stageSelectionGroup != null && stageSelectionGroup.gameObject.activeInHierarchy && stageSelectionGroup.alpha > 0f;

    public void SetCameraPosOfUIUnit()
    {
        if (MenuSceneManager.Instance != null)
            MenuSceneManager.Instance.ActivateMenuCamera(menuSceneCamera);
    }

    [SerializeField] private CanvasGroup stageSelectionGroup;
    [SerializeField] private Button closeButton;
    [SerializeField] private Button startStageButton;
    [SerializeField] private StageSceneTransitionManager stageSceneTransitionManager;
    public static StageSelectionManager Instance { get; private set; }
    public static StageMetaData SelectedStageMetaData { get; private set; }

    [Header("Stage List")]
    [SerializeField] private StageSelectionUnitButton stageUnitPrefab;
    [SerializeField] private Transform stageListRoot;
    [SerializeField] private bool usingStageIndexOrder;

    [Header("Stage Details")]
    [SerializeField] private StageDetailedInfoDisplayUnit detailedInfoDisplayUnit;
    [SerializeField] private string[] rankTitles =
    {
        "Achieved",
        "Stunning",
        "Perfect",
        "Outstanding"
    };

    [Header("Save Data")]
    [SerializeField] private SaveDataManager saveDataManager;

    private readonly List<StageSelectionUnitButton> stageUnits = new List<StageSelectionUnitButton>();
    private StageSelectionUnitButton focusedStageUnit;

    public StageMetaData FocusedStage => focusedStageUnit == null ? null : focusedStageUnit.StageMetaData;
    public bool UsingStageIndexOrder
    {
        get => usingStageIndexOrder;
        set => usingStageIndexOrder = value;
    }

    public string[] RankTitles => rankTitles;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (stageListRoot != null && stageListRoot.GetComponent<LayoutGroup>() == null)
        {
            Debug.LogWarning("스테이지 목록 오브젝트에 LayoutGroup을 추가해 주세요.", stageListRoot);
        }

        BindActionButtons();
        CreateNightModeToggle();
        RefreshStageList();
    }

    private void BindActionButtons()
    {
        if (closeButton != null)
            closeButton.onClick.AddListener(HideLayer);
        if (startStageButton != null)
            startStageButton.onClick.AddListener(StartFocusedStage);
    }


    private Image nightTrack, nightBackground;
    private RectTransform nightKnob;
    private TMP_Text nightLabel;
    private readonly List<UnityEngine.Object> nightSwitchArt = new List<UnityEngine.Object>();

    // A switch beside the start button, built from that button so it matches the menu.
    private void CreateNightModeToggle()
    {
        if (startStageButton == null) return;
        Button toggle = Instantiate(startStageButton, startStageButton.transform.parent);
        toggle.name = "Night mode toggle";
        toggle.interactable = true;
        // The copy must not start the stage.
        toggle.onClick = new Button.ButtonClickedEvent();
        toggle.onClick.AddListener(() =>
        {
            StageTimeOfDay.NightModeEnabled = !StageTimeOfDay.NightModeEnabled;
            ShowNightMode();
        });
        var rect = (RectTransform)toggle.transform;
        var start = (RectTransform)startStageButton.transform;
        rect.sizeDelta = new Vector2(360f, start.sizeDelta.y);
        rect.anchoredPosition = start.anchoredPosition + Vector2.left * (start.rect.width + 20f);

        nightLabel = toggle.GetComponentInChildren<TMP_Text>(true);
        foreach (Image image in toggle.GetComponentsInChildren<Image>(true))
        {
            if (image.name == "Image") nightTrack = image;
            else if (nightBackground == null) nightBackground = image;
        }
        if (nightTrack == null) return;
        // The start button's icon becomes the track of the switch.
        nightTrack.sprite = RoundedSprite(128, 64);
        nightTrack.preserveAspect = false;
        nightTrack.raycastTarget = false;
        nightTrack.rectTransform.sizeDelta = new Vector2(72f, 36f);
        nightKnob = new GameObject("Knob", typeof(RectTransform)).GetComponent<RectTransform>();
        nightKnob.SetParent(nightTrack.transform, false);
        nightKnob.sizeDelta = new Vector2(28f, 28f);
        Image knob = nightKnob.gameObject.AddComponent<Image>();
        knob.sprite = RoundedSprite(64, 64);
        knob.raycastTarget = false;
        if (nightLabel != null)
        {
            RectTransform text = nightLabel.rectTransform;
            text.anchorMin = Vector2.zero;
            text.anchorMax = Vector2.one;
            text.offsetMin = new Vector2(108f, 0f);
            text.offsetMax = new Vector2(-12f, 0f);
            nightLabel.textWrappingMode = TextWrappingModes.NoWrap;
        }
        ShowNightMode();
    }

    private void ShowNightMode()
    {
        bool night = StageTimeOfDay.NightModeEnabled;
        if (nightLabel != null)
        {
            nightLabel.text = night ? "야간 모드 켜짐" : "야간 모드 꺼짐";
            nightLabel.color = night ? Color.white : new Color(0.09f, 0.12f, 0.22f);
        }
        if (nightBackground != null)
            nightBackground.color = night ? new Color(0.13f, 0.17f, 0.31f, 0.96f) : new Color(0.96f, 0.96f, 0.97f, 0.96f);
        if (nightTrack != null)
            nightTrack.color = night ? new Color(0.16f, 0.4f, 1f) : new Color(0.66f, 0.69f, 0.76f);
        if (nightKnob != null)
            nightKnob.anchoredPosition = new Vector2(night ? 18f : -18f, 0f);
    }

    // A white capsule (a circle when square) with a smooth edge.
    private Sprite RoundedSprite(int width, int height)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[width * height];
        float radius = height * 0.5f;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float nearest = Mathf.Clamp(x + 0.5f, radius, width - radius);
                float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(nearest, radius));
                pixels[y * width + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(radius - distance) * 255));
            }
        texture.SetPixels32(pixels);
        texture.Apply();
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f));
        nightSwitchArt.Add(texture);
        nightSwitchArt.Add(sprite);
        return sprite;
    }

    private void OnDestroy()
    {
        foreach (UnityEngine.Object art in nightSwitchArt)
            if (art != null) Destroy(art);

        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(HideLayer);
        }

        if (startStageButton != null)
        {
            startStageButton.onClick.RemoveListener(StartFocusedStage);
        }

        if (Instance == this)
        {
            Instance = null;
        }
    }

    public void HideLayer()
    {
        SetLayerVisible(false);
    }

    /// <summary>
    /// 현재 포커스된 스테이지를 게임플레이 전용 씬에서 시작한다.
    /// </summary>
    public void StartFocusedStage()
    {
        GameplayDiagnostics.Step("START BUTTON clicked; focused=" + (FocusedStage == null ? "none" : FocusedStage.name));
        if (FocusedStage == null)
        {
            Debug.LogWarning("시작할 스테이지를 먼저 선택해 주세요.", this);
            return;
        }

        if (stageSceneTransitionManager == null)
        {
            Debug.LogWarning("StageSelectionManager에 StageSceneTransitionManager가 할당되지 않았습니다.", this);
            return;
        }

        stageSceneTransitionManager.LoadSelectedStageScene();
    }

    public void SetLayerVisible(bool visible)
    {
        if (stageSelectionGroup == null)
        {
            return;
        }

        stageSelectionGroup.alpha = visible ? 1f : 0f;
        stageSelectionGroup.interactable = visible;
        stageSelectionGroup.blocksRaycasts = visible;
        if (MenuSceneManager.Instance != null) MenuSceneManager.Instance.RefreshUIUnitCamera(this);
        MenuControllerNavigation.SetPanel(stageSelectionGroup.transform, visible, HideLayer);

        if (visible && SaveDataDisplay.Instance != null)
        {
            SaveDataDisplay.Instance.HideAuxMenu();
        }

        if (visible)
        {
            RefreshStageRankDisplays();
        }

        if(MenuSceneManager.Instance)
        {
            MenuSceneManager.Instance.SetIngameMenuLayerVisible(!visible);
        }
    }

    /// <summary>
    /// Resources 내부의 모든 StageMetaData를 읽어 스테이지 선택 목록을 다시 구성한다.
    /// </summary>
    public void RefreshStageList()
    {
        ClearStageList();

        if (stageUnitPrefab == null || stageListRoot == null)
        {
            return;
        }

        StageMetaData[] stages = Resources.LoadAll<StageMetaData>(string.Empty);
        Array.Sort(stages, usingStageIndexOrder ? CompareStagesByStoryIndex : CompareStages);

        foreach (StageMetaData stage in stages)
        {
            StageSelectionUnitButton unit = Instantiate(stageUnitPrefab, stageListRoot);
            unit.Setup(stage);
            stageUnits.Add(unit);
        }

        RefreshStageRankDisplays();
    }

    public void FocusStage(StageSelectionUnitButton unit)
    {
        if (unit == null || unit.StageMetaData == null)
        {
            return;
        }

        if (focusedStageUnit != null)
        {
            focusedStageUnit.SetFocused(false);
        }

        focusedStageUnit = unit;
        focusedStageUnit.SetFocused(true);
        SelectedStageMetaData = unit.StageMetaData;
        detailedInfoDisplayUnit?.Display(unit.StageMetaData);
        SaveDataManager activeSaveDataManager = saveDataManager != null
            ? saveDataManager
            : SaveDataManager.Instance;
        detailedInfoDisplayUnit?.DisplayClearInfo(activeSaveDataManager == null
            ? null
            : activeSaveDataManager.GetStageClearInfo(unit.StageMetaData), rankTitles);
    }

    private void ClearStageList()
    {
        focusedStageUnit = null;

        for (int i = stageUnits.Count - 1; i >= 0; i--)
        {
            if (stageUnits[i] != null)
            {
                Destroy(stageUnits[i].gameObject);
            }
        }

        stageUnits.Clear();
        detailedInfoDisplayUnit?.Display(null);
        detailedInfoDisplayUnit?.DisplayClearInfo(null, rankTitles);
    }

    private void RefreshStageRankDisplays()
    {
        SaveDataManager activeSaveDataManager = saveDataManager != null
            ? saveDataManager
            : SaveDataManager.Instance;

        foreach (StageSelectionUnitButton stageUnit in stageUnits)
        {
            if (stageUnit == null)
            {
                continue;
            }

            StageClearInfo clearInfo = activeSaveDataManager == null
                ? null
                : activeSaveDataManager.GetStageClearInfo(stageUnit.StageMetaData);
            stageUnit.DisplayClearInfo(clearInfo, rankTitles);
            if (stageUnit == focusedStageUnit) detailedInfoDisplayUnit?.DisplayClearInfo(clearInfo, rankTitles);
        }
    }

    private static int CompareStages(StageMetaData first, StageMetaData second)
    {
        string firstTitle = string.IsNullOrEmpty(first.StageTitle) ? first.name : first.StageTitle;
        string secondTitle = string.IsNullOrEmpty(second.StageTitle) ? second.name : second.StageTitle;
        return string.Compare(firstTitle, secondTitle, StringComparison.OrdinalIgnoreCase);
    }

    private void OnValidate()
    {
        if (rankTitles == null || rankTitles.Length != 4)
        {
            Array.Resize(ref rankTitles, 4);
        }
    }

    private static int CompareStagesByStoryIndex(StageMetaData first, StageMetaData second)
    {
        int indexComparison = first.StoryIndex.CompareTo(second.StoryIndex);
        return indexComparison != 0 ? indexComparison : CompareStages(first, second);
    }
}
