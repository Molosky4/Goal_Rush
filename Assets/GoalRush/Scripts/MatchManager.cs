using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public enum TeamSide { Blue, Red }

public enum MatchState { Countdown, Playing, GoalCelebration, Paused, Finished }

// One per Match scene (put it on an empty GameObject named MatchManager).
// Owns the score, the match clock, kickoffs/resets, pause and the results screen.
public class MatchManager : MonoBehaviour
{
    public static MatchManager Instance { get; private set; }

    // Players and AI only act when this is true. With no MatchManager in the scene
    // (e.g. an early test scene) it is true, so you can test movement on its own.
    public static bool InputAllowed => Instance == null || Instance.State == MatchState.Playing;

    public MatchState State { get; private set; } = MatchState.Countdown;

    [Header("Match rules")]
    [SerializeField] private float matchLengthSeconds = 120f;
    [SerializeField] private float countdownSeconds = 3f;
    [SerializeField] private float goalPauseSeconds = 2.5f;
    [SerializeField] private string blueTeamName = "FROST";
    [SerializeField] private string redTeamName = "FORGE";
    [Tooltip("Use the match length chosen on the Settings page. Untick it to use 'Match Length Seconds' above (handy for 30-second test matches).")]
    [SerializeField] private bool useSettingsMatchLength = true;
    [Tooltip("After the players are back in formation, wait this long before the restart whistle.")]
    [SerializeField] private float restartPauseSeconds = 0.6f;
    [Tooltip("After a goal the players run back to their kickoff spots. This is the longest that can take.")]
    [SerializeField] private float returnToFormationSeconds = 2.5f;

    [Header("Scene references")]
    [SerializeField] private SoccerBall ball;
    [SerializeField] private PlayerMovement[] bluePlayers = new PlayerMovement[5];
    [SerializeField] private PlayerMovement[] redPlayers = new PlayerMovement[5];
    [SerializeField] private TeamController humanTeam;

    [Header("HUD")]
    [SerializeField] private TMP_Text blueNameText;
    [SerializeField] private TMP_Text redNameText;
    [SerializeField] private TMP_Text blueScoreText;
    [SerializeField] private TMP_Text redScoreText;
    [SerializeField] private TMP_Text timerText;
    [SerializeField] private TMP_Text bannerText;

    [Header("Pause menu")]
    [SerializeField] private GameObject pausePanel;
    [SerializeField] private Selectable pauseFirstSelected;   // the Resume button

    [Header("Results screen")]
    [SerializeField] private GameObject resultsPanel;
    [SerializeField] private TMP_Text resultsHeadlineText;    // "YOU WIN!"
    [SerializeField] private TMP_Text resultsScoreText;       // "FROST 3 - 1 FORGE"
    [SerializeField] private Selectable resultsFirstSelected; // the Rematch button

    [Header("Scenes")]
    [SerializeField] private string mainMenuScene = "MainMenu";

    [Header("Sounds (all optional: a slot left empty is simply skipped)")]
    [Tooltip("Plays the pitch sounds. Created for you if left empty.")]
    [SerializeField] private AudioSource audioSource;
    [Tooltip("KICKOFF whistle, played on GO!")]
    [SerializeField] private AudioClip whistleClip;
    [Tooltip("GOAL cheer, played when a goal is scored.")]
    [SerializeField] private AudioClip goalClip;
    [Tooltip("FINAL WHISTLE, played at full time.")]
    [SerializeField] private AudioClip fullTimeClip;
    [Tooltip("KICKOFF COUNTDOWN: played on each number of the 3-2-1.")]
    [SerializeField] private AudioClip countdownTickClip;
    [Tooltip("CROWD noise. Loops for the whole match.")]
    [SerializeField] private AudioClip crowdClip;
    [SerializeField, Range(0f, 1f)] private float crowdBaseVolume = 0.5f;
    [Tooltip("GAME MUSIC. Loops for the whole match.")]
    [SerializeField] private AudioClip musicClip;
    [SerializeField, Range(0f, 1f)] private float musicBaseVolume = 0.8f;

