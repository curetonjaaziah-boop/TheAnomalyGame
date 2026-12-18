using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

/// <summary>
/// Runs a card scene.
///
/// 1. Click a card to select it. The question + Submit row slides up under the cards.
/// 2. Press Submit. The row slides away again.
/// 3. Correct card (its "Is Correct" box is ticked): counts a point (and updates the WINS text),
///    plays the correct sound, and the card reveals its hidden message.
/// 4. Wrong card: counts a wrong-answer point, plays the wrong sound, the screen shakes briefly
///    and then a transparent sci-fi glass-crack overlay appears. Each wrong answer makes the
///    cracks worse.
/// 5. After 3 wrong answers (counted across the whole game) the game over video plays and the
///    Game Over scene opens. That scene is only reachable this way.
///
/// Add it to an empty GameObject in each card scene, or let it create itself. Make that object a
/// prefab so the sounds, video and scene name only need setting up once.
/// </summary>
public class CardScript : MonoBehaviour
{
    [Header("Submit")]
    [Tooltip("Leave empty and CardScript builds the question + Submit row itself (recommended).")]
    [SerializeField] private Button submitButton;
    [Tooltip("If no Submit button is assigned, one is built automatically.")]
    [SerializeField] private bool createSubmitIfMissing = true;
    [Tooltip("Turns off any older 'final answer' text and Submit button already in the scene, so only this row shows.")]
    [SerializeField] private bool hideOldQuestionUI = true;
    [Tooltip("Extra scene objects to turn off (e.g. an old question made with TextMeshPro).")]
    [SerializeField] private GameObject[] sceneObjectsToHide;
    [SerializeField] private string promptMessage = "Is this your final answer?";
    [SerializeField] private string submitLabel = "Submit";

    [Header("Question row - position & size")]
    [Tooltip("Centre of the whole row, measured from the bottom-centre of the screen (1920x1080 layout). X = right, Y = up. Only used when Dock To Next Button is off or no Next button exists.")]
    [SerializeField] private float rowX = 0f;
    [SerializeField] private float rowY = 150f;
    [Tooltip("Width reserved for the question text.")]
    [SerializeField] private float promptWidth = 760f;
    [SerializeField] private Vector2 submitSize = new Vector2(300f, 90f);
    [Tooltip("Gap between the question text and the Submit button.")]
    [SerializeField] private float rowGap = 30f;

    [Header("Question row - dock to Next button")]
    [Tooltip("Lines the row up with the Next button: same height, ending just left of it. Overrides Row X / Row Y.")]
    [SerializeField] private bool dockToNextButton = true;
    [Tooltip("Space between the Submit button and the Next button.")]
    [SerializeField] private float gapToNext = 40f;
    [Tooltip("Minimum space kept from the left edge of the screen.")]
    [SerializeField] private float leftMargin = 40f;
    [Tooltip("Fine-tune the docked row. X = right, Y = up.")]
    [SerializeField] private Vector2 dockNudge = Vector2.zero;

    [Header("Question row - look")]
    [Tooltip("Font for the question and Submit button. Leave empty to use the Font set under 'Font' below.")]
    [SerializeField] private Font questionFont;
    [SerializeField] private FontStyle questionFontStyle = FontStyle.Bold;
    [SerializeField] private int promptFontSize = 44;
    [SerializeField] private int submitFontSize = 44;
    [SerializeField] private Color promptColor = Color.white;
    [SerializeField] private Color buttonColor = Color.white;
    [SerializeField] private Color buttonHoverColor = new Color32(0xFF, 0xD7, 0x00, 0xFF);
    [SerializeField] private Color buttonTextColor = Color.black;

    [Tooltip("Draw order of the row. Must be higher than your game canvases and cards (cards use 10 and 20).")]
    [SerializeField] private int rowSortingOrder = 100;

    [Header("Question reveal")]
    [Tooltip("How far below its spot the row hides and slides up from.")]
    [SerializeField] private float hiddenDrop = 300f;
    [SerializeField] private float revealSpeed = 10f;

    [Header("Wins")]
    [Tooltip("Your WINS text. Leave empty to auto-find a Text containing the word 'wins'.")]
    [SerializeField] private Text winsText;
    [SerializeField] private string winsFormat = "WINS: {0}";
    [Tooltip("Prints to the Console when a correct answer is counted. Turn off when you're done testing.")]
    [SerializeField] private bool logScoring = true;

