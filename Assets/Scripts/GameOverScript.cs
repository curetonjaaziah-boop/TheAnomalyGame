using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// Runs BOTH end scenes from one script. Tick one box in the Inspector:
///
///   [x] Game Over  -> plays the Game Over state: red "GAME OVER!" title, then Restart and Quit buttons.
///   [x] You Win    -> plays the You Win state: white "YOU WIN!" title, then a single Play Again button.
///
/// Each state has its own settings block (title, colour, buttons, links, sound, background), so
/// changing one never touches the other. The two boxes switch each other off: ticking one unticks
/// the other, and one is always on.
///
/// Add it to an empty GameObject in the Game Over scene AND in the You Win scene, then tick the
/// matching box in each. It builds all of its own UI. Every scene it opens must be in the
/// Build Profiles scene list. Scene changes use GameLogic, so you get the same wipe as the rest
/// of the game. Replaces GameOverScript and YouWinScript (remove those from the scenes).
/// </summary>
public class EndScreenScript : MonoBehaviour
{
    public enum SceneLink { SceneName, BuildIndex }

    /// <summary>One button: its text and where it goes.</summary>
    [Serializable]
    public class ButtonInfo
    {
        public string label = "Button";
        [Tooltip("SceneName = open the scene typed below. BuildIndex = open that number from the Build Profiles scene list (0 = the top scene).")]
        public SceneLink link = SceneLink.SceneName;
        public string sceneName = "";
        public int buildIndex = 0;
    }

    /// <summary>Everything that belongs to one state (Game Over or You Win).</summary>
    [Serializable]
    public class StateSettings
    {
        [Header("Title")]
        public string titleMessage = "TITLE";
        public Color titleColor = Color.white;

        [Header("Buttons")]
        [Tooltip("The first button (always shown).")]
        public ButtonInfo firstButton = new ButtonInfo();
        [Tooltip("Tick to also show a second button next to the first.")]
        public bool showSecondButton = false;
        public ButtonInfo secondButton = new ButtonInfo();

        [Header("Picture")]
        [Tooltip("Optional full-screen picture behind the text. Leave empty if the scene already has its own background image.")]
        public Sprite backgroundImage;

        [Header("Audio (optional)")]
        [Tooltip("Plays when the scene opens.")]
        public AudioClip openSound;
        [Range(0f, 1f)] public float openVolume = 1f;
        [Tooltip("Tick to repeat the sound until it is stopped by the length slider (or until you leave the scene).")]
        public bool loopSound = false;
        [Tooltip("How many seconds the sound lasts before it fades out. 0 = no limit: plays the whole clip (or loops until you leave).")]
        [Range(0f, 30f)] public float soundSeconds = 0f;
    }

    [Header("Which state is this scene? (tick ONE)")]
    [Tooltip("Plays the Game Over state.")]
    [SerializeField] private bool gameOver = true;
    [Tooltip("Plays the You Win state.")]
    [SerializeField] private bool youWin = false;

    [Header("Game Over state")]
    [SerializeField] private StateSettings gameOverSettings = new StateSettings
    {
        titleMessage = "GAME OVER!",
        titleColor = new Color(0.9f, 0f, 0f, 1f),
        firstButton = new ButtonInfo { label = "Restart", link = SceneLink.SceneName, sceneName = "CardScene1", buildIndex = 1 },
        showSecondButton = true,
        secondButton = new ButtonInfo { label = "Quit", link = SceneLink.SceneName, sceneName = "Intro Cover", buildIndex = 0 }
    };

    [Header("You Win state")]
    [SerializeField] private StateSettings youWinSettings = new StateSettings
    {
        titleMessage = "YOU WIN!",
        titleColor = Color.white,
        firstButton = new ButtonInfo { label = "Play Again", link = SceneLink.SceneName, sceneName = "CardScene1", buildIndex = 1 },
        showSecondButton = false,
        secondButton = new ButtonInfo { label = "Quit", link = SceneLink.SceneName, sceneName = "Intro Cover", buildIndex = 0 }
    };