    private int blueScore;
    private int redScore;
    private float timeRemaining;
    private int lastShownSeconds = -1;
    private InputAction pauseAction;
    private AudioSource crowdSource;
    private float crowdSwell;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        pauseAction = new InputAction("Pause", InputActionType.Button);
        pauseAction.AddBinding("<Keyboard>/escape");
        pauseAction.AddBinding("<Gamepad>/start");
    }

    private void OnEnable()
    {
        pauseAction?.Enable();
    }

    private void OnDisable()
    {
        pauseAction?.Disable();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            Time.timeScale = 1f; // never leave the next scene frozen
        }

        pauseAction?.Dispose();
    }

    private void Start()
    {
        Time.timeScale = 1f;
        timeRemaining = useSettingsMatchLength ? GameSettings.MatchLengthSeconds : matchLengthSeconds;

        SetText(blueNameText, blueTeamName);
        SetText(redNameText, redTeamName);
        UpdateScoreUI();
        UpdateTimerUI(true);

        if (pausePanel != null) pausePanel.SetActive(false);
        if (resultsPanel != null) resultsPanel.SetActive(false);

        SetupAudio();
        StartCoroutine(KickoffRoutine());
    }

    private void Update()
    {
        UpdateAudio();

        if (pauseAction.WasPressedThisFrame())
        {
            if (State == MatchState.Playing)
            {
                Pause();
            }
            else if (State == MatchState.Paused)
            {
                Resume();
            }
        }

        switch (State)
        {
            case MatchState.Playing:
                timeRemaining -= Time.deltaTime;
                if (timeRemaining <= 0f)
                {
                    timeRemaining = 0f;
                    UpdateTimerUI();
                    EndMatch();
                }
                else
                {
                    UpdateTimerUI();
                }
                break;

            case MatchState.Paused:
                UIFocus.RestoreIfLost(pauseFirstSelected);
                break;

            case MatchState.Finished:
                if (resultsPanel != null && resultsPanel.activeSelf)
                {
                    UIFocus.RestoreIfLost(resultsFirstSelected);
                }
                break;
        }
    }

    // ---------------------------------------------------------------- goals

    // Called by GoalZone.
    public void GoalScored(TeamSide scoringTeam)
    {
        if (State != MatchState.Playing)
        {
            return;
        }

        if (scoringTeam == TeamSide.Blue) blueScore++;
        else redScore++;

        UpdateScoreUI();
        StartCoroutine(GoalRoutine(scoringTeam));
    }

    private IEnumerator GoalRoutine(TeamSide scoringTeam)
    {
        State = MatchState.GoalCelebration;
        SetAllFrozen(true);
        PlayClip(goalClip);
        crowdSwell = 1f;

        string teamName = scoringTeam == TeamSide.Blue ? blueTeamName : redTeamName;
        SetText(bannerText, $"GOAL!\n<size=50%>{teamName} scores</size>");

        yield return new WaitForSeconds(goalPauseSeconds);

        // Players jog back to their kickoff spots, then play restarts straight away
        // (the 3-2-1 countdown is only for the start of the match).
        yield return ReturnToFormationRoutine();
        yield return ResumePlayRoutine();
    }

    // Restart after a goal: everyone is in formation and the ball is on the centre spot.
    // A short beat, a whistle, and play continues. No countdown.
    private IEnumerator ResumePlayRoutine()
    {
        ResetPositions(); // snaps anyone who hasn't quite arrived, ball to centre, all frozen
        SetText(bannerText, "");

        yield return new WaitForSeconds(restartPauseSeconds);

        PlayClip(whistleClip);
        SetAllFrozen(false);
        State = MatchState.Playing;
    }

    // The ball goes back to the centre spot and every player runs back to where they started
    // (their formation). Ends when everyone has arrived, or after returnToFormationSeconds.
    private IEnumerator ReturnToFormationRoutine()
    {
        State = MatchState.Countdown; // players and AI stay idle; nobody can pick up the ball
        SetText(bannerText, "");

        if (ball != null)
        {
            ball.ResetTo(Vector2.zero);
        }

        BeginReturn(bluePlayers);
        BeginReturn(redPlayers);

        float timer = returnToFormationSeconds;
        while (timer > 0f && AnyReturning())
        {
            timer -= Time.deltaTime;
            yield return null;
        }
    }

    private static void BeginReturn(PlayerMovement[] team)
    {
        foreach (PlayerMovement player in team)
        {
            if (player != null) player.BeginReturnToStart();
        }
    }

    private bool AnyReturning()
    {
        foreach (PlayerMovement player in bluePlayers)
        {
            if (player != null && player.IsReturning) return true;
        }

        foreach (PlayerMovement player in redPlayers)
        {
            if (player != null && player.IsReturning) return true;
        }

        return false;
    }

    // ------------------------------------------------------------- kickoff

    private IEnumerator KickoffRoutine()
    {
        State = MatchState.Countdown;
        ResetPositions();

        float remaining = countdownSeconds;
        int lastShown = -1;
        while (remaining > 0f)
        {
            int shown = Mathf.CeilToInt(remaining);
            if (shown != lastShown)
            {
                lastShown = shown;
                SetText(bannerText, shown.ToString());
                PlayClip(countdownTickClip);
            }

            remaining -= Time.deltaTime;
            yield return null;
        }

        SetText(bannerText, "GO!");
        PlayClip(whistleClip);
        SetAllFrozen(false);
        State = MatchState.Playing;

        yield return new WaitForSeconds(0.7f);

        if (State == MatchState.Playing || State == MatchState.Paused)
        {
            SetText(bannerText, "");
        }
    }

    private void ResetPositions()
    {
        if (ball != null)
        {
            ball.ResetTo(Vector2.zero);
        }

        ResetTeam(bluePlayers);
        ResetTeam(redPlayers);
        SetAllFrozen(true);

        if (humanTeam != null)
        {
            humanTeam.ResetSelection();
        }
    }

    private static void ResetTeam(PlayerMovement[] team)
    {
        foreach (PlayerMovement player in team)
        {
            if (player != null)
            {
                player.ResetToStart();
            }
        }
    }

    private void SetAllFrozen(bool frozen)
    {
        foreach (PlayerMovement player in bluePlayers)
        {
            if (player != null) player.SetFrozen(frozen);
        }

        foreach (PlayerMovement player in redPlayers)
        {
            if (player != null) player.SetFrozen(frozen);
        }
    }

    // --------------------------------------------------------------- pause

    private void Pause()
    {
        State = MatchState.Paused;
        Time.timeScale = 0f;

        if (pausePanel != null)
        {
            pausePanel.SetActive(true);
        }

        UIFocus.Select(pauseFirstSelected);
    }

    // Hook to the Resume button's OnClick.
    public void Resume()
    {
        if (State != MatchState.Paused)
        {
            return;
        }

        Time.timeScale = 1f;

        if (pausePanel != null)
        {
            pausePanel.SetActive(false);
        }

        State = MatchState.Playing;
    }

    // Hook to "Restart Match" and "Rematch" OnClick.
    public void RestartMatch()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    // Hook to "Main Menu" OnClick (pause menu and results screen).
    public void ReturnToMainMenu()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(mainMenuScene);
    }

    // ------------------------------------------------------------- results

    private void EndMatch()
    {
        State = MatchState.Finished;
        SetAllFrozen(true);
        PlayClip(fullTimeClip);
        crowdSwell = 1f;
        StartCoroutine(ShowResultsRoutine());
    }

    private IEnumerator ShowResultsRoutine()
    {
        SetText(bannerText, "FULL TIME");
        yield return new WaitForSeconds(1.5f);
        SetText(bannerText, "");

        string headline;
        if (blueScore > redScore) headline = "YOU WIN!";
        else if (redScore > blueScore) headline = "YOU LOSE";
        else headline = "IT'S A DRAW";

        SetText(resultsHeadlineText, headline);
        SetText(resultsScoreText, $"{blueTeamName}  {blueScore} - {redScore}  {redTeamName}");

        if (resultsPanel != null)
        {
            resultsPanel.SetActive(true);
        }

        UIFocus.Select(resultsFirstSelected);
    }

    // ------------------------------------------------------------------ UI

    private void UpdateScoreUI()
    {
        SetText(blueScoreText, blueScore.ToString());
        SetText(redScoreText, redScore.ToString());
    }

    private void UpdateTimerUI(bool force = false)
    {
        int seconds = Mathf.CeilToInt(timeRemaining);
        if (!force && seconds == lastShownSeconds)
        {
            return;
        }

        lastShownSeconds = seconds;
        SetText(timerText, $"{seconds / 60}:{seconds % 60:00}");
    }

    private static void SetText(TMP_Text target, string value)
    {
        if (target != null)
        {
            target.text = value;
        }
    }

    // ------------------------------------------------------------- audio

    // Pitch sounds use the Pitch Sounds slider from the Settings page.
    private void PlayClip(AudioClip clip)
    {
        if (clip != null && audioSource != null)
        {
            audioSource.PlayOneShot(clip, GameSettings.PitchVolume);
        }
    }

    private void SetupAudio()
    {
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
        }

        if (crowdClip != null)
        {
            GameObject crowd = new GameObject("CrowdLoop");
            crowd.transform.SetParent(transform, false);
            crowdSource = crowd.AddComponent<AudioSource>();
            crowdSource.clip = crowdClip;
            crowdSource.loop = true;
            crowdSource.playOnAwake = false;
            crowdSource.spatialBlend = 0f;
            crowdSource.volume = 0f;
            crowdSource.Play();
        }

        if (musicClip != null)
        {
            MusicPlayer music = gameObject.AddComponent<MusicPlayer>();
            music.Configure(musicClip, musicBaseVolume);
        }
    }

    // Keeps the crowd at the Pitch Sounds volume; it swells after a goal and at full time,
    // and goes quiet under the pause menu.
    private void UpdateAudio()
    {
        if (crowdSource == null)
        {
            return;
        }

        crowdSwell = Mathf.MoveTowards(crowdSwell, 0f, Time.unscaledDeltaTime / 3f);

        float duck = 1f;
        if (State == MatchState.Paused) duck = 0.3f;
        else if (State == MatchState.Finished) duck = 0.6f;

        crowdSource.volume = Mathf.Clamp01(crowdBaseVolume * GameSettings.PitchVolume * duck * (1f + 0.8f * crowdSwell));
    }
}

