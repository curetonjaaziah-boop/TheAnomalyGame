using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UIImage = UnityEngine.UI.Image;
using UIRawImage = UnityEngine.UI.RawImage;
using UIButton = UnityEngine.UI.Button;
using UIText = UnityEngine.UI.Text;

/// <summary>
/// Everything one button press needs, passed to the manager as plain data.
/// (Holds only assets and values, never scene objects, so it stays valid across scene loads.)
/// </summary>
public class TransitionRequest
{
    public string sceneName;
    public AudioClip sfx;
    public float sfxVolume = 1f;
    public float fadeSeconds = 2f;
    public VideoClip videoBefore;
    public bool skipBefore = true;
    public VideoClip videoAfter;
    public bool skipAfter = true;
}

/// <summary>
/// Runs the whole "button press -> scene" sequence:
///
///   sound effect
///   -> fade to black -> VIDEO BEFORE (skippable)      [only if a before-video is set]
///   -> short pause (wipeDelayAfterVideo)
///   -> glitchy sci-fi wipe left to right -> load scene -> wipe reveals the new scene
///   -> short pause -> fade to black -> VIDEO AFTER (skippable) -> fade back  [only if an after-video is set]
///
/// A step with no video is skipped, so the scene just changes (with the wipe).
///
/// This object is created automatically the first time a TransitionButton is pressed
/// and survives scene loads (DontDestroyOnLoad). ALL overlay UI lives under it, so the
/// fade image, video and wipe can never be destroyed halfway through a sequence.
/// To tweak the look, add it to an empty GameObject in your first scene instead.
/// </summary>
public class GameLogic : MonoBehaviour
{
    [Header("Videos (used when the button has none of its own)")]
    [Tooltip("Plays BEFORE the scene changes.")]
    [SerializeField] private VideoClip defaultVideoBefore;
    [SerializeField] private bool skipDefaultBefore = true;
    [Tooltip("Plays AFTER the scene changes.")]
    [SerializeField] private VideoClip defaultVideoAfter;
    [SerializeField] private bool skipDefaultAfter = true;

    [Header("Timing")]
    [Tooltip("Pause (seconds) after a video ends before the wipe starts, and after the wipe before the 'after' video.")]
    [SerializeField] private float wipeDelayAfterVideo = 0.4f;

    [Header("Scene wipe (left to right)")]
    [SerializeField] private float wipeSeconds = 0.9f;
    [Tooltip("Number of horizontal bars that make up the wipe.")]
    [SerializeField, Range(4, 40)] private int wipeRows = 14;
    [Tooltip("How much the bars are offset from each other. 0 = straight edge, higher = more jagged / techy.")]
    [SerializeField, Range(0f, 0.8f)] private float rowStagger = 0.45f;
    [SerializeField] private Color panelColor = new Color(0.02f, 0.05f, 0.09f, 1f);
    [SerializeField] private Color accentColor = new Color(0.1f, 0.9f, 1f, 1f);
    [Tooltip("Width of the glow trailing the bright edge, in canvas pixels (1920x1080 reference).")]
    [SerializeField] private float glowWidth = 160f;

    [Header("Glitch")]
    [Tooltip("0 = clean wipe, 1 = very glitchy. Bars stutter, jump sideways and flash while moving.")]
    [SerializeField, Range(0f, 1f)] private float glitchAmount = 0.7f;
    [Tooltip("How many times per second the glitch pattern changes.")]
    [SerializeField, Range(4f, 60f)] private float glitchRate = 24f;
    [Tooltip("Color a glitching bar flashes.")]
    [SerializeField] private Color glitchFlashColor = new Color(1f, 0.1f, 0.6f, 1f);

    [Header("Skip button")]
    [Tooltip("On: the Skip button shows for the whole video. Off: it only appears when the player moves the mouse or presses a key.")]
    [SerializeField] private bool alwaysShowSkipButton = true;
    [SerializeField] private string skipLabel = "Skip";
    [Tooltip("Seconds into the video before the skip button can appear.")]
    [SerializeField] private float skipDelay = 0.5f;
    [Tooltip("How long the skip button stays visible after the last input.")]
    [SerializeField] private float skipButtonVisibleSeconds = 3f;

