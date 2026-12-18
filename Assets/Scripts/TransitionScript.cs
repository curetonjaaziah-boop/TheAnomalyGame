using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

/// <summary>
/// Replaces SceneChanger. Put this on any UI Button.
/// When pressed it plays: click sfx -> (video before) -> wipe + scene load -> (video after).
/// Leave a video slot empty and that step is skipped. With no videos it is just a scene change with the wipe.
///
/// You can also call ChangeScene("SceneName") from code or from a Button's OnClick list
/// (type the scene name in the OnClick field) for a plain scene change.
///
/// GAME SCENE BUTTON (tick it in the Inspector):
/// - The button is hidden when the scene starts.
/// - Every time a card is submitted, CardScript counts a point (win or loss).
/// - When every card in the level has been submitted, the level is complete and the button appears.
/// - Clicking it hides it again and moves to the next scene.
/// - In the next scene its own copy starts hidden again until that level is complete.
/// Leave it unticked and all of this is ignored.
/// </summary>
[RequireComponent(typeof(Button))]
public class TransitionScript : MonoBehaviour
{
    [Header("Scene")]
    [Tooltip("Must be in the Build Profiles scene list. Leave empty to only play videos.")]
    [SerializeField] private string sceneName;

    [Header("Game Scene Button")]
    [Tooltip("Tick this for the 'next level' button in a card scene. Unticked = normal button, none of the rules below apply.")]
    [SerializeField] private bool gameSceneButton = false;
    [Tooltip("How many submitted cards make the level complete. 0 = every card in the scene.")]
    [SerializeField] private int cardsToComplete = 0;

    [Header("Click Sound")]
    [Tooltip("Plays instantly when the button is clicked.")]
    [SerializeField] private AudioClip sfx;
    [Range(0f, 1f)] [SerializeField] private float sfxVolume = 1f;
    [Tooltip("Slide to choose when the sound stops (in seconds after the click). 0 = play the whole clip.")]
    [Range(0f, 5f)] [SerializeField] private float sfxMaxSeconds = 0.5f;

    [Header("Transition")]
    [SerializeField] private float fadeSeconds = 2f;

    [Header("Video before the scene change (optional)")]
    [SerializeField] private VideoClip videoBefore;
    [SerializeField] private bool skipBefore = true;

    [Header("Video after the scene change (optional)")]
    [SerializeField] private VideoClip videoAfter;
    [SerializeField] private bool skipAfter = true;

    private CanvasGroup group;
    private CardScript scoreSource;
    private int required;

    private void Awake()
    {
        GetComponent<Button>().onClick.AddListener(Press);

        if (gameSceneButton)
        {
            // CanvasGroup hides the button without deactivating it, so it can still listen for the score.
            group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            SetVisible(false);
        }
    }

    private void Start()
    {
        if (!gameSceneButton) return;

        required = cardsToComplete > 0 ? cardsToComplete : FindObjectsByType<AnswerScript>().Length;

        scoreSource = CardScript.Instance;
        scoreSource.OnCardScored += HandleCardScored;
        CheckComplete(scoreSource.RightCount, scoreSource.WrongCount);
    }

    private void OnDestroy()
    {
        if (scoreSource != null) scoreSource.OnCardScored -= HandleCardScored;
    }

    // ---------------- game scene button ----------------

    private void HandleCardScored(bool wasCorrect, int right, int wrong)
    {
        CheckComplete(right, wrong);
    }

    private void CheckComplete(int right, int wrong)
    {
        // Each submit counts one point, either a win or a loss.
        if (required > 0 && right + wrong >= required)
            SetVisible(true);
    }

    private void SetVisible(bool visible)
    {
        if (group == null) return;
        group.alpha = visible ? 1f : 0f;
        group.interactable = visible;
        group.blocksRaycasts = visible;
    }

    // ---------------- transition ----------------

    /// <summary>Uses everything set in the Inspector (scene, sound, videos).</summary>
    public void Press()
    {
        Run(sceneName);
    }

    /// <summary>Changes to the named scene using this button's sound and video settings.</summary>
    public void ChangeScene(string targetScene)
    {
        Run(targetScene);
    }

    private void Run(string targetScene)
    {
        // Game scene button: hide again the moment it is used.
        if (gameSceneButton) SetVisible(false);

        // Play the click sound right now, on a player that survives the scene load.
        ClickSfxPlayer.Play(sfx, sfxVolume, sfxMaxSeconds);

        var request = new TransitionRequest
        {
            sceneName = targetScene,
            sfx = null, // already played above, so the transition doesn't play it a second time
            sfxVolume = sfxVolume,
            fadeSeconds = fadeSeconds,
            videoBefore = videoBefore,
            skipBefore = skipBefore,
            videoAfter = videoAfter,
            skipAfter = skipAfter
        };

        GameLogic.Instance.Begin(request);
    }

    /// <summary>
    /// Tiny persistent 2D audio player, so the click keeps playing across scene changes
    /// and doesn't depend on the button staying alive.
    /// </summary>
    private class ClickSfxPlayer : MonoBehaviour
    {
        private static ClickSfxPlayer instance;
        private AudioSource source;
        private Coroutine stopRoutine;

        public static void Play(AudioClip clip, float volume, float maxSeconds)
        {
            if (clip == null) return;

            if (instance == null)
            {
                var go = new GameObject("ClickSfxPlayer");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<ClickSfxPlayer>();
                instance.source = go.AddComponent<AudioSource>();
                instance.source.playOnAwake = false;
                instance.source.spatialBlend = 0f; // 2D, same volume everywhere
            }

            instance.PlayInternal(clip, volume, maxSeconds);
        }

        private void PlayInternal(AudioClip clip, float volume, float maxSeconds)
        {
            if (stopRoutine != null) StopCoroutine(stopRoutine);

            source.Stop();
            source.clip = clip;
            source.volume = volume;
            source.Play();

            if (maxSeconds > 0f && maxSeconds < clip.length)
                stopRoutine = StartCoroutine(StopAfter(maxSeconds));
        }

        private IEnumerator StopAfter(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            source.Stop();
            stopRoutine = null;
        }
    }
}