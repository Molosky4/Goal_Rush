using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Scrolling credits. Put this on an empty GameObject in the Credits scene.
//   Viewport = a full-screen RectTransform (stretch/stretch).
//   Content  = the credits text, a child of Viewport, anchored TOP-CENTER with
//              pivot (0.5, 1) and a Content Size Fitter (Vertical Fit = Preferred Size).
// Esc / Enter / Start / A / B (or the Back button) returns to the main menu.
public class CreditsController : MonoBehaviour
{
    [SerializeField] private RectTransform viewport;
    [SerializeField] private RectTransform content;
    [SerializeField] private Selectable backButton;
    [SerializeField] private float scrollSpeed = 70f;   // UI units per second
    [SerializeField] private float pauseAtEnd = 1.5f;   // seconds before auto-returning
    [SerializeField] private string mainMenuScene = "MainMenu";

    private InputAction exitAction;
    private float endTimer;
    private bool leaving;

    private void Awake()
    {
        exitAction = new InputAction("ExitCredits", InputActionType.Button);
        exitAction.AddBinding("<Keyboard>/escape");
        exitAction.AddBinding("<Keyboard>/enter");
        exitAction.AddBinding("<Gamepad>/buttonEast");   // B / Circle
        exitAction.AddBinding("<Gamepad>/buttonSouth");  // A / Cross
        exitAction.AddBinding("<Gamepad>/start");
    }

    private void OnEnable()
    {
        exitAction.Enable();
    }

    private void OnDisable()
    {
        exitAction.Disable();
    }

    private void OnDestroy()
    {
        exitAction.Dispose();
    }

    private void Start()
    {
        Time.timeScale = 1f;

        // Make sure the text height is measured, then park it just below the screen.
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        content.anchoredPosition = new Vector2(content.anchoredPosition.x, -viewport.rect.height);

        UIFocus.Select(backButton);
    }

    private void Update()
    {
        if (leaving)
        {
            return;
        }

        // Small delay so the same button press that opened the credits doesn't close them.
        if (Time.timeSinceLevelLoad > 0.3f && exitAction.WasPressedThisFrame())
        {
            BackToMenu();
            return;
        }

        content.anchoredPosition += Vector2.up * (scrollSpeed * Time.deltaTime);

        // Finished when the bottom of the text has scrolled off the top of the screen.
        if (content.anchoredPosition.y >= content.rect.height)
        {
            endTimer += Time.deltaTime;
            if (endTimer >= pauseAtEnd)
            {
                BackToMenu();
            }
        }

        UIFocus.RestoreIfLost(backButton);
    }

    // Also hook this to the Back button's OnClick.
    public void BackToMenu()
    {
        if (leaving)
        {
            return;
        }

        leaving = true;
        SceneManager.LoadScene(mainMenuScene);
    }
}