    [Header("Look (shared by both states)")]
    [Tooltip("Your Orbitron font. Leave empty for the default font.")]
    [SerializeField] private Font font;
    [SerializeField] private FontStyle fontStyle = FontStyle.Bold;
    [SerializeField] private int titleFontSize = 160;
    [Tooltip("Moves the title. X = right, Y = up (1920x1080 layout, from the screen centre).")]
    [SerializeField] private Vector2 titleOffset = new Vector2(0f, 150f);
    [SerializeField] private Vector2 buttonSize = new Vector2(420f, 100f);
    [Tooltip("Space between the two buttons (Game Over).")]
    [SerializeField] private float buttonGap = 60f;
    [Tooltip("Moves the button row. X = right, Y = up (1920x1080 layout, from the screen centre).")]
    [SerializeField] private Vector2 buttonsOffset = new Vector2(0f, -120f);
    [SerializeField] private int buttonFontSize = 48;
    [SerializeField] private Color buttonColor = Color.white;
    [SerializeField] private Color buttonHoverColor = new Color32(0xFF, 0xD7, 0x00, 0xFF);
    [SerializeField] private Color buttonTextColor = Color.black;
    [Tooltip("Draw order of this scene's UI.")]
    [SerializeField] private int sortingOrder = 50;

    [Header("Timing (shared)")]
    [Tooltip("Seconds for the title to fade in. 0 = appears instantly.")]
    [SerializeField] private float titleFadeSeconds = 0.8f;
    [Tooltip("Seconds after the scene opens before the buttons appear.")]
    [SerializeField] private float buttonDelay = 2f;
    [SerializeField] private float buttonFadeSeconds = 0.5f;
    [SerializeField] private float fadeSeconds = 1f;
    [Tooltip("Seconds the sound takes to fade out when its length slider runs out.")]
    [SerializeField] private float soundFadeOutSeconds = 0.5f;

    [Header("Click sound (shared, optional)")]
    [Tooltip("Plays when a button is clicked.")]
    [SerializeField] private AudioClip clickSound;
    [Range(0f, 1f)] [SerializeField] private float clickVolume = 1f;

    // Remember which box was ticked last so the two boxes can switch each other off.
    [SerializeField, HideInInspector] private bool prevGameOver = true;

    private CanvasGroup titleGroup;
    private CanvasGroup buttonsGroup;
    private bool leaving;

    private StateSettings Current => youWin && !gameOver ? youWinSettings : gameOverSettings;

    // Keeps exactly one box ticked in the Inspector.
    private void OnValidate()
    {
        if (gameOver && youWin)
        {
            // Whichever box was just ticked wins; the other one switches off.
            if (!prevGameOver) youWin = false;
            else gameOver = false;
        }
        else if (!gameOver && !youWin)
        {
            // Unticking the only ticked box puts it back: one state is always on.
            if (prevGameOver) gameOver = true;
            else youWin = true;
        }

        prevGameOver = gameOver;
    }

    private void Start()
    {
        // The game used a locked or hidden cursor? Free it so the buttons can be clicked.
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Time.timeScale = 1f;

        EnsureEventSystem();
        BuildUI();

        StartCoroutine(PlaySound(Current));
        StartCoroutine(Sequence());
    }

    // ---------------- audio ----------------

    /// <summary>Plays the state's sound, stopping it (with a short fade-out) after the length slider's seconds.</summary>
    private IEnumerator PlaySound(StateSettings state)
    {
        if (state.openSound == null) yield break;

        var src = gameObject.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.spatialBlend = 0f;
        src.clip = state.openSound;
        src.loop = state.loopSound;
        src.volume = Mathf.Clamp01(state.openVolume);
        src.Play();

        // 0 = no limit: a normal clip just plays to its end, a looping one plays until the scene is left.
        if (state.soundSeconds <= 0f) yield break;

        float fade = Mathf.Min(soundFadeOutSeconds, state.soundSeconds);
        yield return new WaitForSecondsRealtime(state.soundSeconds - fade);

        float startVolume = src.volume;
        float t = 0f;
        while (t < fade && src != null)
        {
            t += Time.unscaledDeltaTime;
            src.volume = Mathf.Lerp(startVolume, 0f, fade > 0f ? t / fade : 1f);
            yield return null;
        }

        if (src != null) src.Stop();
    }

