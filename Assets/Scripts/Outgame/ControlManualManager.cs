using UnityEngine;
using UnityEngine.UI;

public class ControlManualManager : MonoBehaviour
{
    [SerializeField, Tooltip("전체 화면 조작 설명 UI의 CanvasGroup을 연결합니다.")]
    private CanvasGroup controlManualGroup;
    [SerializeField] private Button closeButton;

    void OnEnable()
    {
        BindActionButtons();
    }

    void OnDisable()
    {
        if (closeButton != null) closeButton.onClick.RemoveListener(HideLayer);
    }

    public void ShowLayer()
    {
        /*
        if (controlManualGroup == null) return;

        controlManualGroup.alpha = 0f;
        controlManualGroup.interactable = false;
        controlManualGroup.blocksRaycasts = false;
        */
        SetLayerVisible(true);
    }

    public void HideLayer()
    {
        /*
        if (controlManualGroup == null) return;

        controlManualGroup.alpha = 0f;
        controlManualGroup.interactable = false;
        controlManualGroup.blocksRaycasts = false;
        */
        SetLayerVisible(false);
    }

    public void SetLayerVisible(bool visible)
    {
        if (controlManualGroup == null)
        {
            return;
        }

        if (visible && controlManualGroup.TryGetComponent(out ControlManualPages pages))
            pages.ShowFirstPage();
        controlManualGroup.alpha = visible ? 1f : 0f;
        controlManualGroup.interactable = visible;
        controlManualGroup.blocksRaycasts = visible;
        MenuControllerNavigation.SetPanel(controlManualGroup.transform, visible, HideLayer);

        if (visible && SaveDataDisplay.Instance != null)
        {
            SaveDataDisplay.Instance.HideAuxMenu();
        }

        if(MenuSceneManager.Instance)
        {
            MenuSceneManager.Instance.SetIngameMenuLayerVisible(!visible);
        }
    }

    private void BindActionButtons()
    {
        if (closeButton != null)
            closeButton.onClick.AddListener(HideLayer);
    }
}
