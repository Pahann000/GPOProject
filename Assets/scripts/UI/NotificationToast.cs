using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Плитка уведомления в HUD: полоска-акцент, заголовок и текст, плавное появление
/// и автоскрытие. Используется для случайных событий (пожар и т.п.).
/// </summary>
/// <remarks>
/// Плитки живут в контейнере <c>NotificationArea</c> (HUD). Контейнер ищется
/// по имени, если не задан в инспекторе, поэтому событие показывается и без
/// ручной привязки в префабе.
/// </remarks>
public class NotificationToast : MonoBehaviour
{
    /// <summary>Имя контейнера уведомлений в HUD (создаёт UIBuilder).</summary>
    public const string ContainerName = "NotificationArea";

    [Header("Элементы плитки")]
    [SerializeField] private Image accent;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI messageText;

    [Header("Настройки")]
    [SerializeField] private float showSeconds = 7f;
    [SerializeField] private float fadeSeconds = 0.3f;

    [Tooltip("Цвет полоски по умолчанию (событие).")]
    [SerializeField] private Color accentColor = new Color(0.95f, 0.55f, 0.25f);

    private CanvasGroup _group;
    private float _life;

    private void Awake()
    {
        _group = GetComponent<CanvasGroup>();
        if (_group == null) _group = gameObject.AddComponent<CanvasGroup>();

        // Плитка не должна перехватывать клики по миру под ней.
        _group.blocksRaycasts = false;
        _group.interactable = false;
    }

    /// <summary>Показать сообщение.</summary>
    public void Show(string title, string message, float duration = -1f, Color? color = null)
    {
        if (titleText != null) titleText.text = title;
        if (messageText != null) messageText.text = message;

        Color tint = color ?? accentColor;
        if (accent != null) accent.color = tint;

        _life = duration > 0f ? duration : showSeconds;

        StopAllCoroutines();
        StartCoroutine(FadeInOut());
    }

    private IEnumerator FadeInOut()
    {
        yield return Fade(_group.alpha, 1f);

        while (_life > 0f)
        {
            _life -= Time.deltaTime;
            yield return null;
        }

        yield return Fade(_group.alpha, 0f);

        Destroy(gameObject);
    }

    private IEnumerator Fade(float from, float to)
    {
        float time = 0f;
        _group.alpha = from;

        while (time < fadeSeconds)
        {
            time += Time.deltaTime;
            _group.alpha = Mathf.Lerp(from, to, time / fadeSeconds);
            yield return null;
        }

        _group.alpha = to;
    }

    // ------------------------------------------------------------------
    //  Создание плитки
    // ------------------------------------------------------------------

    /// <summary>
    /// Контейнер уведомлений в HUD. Ищется в загруженном UI, создаётся при
    /// необходимости — так уведомление не зависит от ручной настройки префаба.
    /// </summary>
    public static Transform ResolveContainer()
    {
        UIManager manager = Object.FindFirstObjectByType<UIManager>();
        if (manager != null)
        {
            Transform existing = FindDeep(manager.transform, ContainerName);
            if (existing != null) return existing;
        }

        Canvas canvas = Object.FindFirstObjectByType<Canvas>();
        if (canvas == null) return null;

        return CreateContainer(canvas.transform);
    }

    private static Transform FindDeep(Transform root, string name)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == name) return child;
        }

        return null;
    }

    private static Transform CreateContainer(Transform canvas)
    {
        var go = new GameObject(ContainerName, typeof(RectTransform));
        go.transform.SetParent(canvas, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-24f, -100f);
        rt.sizeDelta = new Vector2(460f, 300f);

        var layout = go.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 10f;
        layout.childAlignment = TextAnchor.UpperRight;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        return go.transform;
    }

    /// <summary>
    /// Создаёт плитку под родителем. Если префаб не задан, собирает её кодом:
    /// уведомления должны работать и без ручной настройки префаба.
    /// </summary>
    public static NotificationToast Create(Transform parent, NotificationToast prefab = null)
    {
        if (prefab != null) return Instantiate(prefab, parent);

        var go = new GameObject("NotificationToast", typeof(RectTransform));
        go.transform.SetParent(parent, false);

        var rt = (RectTransform)go.transform;
        rt.sizeDelta = new Vector2(0f, 96f);

        var layout = go.AddComponent<LayoutElement>();
        layout.preferredHeight = 96f;
        layout.flexibleWidth = 1f;

        var group = go.AddComponent<CanvasGroup>();
        group.alpha = 0f;

        var background = go.AddComponent<Image>();
        background.color = new Color(0.09f, 0.10f, 0.14f, 0.94f);
        background.raycastTarget = false;

        // Полоска-акцент слева.
        var accentGo = new GameObject("Accent", typeof(RectTransform));
        accentGo.transform.SetParent(go.transform, false);

        var accentRt = (RectTransform)accentGo.transform;
        accentRt.anchorMin = new Vector2(0f, 0f);
        accentRt.anchorMax = new Vector2(0f, 1f);
        accentRt.pivot = new Vector2(0f, 0.5f);
        accentRt.sizeDelta = new Vector2(6f, 0f);
        accentRt.anchoredPosition = Vector2.zero;

        var accent = accentGo.AddComponent<Image>();
        accent.color = new Color(0.95f, 0.55f, 0.25f);
        accent.raycastTarget = false;

        TextMeshProUGUI title = CreateText(go.transform, "Title", 44f, 20f, new Color(1f, 0.85f, 0.7f));
        TextMeshProUGUI message = CreateText(go.transform, "Message", 20f, 16f, new Color(0.88f, 0.9f, 0.96f));

        var toast = go.AddComponent<NotificationToast>();
        toast.accent = accent;
        toast.titleText = title;
        toast.messageText = message;
        return toast;
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, float fromTop, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.offsetMin = new Vector2(18f, 0f);
        rt.offsetMax = new Vector2(-14f, 0f);
        rt.sizeDelta = new Vector2(-32f, 26f);
        rt.anchoredPosition = new Vector2(18f, -fromTop);

        var text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal;

        // Шрифт берём у существующего текста HUD: в проекте это основной TMP-шрифт.
        if (font == null)
        {
            TextMeshProUGUI existing = Object.FindFirstObjectByType<TextMeshProUGUI>();
            if (existing != null) font = existing.font;
        }

        if (font != null) text.font = font;

        return text;
    }

    private static TMP_FontAsset font;

    /// <summary>Шрифт, найденный в HUD (общий для всех плиток).</summary>
    public static void SetSharedFont(TMP_FontAsset fontAsset) => font = fontAsset;
}
