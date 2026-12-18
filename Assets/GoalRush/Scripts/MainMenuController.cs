using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Put this on an empty GameObject named MenuController in the MainMenu scene.
// Wire each button's OnClick to one of the public methods below.
// Mouse, keyboard (arrows/WASD + Enter) and gamepad (D-pad/stick + A) all work.
//
// v4: adds the Settings panel (ShowSettings). Esc / B goes back from How to Play and Settings.
public class MainMenuController : MonoBehaviour
{
    [Header("Panels")]
    [SerializeField] private GameObject mainPanel;
    [SerializeField] private GameObject howToPlayPanel;
    [SerializeField] private GameObject settingsPanel;

    [Header("Which button is highlighted when a panel opens")]
    [SerializeField] private Selectable mainFirstSelected;       // Play button
    [SerializeField] private Selectable howToPlayFirstSelected;  // Back button
    [SerializeField] private Selectable settingsFirstSelected;   // the first slider (Difficulty)

    [Header("Scene names (must match File > Build Profiles)")]
    [SerializeField] private string matchScene = "Match";
    [SerializeField] private string creditsScene = "Credits";

    private InputAction backAction;
    private Selectable lastMainSelection;

    private void Awake()
    {
        backAction = new InputAction("Back", InputActionType.Button);
        backAction.AddBinding("<Keyboard>/escape");
        backAction.AddBinding("<Gamepad>/buttonEast"); // B / Circle
    }

    private void OnEnable()
    {
        backAction.Enable();
    }

    private void OnDisable()
    {
        backAction.Disable();
    }

    private void OnDestroy()
    {
        backAction.Dispose();
    }

    private void Start()
    {
        Time.timeScale = 1f;
        ShowMain();
    }

    private void Update()
    {
        bool onHowToPlay = howToPlayPanel != null && howToPlayPanel.activeSelf;
        bool onSettings = settingsPanel != null && settingsPanel.activeSelf;

        if ((onHowToPlay || onSettings) && backAction.WasPressedThisFrame())
        {
            ShowMain();
            return;
        }

        Selectable fallback = mainFirstSelected;
        if (onHowToPlay) fallback = howToPlayFirstSelected;
        else if (onSettings) fallback = settingsFirstSelected;

        UIFocus.RestoreIfLost(fallback);
    }

    // ---- Button handlers -------------------------------------------------

    public void PlayGame()
    {
        SceneManager.LoadScene(matchScene);
    }

    public void ShowHowToPlay()
    {
        RememberMainSelection();

        mainPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(false);
        howToPlayPanel.SetActive(true);
        UIFocus.Select(howToPlayFirstSelected);
    }

    public void ShowSettings()
    {
        RememberMainSelection();

        mainPanel.SetActive(false);
        if (howToPlayPanel != null) howToPlayPanel.SetActive(false);
        settingsPanel.SetActive(true);
        UIFocus.Select(settingsFirstSelected);
    }

    public void ShowMain()
    {
        if (howToPlayPanel != null) howToPlayPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(false);
        mainPanel.SetActive(true);
        UIFocus.Select(lastMainSelection != null ? lastMainSelection : mainFirstSelected);
    }

    public void OpenCredits()
    {
        SceneManager.LoadScene(creditsScene);
    }

    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void RememberMainSelection()
    {
        GameObject current = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        lastMainSelection = current != null ? current.GetComponent<Selectable>() : null;
    }
}
