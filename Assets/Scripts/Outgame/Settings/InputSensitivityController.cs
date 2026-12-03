using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class InputSensitivityController : MonoBehaviour
{
    [Header("Input Binding")]
    [SerializeField, Tooltip("변경할 액션. 미지정 시 moveAction의 Player/Look을 사용합니다.")]
    private InputActionReference targetAction;
    [SerializeField, Tooltip("ScaleVector2가 있는 바인딩 경로. 마우스 Delta: <Pointer>/delta")]
    private string bindingPath = "<Pointer>/delta";

    [Header("UI")]
    [SerializeField] private Slider sensitivitySlider;
    [SerializeField] private TextMeshProUGUI valueText;

    [Header("Value")]
    [SerializeField] private float minimumValue = 0.25f;
    [SerializeField] private float maximumValue = 1.75f;
    [SerializeField] private float defaultValue = 1f;
    [SerializeField] private bool saveToPlayerPrefs = true;
    [SerializeField] private string playerPrefsKey = "InputSensitivity.Mouse";

    public float CurrentValue { get; private set; }
    [SerializeField, Tooltip("플레이 중 실제로 적용된 바인딩 수. 0이면 대상 설정을 확인하세요.")]
    private int appliedBindingCount;

    private sealed class Setting
    {
        public string actionId;
        public string path;
        public float value;
    }

    private static readonly List<Setting> settings = new List<Setting>();
    private static bool applying;
    private static readonly Regex scaleProcessor = new Regex(
        @"(?<=^|,)\s*scaleVector2\s*(\([^)]*\))?\s*(?=,|$)", RegexOptions.IgnoreCase);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRuntime()
    {
        settings.Clear();
        applying = false;
        InputSystem.onActionChange -= OnActionChange;
        InputSystem.onActionChange += OnActionChange;
    }

    private void Awake()
    {
        if (sensitivitySlider == null) sensitivitySlider = GetComponentInChildren<Slider>(true);
        if (valueText == null)
        {
            foreach (var text in GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (text.name.ToLowerInvariant().Contains("value") ||
                    float.TryParse(text.text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    valueText = text;
                    break;
                }
            }
        }
        maximumValue = Mathf.Max(minimumValue, maximumValue);
        if (sensitivitySlider != null)
        {
            sensitivitySlider.wholeNumbers = false;
            sensitivitySlider.minValue = minimumValue;
            sensitivitySlider.maxValue = maximumValue;
        }
        SetValueInternal(saveToPlayerPrefs && !string.IsNullOrWhiteSpace(playerPrefsKey)
            ? PlayerPrefs.GetFloat(playerPrefsKey, defaultValue) : defaultValue, false);
    }

    private void OnEnable()
    {
        if (sensitivitySlider != null) sensitivitySlider.onValueChanged.AddListener(OnSliderChanged);
    }

    private void OnDisable()
    {
        if (sensitivitySlider != null) sensitivitySlider.onValueChanged.RemoveListener(OnSliderChanged);
    }

    [SerializeField] private bool applyOnConfirmation;
    public void ResetSlider() => sensitivitySlider.value = CurrentValue;
    public void ApplySlider() => SetValue(sensitivitySlider.value);

    private void OnSliderChanged(float value)
    {
        if (applyOnConfirmation) valueText.text = value.ToString("0.00", CultureInfo.InvariantCulture);
        else SetValue(value);
    }

    public void SetValue(float value) => SetValueInternal(value, true);

    private void SetValueInternal(float value, bool persist)
    {
        if (!float.IsFinite(value)) value = defaultValue;
        CurrentValue = Mathf.Clamp(value, minimumValue, maximumValue);
        if (sensitivitySlider != null) sensitivitySlider.SetValueWithoutNotify(CurrentValue);
        if (valueText != null) valueText.text = CurrentValue.ToString("0.00", CultureInfo.InvariantCulture);

        string id = targetAction != null && targetAction.action != null ? targetAction.action.id.ToString() : null;
        Setting setting = settings.Find(item => item.actionId == id && item.path == bindingPath);
        if (setting == null)
        {
            setting = new Setting { actionId = id, path = bindingPath };
            settings.Add(setting);
        }
        setting.value = CurrentValue;
        // Includes PlayerInput's private action asset copies, not only the source asset.
        appliedBindingCount = 0;
        foreach (var asset in Resources.FindObjectsOfTypeAll<InputActionAsset>())
            appliedBindingCount += Apply(asset);
        if (targetAction != null && targetAction.action != null && targetAction.action.actionMap?.asset == null)
            appliedBindingCount += Apply(targetAction.action);
        if (persist && appliedBindingCount == 0)
            Debug.LogWarning("[InputSensitivityController] ScaleVector2 적용 대상이 없습니다. Target Action과 Binding Path를 확인하세요.", this);

        if (persist && saveToPlayerPrefs && !string.IsNullOrWhiteSpace(playerPrefsKey))
        {
            PlayerPrefs.SetFloat(playerPrefsKey, CurrentValue);
            PlayerPrefs.Save();
        }
    }

    private static void OnActionChange(object source, InputActionChange change)
    {
        if (applying || (change != InputActionChange.ActionEnabled && change != InputActionChange.ActionMapEnabled &&
            change != InputActionChange.BoundControlsChanged)) return;
        if (source is InputAction action) Apply(action);
        else if (source is InputActionMap map)
            foreach (var item in map.actions) Apply(item);
        else if (source is InputActionAsset asset) Apply(asset);
    }

    private static int Apply(InputActionAsset asset)
    {
        int count = 0;
        foreach (var map in asset.actionMaps)
            foreach (var action in map.actions) count += Apply(action);
        return count;
    }

    private static int Apply(InputAction action)
    {
        if (applying) return 0;
        applying = true;
        int count = 0;
        try
        {
        foreach (var setting in settings)
        {
            bool matches = setting.actionId != null ? action.id.ToString() == setting.actionId
                : action.id.ToString() == "6b444451-8a00-4d00-a97e-f47457f736a8";
            if (!matches || string.IsNullOrWhiteSpace(setting.path)) continue;
            for (int i = 0; i < action.bindings.Count; i++)
            {
                var binding = action.bindings[i];
                if (!MatchesBinding(binding, setting.path)) continue;
                string processors = binding.effectiveProcessors ?? "";
                bool onBinding = scaleProcessor.IsMatch(processors);
                bool onAction = scaleProcessor.IsMatch(action.processors ?? "");
                if (!onBinding && !onAction) continue;
                if (onBinding)
                {
                    string value = setting.value.ToString("R", CultureInfo.InvariantCulture);
                    string updated = scaleProcessor.Replace(processors, $"ScaleVector2(x={value},y={value})");
                    if (updated != processors)
                    {
                        // Preserve path/interaction overrides and all unrelated processors.
                        action.ApplyBindingOverride(i, new InputBinding
                        {
                            overridePath = binding.overridePath,
                            overrideInteractions = binding.overrideInteractions,
                            overrideProcessors = updated
                        });
                    }
                }
                action.ApplyParameterOverride("scaleVector2:x", setting.value, i);
                action.ApplyParameterOverride("scaleVector2:y", setting.value, i);
                count++;
            }
        }
        }
        finally { applying = false; }
        return count;
    }

    private static bool MatchesBinding(InputBinding binding, string selector)
    {
        selector = selector.Trim();
        var comparison = System.StringComparison.OrdinalIgnoreCase;
        if (string.Equals(binding.path, selector, comparison) ||
            string.Equals(binding.effectivePath, selector, comparison) ||
            string.Equals(binding.name, selector, comparison) ||
            string.Equals(binding.id.ToString(), selector, comparison)) return true;
        // Accept the Input Actions editor's display label, e.g. Delta.
        string path = binding.path ?? "";
        int slash = path.LastIndexOf('/');
        return slash >= 0 && string.Equals(path.Substring(slash + 1), selector, comparison);
    }
}