    // ---------------- sequence ----------------

    private IEnumerator Sequence()
    {
        titleGroup.alpha = titleFadeSeconds > 0f ? 0f : 1f;
        buttonsGroup.alpha = 0f;
        buttonsGroup.interactable = false;
        buttonsGroup.blocksRaycasts = false;

        // Title fades in.
        if (titleFadeSeconds > 0f)
        {
            float t = 0f;
            while (t < titleFadeSeconds)
            {
                t += Time.unscaledDeltaTime;
                titleGroup.alpha = Mathf.Clamp01(t / titleFadeSeconds);
                yield return null;
            }
            titleGroup.alpha = 1f;
        }

        // Wait for the buttons (the delay counts from the scene opening).
        float wait = Mathf.Max(0f, buttonDelay - Mathf.Max(0f, titleFadeSeconds));
        if (wait > 0f) yield return new WaitForSecondsRealtime(wait);

        // Buttons fade in, then become clickable.
        if (buttonFadeSeconds > 0f)
        {
            float t = 0f;
            while (t < buttonFadeSeconds)
            {
                t += Time.unscaledDeltaTime;
                buttonsGroup.alpha = Mathf.Clamp01(t / buttonFadeSeconds);
                yield return null;
            }
        }

        buttonsGroup.alpha = 1f;
        if (!leaving)
        {
            buttonsGroup.interactable = true;
            buttonsGroup.blocksRaycasts = true;
        }
    }

    // ---------------- buttons ----------------

    /// <summary>Opens any scene by name. Handy for hooking up your own extra buttons in the Inspector.</summary>
    public void GoToScene(string sceneName) => Leave(sceneName);

    private void OnButton(ButtonInfo info) => Leave(ResolveScene(info));

