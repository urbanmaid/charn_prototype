using System.Collections;
using UnityEngine;
using UnityEngine.Video;

public class InteractMessegeArea : IInteractiveObjectController
{
    [Header("Content")]
    [SerializeField, TextArea(3, 10)] private string title = "TITLE";
    [SerializeField, TextArea(3, 10)] private string content = "SAMPLE TEXT";
    [SerializeField] private VideoClip videoClip;

    [Header("Status")]
    [SerializeField] private bool passed = false;
    private float duration = 4f;
    
    private Coroutine interactionCoroutine;

    void OnTriggerEnter(Collider other)
    {
        if(other.CompareTag("Player"))
        {
            if(passed) return;

            if(interactionCoroutine != null) 
            {
                StopCoroutine(interactionCoroutine);
                interactionCoroutine = null;
            }
            ToggleInteractiveObject(true);
        }
    }

    void OnTriggerExit(Collider other)
    {
        if(other.CompareTag("Player"))
        {
            if(interactionCoroutine != null) StopCoroutine(interactionCoroutine);
            interactionCoroutine = StartCoroutine(ToggleExit(duration));
        }
    }

    IEnumerator ToggleExit(float duration)
    {
        yield return new WaitForSeconds(duration);
        ToggleInteractiveObject(false);
        interactionCoroutine = null;
    }

    public override void ToggleInteractiveObject(bool active)
    {
        if(!passed)
        {
            passed = true;
        }
        
        if(videoClip != null)
        {
            // The delayed exit of a previous area must not reopen its video or
            // dismiss a newer tip. Video tips remain until explicitly dismissed.
            if(active && HUDTipsOverlay.instance)
            {
                HUDTipsOverlay.instance.ShowTips(videoClip, title, content);
            }
        }
        else
        {
            if(HUDTips.instance)
            {
                HUDTips.instance.ShowTips(active ? content : "");
            }
        }
    }
}