    [Header("Video playback")]
    [Tooltip("Give up on a video that has not prepared after this many seconds (the sequence just continues).")]
    [SerializeField] private float prepareTimeout = 10f;
    [Range(0f, 1f)]
    [SerializeField] private float videoVolume = 1f;
    [Tooltip("Pause playing music while a video plays, and resume it afterwards.")]
    [SerializeField] private bool pauseMusicDuringVideo = true;

    private const float EdgeThickness = 4f;

    private static GameLogic instance;

    public static GameLogic Instance
    {
        get
        {
            if (instance == null)
            {
                instance = FindFirstObjectByType<GameLogic>();
                if (instance == null)
                {
                    var go = new GameObject("GameLogic");
                    instance = go.AddComponent<GameLogic>();
                }
            }
            return instance;
        }
    }

    public bool IsBusy { get; private set; }

    // Overlay pieces (all children of this persistent object)
    private Canvas canvas;
    private UIImage fadeImage;
    private UIRawImage videoImage;
    private AspectRatioFitter videoFitter;
    private RectTransform wipeRoot;
    private GameObject skipButtonGo;
    private AudioSource sfxSource;

    // Wipe rows
    private RectTransform[] rowRects;
    private UIImage[] rowImages;
    private Color[] rowBaseColors;
    private float[] rowOrder;
    private UIImage[] leftEdges;
    private UIImage[] rightEdges;
    private UIImage[] leftGlows;
    private UIImage[] rightGlows;

    private readonly List<Texture2D> generatedTextures = new List<Texture2D>();
    private readonly List<Sprite> generatedSprites = new List<Sprite>();

