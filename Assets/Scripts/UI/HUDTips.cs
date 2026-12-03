using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class HUDTips : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI textArea;
    [SerializeField] private CanvasGroup textCanvasGroup;
    public static HUDTips instance;
    private string defaultContent = "";
    private Object overrideOwner;
    private string overrideContent;
    private Image backdrop;
    private Color originalBackdropColor;
    private bool backdropTinted;

    public void Start()
    {
        if(instance == null)
        {
            instance = this;
        }

        ShowTips("");
    }

    public void ShowTips(string content)
    {
        defaultContent = content ?? "";
        RenderTips(overrideOwner != null ? overrideContent : defaultContent);
    }

    public void ShowOverrideTips(Object owner, string content, Color? backdropColor = null)
    {
        if (owner == null) return;
        if (overrideOwner != owner)
        {
            RestoreBackdrop();
            // 미션 안내가 표시되는 동안에만 텍스트 뒤쪽 패널에 색을 적용한다.
            if (backdropColor.HasValue && textArea != null &&
                (backdrop = textArea.GetComponentInParent<Image>()) != null)
            {
                originalBackdropColor = backdrop.color;
                backdrop.color = backdropColor.Value;
                backdropTinted = true;
            }
        }
        overrideOwner = owner;
        overrideContent = content ?? "";
        RenderTips(overrideContent);
    }

    public void ClearOverrideTips(Object owner)
    {
        if (overrideOwner != owner) return;
        RestoreBackdrop();
        overrideOwner = null;
        overrideContent = null;
        RenderTips(defaultContent);
    }

    private void RestoreBackdrop()
    {
        if (backdropTinted && backdrop != null) backdrop.color = originalBackdropColor;
        backdropTinted = false;
    }

    private void RenderTips(string content)
    {
        if(content.Length != 0)
        {
            textCanvasGroup.alpha = 1;
            textArea.text = content;
        }
        else
        {
            textCanvasGroup.alpha = 0;
            textArea.text = "";
        }
    }
}
