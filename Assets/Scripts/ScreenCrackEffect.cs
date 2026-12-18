using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// The "broken glass" screen effect for wrong answers: a brief shake, then a transparent,
/// sci-fi cyan crack overlay on top of the game. It has 3 stages and each stage adds more
/// cracks, so the screen gets worse with every wrong answer.
///
/// The crack textures are drawn by code the first time they are needed, so no art is required.
/// It survives scene loads, so the cracks stay on screen in later levels until Game Over.
/// It creates itself when first used; add it to an empty GameObject only if you want to tweak
/// the look in the Inspector.
/// </summary>
public class ScreenCrackEffect : MonoBehaviour
{
    [Header("Look")]
    [SerializeField] private Color crackColor = new Color(0.45f, 0.95f, 1f, 1f);
    [Tooltip("How see-through the cracks are. Lower = subtler.")]
    [Range(0.1f, 1f)] [SerializeField] private float maxOpacity = 0.6f;
    [Tooltip("Change this number to get a different crack pattern.")]
    [SerializeField] private int seed = 7;
    [SerializeField] private int textureWidth = 1280;
    [SerializeField] private int textureHeight = 720;

    [Header("Shake")]
    [SerializeField] private float shakeSeconds = 0.4f;
    [Tooltip("Shake distance for UI, in canvas pixels.")]
    [SerializeField] private float shakeStrength = 18f;
    [SerializeField] private bool shakeCamera = true;
    [Tooltip("Shake distance for the main camera, in world units.")]
    [SerializeField] private float cameraShakeStrength = 0.15f;

    [Header("Crack appear")]
    [SerializeField] private float crackFadeInSeconds = 0.12f;

    private static ScreenCrackEffect instance;

    public static ScreenCrackEffect Instance
    {
        get
        {
            if (instance == null)
            {
                instance = FindAnyObjectByType<ScreenCrackEffect>();
                if (instance == null)
                {
                    var go = new GameObject("ScreenCrackEffect");
                    instance = go.AddComponent<ScreenCrackEffect>();
                }
            }
            return instance;
        }
    }

    private RawImage crackImage;
    private Texture2D[] stageTextures;
    private int currentStage;
    private bool clearOnNextLoad;
    private bool shaking;

