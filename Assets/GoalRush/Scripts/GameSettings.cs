using System;
using UnityEngine;

public enum Difficulty { Easy = 0, Normal = 1, Hard = 2 }

// Everything the difficulty setting changes. Each value is a MULTIPLIER on what you already
// tuned in the Inspector (1 = unchanged), except the two tackle bonuses, which are added to
// the tackle success chance. The Red (opponent) team uses the chosen profile; your own Blue
// teammates always play on Normal.
public struct DifficultyProfile
{
    public float aggression;          // AI tackle attempts; above ~1.3 the cover player joins the press
    public float aiSpeed;             // AI chase and support speed
    public float reactionScale;       // AI reaction delays and keeper reflexes (lower = quicker)
    public float aimSpreadScale;      // how wide the AI shoots (lower = more accurate)
    public float keeperSpeed;         // goalkeeper movement speed
    public float keeperControl;       // fastest shot the keeper can hold (saves)
    public float keeperAnticipation;  // 0..1: how much the keeper reads where a shot is going
    public float humanPickupScale;    // how easily YOUR team collects a loose ball
    public float aiPickupScale;       // how easily the opponent collects a loose ball
    public float aiTackleBonus;       // added to the opponent's tackle success chance
    public float humanTackleBonus;    // added to your team's tackle success chance
}

// The Settings page writes here, and the Match scene reads from here.
// Saved with PlayerPrefs, so choices survive closing the game.
public static class GameSettings
{
    private const string DifficultyKey = "GoalRush.Difficulty";
    private const string MatchTimeKey = "GoalRush.MatchTimeIndex";
    private const string MusicKey = "GoalRush.MusicVolume";
    private const string PitchKey = "GoalRush.PitchVolume";

    private const float DefaultMusic = 0.6f;
    private const float DefaultPitch = 0.8f;
    private const int DefaultTimeIndex = 1; // 2:00

    // Match lengths offered on the Settings page, in seconds.
    public static readonly float[] MatchLengthOptions = { 60f, 120f, 180f, 300f };

    private static readonly DifficultyProfile[] Profiles =
    {
        // Easy: gentle opponents, a keeper who can be beaten, and the ball is easier for you to win.
        new DifficultyProfile
        {
            aggression = 0.5f, aiSpeed = 0.88f, reactionScale = 1.5f, aimSpreadScale = 1.3f,
            keeperSpeed = 0.8f, keeperControl = 0.75f, keeperAnticipation = 0.0f,
            humanPickupScale = 1.15f, aiPickupScale = 0.9f, aiTackleBonus = -0.15f, humanTackleBonus = 0.1f
        },
        // Normal: close to how the game played before this page existed.
        new DifficultyProfile
        {
            aggression = 1f, aiSpeed = 1f, reactionScale = 1f, aimSpreadScale = 1f,
            keeperSpeed = 1f, keeperControl = 1f, keeperAnticipation = 0.3f,
            humanPickupScale = 1f, aiPickupScale = 1f, aiTackleBonus = 0f, humanTackleBonus = 0f
        },
        // Hard: pressing, quick reactions, a keeper who reads shots, and a stingier ball for you.
        new DifficultyProfile
        {
            aggression = 1.6f, aiSpeed = 1.1f, reactionScale = 0.5f, aimSpreadScale = 0.7f,
            keeperSpeed = 1.1f, keeperControl = 1.3f, keeperAnticipation = 0.9f,
            humanPickupScale = 0.85f, aiPickupScale = 1.15f, aiTackleBonus = 0.1f, humanTackleBonus = -0.1f
        }
    };

    private static bool loaded;
    private static Difficulty difficulty = Difficulty.Normal;
    private static int matchTimeIndex = DefaultTimeIndex;
    private static float musicVolume = DefaultMusic;
    private static float pitchVolume = DefaultPitch;