    [Header("Sounds (drop your own in)")]
    [SerializeField] private AudioClip correctSound;
    [Range(0f, 1f)] [SerializeField] private float correctVolume = 1f;
    [SerializeField] private AudioClip wrongSound;
    [Range(0f, 1f)] [SerializeField] private float wrongVolume = 1f;

    [Header("Wrong answers")]
    [Tooltip("Wrong answers allowed across the whole game. The last one triggers Game Over.")]
    [SerializeField] private int maxWrongAnswers = 3;

    [Header("Game Over")]
    [Tooltip("Must be in the Build Profiles scene list. Only opened after the last wrong answer.")]
    [SerializeField] private string gameOverSceneName = "GameOver";
    [Tooltip("Plays before the Game Over scene opens. Leave empty for no video.")]
    [SerializeField] private VideoClip gameOverVideo;
    [SerializeField] private bool allowSkipGameOverVideo = false;
    [Tooltip("Seconds the fully cracked screen stays visible before the video starts.")]
    [SerializeField] private float gameOverDelay = 1.5f;

    [Header("Background dim (while a card is hovered or selected)")]
    [Range(0f, 1f)] [SerializeField] private float dimAmount = 0.55f;
    [SerializeField] private float dimSpeed = 8f;

    [Header("Font")]
    [Tooltip("Font for the Submit row and the correct-answer message. Leave empty for the default font.")]
    [SerializeField] private Font messageFont;

    public enum MessageAnchor { BottomCenter, Center, TopCenter }

    [Header("Correct Message - position")]
    [Tooltip("Where the X / Y numbers are measured from.")]
    [SerializeField] private MessageAnchor messageAnchor = MessageAnchor.BottomCenter;
    [Tooltip("X moves the message right (negative = left).")]
    [SerializeField] private float messageX = 0f;
    [Tooltip("Y moves the message up (negative = down).")]
    [SerializeField] private float messageY = 60f;
    [SerializeField] private Vector2 messageBoxSize = new Vector2(900f, 110f);
    [Tooltip("Seconds to fade in. 0 = appears instantly.")]
    [SerializeField] private float messageFadeSeconds = 0.4f;

    [Header("Correct Message - text look")]
    [SerializeField] private FontStyle messageFontStyle = FontStyle.Bold;
    [SerializeField] private int messageFontSize = 36;
    [Tooltip("Shrinks long text to fit the box, down to Min Font Size.")]
    [SerializeField] private bool messageBestFit = true;
    [SerializeField] private int messageMinFontSize = 12;
    [SerializeField] private TextAnchor messageAlignment = TextAnchor.MiddleCenter;
    [SerializeField] private float messageLineSpacing = 1f;
    [SerializeField] private Color messageColor = Color.white;
    [SerializeField] private Color messageBackground = new Color(0f, 0f, 0f, 0.7f);
    [Tooltip("Space between the box edge and the text.")]
    [SerializeField] private Vector2 messagePadding = new Vector2(20f, 10f);
    [SerializeField] private bool messageShadow = true;
    [SerializeField] private Color messageShadowColor = new Color(0f, 0f, 0f, 0.8f);
    [SerializeField] private bool messageOutline = false;
    [SerializeField] private Color messageOutlineColor = Color.black;

    private static CardScript instance;
    private static int totalWrong;
    private static int totalRight;

    public static CardScript Instance
    {
        get
        {
            if (instance == null)
            {
                instance = FindAnyObjectByType<CardScript>();
                if (instance == null)
                {
                    var go = new GameObject("CardScript");
                    instance = go.AddComponent<CardScript>();
                }
            }
            return instance;
        }
    }

    /// <summary>Wrong answers so far in the whole game (carries across levels).</summary>
    public static int TotalWrong => totalWrong;

    /// <summary>Correct answers so far in the whole game (carries across levels).</summary>
    public static int TotalRight => totalRight;

    /// <summary>Fired once per submitted card: (wasCorrect, rightCount, wrongCount) for this level.</summary>
    public event Action<bool, int, int> OnCardScored;

    public int RightCount { get; private set; }
    public int WrongCount { get; private set; }
    public int TotalCards => cards.Length;
    public bool IsGameOver { get; private set; }

    private AnswerScript[] cards = Array.Empty<AnswerScript>();
    private AnswerScript selected;
    private AudioSource sfxSource;
    private Image dimImage;
    private GameObject inputBlocker;
    private GameObject submitUiRoot;

