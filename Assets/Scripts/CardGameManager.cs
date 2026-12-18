using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Drop this on an empty GameObject in CardScene1 (one per scene).
/// Tracks wins/losses, cracks the screen on every wrong answer, shatters it
/// at the limit, then shows a black GAME OVER screen with Restart / Quit.
/// All overlay UI is built at runtime, so there is nothing else to wire up.
/// </summary>
public class CardGameManager : MonoBehaviour
{
    public static CardGameManager Instance { get; private set; }

    [Header("Rules")]
    [Tooltip("Wrong answers allowed before the screen shatters (the Nth wrong answer ends the game).")]
    [SerializeField] private int maxLosses = 5;

    [Header("Scenes (must be in Build Settings)")]
    [SerializeField] private string cardSceneName = "CardScene1";
    [SerializeField] private string introSceneName = "Intro Cover";

    [Header("Font")]
    [Tooltip("Drag your Orbitron .ttf here. Falls back to an OS font if empty.")]
    [SerializeField] private Font orbitronFont;

    [Header("Timing")]
    [SerializeField] private float buttonDelay = 2f;
    [SerializeField] private float shatterDuration = 1.4f;

    [Header("Shatter")]
    [SerializeField] private int shardColumns = 9;
    [SerializeField] private int shardRows = 5;

    [Header("Sounds")]
    [Tooltip("Plays when a submitted answer is wrong (loss state).")]
    [SerializeField] private AudioClip wrong;
    [Tooltip("Plays when a submitted answer is correct (win state).")]
    [SerializeField] private AudioClip right;
    [Range(0f, 1f)] [SerializeField] private float sfxVolume = 1f;

    [Header("Background (blurs and fades when a question is hovered)")]
    [Tooltip("Drag your full-screen background Image here.")]
    [SerializeField] private Image backgroundImage;
    [Range(0f, 1f)] [SerializeField] private float dimmedOpacity = 0.6f;
    [Tooltip("Higher = blurrier.")]
    [Range(4, 32)] [SerializeField] private int blurAmount = 16;

    [Header("Final answer prompt")]
    [SerializeField] private string promptMessage = "Is this your final answer?";
    [Tooltip("Offsets from screen center, in canvas units (1920x1080 reference).")]
    [SerializeField] private Vector2 promptPosition = new Vector2(0f, -330f);
    [SerializeField] private Vector2 submitPosition = new Vector2(0f, -440f);

    public int Wins { get; private set; }
    public int Losses { get; private set; }   // counted, never displayed
    public bool IsGameOver { get; private set; }

    // ---- runtime UI ----
    private Canvas canvas;
    private RectTransform canvasRect;
    private Text winsText;
    private RectTransform crackContainer;
    private Image blackPanel;
    private Text gameOverText;
    private GameObject buttonsRoot;
    private Font fallbackFont;

    // ---- selection / feedback ----
    private RectTransform selectionRoot;
    private Text winBanner;
    private Coroutine bannerRoutine;
    private AudioSource sfxSource;
     private AnswerScript selected;

    private bool backgroundDimmed;
    private RenderTexture blurRT;

    // ---- cracks ----
    private class CrackBranch
    {
        public Vector2 origin;
        public float angle;
        public float lengthMul;
        public int seed;
        public float visible; // 0..1 grow-in
    }

    private readonly List<CrackBranch> branches = new List<CrackBranch>();
    private readonly List<Image> linePool = new List<Image>();
    private int poolUsed;
    private float levelDisplay;
    private Coroutine growRoutine;

    // ------------------------------------------------------------------

    private void Awake()
    {
        Instance = this;
        maxLosses = Mathf.Max(1, maxLosses);
        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.spatialBlend = 0f; // 2D
        BuildUI();
        UpdateWinsText();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (blurRT != null)
        {
            blurRT.Release();
            Destroy(blurRT);
        }
    }