    private bool skipRequested;
    private GameObject ownEventSystem;
    private Vector3 lastMousePosition;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject);
        BuildOverlay();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;

        foreach (var s in generatedSprites) if (s != null) Destroy(s);
        foreach (var t in generatedTextures) if (t != null) Destroy(t);
    }

    // ------------------------------------------------------------------
    // Public API
    // ------------------------------------------------------------------

    /// <summary>Starts the sequence. Returns false (and does nothing) if one is already running.</summary>
    public bool Begin(TransitionRequest request)
    {
        if (request == null || IsBusy) return false;

        // Fall back to the videos assigned on this component.
        if (request.videoBefore == null && defaultVideoBefore != null)
        {
            request.videoBefore = defaultVideoBefore;
            request.skipBefore = skipDefaultBefore;
        }
        if (request.videoAfter == null && defaultVideoAfter != null)
        {
            request.videoAfter = defaultVideoAfter;
            request.skipAfter = skipDefaultAfter;
        }

        IsBusy = true; // set now so a double click in the same frame is ignored
        StartCoroutine(RunSequence(request));
        return true;
    }

    /// <summary>
    /// Simple entry point for a Button's OnClick list: drag the GameLogic object in and pick
    /// GameLogic > ChangeScene, then type the scene name. Uses the videos set on this component.
    /// </summary>
    public void ChangeScene(string sceneName)
    {
        Begin(new TransitionRequest { sceneName = sceneName });
    }

    // ------------------------------------------------------------------
    // The sequence
    // ------------------------------------------------------------------

    private IEnumerator RunSequence(TransitionRequest r)
    {
        canvas.enabled = true;
        SetFadeAlpha(0f);
        wipeRoot.gameObject.SetActive(false);
        videoImage.enabled = false;
        skipButtonGo.SetActive(false);

        Debug.Log($"[GameLogic] Transition to '{r.sceneName}'. " +
                  $"Video before: {(r.videoBefore != null ? r.videoBefore.name : "none")}, " +
                  $"video after: {(r.videoAfter != null ? r.videoAfter.name : "none")}.");

        try
        {
            // 1. Sound effect (plays alongside the fade, and keeps playing through the
            //    wipe if there is no video, because this object survives the scene load).
            if (r.sfx != null)
            {
                sfxSource.Stop();
                sfxSource.clip = r.sfx;
                sfxSource.volume = Mathf.Clamp01(r.sfxVolume);
                sfxSource.Play();
            }

            bool blackScreen = false;
            bool playedBefore = false;

            // 2. Video BEFORE the scene change
            if (r.videoBefore != null)
            {
                yield return FadeTo(1f, r.fadeSeconds);
                blackScreen = true;
                yield return PlayVideo(r.videoBefore, r.skipBefore);
                playedBefore = true;
            }

            // 3. Scene change with the wipe
            bool hasScene = !string.IsNullOrEmpty(r.sceneName);
            bool canLoad = hasScene && Application.CanStreamedLevelBeLoaded(r.sceneName);
            if (hasScene && !canLoad)
            {
                Debug.LogError($"[GameLogic] Scene '{r.sceneName}' can't be loaded. " +
                               "Check the spelling and that it is in the Build Profiles scene list.");
            }

            if (canLoad)
            {
                // The effect starts a moment after the video has finished.
                if (playedBefore)
                    yield return WaitUnscaled(wipeDelayAfterVideo);

                yield return Wipe(true);   // screen fully covered by the wipe from here

                SetFadeAlpha(0f);          // safe to drop the black fade now
                AsyncOperation op = SceneManager.LoadSceneAsync(r.sceneName);
                while (op != null && !op.isDone)
                    yield return null;
                yield return null;         // let the new scene's Start() run while still covered

                yield return Wipe(false);  // wipe reveals the new scene
            }
            else if (blackScreen)
            {
                yield return FadeTo(0f, 0.5f);
            }

            // 4. Video AFTER the scene change
            if (r.videoAfter != null)
            {
                yield return WaitUnscaled(wipeDelayAfterVideo);
                yield return FadeTo(1f, r.fadeSeconds);
                yield return PlayVideo(r.videoAfter, r.skipAfter);
                yield return FadeTo(0f, 0.5f);
            }
        }
        finally
        {
            if (fadeImage != null) SetFadeAlpha(0f);
            if (wipeRoot != null) wipeRoot.gameObject.SetActive(false);
            if (canvas != null) canvas.enabled = false;
            IsBusy = false;
        }
    }

    private static IEnumerator WaitUnscaled(float seconds)
    {
        if (seconds <= 0f) yield break;
        float start = Time.unscaledTime;
        while (Time.unscaledTime - start < seconds)
            yield return null;
    }

    // ------------------------------------------------------------------
    // Fade
    // ------------------------------------------------------------------

    private void SetFadeAlpha(float a)
    {
        if (fadeImage != null)
            fadeImage.color = new Color(0f, 0f, 0f, Mathf.Clamp01(a));
    }

    private IEnumerator FadeTo(float target, float seconds)
    {
        float from = fadeImage.color.a;

        if (seconds > 0f)
        {
            float start = Time.unscaledTime;
            while (true)
            {
                float t = (Time.unscaledTime - start) / seconds;
                if (t >= 1f) break;
                SetFadeAlpha(Mathf.Lerp(from, target, t));
                yield return null;
            }
        }

        SetFadeAlpha(target);
    }

    // ------------------------------------------------------------------
    // Glitchy sci-fi wipe (left to right)
    // ------------------------------------------------------------------

    private IEnumerator Wipe(bool cover)
    {
        wipeRoot.gameObject.SetActive(true);

        float total = Mathf.Max(0.05f, wipeSeconds);
        float start = Time.unscaledTime;
        ApplyWipe(0f, cover);

        while (true)
        {
            float t = (Time.unscaledTime - start) / total;
            if (t >= 1f) break;
            ApplyWipe(t, cover);
            yield return null;
        }

        ApplyWipe(1f, cover);

        if (!cover)
            wipeRoot.gameObject.SetActive(false);
    }

    private static float Smooth(float x)
    {
        return x * x * (3f - 2f * x); // smoothstep
    }

    /// <summary>Deterministic pseudo-random number 0..1 from three ints (changes when the glitch tick changes).</summary>
    private static float Rand01(int a, int b, int c)
    {
        float x = Mathf.Sin(a * 12.9898f + b * 78.233f + c * 37.719f) * 43758.5453f;
        return x - Mathf.Floor(x);
    }

    /// <summary>
    /// cover = true : each bar grows from the left edge to the right edge.
    /// cover = false: each bar's left edge moves right until the bar is gone.
    /// Either way the motion is left to right. Bars start at different times (stagger).
    /// While a bar is moving it glitches: it stutters in steps, jitters its edge,
    /// jumps sideways and flashes. All glitching is zero at the very start and end,
    /// so the wipe always finishes perfectly clean.
    /// </summary>
    private void ApplyWipe(float t, bool cover)
    {
        float stagger = Mathf.Clamp(rowStagger, 0f, 0.8f);
        int tick = Mathf.FloorToInt(Time.unscaledTime * glitchRate);

        for (int i = 0; i < rowRects.Length; i++)
        {
            float delay = rowOrder[i] * stagger;
            float local = Mathf.Clamp01((t - delay) / (1f - stagger));

            bool moving = local > 0.001f && local < 0.999f;
            float g = moving ? glitchAmount : 0f;

            float r1 = Rand01(i, tick, 1);
            float r2 = Rand01(i, tick, 2);
            float r3 = Rand01(i, tick, 3);
            float r4 = Rand01(i, tick, 4);
            float r5 = Rand01(i, tick, 5);

            // Stutter: some bars freeze and jump in coarse steps instead of moving smoothly.
            if (g > 0f && r1 < 0.35f * g)
                local = Mathf.Floor(local * 5f) / 5f;

            float eased = Smooth(local);

            // Edge jitter (strongest mid-motion, zero at both ends).
            if (g > 0f)
            {
                float jitter = (r2 - 0.5f) * 0.14f * g * Mathf.Sin(eased * Mathf.PI);
                eased = Mathf.Clamp01(eased + jitter);
            }

            float minX = cover ? 0f : eased;
            float maxX = cover ? eased : 1f;

            RectTransform rt = rowRects[i];
            rt.anchorMin = new Vector2(minX, rt.anchorMin.y);
            rt.anchorMax = new Vector2(maxX, rt.anchorMax.y);

            // Sideways tear: the whole bar briefly jumps left or right by some pixels.
            float shift = 0f;
            if (g > 0f && r3 < 0.22f * g)
                shift = (r4 - 0.5f) * 140f * g;
            rt.offsetMin = new Vector2(shift, -1f);
            rt.offsetMax = new Vector2(shift, 1f);

            // Color flash: bar flickers to the glitch color or the accent color.
            Color c = rowBaseColors[i];
            if (g > 0f && r5 < 0.16f * g)
                c = (r1 > 0.5f) ? glitchFlashColor : accentColor;
            rowImages[i].color = c;

            // Bright edge + glow only on an end that is actually inside the screen.
            bool showLeft = minX > 0.001f && minX < 0.999f;
            bool showRight = maxX > 0.001f && maxX < 0.999f;

            // Glitch: the glow sometimes drops out for a tick.
            if (g > 0f && r2 < 0.12f * g)
            {
                showLeft = false;
                showRight = false;
            }

            leftEdges[i].enabled = showLeft;
            leftGlows[i].enabled = showLeft;
            rightEdges[i].enabled = showRight;
            rightGlows[i].enabled = showRight;
        }
    }

    // ------------------------------------------------------------------
    // Video
    // ------------------------------------------------------------------

    private IEnumerator PlayVideo(VideoClip clip, bool canSkip)
    {
        if (sfxSource != null) sfxSource.Stop();

        List<AudioSource> pausedMusic = pauseMusicDuringVideo ? PauseActiveMusic() : null;

        // A locked cursor couldn't click the Skip button, so free it for the video.
        CursorLockMode previousLock = Cursor.lockState;
        bool previousVisible = Cursor.visible;

        GameObject playerGo = null;
        RenderTexture rt = null;
        VideoPlayer vp = null;

        bool finished = false;
        bool failed = false;
        skipRequested = false;

        VideoPlayer.EventHandler onEnd = _ => finished = true;
        VideoPlayer.ErrorEventHandler onError = (_, msg) =>
        {
            Debug.LogWarning($"[GameLogic] Video error: {msg}");
            failed = true;
        };
        VideoPlayer.FrameReadyEventHandler onFrame = (_, __) =>
        {
            if (videoImage != null) videoImage.enabled = true;
        };

        try
        {
            // The Skip button needs an EventSystem to receive clicks.
            if (canSkip && EventSystem.current == null)
                ownEventSystem = CreateEventSystem(transform);

            playerGo = new GameObject("VideoPlayer", typeof(VideoPlayer), typeof(AudioSource));
            playerGo.transform.SetParent(transform, false);

            var audioSource = playerGo.GetComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.volume = videoVolume;

            vp = playerGo.GetComponent<VideoPlayer>();
            vp.playOnAwake = false;
            vp.isLooping = false;
            vp.source = VideoSource.VideoClip;
            vp.clip = clip;
            vp.renderMode = VideoRenderMode.RenderTexture;
            vp.audioOutputMode = VideoAudioOutputMode.AudioSource;
            vp.controlledAudioTrackCount = 1;
            vp.EnableAudioTrack(0, true);
            vp.SetTargetAudioSource(0, audioSource);
            vp.sendFrameReadyEvents = true;

            vp.loopPointReached += onEnd;
            vp.errorReceived += onError;
            vp.frameReady += onFrame;

            // Prepare (the screen is black, so any wait is invisible)
            vp.Prepare();
            float prepareStart = Time.unscaledTime;
            while (!vp.isPrepared && !failed)
            {
                if (Time.unscaledTime - prepareStart > prepareTimeout)
                {
                    Debug.LogWarning("[GameLogic] Video took too long to prepare. Skipping it.");
                    failed = true;
                    break;
                }
                yield return null;
            }

            if (failed)
                yield break; // finally cleans up; the sequence carries on without the video

            rt = new RenderTexture(Mathf.Max(2, (int)vp.width), Mathf.Max(2, (int)vp.height), 0);
            vp.targetTexture = rt;
            videoImage.texture = rt;
            videoFitter.aspectRatio = (float)rt.width / rt.height;

            vp.Play();

            float playStart = Time.unscaledTime;
            float hideButtonAt = 0f;
            lastMousePosition = CurrentMousePosition();

            while (!finished && !failed)
            {
                if (canSkip)
                {
                    bool buttonVisible = skipButtonGo.activeSelf;

                    // Any interaction reveals the Skip button.
                    if (Time.unscaledTime - playStart >= skipDelay && (alwaysShowSkipButton || AnyPlayerInput()))
                    {
                        if (!buttonVisible)
                        {
                            skipButtonGo.SetActive(true);
                            Cursor.lockState = CursorLockMode.None;
                            Cursor.visible = true;
                        }
                        hideButtonAt = Time.unscaledTime + skipButtonVisibleSeconds;
                    }
                    else if (buttonVisible && Time.unscaledTime > hideButtonAt)
                    {
                        skipButtonGo.SetActive(false);
                    }

                    // Clicked the button, or Esc / Space / Enter / gamepad A while it is shown.
                    if (skipRequested || (skipButtonGo.activeSelf && SkipConfirmPressed()))
                        break;
                }
                yield return null;
            }
        }
        finally
        {
            if (videoImage != null)
            {
                videoImage.enabled = false;
                videoImage.texture = null;
            }
            if (vp != null)
            {
                vp.loopPointReached -= onEnd;
                vp.errorReceived -= onError;
                vp.frameReady -= onFrame;
                vp.Stop();
            }
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
            }
            if (playerGo != null) Destroy(playerGo);
            if (skipButtonGo != null) skipButtonGo.SetActive(false);
            if (ownEventSystem != null)
            {
                Destroy(ownEventSystem);
                ownEventSystem = null;
            }

            Cursor.lockState = previousLock;
            Cursor.visible = previousVisible;

            if (pausedMusic != null)
                ResumeMusic(pausedMusic);
        }
    }

    // ------------------------------------------------------------------
    // Music
    // ------------------------------------------------------------------

    private List<AudioSource> PauseActiveMusic()
    {
        var paused = new List<AudioSource>();
        foreach (var src in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
        {
            if (src == null || src.transform.IsChildOf(transform)) continue; // ignore our own sources
            if (src.isPlaying)
            {
                src.Pause();
                paused.Add(src);
            }
        }
        return paused;
    }

    private static void ResumeMusic(List<AudioSource> sources)
    {
        foreach (var src in sources)
        {
            if (src == null) continue; // destroyed in the meantime
            src.UnPause();
            if (!src.isPlaying && src.loop) src.Play(); // looping music something stopped meanwhile
        }
    }

    // ------------------------------------------------------------------
    // Building the overlay (once)
    // ------------------------------------------------------------------

    private void BuildOverlay()
    {
        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.loop = false;
        sfxSource.spatialBlend = 0f;

        var canvasGo = new GameObject("TransitionCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);

        canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;

        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // Hierarchy order = draw order: fade, video, wipe, skip button.

        // Fade: also blocks clicks on the scene underneath while a sequence runs.
        fadeImage = MakeImage("Fade", canvasGo.transform, new Color(0f, 0f, 0f, 0f));
        fadeImage.raycastTarget = true;
        Stretch(fadeImage.rectTransform);

        var videoGo = new GameObject("Video", typeof(RectTransform), typeof(UIRawImage), typeof(AspectRatioFitter));
        videoGo.transform.SetParent(canvasGo.transform, false);
        videoImage = videoGo.GetComponent<UIRawImage>();
        videoImage.raycastTarget = false;
        videoImage.enabled = false;
        videoFitter = videoGo.GetComponent<AspectRatioFitter>();
        videoFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        Stretch(videoGo.GetComponent<RectTransform>());

        BuildWipe(canvasGo.transform);

        skipButtonGo = BuildSkipButton(canvasGo.transform);
        skipButtonGo.SetActive(false);

        canvas.enabled = false;
    }

    private void BuildWipe(Transform parent)
    {
        var rootGo = new GameObject("Wipe", typeof(RectTransform));
        rootGo.transform.SetParent(parent, false);
        wipeRoot = rootGo.GetComponent<RectTransform>();
        Stretch(wipeRoot);

        int rows = Mathf.Clamp(wipeRows, 4, 40);
        rowRects = new RectTransform[rows];
        rowImages = new UIImage[rows];
        rowBaseColors = new Color[rows];
        rowOrder = new float[rows];
        leftEdges = new UIImage[rows];
        rightEdges = new UIImage[rows];
        leftGlows = new UIImage[rows];
        rightGlows = new UIImage[rows];

        // Glow fades out away from the bright edge.
        Sprite glowOnRightOfEdge = MakeGlowSprite(false); // bright at its left side
        Sprite glowOnLeftOfEdge = MakeGlowSprite(true);   // bright at its right side
        Color glowColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.55f);

        for (int i = 0; i < rows; i++)
        {
            // 7919 is prime, so this scrambles the bar order without repeating.
            float order = ((i * 7919) % rows) / (float)Mathf.Max(1, rows - 1);
            rowOrder[i] = order;

            float shade = 0.8f + 0.4f * order; // slight brightness variation per bar
            var barColor = new Color(
                Mathf.Clamp01(panelColor.r * shade),
                Mathf.Clamp01(panelColor.g * shade),
                Mathf.Clamp01(panelColor.b * shade),
                1f);

            UIImage row = MakeImage("Row" + i, rootGo.transform, barColor);
            rowImages[i] = row;
            rowBaseColors[i] = barColor;

            RectTransform rt = row.rectTransform;
            rt.anchorMin = new Vector2(0f, i / (float)rows);
            rt.anchorMax = new Vector2(0f, (i + 1) / (float)rows);
            rt.offsetMin = new Vector2(0f, -1f); // 1px overlap hides seams between bars
            rt.offsetMax = new Vector2(0f, 1f);
            rowRects[i] = rt;

            // Right-hand end of the bar
            rightGlows[i] = MakeEdgePiece("GlowR", rt, glowColor, glowOnRightOfEdge, 1f, 0f, glowWidth);
            rightEdges[i] = MakeEdgePiece("EdgeR", rt, accentColor, null, 1f, 0.5f, EdgeThickness);

            // Left-hand end of the bar
            leftGlows[i] = MakeEdgePiece("GlowL", rt, glowColor, glowOnLeftOfEdge, 0f, 1f, glowWidth);
            leftEdges[i] = MakeEdgePiece("EdgeL", rt, accentColor, null, 0f, 0.5f, EdgeThickness);
        }

        wipeRoot.gameObject.SetActive(false);
    }

    /// <summary>A thin vertical piece pinned to the left (x=0) or right (x=1) end of a bar.</summary>
    private UIImage MakeEdgePiece(string name, RectTransform bar, Color color, Sprite sprite,
                                  float anchorX, float pivotX, float width)
    {
        UIImage img = MakeImage(name, bar, color);
        img.sprite = sprite;
        RectTransform rt = img.rectTransform;
        rt.anchorMin = new Vector2(anchorX, 0f);
        rt.anchorMax = new Vector2(anchorX, 1f);
        rt.pivot = new Vector2(pivotX, 0.5f);
        rt.sizeDelta = new Vector2(width, 0f);
        rt.anchoredPosition = Vector2.zero;
        img.enabled = false;
        return img;
    }

    private Sprite MakeGlowSprite(bool brightOnRight)
    {
        const int w = 64;
        var tex = new Texture2D(w, 1, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        var pixels = new Color[w];
        for (int x = 0; x < w; x++)
        {
            float u = x / (float)(w - 1);
            float a = brightOnRight ? u : 1f - u;
            pixels[x] = new Color(1f, 1f, 1f, a * a);
        }
        tex.SetPixels(pixels);
        tex.Apply();

        Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, w, 1f), new Vector2(0.5f, 0.5f), 100f);
        generatedTextures.Add(tex);
        generatedSprites.Add(sprite);
        return sprite;
    }

    private GameObject BuildSkipButton(Transform parent)
    {
        var btnGo = new GameObject("SkipButton", typeof(RectTransform), typeof(UIImage), typeof(UIButton));
        btnGo.transform.SetParent(parent, false);

        var btnRt = btnGo.GetComponent<RectTransform>();
        btnRt.anchorMin = btnRt.anchorMax = btnRt.pivot = new Vector2(1f, 0f); // bottom-right
        btnRt.anchoredPosition = new Vector2(-50f, 50f);
        btnRt.sizeDelta = new Vector2(220f, 70f);

        var img = btnGo.GetComponent<UIImage>();
        img.color = new Color(0f, 0f, 0f, 0.65f);
        img.raycastTarget = true;

        var btn = btnGo.GetComponent<UIButton>();
        btn.targetGraphic = img;
        var colors = btn.colors;
        colors.highlightedColor = new Color(0.35f, 0.35f, 0.35f, 1f);
        colors.pressedColor = new Color(0.6f, 0.6f, 0.6f, 1f);
        btn.colors = colors;
        btn.onClick.AddListener(() => skipRequested = true);

        var labelGo = new GameObject("Label", typeof(RectTransform), typeof(UIText));
        labelGo.transform.SetParent(btnGo.transform, false);
        Stretch(labelGo.GetComponent<RectTransform>());

        var text = labelGo.GetComponent<UIText>();
        text.text = skipLabel;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 34;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.raycastTarget = false;

        return btnGo;
    }

    private static GameObject CreateEventSystem(Transform parent)
    {
        var go = new GameObject("TransitionEventSystem", typeof(EventSystem));
        go.transform.SetParent(parent, false);
#if ENABLE_INPUT_SYSTEM
        var module = go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        module.AssignDefaultActions();
#else
        go.AddComponent<StandaloneInputModule>();
#endif
        return go;
    }

    private static UIImage MakeImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(UIImage));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<UIImage>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // ------------------------------------------------------------------
    // Input helpers (work with the new Input System or the legacy one)
    // ------------------------------------------------------------------

    private static Vector3 CurrentMousePosition()
    {
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null)
        {
            Vector2 p = Mouse.current.position.ReadValue();
            return new Vector3(p.x, p.y, 0f);
        }
        return Vector3.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.mousePosition;
