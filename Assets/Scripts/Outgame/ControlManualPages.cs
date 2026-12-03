using UnityEngine;
using UnityEngine.UI;

public sealed class ControlManualPages : MonoBehaviour
{
    [SerializeField] private Image pageImage;
    [SerializeField] private Sprite[] pages;
    [SerializeField] private Button previousButton;
    [SerializeField] private Button nextButton;
    private int index;

    public void ShowFirstPage() => ShowPage(0);
    public void PreviousPage() => ShowPage(index - 1);
    public void NextPage() => ShowPage(index + 1);

    private void ShowPage(int page)
    {
        index = Mathf.Clamp(page, 0, pages.Length - 1);
        pageImage.sprite = pages[index];
        previousButton.interactable = index > 0;
        nextButton.interactable = index < pages.Length - 1;
    }
}
