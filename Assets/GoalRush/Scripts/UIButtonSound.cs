using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Add to every menu button (select them all, then Add Component once).
//   - TAP  plays when the highlight lands on the button (mouse hover, D-pad, arrows, stick).
//   - CLICK plays when the button is pressed (mouse click, Enter / Space, gamepad South).
//
// Works together with ButtonHoverSelect: hovering selects the button, which plays the tap.
// Sounds play through a small hidden object that survives scene loads, so the click is not
// cut off when the button loads another scene (Play, Back, Quit to menu).
//
// Zero setup: put the Kenney files in Assets/Resources/UISounds/ named tap-a and click-a.
// To give one button a different sound (for example click-b on Back / Quit), drag a clip into
// its slot below.
[RequireComponent(typeof(Selectable))]
public class UIButtonSound : MonoBehaviour, ISelectHandler, ISubmitHandler, IPointerClickHandler
{
    [Header("Clips (leave empty to use Resources/UISounds)")]
    [SerializeField] private AudioClip clickClip;
    [SerializeField] private AudioClip tapClip;

    [Header("Mix")]
    [SerializeField, Range(0f, 1f)] private float volume = 0.8f;

    [Header("Behaviour")]
    [Tooltip("Play the tap sound when the highlight moves onto this button.")]
    [SerializeField] private bool playTapOnSelect = true;
    [Tooltip("No tap for this many seconds after the button appears, so a menu that selects its first button when it opens stays silent.")]
    [SerializeField] private float silentAfterEnable = 0.3f;

    private const string DefaultClickPath = "UISounds/click-a";
    private const string DefaultTapPath = "UISounds/tap-a";

    private Selectable selectable;
    private float enabledAt;

    private void Awake()
    {
        selectable = GetComponent<Selectable>();
    }

    private void OnEnable()
    {
        // unscaledTime keeps working while the pause menu has Time.timeScale = 0.
        enabledAt = Time.unscaledTime;
    }

    // Highlight moved here.
    public void OnSelect(BaseEventData eventData)
    {
        if (!playTapOnSelect || !selectable.IsInteractable())
        {
            return;
        }

        if (Time.unscaledTime - enabledAt < silentAfterEnable)
        {
            return;
        }

        UISound.Play(tapClip != null ? tapClip : UISound.Load(DefaultTapPath), volume, true);
    }

    // Keyboard Enter / Space or gamepad South on the highlighted button.
    public void OnSubmit(BaseEventData eventData)
    {
        PlayClick();
    }

    // Mouse (or touch) click.
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            PlayClick();
        }
    }

    private void PlayClick()
    {
        if (!selectable.IsInteractable())
        {
            return;
        }

        UISound.Play(clickClip != null ? clickClip : UISound.Load(DefaultClickPath), volume, false);
    }
}

// Plays UI sounds from one hidden AudioSource that is not destroyed when a scene changes.
// Needs an AudioListener in the scene (the Main Camera has one by default).
public static class UISound
{
    private const float MinSecondsBetweenTaps = 0.05f;

    private static AudioSource source;
    private static float lastTapTime = -10f;
    private static readonly Dictionary<string, AudioClip> cache = new Dictionary<string, AudioClip>();
    private static readonly HashSet<string> warned = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        source = null;
        lastTapTime = -10f;
        cache.Clear();
        warned.Clear();
    }

    public static AudioClip Load(string resourcePath)
    {
        AudioClip clip;
        if (cache.TryGetValue(resourcePath, out clip))
        {
            return clip;
        }

        clip = Resources.Load<AudioClip>(resourcePath);
        cache[resourcePath] = clip;

        if (clip == null && warned.Add(resourcePath))
        {
            Debug.LogWarning("UISound: no clip at Assets/Resources/" + resourcePath +
                             ". Copy the Kenney .ogg there, or drag a clip into the button's UIButtonSound.");
        }

        return clip;
    }

    public static void Play(AudioClip clip, float volume, bool isTap)
    {
        if (clip == null)
        {
            return;
        }

        if (isTap)
        {
            // Stops a fast stick sweep or a mouse flick from machine-gunning the tap.
            if (Time.unscaledTime - lastTapTime < MinSecondsBetweenTaps)
            {
                return;
            }

            lastTapTime = Time.unscaledTime;
        }

        EnsureSource();
        source.PlayOneShot(clip, volume);
    }

    private static void EnsureSource()
    {
        if (source != null)
        {
            return;
        }

        GameObject host = new GameObject("UISound");
        Object.DontDestroyOnLoad(host);

        source = host.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;               // plain 2D sound
        source.ignoreListenerPause = true;      // still plays if a pause ever uses AudioListener.pause
    }
}
