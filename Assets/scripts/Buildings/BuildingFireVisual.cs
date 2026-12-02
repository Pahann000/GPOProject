using UnityEngine;

/// <summary>
/// Клиентский визуал пожара: пламя (спрайт-анимация) и дым поверх здания.
/// Ничего не считает — включается и выключается по SyncVar-флагу <see cref="Building.IsOnFire"/>.
/// </summary>
/// <remarks>
/// Пламя — отдельный дочерний спрайт с высоким sortingOrder: свой SpriteRenderer
/// здания занят фракционной текстурой и анимацией FactionVisuals.
/// Кадры огня генерируются кодом (Tools/Пожар/Создать спрайты огня), поэтому
/// визуал работает даже без художественных ассетов.
/// </remarks>
[DisallowMultipleComponent]
public class BuildingFireVisual : MonoBehaviour
{
    [Tooltip("Кадры пламени по кругу. Пусто — кадры ищутся в Resources/Fire/flame_0..3.")]
    [SerializeField] private Sprite[] flames;

    [Tooltip("Кадров в секунду.")]
    [SerializeField] private float framesPerSecond = 9f;

    [Tooltip("Смещение огня относительно центра здания.")]
    [SerializeField] private Vector3 offset = new Vector3(0f, 0.15f, 0f);

    [Tooltip("Порядок отрисовки пламени (у здания 1, у юнитов 0).")]
    [SerializeField] private int sortingOrder = 40;

    private SpriteRenderer _flameRenderer;
    private int _frame;
    private float _timer;
    private bool _running;

    /// <summary>Возвращает компонент на объекте, создавая его при необходимости.</summary>
    public static BuildingFireVisual Ensure(GameObject target)
    {
        if (target == null) return null;

        BuildingFireVisual visual = target.GetComponent<BuildingFireVisual>();
        if (visual == null) visual = target.AddComponent<BuildingFireVisual>();

        return visual;
    }

    private void Awake()
    {
        var go = new GameObject("FireVisual", typeof(SpriteRenderer));
        go.layer = gameObject.layer;
        go.transform.SetParent(transform, false);
        go.transform.localPosition = offset;
        go.transform.localRotation = Quaternion.identity;

        _flameRenderer = go.GetComponent<SpriteRenderer>();
        _flameRenderer.sortingOrder = sortingOrder;
        _flameRenderer.enabled = false;

        if (flames == null || flames.Length == 0)
        {
            flames = LoadFrames();
        }
    }

    /// <summary>Кадры огня из Resources (если в инспекторе не назначены).</summary>
    private static Sprite[] LoadFrames()
    {
        var frames = new Sprite[4];
        int count = 0;

        for (int i = 0; i < frames.Length; i++)
        {
            Sprite sprite = Resources.Load<Sprite>($"Fire/flame_{i}");
            if (sprite == null) continue;

            frames[count++] = sprite;
        }

        if (count == frames.Length) return frames;
        if (count == 0) return null;

        var trimmed = new Sprite[count];
        System.Array.Copy(frames, trimmed, count);
        return trimmed;
    }

    /// <summary>Включает огонь.</summary>
    public void Show()
    {
        _running = true;
        _frame = 0;
        _timer = 0f;

        if (_flameRenderer == null) return;

        bool hasFrames = flames != null && flames.Length > 0;
        _flameRenderer.enabled = hasFrames;
        if (hasFrames) _flameRenderer.sprite = flames[0];
    }

    /// <summary>Выключает огонь.</summary>
    public void Hide()
    {
        _running = false;

        if (_flameRenderer != null) _flameRenderer.enabled = false;
    }

    private void Update()
    {
        if (!_running || flames == null || flames.Length < 2 || _flameRenderer == null) return;

        _timer += Time.deltaTime;
        float frameTime = 1f / Mathf.Max(1f, framesPerSecond);

        while (_timer >= frameTime)
        {
            _timer -= frameTime;
            _frame = (_frame + 1) % flames.Length;
            _flameRenderer.sprite = flames[_frame];
        }
    }
}