    /// <summary>Called by CardAnswer when a card is flipped.</summary>
    public void RegisterAnswer(bool isCorrect)
    {
        if (IsGameOver) return;

        if (isCorrect)
        {
            Wins++;
            UpdateWinsText();
            PlaySfx(right);
            ShowWinBanner();
            return;
        }

        Losses++;
        PlaySfx(wrong);

        // Finish any grow animation that is still running.
        if (growRoutine != null)
        {
            StopCoroutine(growRoutine);
            growRoutine = null;
            foreach (var b in branches) b.visible = 1f;
        }

        var fresh = AddImpact();

        if (Losses >= maxLosses)
        {
            IsGameOver = true;
            StartCoroutine(GameOverRoutine(fresh));
        }
        else
        {
            growRoutine = StartCoroutine(GrowCracks(Losses, fresh));
        }
    }

    // ================= UI BUILD =================

    private void BuildUI()
    {
        var go = new GameObject("CardGameOverlay",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(transform, false);

        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        canvasRect = (RectTransform)go.transform;

        // Wins counter, top-right corner.
        winsText = MakeText("WinsText", canvasRect, "", 56, Color.white, TextAnchor.UpperRight);
        var wr = winsText.rectTransform;
        wr.anchorMin = wr.anchorMax = wr.pivot = new Vector2(1f, 1f);
        wr.sizeDelta = new Vector2(600, 90);
        wr.anchoredPosition = new Vector2(-40f, -30f);
        var shadow = winsText.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0, 0, 0, 0.8f);
        shadow.effectDistance = new Vector2(3, -3);

        BuildSelectionUI();
        BuildWinBanner();

        // Crack layer.
        crackContainer = MakeRect("Cracks", canvasRect);
        Stretch(crackContainer);

        // Black Game Over panel (hidden until shatter).
        var panelGO = new GameObject("GameOverPanel", typeof(RectTransform), typeof(Image));
        panelGO.transform.SetParent(canvasRect, false);
        blackPanel = panelGO.GetComponent<Image>();
        blackPanel.color = Color.black;
        blackPanel.raycastTarget = true; // blocks clicks on the cards
        Stretch(blackPanel.rectTransform);

        gameOverText = MakeText("GameOverText", blackPanel.transform, "GAME OVER!", 150,
            new Color(0.9f, 0f, 0f), TextAnchor.MiddleCenter);
        var gr = gameOverText.rectTransform;
        gr.anchorMin = gr.anchorMax = gr.pivot = new Vector2(0.5f, 0.5f);
        gr.sizeDelta = new Vector2(1700, 300);
        gr.anchoredPosition = new Vector2(0, 120);
        gameOverText.gameObject.SetActive(false);

        // Buttons, side by side in the center.
        buttonsRoot = MakeRect("Buttons", blackPanel.transform).gameObject;
        Stretch((RectTransform)buttonsRoot.transform);
        MakeButton("Restart", buttonsRoot.transform, new Vector2(-220, -140), OnRestart);
        MakeButton("Quit", buttonsRoot.transform, new Vector2(220, -140), OnQuit);
        buttonsRoot.SetActive(false);

        blackPanel.gameObject.SetActive(false);

        Canvas.ForceUpdateCanvases();
    }

    public Font GetFont()
    {
        if (orbitronFont != null) return orbitronFont;
        if (fallbackFont == null)
            fallbackFont = Font.CreateDynamicFontFromOSFont(new[] { "Orbitron", "Arial" }, 16);
        return fallbackFont;
    }