    // question row slide-in
    private RectTransform promptRt, submitRt;
    private Vector2 promptShown, submitShown;
    private CanvasGroup submitGroup;
    private Text promptText, submitLabelText;
    private Image submitImage;
    private Button builtButton;
    private Font inheritedFont;
    private readonly System.Collections.Generic.List<GameObject> hiddenOld =
        new System.Collections.Generic.List<GameObject>();
    private float revealT;
    private bool revealWanted;

    // docking to the Next button
    private RectTransform nextRt;
    private RectTransform submitCanvasRt;
    private readonly Vector3[] nextCorners = new Vector3[4];

    // correct-answer message
    private GameObject messageRoot;
    private RectTransform messageRt;
    private Image messageBg;
    private Text messageText;
    private Shadow messageShadowComp;
    private Outline messageOutlineComp;
    private CanvasGroup messageGroup;
    private string messageString = "";
    private float messageFade;
    private readonly System.Collections.Generic.List<Button> hookedNextButtons =
        new System.Collections.Generic.List<Button>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        totalWrong = 0;
        totalRight = 0;
    }

    /// <summary>Starts a fresh game: forgets the scores and clears the cracks.</summary>
    public static void ResetProgress()
    {
        totalWrong = 0;
        totalRight = 0;
        ScreenCrackEffect.ClearAll();
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            // Only remove this extra component. Never destroy the GameObject it sits on.
            enabled = false;
            Destroy(this);
            return;
        }

        instance = this;

        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.loop = false;
        sfxSource.spatialBlend = 0f;

        BuildDim();
    }

    private void Start()
    {
        RefreshCards();

        // Build our own Submit button first, so a leftover scene button can't replace it.
        if (submitButton == null && createSubmitIfMissing)
            submitButton = BuildSubmitUI();

        // Only look for an existing button by name when auto-build is switched off.
        if (submitButton == null)
        {
            foreach (var b in FindObjectsByType<Button>())
            {
                if (b.name.IndexOf("submit", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    submitButton = b;
                    break;
                }
            }
        }

        if (submitButton != null)
            submitButton.onClick.AddListener(Submit);
        else
            Debug.LogWarning("CardScript: no Submit button found. Assign one in the Inspector.", this);

        // Auto-connect the WINS label if it wasn't assigned.
        if (winsText == null)
        {
            foreach (var t in FindObjectsByType<Text>())
            {
                if (t.text.IndexOf("wins", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    winsText = t;
                    break;
                }
            }
        }

        // The message goes away when the Next button (TransitionScript) is pressed.
        // The first Next button found is also remembered so the question row can dock to it.
        foreach (var tb in FindObjectsByType<TransitionScript>())
        {
            var nb = tb.GetComponent<Button>();
            if (nb == null) continue;
            nb.onClick.AddListener(HideMessage);
            hookedNextButtons.Add(nb);
            if (nextRt == null) nextRt = nb.transform as RectTransform;
        }

        HideOldQuestionUI();

        UpdateSubmit();
        UpdateWinsText();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (submitButton != null) submitButton.onClick.RemoveListener(Submit);
        foreach (var b in hookedNextButtons)
            if (b != null) b.onClick.RemoveListener(HideMessage);
    }

    /// <summary>Finds the cards in the scene again (call this if you spawn cards at runtime).</summary>
    public void RefreshCards()
    {
        cards = FindObjectsByType<AnswerScript>();
        ValidateCards();
    }

    /// <summary>Warns when no card in the scene is marked correct, since every answer would then
    /// be treated as wrong. (A card counts as correct only when its "Is Correct" box is ticked.)</summary>
    private void ValidateCards()
    {
        if (cards.Length == 0) return;

        foreach (var card in cards)
            if (card != null && card.IsCorrect) return;

        Debug.LogWarning("CardScript: none of the cards in this scene has 'Is Correct' ticked, so every " +
                         "answer will count as wrong. Tick 'Is Correct' on the right card.", this);
    }

    // ---------------- used by the cards ----------------

    public Font GetFont()
    {
        return messageFont != null ? messageFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    public Font GetQuestionFont()
    {
        if (questionFont != null) return questionFont;
        if (inheritedFont != null) return inheritedFont; // copied from the old question text
        return GetFont();
    }

    public void PlaySfx(AudioClip clip, float volume)
    {
        if (clip == null || sfxSource == null) return;
        sfxSource.PlayOneShot(clip, Mathf.Clamp01(volume));
    }

    public void SelectCard(AnswerScript card)
    {
        if (IsGameOver || card == null || card.IsAnswered) return;

        if (selected != null && selected != card)
            selected.SetSelected(false);

        selected = card;
        card.SetSelected(true);
        UpdateSubmit();
    }

    // ---------------- submit ----------------

    public void Submit()
    {
        if (IsGameOver || selected == null || selected.IsAnswered) return;

        AnswerScript card = selected;
        selected = null;
        card.Lock(); // a correct card reveals its hidden message here

        if (card.IsCorrect)
        {
            RightCount++;
            totalRight++;
            if (logScoring) Debug.Log($"CardScript: correct! wins = {totalRight}", this);
            UpdateWinsText();
            PlaySfx(correctSound, correctVolume);
            UpdateSubmit();
            OnCardScored?.Invoke(true, RightCount, WrongCount);
            return;
        }

        WrongCount++;
        totalWrong++;
        if (logScoring) Debug.Log($"CardScript: wrong. wrong answers = {totalWrong}", this);
        PlaySfx(wrongSound, wrongVolume);

        int limit = Mathf.Max(1, maxWrongAnswers);
        int stage = Mathf.Clamp(Mathf.CeilToInt(totalWrong * 3f / limit), 1, 3);
        bool gameOver = totalWrong >= limit;

        if (gameOver)
        {
            IsGameOver = true;
            BlockInput();
        }

        UpdateSubmit();
        StartCoroutine(WrongRoutine(stage, gameOver));
        OnCardScored?.Invoke(false, RightCount, WrongCount);
    }

    private IEnumerator WrongRoutine(int stage, bool gameOver)
    {
        // Brief shake, then the glass cracks.
        yield return ScreenCrackEffect.Instance.Play(stage);

        if (!gameOver) yield break;

        yield return new WaitForSecondsRealtime(gameOverDelay);
        StartGameOver();
    }

    private void StartGameOver()
    {
        bool canLoad = !string.IsNullOrEmpty(gameOverSceneName) &&
                       Application.CanStreamedLevelBeLoaded(gameOverSceneName);

        if (!canLoad)
        {
            Debug.LogError($"CardScript: Game Over scene '{gameOverSceneName}' can't be loaded. " +
                           "Check the name and that it is in the Build Profiles scene list.", this);
            if (inputBlocker != null) Destroy(inputBlocker);
            if (gameOverVideo == null) return;
        }
        else
        {
            ScreenCrackEffect.Instance.ClearOnNextSceneLoad();
        }

        totalWrong = 0; // a new game starts after Game Over
        totalRight = 0;

        var request = new TransitionRequest
        {
            sceneName = canLoad ? gameOverSceneName : null,
            videoBefore = gameOverVideo,
            skipBefore = allowSkipGameOverVideo,
            fadeSeconds = 1f
        };

        // GameLogic ignores a request while another transition is running (for example if Next was
        // pressed just before). Keep trying until it accepts, so Game Over can never get lost.
        if (!GameLogic.Instance.Begin(request))
            StartCoroutine(BeginGameOverWhenFree(request));
    }

    private IEnumerator BeginGameOverWhenFree(TransitionRequest request)
    {
        while (!GameLogic.Instance.Begin(request))
            yield return null;
    }

    private void UpdateSubmit()
    {
        bool canSubmit = !IsGameOver && selected != null && !selected.IsAnswered;

        if (submitButton != null)
            submitButton.interactable = canSubmit;

        // The auto-built prompt and button slide up while a card is selected, and away otherwise.
        revealWanted = canSubmit;
    }

    private void UpdateWinsText()
    {
        if (winsText != null) winsText.text = string.Format(winsFormat, totalRight);
    }

    // ---------------- question row slide ----------------

    private void AnimateSubmitUI()
    {
        if (submitUiRoot == null || promptRt == null) return;

        ApplySubmitLayout(); // re-applied every frame so Inspector changes show live

        float target = revealWanted ? 1f : 0f;
        revealT = Mathf.Lerp(revealT, target, 1f - Mathf.Exp(-revealSpeed * Time.unscaledDeltaTime));
        if (Mathf.Abs(revealT - target) < 0.002f) revealT = target;
        ApplyReveal();
    }

    private void ApplyReveal()
    {
        Vector2 drop = new Vector2(0f, -hiddenDrop * (1f - revealT));
        promptRt.anchoredPosition = promptShown + drop;
        submitRt.anchoredPosition = submitShown + drop;

        if (submitGroup != null)
        {
            submitGroup.alpha = revealT;
            submitGroup.blocksRaycasts = revealWanted;
        }
    }

    // ---------------- background dim + input blocker ----------------

    private void Update()
    {
        AnimateSubmitUI();
        UpdateMessage();

        if (dimImage == null) return;

        bool wantDim = false;
        foreach (var card in cards)
        {
            if (card != null && card.WantsDim)
            {
                wantDim = true;
                break;
            }
        }

        float target = (wantDim && !IsGameOver) ? dimAmount : 0f;
        Color c = dimImage.color;
        c.a = Mathf.Lerp(c.a, target, 1f - Mathf.Exp(-dimSpeed * Time.unscaledDeltaTime));
        dimImage.color = c;
        dimImage.enabled = c.a > 0.002f;
    }

    private void LateUpdate()
    {
        // Keep the old question / Submit hidden even if another script turns them back on.
        for (int i = 0; i < hiddenOld.Count; i++)
            if (hiddenOld[i] != null && hiddenOld[i].activeSelf) hiddenOld[i].SetActive(false);
    }

    private Button BuildSubmitUI()
    {
        // One fixed overlay canvas (1920x1080 reference). When docking is on, the row's position
        // is read from the Next button; otherwise it comes from the Inspector. Sorts above a
        // selected (enlarged) card (20), below the message (50) and the input blocker (900).
        submitUiRoot = new GameObject("SubmitUI", typeof(Canvas), typeof(CanvasScaler),
            typeof(GraphicRaycaster), typeof(CanvasGroup));
        submitUiRoot.transform.SetParent(transform, false);
        submitCanvasRt = (RectTransform)submitUiRoot.transform;

        var canvas = submitUiRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = true;
        canvas.sortingOrder = rowSortingOrder;

        var scaler = submitUiRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        submitGroup = submitUiRoot.GetComponent<CanvasGroup>();

        // Question text (right-aligned so it ends next to Submit)
        var promptGo = new GameObject("FinalAnswerPrompt", typeof(RectTransform), typeof(Text));
        promptGo.transform.SetParent(submitUiRoot.transform, false);
        promptText = promptGo.GetComponent<Text>();
        promptText.alignment = TextAnchor.MiddleRight;
        promptText.horizontalOverflow = HorizontalWrapMode.Wrap;
        promptText.verticalOverflow = VerticalWrapMode.Truncate;
        promptText.raycastTarget = false;
        promptRt = promptText.rectTransform;
        promptRt.anchorMin = promptRt.anchorMax = promptRt.pivot = new Vector2(0.5f, 0f);
        var ps = promptGo.AddComponent<Shadow>();
        ps.effectColor = new Color(0f, 0f, 0f, 0.85f);
        ps.effectDistance = new Vector2(2f, -2f);

        // Submit button
        var btnGo = new GameObject("SubmitButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(submitUiRoot.transform, false);
        submitRt = (RectTransform)btnGo.transform;
        submitRt.anchorMin = submitRt.anchorMax = submitRt.pivot = new Vector2(0.5f, 0f);

        submitImage = btnGo.GetComponent<Image>();
        builtButton = btnGo.GetComponent<Button>();
        builtButton.targetGraphic = submitImage;
        builtButton.transition = Selectable.Transition.ColorTint;
        builtButton.navigation = new Navigation { mode = Navigation.Mode.None };

        var labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelGo.transform.SetParent(btnGo.transform, false);
        submitLabelText = labelGo.GetComponent<Text>();
        submitLabelText.alignment = TextAnchor.MiddleCenter;
        submitLabelText.raycastTarget = false;
        var lrt = submitLabelText.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = Vector2.zero;
        lrt.offsetMax = Vector2.zero;

        ApplySubmitLayout();

        // Start hidden below, slide up when a card is selected.
        revealT = 0f;
        revealWanted = false;
        ApplyReveal();

        return builtButton;
    }

    /// <summary>Finds where the Next button is, in this row's canvas units
    /// (X from screen centre, Y from screen bottom).</summary>
    private bool TryGetDockAnchor(out float nextLeftX, out float centerY)
    {
        nextLeftX = 0f;
        centerY = 0f;

        if (!dockToNextButton || nextRt == null || submitCanvasRt == null) return false;

        Rect canvasRect = submitCanvasRt.rect;
        if (canvasRect.width < 1f) return false; // canvas not laid out yet; retried next frame

        // Work out which camera (if any) the Next button's canvas renders with.
        Camera cam = null;
        var parentCanvas = nextRt.GetComponentInParent<Canvas>();
        if (parentCanvas != null)
        {
            parentCanvas = parentCanvas.rootCanvas;
            if (parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                cam = parentCanvas.worldCamera != null ? parentCanvas.worldCamera : Camera.main;
        }

        nextRt.GetWorldCorners(nextCorners);
        Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(cam, nextCorners[0]);
        Vector2 topRight = RectTransformUtility.WorldToScreenPoint(cam, nextCorners[2]);
        Vector2 midLeft = new Vector2(bottomLeft.x, (bottomLeft.y + topRight.y) * 0.5f);

        // Our canvas is Screen Space Overlay, so the camera is null here.
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                submitCanvasRt, midLeft, null, out Vector2 local))
            return false;

        nextLeftX = local.x;
        centerY = local.y + canvasRect.height * 0.5f; // convert from "centre origin" to "bottom origin"
        return true;
    }

    /// <summary>Position, size, font and colours of the question row. Runs every frame.</summary>
    private void ApplySubmitLayout()
    {
        if (promptText == null) return;

        float effPromptWidth = promptWidth;
        float left;
        float centerY;

        if (TryGetDockAnchor(out float nextLeftX, out float nextCenterY))
        {
            // Same row as Next, ending just left of it.
            float rightEdge = nextLeftX - gapToNext + dockNudge.x;
            float screenLeft = -submitCanvasRt.rect.width * 0.5f + leftMargin;
            float room = rightEdge - screenLeft - rowGap - submitSize.x;
            effPromptWidth = Mathf.Min(promptWidth, Mathf.Max(100f, room));

            float total = effPromptWidth + rowGap + submitSize.x;
            left = rightEdge - total;
            centerY = nextCenterY + dockNudge.y;
        }
        else
        {
            // No Next button found: use the manual position.
            float total = promptWidth + rowGap + submitSize.x;
            left = rowX - total * 0.5f;
            centerY = rowY;
        }

        promptShown = new Vector2(left + effPromptWidth * 0.5f, centerY - submitSize.y * 0.5f);
        submitShown = new Vector2(left + effPromptWidth + rowGap + submitSize.x * 0.5f,
                                  centerY - submitSize.y * 0.5f);

        promptRt.sizeDelta = new Vector2(effPromptWidth, submitSize.y);
        submitRt.sizeDelta = submitSize;

        Font f = GetQuestionFont();

        promptText.font = f;
        promptText.text = promptMessage;
        promptText.fontStyle = questionFontStyle;
        promptText.fontSize = promptFontSize;
        promptText.resizeTextForBestFit = true;      // only shrinks if the text won't fit the width
        promptText.resizeTextMinSize = 12;
        promptText.resizeTextMaxSize = promptFontSize;
        promptText.color = promptColor;

        submitLabelText.font = f;
        submitLabelText.text = submitLabel;
        submitLabelText.fontStyle = questionFontStyle;
        submitLabelText.fontSize = submitFontSize;
        submitLabelText.resizeTextForBestFit = true;
        submitLabelText.resizeTextMinSize = 12;
        submitLabelText.resizeTextMaxSize = submitFontSize;
        submitLabelText.color = buttonTextColor;

        submitImage.color = buttonColor;
        var colors = builtButton.colors;
        colors.normalColor = buttonColor;
        colors.highlightedColor = buttonHoverColor;
        colors.selectedColor = buttonColor;
        colors.pressedColor = buttonHoverColor * 0.9f;
        colors.disabledColor = new Color(buttonColor.r, buttonColor.g, buttonColor.b, 0.5f);
        colors.fadeDuration = 0.08f;
        builtButton.colors = colors;
    }

    private static bool IsTextLike(Component c)
    {
        return c is Text || c.GetType().Name.IndexOf("Text", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Reads the text of a UI Text or a TextMeshPro component (no TMP reference needed).
    private static string ReadText(Component c)
    {
        try
        {
            if (c is Text t) return t.text;
            var p = c.GetType().GetProperty("text");
            if (p != null && p.PropertyType == typeof(string)) return (string)p.GetValue(c);
        }
        catch (Exception) { }
        return null;
    }

    private static Font ReadFont(Component c)
    {
        try
        {
            if (c is Text t) return t.font;
            var p = c.GetType().GetProperty("font");
            var asset = p != null ? p.GetValue(c) : null;
            if (asset is Font f) return f;
            if (asset != null)
            {
                var src = asset.GetType().GetProperty("sourceFontFile");
                if (src != null) return src.GetValue(asset) as Font;
            }
        }
        catch (Exception) { }
        return null;
    }

    /// <summary>Turns off older question / Submit objects made in the scene (UI Text or TextMeshPro),
    /// so only this row shows. Lists what it hid in the Console.</summary>
    private void HideOldQuestionUI()
    {
        hiddenOld.Clear();

        if (sceneObjectsToHide != null)
            foreach (var go in sceneObjectsToHide)
                if (go != null && !hiddenOld.Contains(go)) hiddenOld.Add(go);

        if (hideOldQuestionUI && submitUiRoot != null)
        {
            foreach (var canvas in FindObjectsByType<Canvas>())
            {
                foreach (var c in canvas.GetComponentsInChildren<Component>(false))
                {
                    if (c == null || c is Transform || !IsTextLike(c)) continue;
                    if (c.transform.IsChildOf(transform)) continue;                 // our own UI
                    if (c.GetComponentInParent<AnswerScript>() != null) continue;   // card text
                    if (c.GetComponentInParent<TransitionScript>() != null) continue; // Next button

                    string txt = ReadText(c);
                    if (string.IsNullOrEmpty(txt)) continue;

                    if (txt.IndexOf("final answer", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (inheritedFont == null) inheritedFont = ReadFont(c);
                        if (!hiddenOld.Contains(c.gameObject)) hiddenOld.Add(c.gameObject);
                    }
                    else if (txt.Trim().Equals("submit", StringComparison.OrdinalIgnoreCase))
                    {
                        var b = c.GetComponentInParent<Button>();
                        var target = b != null ? b.gameObject : c.gameObject;
                        if (!hiddenOld.Contains(target)) hiddenOld.Add(target);
                    }
                }
            }

            foreach (var b in FindObjectsByType<Button>())
            {
                if (b == submitButton || b.transform.IsChildOf(transform)) continue;
                if (b.GetComponent<AnswerScript>() != null || b.GetComponent<TransitionScript>() != null) continue;
                if (b.name.IndexOf("submit", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    !hiddenOld.Contains(b.gameObject))
                    hiddenOld.Add(b.gameObject);
            }
        }

        foreach (var go in hiddenOld)
        {
            Debug.Log($"CardScript: hid old scene object '{go.name}' (the question/Submit row is now built by CardScript).", go);
            go.SetActive(false);
        }

        if (hiddenOld.Count == 0)
            Debug.Log("CardScript: found no old question/Submit objects to hide.", this);
    }

    // ---------------- correct-answer message ----------------

    /// <summary>Called by the correct card. Shows its hidden message using the settings above.</summary>
    public void ShowMessage(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            Debug.LogWarning("CardScript: the correct card's 'Correct Message' is empty, so there is " +
                             "nothing to reveal. Type the message on the card's AnswerScript.", this);
            return;
        }

        if (messageRoot == null) BuildMessage();

        messageString = text;
        ApplyMessageLook();
        messageFade = 0f;
        messageGroup.alpha = messageFadeSeconds > 0f ? 0f : 1f;
        messageRoot.SetActive(true);
    }

    public void HideMessage()
    {
        if (messageRoot != null) messageRoot.SetActive(false);
    }

    private void BuildMessage()
    {
        // Own overlay canvas: above cards (10/20) and the Submit row (30), below the input blocker (900).
        messageRoot = new GameObject("CorrectMessageCanvas", typeof(Canvas), typeof(CanvasScaler),
            typeof(CanvasGroup));
        messageRoot.transform.SetParent(transform, false);

        var canvas = messageRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = rowSortingOrder + 10;

        var scaler = messageRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        messageGroup = messageRoot.GetComponent<CanvasGroup>();
        messageGroup.blocksRaycasts = false;
        messageGroup.interactable = false;

        var box = new GameObject("MessageBox", typeof(RectTransform), typeof(Image));
        box.transform.SetParent(messageRoot.transform, false);
        messageRt = (RectTransform)box.transform;
        messageBg = box.GetComponent<Image>();
        messageBg.raycastTarget = false;

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(box.transform, false);
        var trt = (RectTransform)textGo.transform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;

        messageText = textGo.GetComponent<Text>();
        messageText.raycastTarget = false;
        messageShadowComp = textGo.AddComponent<Shadow>();
        messageOutlineComp = textGo.AddComponent<Outline>();
    }

    /// <summary>Applies position, font and colours. Also runs every frame while the message is
    /// visible, so Inspector changes show up live in Play mode.</summary>
    private void ApplyMessageLook()
    {
        if (messageRoot == null) return;

        Vector2 a;
        switch (messageAnchor)
        {
            case MessageAnchor.Center: a = new Vector2(0.5f, 0.5f); break;
            case MessageAnchor.TopCenter: a = new Vector2(0.5f, 1f); break;
            default: a = new Vector2(0.5f, 0f); break;
        }
        messageRt.anchorMin = messageRt.anchorMax = messageRt.pivot = a;
        messageRt.anchoredPosition = new Vector2(messageX, messageY);
        messageRt.sizeDelta = messageBoxSize;

        messageBg.color = messageBackground;
        messageBg.enabled = messageBackground.a > 0.001f;

        var trt = (RectTransform)messageText.transform;
        trt.offsetMin = new Vector2(messagePadding.x, messagePadding.y);
        trt.offsetMax = new Vector2(-messagePadding.x, -messagePadding.y);

        messageText.font = GetFont();
        messageText.fontStyle = messageFontStyle;
        messageText.fontSize = messageFontSize;
        messageText.alignment = messageAlignment;
        messageText.lineSpacing = messageLineSpacing;
        messageText.color = messageColor;
        messageText.horizontalOverflow = HorizontalWrapMode.Wrap;
        messageText.verticalOverflow = VerticalWrapMode.Truncate;
        messageText.resizeTextForBestFit = messageBestFit;
        messageText.resizeTextMinSize = Mathf.Max(1, messageMinFontSize);
        messageText.resizeTextMaxSize = messageFontSize;
        messageText.text = messageString;

        messageShadowComp.enabled = messageShadow;
        messageShadowComp.effectColor = messageShadowColor;
        messageShadowComp.effectDistance = new Vector2(2f, -2f);

        messageOutlineComp.enabled = messageOutline;
        messageOutlineComp.effectColor = messageOutlineColor;
        messageOutlineComp.effectDistance = new Vector2(1.5f, -1.5f);
    }

    private void UpdateMessage()
    {
        if (messageRoot == null || !messageRoot.activeSelf) return;

        ApplyMessageLook();

        if (messageFadeSeconds <= 0f)
        {
            messageGroup.alpha = 1f;
            return;
        }

        messageFade = Mathf.Min(1f, messageFade + Time.unscaledDeltaTime / messageFadeSeconds);
        messageGroup.alpha = messageFade;
    }

    private void BuildDim()
    {
        // Sits below a hovered or selected card (they sort at 10 and 20), above everything else.
        var canvasGo = new GameObject("DimCanvas", typeof(Canvas));
        canvasGo.transform.SetParent(transform, false);

        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5;

        dimImage = MakeFullScreenImage("Dim", canvasGo.transform, new Color(0f, 0f, 0f, 0f));
        dimImage.raycastTarget = false;
        dimImage.enabled = false;
    }

    private void BlockInput()
    {
        // Invisible full-screen blocker, so nothing (like the next-level button) can be clicked
        // between the last wrong answer and the Game Over scene.
        inputBlocker = new GameObject("InputBlocker", typeof(Canvas), typeof(GraphicRaycaster));
        inputBlocker.transform.SetParent(transform, false);

        var canvas = inputBlocker.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;

        var img = MakeFullScreenImage("Block", inputBlocker.transform, new Color(0f, 0f, 0f, 0.004f));
        img.raycastTarget = true;
        img.canvasRenderer.cullTransparentMesh = false;
    }

    private static Image MakeFullScreenImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);

        var img = go.GetComponent<Image>();
        img.color = color;

        var rt = img.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return img;
    }
}