#else
        return Vector3.zero;
#endif
    }

    /// <summary>True when the player touches, clicks, moves the mouse, or presses anything.</summary>
    private bool AnyPlayerInput()
    {
        Vector3 mouse = CurrentMousePosition();
        bool mouseMoved = (mouse - lastMousePosition).sqrMagnitude > 4f;
        lastMousePosition = mouse;

#if ENABLE_INPUT_SYSTEM
        if (mouseMoved) return true;
        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame) return true;
        if (Mouse.current != null &&
            (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame)) return true;
        if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame) return true;
        if (Gamepad.current != null)
        {
            var pad = Gamepad.current;
            if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame ||
                pad.leftStick.ReadValue().sqrMagnitude > 0.25f) return true;
        }
        return false;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return mouseMoved || Input.anyKeyDown || Input.touchCount > 0;
#else
        return false;
#endif
    }

    /// <summary>Keyboard/gamepad confirm, used while the Skip button is visible.</summary>
    private static bool SkipConfirmPressed()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null &&
            (Keyboard.current.escapeKey.wasPressedThisFrame ||
             Keyboard.current.spaceKey.wasPressedThisFrame ||
             Keyboard.current.enterKey.wasPressedThisFrame)) return true;
        if (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame) return true;
        return false;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.Escape) ||
               Input.GetKeyDown(KeyCode.Space) ||
               Input.GetKeyDown(KeyCode.Return);
#else
        return false;
#endif
    }
}