    private Text MakeText(string name, Transform parent, string content, int size,
                          Color color, TextAnchor anchor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = GetFont();
        t.text = content;
        t.fontSize = size;
        t.fontStyle = FontStyle.Bold;
        t.color = color;
        t.alignment = anchor;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    private void MakeButton(string label, Transform parent, Vector2 pos, UnityAction onClick)
    {
        var go = new GameObject(label + "Button",
            typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
        go.transform.SetParent(parent, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(360, 100);
        rt.anchoredPosition = pos;

        var img = go.GetComponent<Image>();
        img.color = new Color(0.08f, 0.08f, 0.08f, 1f);

        var outline = go.GetComponent<Outline>();
        outline.effectColor = Color.red;
        outline.effectDistance = new Vector2(3, -3);

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);

        var txt = MakeText("Label", go.transform, label, 44, new Color(0.9f, 0f, 0f),
            TextAnchor.MiddleCenter);
        Stretch(txt.rectTransform);
    }

    private static RectTransform MakeRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private void UpdateWinsText()
    {
        winsText.text = "WINS: " + Wins;
    }

    private Vector2 CanvasSize()
    {
        Vector2 s = canvasRect.rect.size;
        if (s.x < 1f || s.y < 1f)
            s = new Vector2(Screen.width, Screen.height) / Mathf.Max(0.01f, canvas.scaleFactor);
        return s;
    }

    // ================= SELECTION / SUBMIT =================

    private void BuildSelectionUI()
    {
        selectionRoot = MakeRect("SelectionUI", canvasRect);
        Stretch(selectionRoot);

        // "Is this your final answer?"
        var prompt = MakeText("FinalAnswerPrompt", selectionRoot, promptMessage, 54,
            Color.white, TextAnchor.MiddleCenter);
        var pr = prompt.rectTransform;
        pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(0.5f, 0.5f);
        pr.sizeDelta = new Vector2(1400f, 100f);
        pr.anchoredPosition = promptPosition;
        var ps = prompt.gameObject.AddComponent<Shadow>();
        ps.effectColor = new Color(0f, 0f, 0f, 0.85f);
        ps.effectDistance = new Vector2(3f, -3f);

        // Submit button: light by default, gold (FFD700) on hover, text always black.
        var go = new GameObject("SubmitButton", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(selectionRoot, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(340f, 100f);
        rt.anchoredPosition = submitPosition;

        var img = go.GetComponent<Image>();
        img.color = Color.white;

        var gold = new Color32(0xFF, 0xD7, 0x00, 0xFF); // FFD700
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.ColorTint;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        var colors = btn.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = gold;
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color32(0xE6, 0xC2, 0x00, 0xFF);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        btn.colors = colors;
        btn.onClick.AddListener(OnSubmit);

        // Label is a separate Text, so the tint never touches it: it stays black.
        var label = MakeText("Label", go.transform, "Submit", 46, Color.black,
            TextAnchor.MiddleCenter);
        Stretch(label.rectTransform);

        selectionRoot.gameObject.SetActive(false);
    }

    private void BuildWinBanner()
    {
        winBanner = MakeText("WinBanner", canvasRect, "CORRECT!", 110,
            new Color(0.2f, 1f, 0.35f), TextAnchor.MiddleCenter);
        var rt = winBanner.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(1400f, 200f);
        rt.anchoredPosition = new Vector2(0f, 380f);
        var sh = winBanner.gameObject.AddComponent<Shadow>();
        sh.effectColor = new Color(0f, 0f, 0f, 0.85f);
        sh.effectDistance = new Vector2(4f, -4f);
        winBanner.gameObject.SetActive(false);
    }

    /// <summary>Called by a card when it is clicked. Only one card stays selected.</summary>
    public void SelectCard(AnswerScript card)
    {
        if (IsGameOver || card == null || selected == card) return;

        if (selected != null) selected.SetSelected(false);
        selected = card;
        card.SetSelected(true);
        selectionRoot.gameObject.SetActive(true);
    }

    private void OnSubmit()
    {
        if (IsGameOver || selected == null) return;

        var card = selected;
        selected = null;
        selectionRoot.gameObject.SetActive(false);

        card.Lock();
        RegisterAnswer(card.IsCorrect);
    }

    public void PlaySfx(AudioClip clip, float volume = 1f)
    {
        if (clip == null || sfxSource == null) return;
        sfxSource.PlayOneShot(clip, volume * sfxVolume);
    }

    private void ShowWinBanner()
    {
        if (bannerRoutine != null) StopCoroutine(bannerRoutine);
        bannerRoutine = StartCoroutine(WinBannerRoutine());
    }

    private IEnumerator WinBannerRoutine()
    {
        winBanner.gameObject.SetActive(true);
        const float dur = 1.4f;
        float t = 0f;

        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / dur);

            var c = winBanner.color;
            c.a = 1f - Mathf.Clamp01((k - 0.6f) / 0.4f);
            winBanner.color = c;
            winBanner.rectTransform.localScale =
                Vector3.one * Mathf.Lerp(0.6f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k * 4f)));
            yield return null;
        }

        winBanner.gameObject.SetActive(false);
        bannerRoutine = null;
    }

