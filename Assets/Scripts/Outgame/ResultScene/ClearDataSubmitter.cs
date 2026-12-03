using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Charm.Mechanism.Missions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Explicitly submits the completed result to the local per-stage leaderboard.</summary>
[DisallowMultipleComponent]
public sealed class ClearDataSubmitter : MonoBehaviour
{
    public const int MaximumRecordsPerStage = 25;
    public static string SavePath => Path.Combine(Application.persistentDataPath, "SaveData", "ClearDataSurvey.json");

    [Serializable]
    public sealed class ClearRecord
    {
        public double clearTimeSeconds;
        public string playId;
    }

    [Serializable]
    public sealed class StageRecords
    {
        public string stageId;
        public List<ClearRecord> records = new List<ClearRecord>();
    }

    [Serializable]
    public sealed class SurveyData
    {
        public List<StageRecords> stages = new List<StageRecords>();
    }

    [SerializeField] private TMP_InputField playIdInput;
    [SerializeField] private Button submitButton;
    private TMP_Text buttonLabel;
    private string stageId;
    private double clearSeconds;
    private bool canSubmit, submitted;

    public void Initialize(string completedStageId, StageAttemptResult result)
    {
        if (submitButton != null) submitButton.onClick.RemoveListener(Submit);
        if (playIdInput == null) playIdInput = GetComponentInChildren<TMP_InputField>(true);
        if (submitButton == null)
            submitButton = GetComponentsInChildren<Button>(true).FirstOrDefault(button => button.name == "SubmissionButton");
        buttonLabel = submitButton != null ? submitButton.GetComponentInChildren<TMP_Text>(true) : null;
        stageId = completedStageId;
        // Match the result screen: successful mission durations, excluding failed attempts.
        clearSeconds = result?.completedMissions?.Sum(mission => mission.seconds) ?? 0d;
        canSubmit = result != null && result.stageCompleted && !result.stageFailed &&
            !string.IsNullOrWhiteSpace(stageId) && IsValidTime(clearSeconds) && !submitted;
        if (playIdInput != null)
        {
            if (string.IsNullOrWhiteSpace(playIdInput.text))
                playIdInput.text = Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
            playIdInput.interactable = canSubmit;
        }
        if (submitButton != null)
        {
            submitButton.interactable = canSubmit;
            submitButton.onClick.AddListener(Submit);
        }
    }

    public void Submit()
    {
        if (!canSubmit || submitted) return;
        string playId = playIdInput != null ? playIdInput.text.Trim() : string.Empty;
        if (string.IsNullOrWhiteSpace(playId)) playId = Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
        if (playIdInput != null) playIdInput.text = playId;
        try
        {
            // Read on submission so records from earlier results are preserved.
            var data = File.Exists(SavePath)
                ? JsonUtility.FromJson<SurveyData>(File.ReadAllText(SavePath)) : new SurveyData();
            if (data == null || data.stages == null)
                throw new InvalidDataException("클리어 기록 파일의 형식이 올바르지 않습니다.");
            AddRecord(data, stageId, clearSeconds, playId);
            AtomicSaveFile.Write(SavePath, JsonUtility.ToJson(data, true));
            submitted = true;
            canSubmit = false;
            if (submitButton != null) submitButton.interactable = false;
            if (playIdInput != null) playIdInput.interactable = false;
            if (buttonLabel != null) buttonLabel.text = "기록 완료";
        }
        catch (Exception exception)
        {
            // Keep the existing file and allow another click after the problem is resolved.
            Debug.LogError($"클리어 기록을 저장하지 못했습니다: {exception.Message}", this);
            if (buttonLabel != null) buttonLabel.text = "저장 실패 · 다시 시도";
        }
    }

    public static void AddRecord(SurveyData data, string stageId, double seconds, string playId)
    {
        if (data == null || data.stages == null || string.IsNullOrWhiteSpace(stageId) ||
            string.IsNullOrWhiteSpace(playId) || !IsValidTime(seconds))
            throw new ArgumentException("Invalid clear record.");
        var stage = data.stages.Find(entry => entry != null && entry.stageId == stageId);
        if (stage == null)
        {
            stage = new StageRecords { stageId = stageId };
            data.stages.Add(stage);
        }
        if (stage.records == null) stage.records = new List<ClearRecord>();
        stage.records.Add(new ClearRecord { clearTimeSeconds = seconds, playId = playId.Trim() });
        // Stable ordering keeps earlier submissions first when clear times tie.
        stage.records = stage.records.Where(record => record != null && IsValidTime(record.clearTimeSeconds)
                && !string.IsNullOrWhiteSpace(record.playId))
            .OrderBy(record => record.clearTimeSeconds).Take(MaximumRecordsPerStage).ToList();
    }

    private static bool IsValidTime(double seconds) => !double.IsNaN(seconds) && !double.IsInfinity(seconds) && seconds >= 0;

    private void OnDestroy()
    {
        if (submitButton != null) submitButton.onClick.RemoveListener(Submit);
    }
}
