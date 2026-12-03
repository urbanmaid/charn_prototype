using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[Serializable]
public class StageClearInfo
{
    public string stageId = string.Empty;
    public float clearTimeSeconds = -1f;
    public bool[] rankConditions = new bool[StageDetailedInfoDisplayUnit.RankConditionCount];
    public bool achievedSpecialGoal;

    public bool IsCleared => rankConditions != null &&
                             rankConditions.Length > 0 &&
                             rankConditions[0];

    public bool GetRankCondition(int index)
    {
        return rankConditions != null &&
               index >= 0 &&
               index < rankConditions.Length &&
               rankConditions[index];
    }
}

public class StageDetailedInfoDisplayUnit : MonoBehaviour
{
    public const int RankConditionCount = 3;

    [Header("Stage Information")]
    [SerializeField] private TextMeshProUGUI descriptionText;

    [Header("Stage Clear Information")]
    [SerializeField] private TextMeshProUGUI clearTimeText;
    [SerializeField] private TextMeshProUGUI rankText;
    [SerializeField] private GameObject rankTextBox;

    public void Display(StageMetaData stageMetaData)
    {
        if (descriptionText != null)
        {
            descriptionText.text = stageMetaData == null ? string.Empty : stageMetaData.StageDescription;
        }
    }

    /// <summary>
    /// 선택한 세이브의 클리어 여부와 시간을 표시한다.
    /// </summary>
    public void DisplayClearInfo(StageClearInfo clearInfo)
    {
        DisplayClearInfo(clearInfo, null);
    }

    public void DisplayClearInfo(StageClearInfo clearInfo, string[] rankTitles)
    {
        bool isCleared = clearInfo != null && clearInfo.IsCleared;

        if (clearTimeText != null)
        {
            clearTimeText.text = isCleared && clearInfo.clearTimeSeconds >= 0f && clearInfo.clearTimeSeconds < TimeSpan.MaxValue.TotalSeconds
                ? $"{FormatClearTime(clearInfo.clearTimeSeconds)}"
                : "--:--.---";
        }

        if (rankText != null)
        {
            rankText.text = isCleared ? "clear" : string.Empty;
        }

        if (rankTextBox != null)
        {
            rankTextBox.SetActive(isCleared);
        }
    }


    public static string GetRankTitle(StageClearInfo clearInfo, string[] rankTitles)
    {
        if (clearInfo == null || !clearInfo.IsCleared)
        {
            return string.Empty;
        }

        if (clearInfo.achievedSpecialGoal)
        {
            return GetRankTitleAt(rankTitles, 3);
        }

        int achievedConditionCount = 0;
        for (int i = 0; i < RankConditionCount; i++)
        {
            if (clearInfo.GetRankCondition(i))
            {
                achievedConditionCount++;
            }
        }

        int titleIndex = Mathf.Clamp(achievedConditionCount - 1, 0, 2);
        return GetRankTitleAt(rankTitles, titleIndex);
    }

    private static string GetRankTitleAt(string[] rankTitles, int index)
    {
        return rankTitles != null && index >= 0 && index < rankTitles.Length
            ? rankTitles[index]
            : string.Empty;
    }

    private static string FormatClearTime(float clearTimeSeconds)
    {
        TimeSpan time = TimeSpan.FromSeconds(clearTimeSeconds);
        return $"{(long)time.TotalMinutes:00}:{time.Seconds:00}.{time.Milliseconds:000}";
    }
}