    // Drawing buffers (only used while the textures are being built)
    private float[] glow;
    private float[] core;
    private int texW;
    private int texH;
    private System.Random rng;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            enabled = false;
            Destroy(this);
            return;
        }

        instance = this;
        if (transform.parent == null) DontDestroyOnLoad(gameObject);

        BuildOverlay();
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        if (stageTextures != null)
            foreach (var t in stageTextures)
                if (t != null) Destroy(t);
    }

    // ------------------------------------------------------------------
    // Public API
    // ------------------------------------------------------------------

    /// <summary>Shake, then show the cracks for this stage (1 to 3). Wait on it with yield return.</summary>
    public Coroutine Play(int stage)
    {
        return StartCoroutine(PlayRoutine(Mathf.Clamp(stage, 1, 3)));
    }

    /// <summary>Removes the cracks.</summary>
    public void Clear()
    {
        currentStage = 0;
        if (crackImage != null) crackImage.enabled = false;
    }

    /// <summary>Removes the cracks if the effect exists (never creates it).</summary>
    public static void ClearAll()
    {
        if (instance != null) instance.Clear();
    }

    /// <summary>Removes the cracks as soon as the next scene has loaded.</summary>
    public void ClearOnNextSceneLoad()
    {
        clearOnNextLoad = true;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!clearOnNextLoad) return;
        clearOnNextLoad = false;
        Clear();
    }

    // ------------------------------------------------------------------
    // Sequence
    // ------------------------------------------------------------------

    private IEnumerator PlayRoutine(int stage)
    {
        EnsureTextures();

        if (!shaking) yield return ShakeRoutine();
        else while (shaking) yield return null;

        // Safety: make sure the textures exist and the stage can never fall outside them.
        if (stageTextures == null || stageTextures.Length == 0) EnsureTextures();
        if (stageTextures == null || stageTextures.Length == 0 || crackImage == null) yield break;

        bool firstCracks = currentStage == 0;
        currentStage = Mathf.Clamp(Mathf.Max(currentStage, stage), 1, stageTextures.Length);

        crackImage.texture = stageTextures[currentStage - 1];
        crackImage.enabled = true;

        if (firstCracks && crackFadeInSeconds > 0f)
        {
            float t = 0f;
            while (t < crackFadeInSeconds)
            {
                t += Time.unscaledDeltaTime;
                crackImage.color = new Color(1f, 1f, 1f, Mathf.Clamp01(t / crackFadeInSeconds));
                yield return null;
            }
        }

        crackImage.color = Color.white;
    }

    private IEnumerator ShakeRoutine()
    {
        shaking = true;

        // Shake everything that sits directly on the game's own canvases.
        var targets = new List<RectTransform>();
        var origins = new List<Vector2>();

        foreach (var canvas in FindObjectsByType<Canvas>())
        {
            if (canvas == null || !canvas.isRootCanvas) continue;
            if (canvas.GetComponentInParent<ScreenCrackEffect>() != null) continue;
            if (canvas.GetComponentInParent<GameLogic>() != null) continue;
            if (canvas.GetComponentInParent<CardScript>() != null) continue;

            foreach (Transform child in canvas.transform)
            {
                var rt = child as RectTransform;
                if (rt == null) continue;
                targets.Add(rt);
                origins.Add(rt.anchoredPosition);
            }
        }

        Camera cam = shakeCamera ? Camera.main : null;
        Vector3 camOrigin = cam != null ? cam.transform.localPosition : Vector3.zero;

        float duration = Mathf.Max(0.05f, shakeSeconds);
        float start = Time.unscaledTime;

        while (true)
        {
            float t = (Time.unscaledTime - start) / duration;
            if (t >= 1f) break;

            float fade = (1f - t) * (1f - t); // strong at first, settles quickly

            for (int i = 0; i < targets.Count; i++)
                if (targets[i] != null)
                    targets[i].anchoredPosition = origins[i] + Random.insideUnitCircle * shakeStrength * fade;

            if (cam != null)
                cam.transform.localPosition = camOrigin + (Vector3)(Random.insideUnitCircle * cameraShakeStrength * fade);

            yield return null;
        }

        for (int i = 0; i < targets.Count; i++)
            if (targets[i] != null)
                targets[i].anchoredPosition = origins[i];

        if (cam != null) cam.transform.localPosition = camOrigin;

        shaking = false;
    }

    // ------------------------------------------------------------------
    // Overlay
    // ------------------------------------------------------------------

    private void BuildOverlay()
    {
        // Below the transition overlay (GameLogic), so wipes and videos still cover the cracks.
        // No GraphicRaycaster and no raycast target, so it never blocks clicks.
        var canvasGo = new GameObject("CrackCanvas", typeof(Canvas));
        canvasGo.transform.SetParent(transform, false);

        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 800;

        var imgGo = new GameObject("Cracks", typeof(RectTransform), typeof(RawImage));
        imgGo.transform.SetParent(canvasGo.transform, false);

        crackImage = imgGo.GetComponent<RawImage>();
        crackImage.raycastTarget = false;
        crackImage.enabled = false;

        var rt = crackImage.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // ------------------------------------------------------------------
    // Crack drawing (done once, the first time cracks are needed)
    // ------------------------------------------------------------------

    private void EnsureTextures()
    {
        if (stageTextures != null) return;

        texW = Mathf.Max(256, textureWidth);
        texH = Mathf.Max(144, textureHeight);
        glow = new float[texW * texH];
        core = new float[texW * texH];
        rng = new System.Random(seed);
        stageTextures = new Texture2D[3];

        // Each stage keeps the earlier cracks and adds more on top.
        AddImpact(new Vector2(texW * 0.62f, texH * 0.45f), 9, texW * 0.30f);
        stageTextures[0] = Compose();

        AddImpact(new Vector2(texW * 0.27f, texH * 0.62f), 8, texW * 0.25f);
        AddImpact(new Vector2(texW * 0.82f, texH * 0.22f), 6, texW * 0.17f);
        stageTextures[1] = Compose();

        AddImpact(new Vector2(texW * 0.48f, texH * 0.18f), 10, texW * 0.33f);
        AddImpact(new Vector2(texW * 0.12f, texH * 0.20f), 7, texW * 0.20f);
        AddImpact(new Vector2(texW * 0.90f, texH * 0.80f), 7, texW * 0.22f);
        stageTextures[2] = Compose();

        glow = null;
        core = null;
    }

    private float Rnd()
    {
        return (float)rng.NextDouble();
    }

    private float Rnd(float min, float max)
    {
        return Mathf.Lerp(min, max, Rnd());
    }

    /// <summary>One point of impact: cracks spreading outward, linked by jagged web lines.</summary>
    private void AddImpact(Vector2 center, int arms, float length)
    {
        var armPoints = new List<List<Vector2>>();
        float startAngle = Rnd() * Mathf.PI * 2f;

        for (int i = 0; i < arms; i++)
        {
            float angle = startAngle + i * (Mathf.PI * 2f / arms) + (Rnd() - 0.5f) * 0.5f;
            armPoints.Add(Walk(center, angle, length * Rnd(0.65f, 1f), 1f, 0));
        }

        // Web lines between neighbouring cracks, like real shattered glass.
        for (int ring = 3; ring <= 9; ring += 3)
        {
            for (int i = 0; i < armPoints.Count; i++)
            {
                var a = armPoints[i];
                var b = armPoints[(i + 1) % armPoints.Count];
                if (ring >= a.Count || ring >= b.Count || Rnd() > 0.75f) continue;
                DrawJagged(a[ring], b[ring], 0.8f, 2.2f);
            }
        }

        Stamp(glow, center, 150f, 0.22f, true);   // soft haze around the impact
        Stamp(glow, center, 18f, 0.7f, true);
        Stamp(core, center, 5f, 1f, false);       // bright impact point
    }

    /// <summary>A wandering crack line that sometimes splits into shorter branches.</summary>
    private List<Vector2> Walk(Vector2 start, float angle, float length, float thickness, int depth)
    {
        var points = new List<Vector2> { start };
        Vector2 pos = start;
        float travelled = 0f;

        while (travelled < length)
        {
            float step = Rnd(12f, 26f);
            angle += (Rnd() - 0.5f) * 0.7f;

            Vector2 next = pos + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * step;
            float taper = 1f - travelled / length; // thinner toward the tip

            DrawSegment(pos, next,
                Mathf.Lerp(0.6f, 1.5f, taper) * thickness,
                Mathf.Lerp(2f, 4.5f, taper) * thickness);

            points.Add(next);

            if (depth < 2 && Rnd() < 0.16f)
            {
                float side = Rnd() < 0.5f ? -1f : 1f;
                float branchAngle = angle + side * Rnd(0.5f, 1.2f);
                Walk(next, branchAngle, length * Rnd(0.2f, 0.45f), thickness * 0.7f, depth + 1);
            }

            pos = next;
            travelled += step;

            if (pos.x < -40f || pos.x > texW + 40f || pos.y < -40f || pos.y > texH + 40f) break;
        }

        return points;
    }

    private void DrawJagged(Vector2 a, Vector2 b, float coreRadius, float glowRadius)
    {
        const int segments = 3;
        Vector2 dir = b - a;
        Vector2 perp = new Vector2(-dir.y, dir.x).normalized;
        Vector2 prev = a;

        for (int i = 1; i <= segments; i++)
        {
            Vector2 target = Vector2.Lerp(a, b, i / (float)segments);
            if (i < segments) target += perp * Rnd(-9f, 9f);
            DrawSegment(prev, target, coreRadius, glowRadius);
            prev = target;
        }
    }

    private void DrawSegment(Vector2 a, Vector2 b, float coreRadius, float glowRadius)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b)));
        for (int i = 0; i <= steps; i++)
        {
            Vector2 p = Vector2.Lerp(a, b, i / (float)steps);
            Stamp(glow, p, glowRadius, 0.5f, true);
            Stamp(core, p, coreRadius, 1f, false);
        }
    }

    /// <summary>Paints a soft round dot into a buffer, keeping the brightest value per pixel.</summary>
    private void Stamp(float[] buffer, Vector2 p, float radius, float strength, bool squared)
    {
        int x0 = Mathf.Max(0, Mathf.FloorToInt(p.x - radius));
        int x1 = Mathf.Min(texW - 1, Mathf.CeilToInt(p.x + radius));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(p.y - radius));
        int y1 = Mathf.Min(texH - 1, Mathf.CeilToInt(p.y + radius));

        for (int y = y0; y <= y1; y++)
        {
            float dy = y - p.y;
            for (int x = x0; x <= x1; x++)
            {
                float dx = x - p.x;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d > radius) continue;

                float f = 1f - d / radius;
                float v = (squared ? f * f : f) * strength;

                int idx = y * texW + x;
                if (v > buffer[idx]) buffer[idx] = v;
            }
        }
    }

    private Texture2D Compose()
    {
        var pixels = new Color32[texW * texH];

        byte baseR = (byte)(crackColor.r * 255f);
        byte baseG = (byte)(crackColor.g * 255f);
        byte baseB = (byte)(crackColor.b * 255f);

        for (int i = 0; i < pixels.Length; i++)
        {
            float g = glow[i];
            float c = core[i];

            if (g <= 0.001f && c <= 0.001f)
            {
                // Same colour as the cracks (not black), so soft edges don't get a dark fringe.
                pixels[i] = new Color32(baseR, baseG, baseB, 0);
                continue;
            }

            float alpha = Mathf.Clamp01(g * 0.5f + c) * maxOpacity;
            Color col = Color.Lerp(crackColor, Color.white, Mathf.Clamp01(c));

            pixels[i] = new Color32(
                (byte)(col.r * 255f),
                (byte)(col.g * 255f),
                (byte)(col.b * 255f),
                (byte)(alpha * 255f));
        }

        var tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        tex.SetPixels32(pixels);
        tex.Apply(false);
        return tex;
    }
}