    /// <summary>Turns a button's link (scene name or Build Profiles number) into a scene name.</summary>
    private string ResolveScene(ButtonInfo info)
    {
        if (info.link == SceneLink.SceneName) return info.sceneName;

        if (info.buildIndex < 0 || info.buildIndex >= SceneManager.sceneCountInBuildSettings)
        {
            Debug.LogError($"EndScreenScript: build index {info.buildIndex} is not in the Build Profiles scene list " +
                           $"(it has {SceneManager.sceneCountInBuildSettings} scenes).", this);
            return null;
        }

        return Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(info.buildIndex));
    }

    private void Leave(string sceneName)
    {
        if (leaving) return;

        if (string.IsNullOrEmpty(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"EndScreenScript: scene '{sceneName}' can't be loaded. " +
                           "Check the name and that it is in the Build Profiles scene list.", this);
            return;
        }

        leaving = true;
        buttonsGroup.interactable = false;

        // A new game starts from here: scores back to zero and cracks cleared.
        CardScript.ResetProgress();

        StartCoroutine(LeaveRoutine(sceneName));
    }

    private IEnumerator LeaveRoutine(string sceneName)
    {
        var request = new TransitionRequest
        {
            sceneName = sceneName,
            sfx = clickSound,
            sfxVolume = clickVolume,
            fadeSeconds = fadeSeconds
        };

        // GameLogic ignores a request while another transition is still finishing
        // (for example the wipe that opened this scene). Keep trying until it accepts.
        while (!GameLogic.Instance.Begin(request))
            yield return null;
    }

    // ---------------- building the UI ----------------

    private static void EnsureEventSystem()
    {
        if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;

        var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
        var module = go.AddComponent<InputSystemUIInputModule>();
        module.AssignDefaultActions();
#else
        go.AddComponent<StandaloneInputModule>();
#endif
    }

    private Font GetFont()
    {
        return font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    private void BuildUI()
    {
        var state = Current;

        var root = new GameObject("EndScreenCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);

        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // Background picture (only built when you assign one; there is no background colour)
        if (state.backgroundImage != null)
        {
            var bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(root.transform, false);
            var bg = bgGo.GetComponent<Image>();
            bg.sprite = state.backgroundImage;
            bg.preserveAspect = false;
            bg.raycastTarget = false;
            Stretch(bg.rectTransform);
        }

        // Title
        var titleGo = new GameObject("Title", typeof(RectTransform), typeof(Text), typeof(CanvasGroup));
        titleGo.transform.SetParent(root.transform, false);
        titleGroup = titleGo.GetComponent<CanvasGroup>();
        titleGroup.blocksRaycasts = false;
        titleGroup.interactable = false;

        var title = titleGo.GetComponent<Text>();
        title.text = state.titleMessage;
        title.font = GetFont();
        title.fontStyle = fontStyle;
        title.fontSize = titleFontSize;
        title.color = state.titleColor;
        title.alignment = TextAnchor.MiddleCenter;
        title.horizontalOverflow = HorizontalWrapMode.Overflow;
        title.verticalOverflow = VerticalWrapMode.Overflow;
        title.raycastTarget = false;

        var trt = title.rectTransform;
        trt.anchorMin = trt.anchorMax = trt.pivot = new Vector2(0.5f, 0.5f);
        trt.sizeDelta = new Vector2(1600f, titleFontSize * 1.5f);
        trt.anchoredPosition = titleOffset;

        // Button row, centred (one button or a pair)
        int count = state.showSecondButton ? 2 : 1;
        var rowGo = new GameObject("Buttons", typeof(RectTransform), typeof(CanvasGroup));
        rowGo.transform.SetParent(root.transform, false);
        buttonsGroup = rowGo.GetComponent<CanvasGroup>();

        var rowRt = (RectTransform)rowGo.transform;
        rowRt.anchorMin = rowRt.anchorMax = rowRt.pivot = new Vector2(0.5f, 0.5f);
        rowRt.sizeDelta = new Vector2(buttonSize.x * count + buttonGap * (count - 1), buttonSize.y);
        rowRt.anchoredPosition = buttonsOffset;

        if (count == 1)
        {
            MakeButton("Button1", state.firstButton, rowGo.transform, Vector2.zero);
        }
        else
        {
            float half = (buttonSize.x + buttonGap) * 0.5f;
            MakeButton("Button1", state.firstButton, rowGo.transform, new Vector2(-half, 0f));
            MakeButton("Button2", state.secondButton, rowGo.transform, new Vector2(half, 0f));
        }
    }

    private Button MakeButton(string objectName, ButtonInfo info, Transform parent, Vector2 position)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = buttonSize;
        rt.anchoredPosition = position;

        var img = go.GetComponent<Image>();
        img.color = buttonColor;

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.ColorTint;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };

        var colors = btn.colors;
        colors.normalColor = buttonColor;
        colors.highlightedColor = buttonHoverColor;
        colors.selectedColor = buttonColor;
        colors.pressedColor = buttonHoverColor * 0.9f;
        colors.disabledColor = new Color(buttonColor.r, buttonColor.g, buttonColor.b, 0.5f);
        colors.fadeDuration = 0.08f;
        btn.colors = colors;

        var labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelGo.transform.SetParent(go.transform, false);
        var text = labelGo.GetComponent<Text>();
        text.text = info.label;
        text.font = GetFont();
        text.fontStyle = fontStyle;
        text.fontSize = buttonFontSize;
        text.color = buttonTextColor;
        text.alignment = TextAnchor.MiddleCenter;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 12;
        text.resizeTextMaxSize = buttonFontSize;
        text.raycastTarget = false;
        Stretch(text.rectTransform);

        btn.onClick.AddListener(() => OnButton(info));
        return btn;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}