    // Raised whenever any setting changes (MusicPlayer and the match audio listen to this).
    public static event Action Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        loaded = false;
        Changed = null;
    }

    private static void EnsureLoaded()
    {
        if (loaded)
        {
            return;
        }

        loaded = true;
        difficulty = (Difficulty)Mathf.Clamp(PlayerPrefs.GetInt(DifficultyKey, (int)Difficulty.Normal), 0, 2);
        matchTimeIndex = Mathf.Clamp(PlayerPrefs.GetInt(MatchTimeKey, DefaultTimeIndex), 0, MatchLengthOptions.Length - 1);
        musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MusicKey, DefaultMusic));
        pitchVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PitchKey, DefaultPitch));
    }

    // ------------------------------------------------------------- values

    public static Difficulty CurrentDifficulty
    {
        get { EnsureLoaded(); return difficulty; }
        set
        {
            EnsureLoaded();
            if (difficulty == value) return;
            difficulty = value;
            PlayerPrefs.SetInt(DifficultyKey, (int)value);
            Changed?.Invoke();
        }
    }

    public static int MatchTimeIndex
    {
        get { EnsureLoaded(); return matchTimeIndex; }
        set
        {
            EnsureLoaded();
            value = Mathf.Clamp(value, 0, MatchLengthOptions.Length - 1);
            if (matchTimeIndex == value) return;
            matchTimeIndex = value;
            PlayerPrefs.SetInt(MatchTimeKey, value);
            Changed?.Invoke();
        }
    }

    public static float MatchLengthSeconds => MatchLengthOptions[MatchTimeIndex];

    // 0..1. Menu and in-game music.
    public static float MusicVolume
    {
        get { EnsureLoaded(); return musicVolume; }
        set
        {
            EnsureLoaded();
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(musicVolume, value)) return;
            musicVolume = value;
            PlayerPrefs.SetFloat(MusicKey, value);
            Changed?.Invoke();
        }
    }

    // 0..1. Everything that happens on the pitch: kicks, tackles, whistles, countdown, crowd.
    public static float PitchVolume
    {
        get { EnsureLoaded(); return pitchVolume; }
        set
        {
            EnsureLoaded();
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(pitchVolume, value)) return;
            pitchVolume = value;
            PlayerPrefs.SetFloat(PitchKey, value);
            Changed?.Invoke();
        }
    }

    // ------------------------------------------------------------ profiles

    public static DifficultyProfile Profile => Profiles[(int)CurrentDifficulty];
    public static DifficultyProfile NormalProfile => Profiles[(int)Difficulty.Normal];

    // Added to the chance that a tackle by this team steals the ball.
    public static float TackleBonus(TeamSide tackler)
    {
        DifficultyProfile p = Profile;
        return tackler == TeamSide.Red ? p.aiTackleBonus : p.humanTackleBonus;
    }

    // ------------------------------------------------------------- helpers

    public static string DifficultyLabel(Difficulty value)
    {
        switch (value)
        {
            case Difficulty.Easy: return "EASY";
            case Difficulty.Hard: return "HARD";
            default: return "NORMAL";
        }
    }

    public static string DifficultyHint(Difficulty value)
    {
        switch (value)
        {
            case Difficulty.Easy: return "Relaxed opponents and an easier ball to win.";
            case Difficulty.Hard: return "Pressing opponents, a sharp keeper, and a ball that is harder to win.";
            default: return "A fair match.";
        }
    }

    public static string FormatMatchLength(float seconds)
    {
        int total = Mathf.RoundToInt(seconds);
        return (total / 60) + ":" + (total % 60).ToString("00");
    }

    public static void ResetToDefaults()
    {
        EnsureLoaded();
        CurrentDifficulty = Difficulty.Normal;
        MatchTimeIndex = DefaultTimeIndex;
        MusicVolume = DefaultMusic;
        PitchVolume = DefaultPitch;
    }

    public static void Save()
    {
        PlayerPrefs.Save();
    }
}
