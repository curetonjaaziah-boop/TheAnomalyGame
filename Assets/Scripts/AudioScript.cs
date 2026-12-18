using System.Collections;
using UnityEngine;

/// <summary>
/// Background music that keeps playing through every scene.
///
/// Put it on an empty GameObject (make that a prefab) and drop your music into "Music".
/// It survives scene loads, so the song never restarts when the scene changes. If you add the
/// same prefab to several scenes, only the first one is kept and the extra copies delete
/// themselves, so it is safe to put it in every scene (handy when you press Play from any scene).
///
/// Videos: GameLogic already pauses any playing AudioSource while a video plays and resumes it
/// afterwards. This script just has to be a normal AudioSource, which it is. Keep
/// "Pause Music During Video" ticked on the GameLogic object.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class AudioScript : MonoBehaviour
{
    [Header("Music")]
    [SerializeField] private AudioClip music;
    [Tooltip("Low but audible. Try 0.15 to 0.35.")]
    [Range(0f, 1f)] [SerializeField] private float volume = 0.25f;
    [Tooltip("Seconds to fade in when the game first starts. 0 = starts instantly.")]
    [SerializeField] private float fadeInSeconds = 2f;

    private static AudioScript instance;

    /// <summary>The music player that is currently alive (null before the first scene loads).</summary>
    public static AudioScript Instance => instance;

    private AudioSource source;
    private bool fading;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            // Another copy is already playing. Remove this one so the music never doubles up.
            Destroy(gameObject);
            return;
        }

        instance = this;

        // DontDestroyOnLoad only works on a top-level object.
        if (transform.parent != null) transform.SetParent(null);
        DontDestroyOnLoad(gameObject);

        source = GetComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f; // plain 2D sound, same volume everywhere
        source.clip = music;
    }

    private void Start()
    {
        if (instance != this) return;

        if (music == null)
        {
            Debug.LogWarning("AudioScript: no music clip assigned. Drop a song into 'Music'.", this);
            return;
        }

        StartCoroutine(StartMusic());
    }

    private IEnumerator StartMusic()
    {
        source.volume = fadeInSeconds > 0f ? 0f : volume;
        source.Play();

        if (fadeInSeconds <= 0f) yield break;

        fading = true;
        float t = 0f;
        while (t < fadeInSeconds)
        {
            t += Time.unscaledDeltaTime;
            source.volume = Mathf.Lerp(0f, volume, Mathf.Clamp01(t / fadeInSeconds));
            yield return null;
        }

        source.volume = volume;
        fading = false;
    }

    // Lets you drag the Volume slider while the game is running and hear it change.
    private void Update()
    {
        if (source != null && instance == this && !fading && source.volume != volume)
            source.volume = volume;
    }

    /// <summary>Change the volume from another script, for example AudioScript.Instance.SetVolume(0.2f).</summary>
    public void SetVolume(float newVolume)
    {
        volume = Mathf.Clamp01(newVolume);
        if (source != null) source.volume = volume;
    }
}