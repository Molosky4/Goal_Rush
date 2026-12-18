using UnityEngine;

// Loops one music clip and follows the Music slider on the Settings page.
//   MainMenu scene: add this to an empty "MenuMusic" object and drag a clip into Music Clip.
//   Match scene:    you don't need to add it. MatchManager has its own Music Clip slot and
//                   creates one of these for you.
public class MusicPlayer : MonoBehaviour
{
    [SerializeField] private AudioClip musicClip;
    [SerializeField, Range(0f, 1f)] private float baseVolume = 0.8f;
    [SerializeField] private float fadeInSeconds = 1.5f;
    [Tooltip("Volume multiplier while a match is paused or finished.")]
    [SerializeField, Range(0f, 1f)] private float pausedVolume = 0.35f;

    private AudioSource source;
    private float fade;

    private void Awake()
    {
        EnsureSource();
    }

    private void Start()
    {
        StartPlaying();
    }

    // Used by MatchManager to hand over its Music Clip slot.
    public void Configure(AudioClip clip, float volume)
    {
        musicClip = clip;
        baseVolume = volume;
        EnsureSource();
        StartPlaying();
    }

    private void EnsureSource()
    {
        if (source != null)
        {
            return;
        }

        source = GetComponent<AudioSource>();
        if (source == null)
        {
            source = gameObject.AddComponent<AudioSource>();
        }

        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.ignoreListenerPause = true;
    }

    private void StartPlaying()
    {
        if (musicClip == null || source == null)
        {
            return; // no clip yet: stay silent
        }

        if (source.clip != musicClip)
        {
            source.clip = musicClip;
        }

        if (!source.isPlaying)
        {
            fade = 0f;
            source.volume = 0f;
            source.Play();
        }
    }

    private void Update()
    {
        if (source == null || !source.isPlaying)
        {
            return;
        }

        // Unscaled time keeps the fade and the slider working while the pause menu is open.
        fade = fadeInSeconds <= 0f ? 1f : Mathf.MoveTowards(fade, 1f, Time.unscaledDeltaTime / fadeInSeconds);

        float duck = 1f;
        MatchManager match = MatchManager.Instance;
        if (match != null && (match.State == MatchState.Paused || match.State == MatchState.Finished))
        {
            duck = pausedVolume;
        }

        source.volume = baseVolume * GameSettings.MusicVolume * duck * fade;
    }
}
