using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class PausePanels : MonoBehaviour
{
    [SerializeField] private GameObject settings, manual;
    [SerializeField] private Button closeSettings, closeManual, apply;
    [SerializeField] private Slider firstSlider;
    [SerializeField] private ControlManualPages pages;
    [SerializeField] private AudioMixerSettingController bgm, sfx;
    [SerializeField] private InputSensitivityController sensitivity;
    private Action onClose;

    public bool ManualIsOpen => manual.activeSelf;
    public bool IsOpen => ManualIsOpen || settings.activeSelf;

    private void Awake()
    {
        closeManual.onClick.AddListener(RequestClose);
        closeSettings.onClick.AddListener(RequestClose);
        apply.onClick.AddListener(Apply);
    }

    public void Open(bool showManual, Action close)
    {
        onClose = close;
        transform.SetAsLastSibling();
        if (showManual)
        {
            manual.SetActive(true);
            pages.ShowFirstPage();
        }
        else
        {
            settings.SetActive(true);
            bgm.ResetSlider();
            sfx.ResetSlider();
            sensitivity.ResetSlider();
        }
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(showManual ? closeManual.gameObject : firstSlider.gameObject);
    }

    private void Apply()
    {
        bgm.ApplySlider();
        sfx.ApplySlider();
        sensitivity.ApplySlider();
    }

    private void RequestClose() => onClose?.Invoke();

    public void Close()
    {
        onClose = null;
        manual.SetActive(false);
        settings.SetActive(false);
    }
}
