using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Put this on the SettingsPanel in the MainMenu scene (the panel that holds the four sliders).
// Every change is saved immediately through GameSettings, so the Match scene picks it up.
//
// Sliders work with mouse, keyboard (left/right) and controller (D-pad or stick left/right).
// The script sets each slider's range for you, so you don't have to type Min / Max / Whole Numbers.
public class SettingsMenu : MonoBehaviour
{
    [Header("Sliders")]
    [SerializeField] private Slider musicSlider;
    [SerializeField] private Slider pitchSlider;
    [SerializeField] private Slider difficultySlider;
    [SerializeField] private Slider timeSlider;

    [Header("Value labels (all optional)")]
    [SerializeField] private TMP_Text musicValueText;
    [SerializeField] private TMP_Text pitchValueText;
    [SerializeField] private TMP_Text difficultyValueText;
    [SerializeField] private TMP_Text difficultyHintText;
    [SerializeField] private TMP_Text timeValueText;

    private bool refreshing;

    private void OnEnable()
    {
        ConfigureRanges();
        LoadValues();

        if (musicSlider != null) musicSlider.onValueChanged.AddListener(OnMusicChanged);
        if (pitchSlider != null) pitchSlider.onValueChanged.AddListener(OnPitchChanged);
        if (difficultySlider != null) difficultySlider.onValueChanged.AddListener(OnDifficultyChanged);
        if (timeSlider != null) timeSlider.onValueChanged.AddListener(OnTimeChanged);
    }

    private void OnDisable()
    {
        if (musicSlider != null) musicSlider.onValueChanged.RemoveListener(OnMusicChanged);
        if (pitchSlider != null) pitchSlider.onValueChanged.RemoveListener(OnPitchChanged);
        if (difficultySlider != null) difficultySlider.onValueChanged.RemoveListener(OnDifficultyChanged);
        if (timeSlider != null) timeSlider.onValueChanged.RemoveListener(OnTimeChanged);

        GameSettings.Save();
    }

    private void ConfigureRanges()
    {
        if (musicSlider != null)
        {
            musicSlider.wholeNumbers = false;
            musicSlider.minValue = 0f;
            musicSlider.maxValue = 1f;
        }

        if (pitchSlider != null)
        {
            pitchSlider.wholeNumbers = false;
            pitchSlider.minValue = 0f;
            pitchSlider.maxValue = 1f;
        }

        if (difficultySlider != null)
        {
            difficultySlider.wholeNumbers = true;
            difficultySlider.minValue = 0f;
            difficultySlider.maxValue = 2f;
        }

        if (timeSlider != null)
        {
            timeSlider.wholeNumbers = true;
            timeSlider.minValue = 0f;
            timeSlider.maxValue = GameSettings.MatchLengthOptions.Length - 1;
        }
    }

    // Moves the sliders to the saved values without triggering the change handlers.
    private void LoadValues()
    {
        refreshing = true;

        if (musicSlider != null) musicSlider.value = GameSettings.MusicVolume;
        if (pitchSlider != null) pitchSlider.value = GameSettings.PitchVolume;
        if (difficultySlider != null) difficultySlider.value = (int)GameSettings.CurrentDifficulty;
        if (timeSlider != null) timeSlider.value = GameSettings.MatchTimeIndex;

        refreshing = false;
        UpdateLabels();
    }

    // Hook to the "Reset" button's OnClick (optional).
    public void ResetToDefaults()
    {
        GameSettings.ResetToDefaults();
        LoadValues();
    }

    // ------------------------------------------------------------ handlers

    private void OnMusicChanged(float value)
    {
        if (refreshing) return;
        GameSettings.MusicVolume = value;
        UpdateLabels();
    }

    private void OnPitchChanged(float value)
    {
        if (refreshing) return;
        GameSettings.PitchVolume = value;
        UpdateLabels();

        // A short tick at the new volume, so you can hear what you are choosing.
        UISound.Play(UISound.Load("UISounds/tap-a"), 0.8f * GameSettings.PitchVolume, true);
    }

    private void OnDifficultyChanged(float value)
    {
        if (refreshing) return;
        GameSettings.CurrentDifficulty = (Difficulty)Mathf.RoundToInt(value);
        UpdateLabels();
    }

    private void OnTimeChanged(float value)
    {
        if (refreshing) return;
        GameSettings.MatchTimeIndex = Mathf.RoundToInt(value);
        UpdateLabels();
    }

    private void UpdateLabels()
    {
        SetText(musicValueText, Mathf.RoundToInt(GameSettings.MusicVolume * 100f) + "%");
        SetText(pitchValueText, Mathf.RoundToInt(GameSettings.PitchVolume * 100f) + "%");
        SetText(difficultyValueText, GameSettings.DifficultyLabel(GameSettings.CurrentDifficulty));
        SetText(difficultyHintText, GameSettings.DifficultyHint(GameSettings.CurrentDifficulty));
        SetText(timeValueText, GameSettings.FormatMatchLength(GameSettings.MatchLengthSeconds));
    }

    private static void SetText(TMP_Text target, string value)
    {
        if (target != null)
        {
            target.text = value;
        }
    }
}
