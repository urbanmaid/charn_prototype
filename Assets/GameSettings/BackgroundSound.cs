using System.Collections.Generic;
using UnityEngine;

public class BackgroundSound : MonoBehaviour
{
    public List<AudioClip> bgmClips;
    private int bgmClipsIndex;
    private AudioSource audioSource;
    private StageSceneInitializer stageInitializer;
    private bool stageLoop;
    private float originalVolume;
    private float originalSpatialBlend;

    void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        if (!audioSource) audioSource = gameObject.AddComponent<AudioSource>();
        originalVolume = audioSource.volume;
        originalSpatialBlend = audioSource.spatialBlend;
        audioSource.loop = false;
        audioSource.playOnAwake = false;
    }
    void OnEnable() { CombatAudioFocus.RegisterBackground(GetComponent<AudioSource>()); }
    void OnDisable() { CombatAudioFocus.UnregisterBackground(audioSource); }
    void Start()
    {
        stageInitializer = FindAnyObjectByType<StageSceneInitializer>();
        if (stageInitializer) stageInitializer.StageInitialized += OnStageInitialized;
        ApplyStage(stageInitializer ? stageInitializer.ActiveStageMetaData : StageSelectionManager.SelectedStageMetaData);
    }
    private void OnStageInitialized(StageMetaData stage, GameObject root) => ApplyStage(stage);
    public static void PlayLobbyMusic()
    {
        BackgroundSound player = FindAnyObjectByType<BackgroundSound>();
        if (!player)
        {
            var musicObject = new GameObject("Lobby background music");
            musicObject.AddComponent<AudioSource>();
            player = musicObject.AddComponent<BackgroundSound>();
        }

        AudioSource source = player.GetComponent<AudioSource>();
        if (!source) source = player.gameObject.AddComponent<AudioSource>();
        if (!FindAnyObjectByType<AudioListener>())
            source.gameObject.AddComponent<AudioListener>();

        AudioClip lobbyTheme = Resources.Load<AudioClip>("Music/lobby_1_invoker");
        if (!lobbyTheme)
        {
            Debug.LogError("Lobby BGM not found at Resources/Music/lobby_1_invoker");
            return;
        }

        player.audioSource = source;
        player.stageLoop = true;
        source.Stop();
        source.clip = lobbyTheme;
        source.loop = true;
        source.volume = 1f;
        source.mute = false;
        source.spatialBlend = 0f;
        source.playOnAwake = false;
        source.enabled = true;
        source.Play();
    }

    private void ApplyStage(StageMetaData stage)
    {
        AudioClip theme = null;
        string musicResource = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Menu"
            ? "Music/lobby_1_invoker"
            : stage ? stage.StageId == "vandalism_block" ? "Music/vandalism_fps_loop"
                : stage.StageId == "451D3F62" || stage.StageId == "TestStage_451D3F62" ? "Music/mission_05_landscape"
                : stage.StageId == "779AD4DE" || stage.StageId == "Stage_Tutorial" ? "Music/tutorial_01_citysage"
                : null
            : null;
        if (!string.IsNullOrEmpty(musicResource)) theme = Resources.Load<AudioClip>(musicResource);
        audioSource.Stop();
        stageLoop = theme != null;
        audioSource.loop = stageLoop;
        bool isLobbyTheme = theme && theme.name == "lobby_1_invoker";
        audioSource.volume = isLobbyTheme ? 1f : stageLoop ? .18f : originalVolume;
        audioSource.spatialBlend = stageLoop ? 0f : originalSpatialBlend;
        if (theme) {
            audioSource.spatialBlend = 0f;
            audioSource.clip = theme;
            audioSource.Play();
        } else PlayCurrentBGM();
    }
    void Update()
    {
        if (!stageLoop && audioSource && !audioSource.isPlaying && bgmClips != null && bgmClips.Count > 0) {
            bgmClipsIndex = (bgmClipsIndex + 1) % bgmClips.Count;
            PlayCurrentBGM();
        }
    }
    private void PlayCurrentBGM()
    {
        if (bgmClips == null || bgmClips.Count == 0) return;
        bgmClipsIndex = Mathf.Clamp(bgmClipsIndex, 0, bgmClips.Count - 1);
        audioSource.clip = bgmClips[bgmClipsIndex];
        if (audioSource.clip) audioSource.Play();
    }
    private void OnDestroy()
    {
        if (stageInitializer) stageInitializer.StageInitialized -= OnStageInitialized;
    }
}
