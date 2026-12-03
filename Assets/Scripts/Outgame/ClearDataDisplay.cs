using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;

/// <summary>Reads the clear survey directly, independently of menu and save managers.</summary>
[DisallowMultipleComponent]
public sealed class ClearDataDisplay : MonoBehaviour
{
    [SerializeField] private StageMetaData stageData;
    [SerializeField] private TextMeshProUGUI stageTitleText;
    [Tooltip("Assets/UI/ClearRank_Unit.prefab")]
    [SerializeField] private GameObject displayUnitPrefab;
    [Tooltip("랭크 유닛을 배치할 목록 부모입니다. LayoutGroup 사용을 권장합니다.")]
    [SerializeField] private Transform listRoot;
    [SerializeField, Min(1)] private int displayCount = 5;

    // Local JSON transport types intentionally do not depend on ClearDataSubmitter.
    [Serializable] private sealed class Survey
    {
        public List<StageRecords> stages = new List<StageRecords>();
    }
    [Serializable] private sealed class StageRecords
    {
        public string stageId = string.Empty;
        public List<Record> records = new List<Record>();
    }
    [Serializable] private sealed class Record
    {
        public double clearTimeSeconds = 0;
        public string playId = string.Empty;
    }

    private readonly List<GameObject> spawnedUnits = new List<GameObject>();

    private void OnEnable() => Refresh();

    /// <summary>Changes the selected stage and immediately refreshes its ranking.</summary>
    public void SetStage(StageMetaData stage)
    {
        stageData = stage;
        Refresh();
    }

    [ContextMenu("Refresh Clear Ranking")]
    public void Refresh()
    {
        ClearUnits();
        if (stageTitleText != null)
            stageTitleText.text = stageData == null ? "—" :
                string.IsNullOrWhiteSpace(stageData.StageTitle) ? stageData.StageId : stageData.StageTitle;
        if (stageData == null) return;
        if (displayUnitPrefab == null || listRoot == null)
        {
            Debug.LogWarning("ClearDataDisplay의 Display Unit Prefab과 List Root를 지정해 주세요.", this);
            return;
        }

        string path = Path.Combine(Application.persistentDataPath, "SaveData", "ClearDataSurvey.json");
        if (!File.Exists(path)) return;
        try
        {
            var survey = JsonUtility.FromJson<Survey>(File.ReadAllText(path));
            if (survey?.stages == null) return;
            var records = survey.stages.Where(stage => stage != null && stage.stageId == stageData.StageId)
                .SelectMany(stage => stage.records ?? new List<Record>())
                .Where(record => record != null && !string.IsNullOrWhiteSpace(record.playId)
                    && !double.IsNaN(record.clearTimeSeconds) && !double.IsInfinity(record.clearTimeSeconds)
                    && record.clearTimeSeconds >= 0 && record.clearTimeSeconds < TimeSpan.MaxValue.TotalSeconds)
                .OrderBy(record => record.clearTimeSeconds).Take(Math.Max(1, displayCount));
            int rank = 1;
            foreach (var record in records)
            {
                var unit = Instantiate(displayUnitPrefab, listRoot, false);
                spawnedUnits.Add(unit);
                var fields = unit.GetComponentsInChildren<TextMeshProUGUI>(true);
                var rankText = fields.FirstOrDefault(field => field.name == "RankIndex");
                var idText = fields.FirstOrDefault(field => field.name == "PlayID");
                var timeText = fields.FirstOrDefault(field => field.name == "Value");
                if (rankText == null || idText == null || timeText == null)
                    throw new InvalidDataException("ClearRank_Unit에 RankIndex, PlayID, Value 텍스트가 필요합니다.");
                rankText.text = rank++.ToString(CultureInfo.InvariantCulture);
                idText.richText = false;
                idText.text = record.playId;
                var time = TimeSpan.FromSeconds(record.clearTimeSeconds);
                timeText.text = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:00}",
                    (long)time.TotalMinutes, time.Seconds, time.Milliseconds / 10);
                unit.SetActive(true);
            }
        }
        catch (Exception exception)
        {
            ClearUnits();
            Debug.LogWarning($"클리어 랭크를 표시하지 못했습니다: {exception.Message}", this);
        }
    }

    private void ClearUnits()
    {
        foreach (var unit in spawnedUnits)
        {
            if (unit == null) continue;
            unit.SetActive(false);
            if (Application.isPlaying) Destroy(unit);
            else DestroyImmediate(unit);
        }
        spawnedUnits.Clear();
    }

    private void OnDestroy() => ClearUnits();

#if UNITY_EDITOR
    private void Reset()
    {
        displayUnitPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/ClearRank_Unit.prefab");
    }
#endif
}
