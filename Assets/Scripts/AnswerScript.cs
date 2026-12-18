using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// One answer card. Click it to select it, then press Submit (handled by CardScript).
/// Tick "Is Correct" on the card that is the right answer (win state + 1 point).
/// Tick "Is Wrong" on a wrong card (glass crack effect).
/// Only one of the two can be ticked at a time. A card with neither ticked counts as wrong
/// and prints a warning in the Console.
/// The question + Submit row is built and animated by CardScript.
/// </summary>
[RequireComponent(typeof(Button))]
public class AnswerScript : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("Answer (tick exactly one)")]
    [Tooltip("Ticked = correct card: win state, +1 point and the hidden message.")]
    [SerializeField] private bool isCorrect = false;
    [Tooltip("Ticked = wrong card: wrong sound and the glass crack effect.")]
    [SerializeField] private bool isWrong = false;

    // Remembers the last values so ticking one box can untick the other.
    [SerializeField, HideInInspector] private bool prevCorrect;
    [SerializeField, HideInInspector] private bool prevWrong;

    [Header("Hidden Message (revealed after a correct answer)")]
    [Tooltip("Shown after this card is submitted as the right answer. Leave empty for no message.\n" +
             "Position, font and colours are set on CardScript.")]
    [TextArea(2, 5)] [SerializeField] private string correctMessage = "";

    [Header("Hover / Select")]
    [SerializeField] private float enlargedScale = 2f;
    [SerializeField] private float scaleSpeed = 14f;
    [SerializeField] private Color glowColor = new Color(1f, 0.843f, 0f, 1f);
    [SerializeField] private bool resetSpriteOnDeselect = true;
    [SerializeField] private bool dimBackgroundOnHover = true;

    [Header("Sound")]
    [Tooltip("Plays when this card is clicked (selected). The right/wrong sounds are set on CardScript.")]
    [SerializeField] private AudioClip clickingSound;
    [Range(0f, 1f)] [SerializeField] private float clickingVolume = 1f;

    /// <summary>True only when the "Is Correct" box is ticked. Everything else is wrong.</summary>
    public bool IsCorrect => isCorrect;
    public bool IsSelected => selected;
    public bool IsAnswered => answered;
    public bool IsHovered => hovered;

    /// <summary>True while CardScript should dim the background behind this card.</summary>
    public bool WantsDim => dimBackgroundOnHover && !answered && (hovered || selected);

    private Image cardImage;
    private Sprite defaultSprite;
    private Button button;
    private Canvas cardCanvas;
    private Outline glow;
    private Vector3 baseScale;
    private bool hovered;
    private bool selected;
    private bool answered;

    // Keeps the two boxes from being ticked together (runs in the Editor when you change a value).
    private void OnValidate()
    {
        if (isCorrect && isWrong)
        {
            // Whichever box was just ticked wins; the other one is unticked.
            if (!prevCorrect) isWrong = false;
            else isCorrect = false;
        }

        prevCorrect = isCorrect;
        prevWrong = isWrong;
    }

    private void Awake()
    {
        if (!isCorrect && !isWrong)
        {
            Debug.LogWarning($"AnswerScript: card '{name}' has neither 'Is Correct' nor 'Is Wrong' ticked, " +
                             "so it counts as WRONG. Tick one of them on the card.", this);
        }

        button = GetComponent<Button>();
        cardImage = GetComponent<Image>();
        defaultSprite = cardImage != null ? cardImage.sprite : null;
        baseScale = transform.localScale;

        cardCanvas = GetComponent<Canvas>();
        if (cardCanvas == null) cardCanvas = gameObject.AddComponent<Canvas>();
        if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();
        cardCanvas.overrideSorting = false;

        glow = GetComponent<Outline>();
        if (glow == null) glow = gameObject.AddComponent<Outline>();
        glow.enabled = false;
    }

    private void OnEnable()
    {
        if (button == null) button = GetComponent<Button>();
        button.onClick.AddListener(OnClicked);
    }

    private void OnDisable()
    {
        if (button != null) button.onClick.RemoveListener(OnClicked);
    }

    // ---------------- hidden message ----------------
    // Drawn by CardScript, which owns the position and font settings.

    // ---------------- pointer / click ----------------

    public void OnPointerEnter(PointerEventData eventData) => hovered = true;

    public void OnPointerExit(PointerEventData eventData) => hovered = false;

    private void OnClicked()
    {
        if (answered) return;

        var manager = CardScript.Instance;
        if (manager.IsGameOver) return;

        if (clickingSound != null) manager.PlaySfx(clickingSound, clickingVolume);

        manager.SelectCard(this);
    }

    // ---------------- called by CardScript ----------------

    public void SetSelected(bool value)
    {
        selected = value;
        glow.enabled = value;


        if (!value && !answered && resetSpriteOnDeselect && cardImage != null)
            cardImage.sprite = defaultSprite;
    }

    /// <summary>Called when this card is submitted. A correct card reveals its hidden message.</summary>
    public void Lock()
    {
        answered = true;
        selected = false;
        glow.enabled = false;

        var colors = button.colors;
        colors.disabledColor = Color.white;
        button.colors = colors;
        button.interactable = false;


        if (isCorrect) CardScript.Instance.ShowMessage(correctMessage);
    }

    // ---------------- per-frame ----------------

    private void Update()
    {
        bool big = !answered && (hovered || selected);
        Vector3 goal = baseScale * (big ? enlargedScale : 1f);
        transform.localScale = Vector3.Lerp(transform.localScale, goal,
            1f - Mathf.Exp(-scaleSpeed * Time.unscaledDeltaTime));

        bool front = !answered && (hovered || selected);
        if (cardCanvas.overrideSorting != front) cardCanvas.overrideSorting = front;
        if (front) cardCanvas.sortingOrder = selected ? 20 : 10;

        if (selected)
        {
            float p = (Mathf.Sin(Time.unscaledTime * 4f) + 1f) * 0.5f;
            glow.effectColor = new Color(glowColor.r, glowColor.g, glowColor.b,
                                         Mathf.Lerp(0.5f, 1f, p));
            glow.effectDistance = Vector2.one * Mathf.Lerp(5f, 11f, p);
        }

    }
}