    // ================= BACKGROUND BLUR =================

    /// <summary>
    /// Called when a question is hovered. Blurs the background and drops it to the
    /// dimmed opacity. It stays that way until the scene changes.
    /// </summary>
    public void DimBackground()
    {
        if (backgroundDimmed || IsGameOver) return;
        backgroundDimmed = true;

        if (backgroundImage == null)
        {
            var found = GameObject.Find("Background");
            if (found != null) backgroundImage = found.GetComponent<Image>();
        }

        if (backgroundImage == null)
        {
            Debug.LogWarning("CardGameManager: assign a Background Image to blur and dim it.", this);
            return;
        }

        StartCoroutine(DimBackgroundRoutine());
    }

    private IEnumerator DimBackgroundRoutine()
    {
        Image src = backgroundImage;
        Color c = src.color;
        RawImage blur = CreateBlurCopy(src);

        const float dur = 0.4f;
        float t = 0f;

        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / dur);

            if (blur != null)
            {
                // Crossfade from the sharp image to the blurred copy at the dimmed opacity.
                blur.color = new Color(c.r, c.g, c.b, Mathf.Lerp(0f, dimmedOpacity, k));
                src.color = new Color(c.r, c.g, c.b, Mathf.Lerp(c.a, 0f, k));
            }
            else
            {
                src.color = new Color(c.r, c.g, c.b, Mathf.Lerp(c.a, dimmedOpacity, k));
            }
            yield return null;
        }

        if (blur != null) src.enabled = false;
    }

    // Blur = shrink the texture a lot, then scale it back up with bilinear filtering.
    private RawImage CreateBlurCopy(Image src)
    {
        if (src.sprite == null || src.sprite.texture == null) return null;

        Texture tex = src.sprite.texture;
        int w = Mathf.Max(16, tex.width / 4);
        int h = Mathf.Max(16, tex.height / 4);
        int sw = Mathf.Max(8, tex.width / Mathf.Max(4, blurAmount));
        int sh = Mathf.Max(8, tex.height / Mathf.Max(4, blurAmount));

        var a = RenderTexture.GetTemporary(w, h, 0);
        var b = RenderTexture.GetTemporary(sw, sh, 0);
        a.filterMode = FilterMode.Bilinear;
        b.filterMode = FilterMode.Bilinear;

        blurRT = new RenderTexture(w, h, 0) { filterMode = FilterMode.Bilinear };
        Graphics.Blit(tex, a);
        Graphics.Blit(a, b);
        Graphics.Blit(b, blurRT);

        RenderTexture.ReleaseTemporary(a);
        RenderTexture.ReleaseTemporary(b);

        // Copy the background's rect so the blurred version sits exactly on top of it.
        var go = new GameObject("BackgroundBlur", typeof(RectTransform), typeof(RawImage));
        var rt = (RectTransform)go.transform;
        var srt = src.rectTransform;
        rt.SetParent(srt.parent, false);
        rt.anchorMin = srt.anchorMin;
        rt.anchorMax = srt.anchorMax;
        rt.pivot = srt.pivot;
        rt.anchoredPosition = srt.anchoredPosition;
        rt.sizeDelta = srt.sizeDelta;
        rt.localScale = srt.localScale;
        rt.localRotation = srt.localRotation;
        rt.SetSiblingIndex(srt.GetSiblingIndex() + 1);

        var raw = go.GetComponent<RawImage>();
        raw.texture = blurRT;
        raw.raycastTarget = false;
        Rect r = src.sprite.textureRect;
        raw.uvRect = new Rect(r.x / tex.width, r.y / tex.height,
                              r.width / tex.width, r.height / tex.height);
        var c = src.color;
        raw.color = new Color(c.r, c.g, c.b, 0f);
        return raw;
    }

    // ================= CRACKS =================

    private List<CrackBranch> AddImpact()
    {
        Vector2 size = CanvasSize();
        float spread = Losses == 1 ? 0.15f : 0.38f;
        Vector2 origin = new Vector2(
            Random.Range(-spread, spread) * size.x,
            Random.Range(-spread, spread) * size.y);

        const int count = 5;
        float baseAngle = Random.Range(0f, 360f);
        var fresh = new List<CrackBranch>();

        for (int i = 0; i < count; i++)
        {
            var b = new CrackBranch
            {
                origin = origin,
                angle = baseAngle + i * (360f / count) + Random.Range(-15f, 15f),
                lengthMul = Random.Range(0.75f, 1.1f),
                seed = Random.Range(0, int.MaxValue),
                visible = 0f
            };
            branches.Add(b);
            fresh.Add(b);
        }
        return fresh;
    }

    private IEnumerator GrowCracks(int toLoss, List<CrackBranch> fresh)
    {
        float start = levelDisplay;
        float end = toLoss;
        const float dur = 0.3f;
        float t = 0f;

        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
            levelDisplay = Mathf.Lerp(start, end, k);
            foreach (var b in fresh) b.visible = k;
            RebuildCracks();
            yield return null;
        }

        levelDisplay = end;
        foreach (var b in fresh) b.visible = 1f;
        RebuildCracks();
        growRoutine = null;
    }

    private void RebuildCracks()
    {
        poolUsed = 0;
        Vector2 size = CanvasSize();
        float diag = size.magnitude;
        float frac = Mathf.Clamp01(levelDisplay / maxLosses);

        foreach (var b in branches)
        {
            float len = diag * Mathf.Lerp(0.15f, 1.1f, frac) * b.lengthMul * b.visible;
            if (len < 2f) continue;
            DrawCrack(b.origin, b.angle, len, Mathf.Lerp(5f, 9f, frac),
                new System.Random(b.seed), 0);
        }

        for (int i = poolUsed; i < linePool.Count; i++)
            linePool[i].gameObject.SetActive(false);
    }

    private void DrawCrack(Vector2 start, float angleDeg, float length, float thickness,
                           System.Random rng, int depth)
    {
        const float step = 55f;
        int segs = Mathf.Max(1, Mathf.CeilToInt(length / step));
        Vector2 pos = start;

        for (int i = 0; i < segs; i++)
        {
            // Fixed RNG consumption per segment keeps cracks stable as they grow.
            double jitter = rng.NextDouble();
            double forkRoll = rng.NextDouble();
            int forkSeed = rng.Next();
            double side = rng.NextDouble();

            float segLen = Mathf.Min(step, length - i * step);
            if (segLen <= 0f) break;

            float angle = angleDeg + ((float)jitter * 2f - 1f) * 28f;
            Vector2 next = pos + new Vector2(
                Mathf.Cos(angle * Mathf.Deg2Rad),
                Mathf.Sin(angle * Mathf.Deg2Rad)) * segLen;

            float tk = thickness * (1f - 0.65f * (i / (float)segs));
            DrawLine(pos, next, tk + 4f, new Color(0f, 0f, 0f, 0.5f)); // shadow
            DrawLine(pos, next, tk, new Color(0.95f, 0.97f, 1f, 0.95f));

            if (depth < 2 && i > 1 && forkRoll < 0.22)
            {
                float forkAngle = angle + (side < 0.5 ? -1f : 1f) *
                                  (25f + (float)(forkRoll / 0.22) * 30f);
                float forkLen = (length - (i + 1) * step) * 0.4f;
                if (forkLen > step)
                    DrawCrack(next, forkAngle, forkLen, tk * 0.6f,
                        new System.Random(forkSeed), depth + 1);
            }

            pos = next;
        }
    }

    private void DrawLine(Vector2 a, Vector2 b, float thickness, Color color)
    {
        Image img = GetLineImage();
        Vector2 d = b - a;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(d.magnitude + thickness * 0.5f, thickness);
        rt.anchoredPosition = (a + b) * 0.5f;
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        img.color = color;
    }

    private Image GetLineImage()
    {
        if (poolUsed >= linePool.Count)
        {
            var go = new GameObject("Crack", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(crackContainer, false);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            linePool.Add(img);
        }
        var result = linePool[poolUsed++];
        result.gameObject.SetActive(true);
        return result;
    }

    // ================= GAME OVER =================

    private IEnumerator GameOverRoutine(List<CrackBranch> fresh)
    {
        // Final, screen-filling crack growth.
        yield return GrowCracks(maxLosses, fresh);
        yield return new WaitForSecondsRealtime(0.35f);

        // Capture the cracked screen so the shards show it.
        yield return new WaitForEndOfFrame();
        Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();

        blackPanel.gameObject.SetActive(true); // black underneath the shards

        var shardRoot = MakeRect("Shards", canvasRect);
        Stretch(shardRoot);
        yield return ShatterShards(shardRoot, shot);

        Destroy(shardRoot.gameObject);
        Destroy(shot);

        gameOverText.gameObject.SetActive(true);

        yield return new WaitForSecondsRealtime(buttonDelay);
        buttonsRoot.SetActive(true);
    }

    private class Shard
    {
        public RectTransform rt;
        public Vector2 pos;
        public Vector2 vel;
        public float rot;
        public float angVel;
        public float delay;
    }

    private IEnumerator ShatterShards(RectTransform root, Texture2D shot)
    {
        int cols = Mathf.Max(2, shardColumns);
        int rows = Mathf.Max(2, shardRows);
        var shards = new List<Shard>();

        for (int x = 0; x < cols; x++)
        {
            for (int y = 0; y < rows; y++)
            {
                var go = new GameObject("Shard", typeof(RectTransform), typeof(RawImage));
                go.transform.SetParent(root, false);

                var raw = go.GetComponent<RawImage>();
                raw.texture = shot;
                raw.raycastTarget = false;
                raw.uvRect = new Rect(x / (float)cols, y / (float)rows, 1f / cols, 1f / rows);

                var rt = raw.rectTransform;
                rt.anchorMin = new Vector2(x / (float)cols, y / (float)rows);
                rt.anchorMax = new Vector2((x + 1) / (float)cols, (y + 1) / (float)rows);
                rt.offsetMin = rt.offsetMax = Vector2.zero;

                // Shards near the middle (where the cracks started) let go first.
                float cx = Mathf.Abs((x + 0.5f) / cols - 0.5f);
                float cy = Mathf.Abs((y + 0.5f) / rows - 0.5f);

                shards.Add(new Shard
                {
                    rt = rt,
                    pos = Vector2.zero,
                    vel = new Vector2(Random.Range(-300f, 300f), Random.Range(0f, 250f)),
                    angVel = Random.Range(-220f, 220f),
                    delay = (cx + cy) * 0.35f + Random.Range(0f, 0.15f)
                });
            }
        }

        const float gravity = -3400f;
        float t = 0f;

        while (t < shatterDuration)
        {
            float dt = Time.unscaledDeltaTime;
            t += dt;

            foreach (var s in shards)
            {
                if (t < s.delay) continue;
                s.vel.y += gravity * dt;
                s.pos += s.vel * dt;
                s.rot += s.angVel * dt;
                s.rt.anchoredPosition = s.pos;
                s.rt.localRotation = Quaternion.Euler(0f, 0f, s.rot);
            }
            yield return null;
        }
    }

    // ================= BUTTONS =================

    private void OnRestart() => SceneManager.LoadScene(cardSceneName);
    private void OnQuit() => SceneManager.LoadScene(introSceneName);
}