using UnityEngine;

/// <summary>
/// Пиксельный фон-параллакс: небо и две гряды скал рисуются за игровым миром
/// и слегка смещаются при движении камеры.
/// </summary>
/// <remarks>
/// Раньше фона не было вообще: камера заливала «пустое небо» тёмным цветом
/// (Solid Color), а Skybox не задан. Слои фона ставятся перед камерой
/// (sortingOrder ниже ноля), поэтому они видны из любой точки мира и не
/// перекрывают мир.
///
/// Если в сцене нет объекта фона, компонент создаёт его сам при старте —
/// игра не должна зависеть от того, сохранён ли объект в сцене.
/// </remarks>
public class ParallaxBackground : MonoBehaviour
{
    /// <summary>Имя объекта фона в сцене.</summary>
    public const string RootName = "Background";

    [System.Serializable]
    public class Layer
    {
        [Tooltip("Спрайт слоя.")]
        public Sprite Sprite;

        [Tooltip("Насколько слой следует за камерой: 0 — стоит, 1 — движется вместе с ней.")]
        [Range(0f, 1f)] public float Parallax;

        [Tooltip("Порядок отрисовки (меньше — дальше).")]
        public int SortingOrder;

        [Tooltip("Размер слоя в мировых единицах (ширина, высота).")]
        public Vector2 Size = new Vector2(60f, 40f);

        [Tooltip("Смещение слоя относительно центра камеры.")]
        public Vector2 Offset = Vector2.zero;

        [Tooltip("Заменять спрайт-заглушку на этот цвет, если картинка не загрузилась.")]
        public Color FallbackColor = Color.white;
    }

    [Header("Камера")]
    [Tooltip("Камера, за которой следует фон. Пусто — Camera.main.")]
    [SerializeField] private Camera targetCamera;

    [Tooltip("Смещение фона от камеры по Z: чуть дальше камеры, перед ближней плоскостью.")]
    [SerializeField] private float depth = 5f;

    [Header("Слои")]
    [SerializeField] private Layer[] layers;

    private Camera _camera;
    private Transform[] _layerTransforms;

    private void Start()
    {
        _camera = targetCamera != null ? targetCamera : Camera.main;
        if (_camera == null)
        {
            Debug.LogWarning("[ParallaxBackground] Нет камеры: фон не будет двигаться.");
            return;
        }

        if (layers == null || layers.Length == 0) BuildDefaultLayers();

        EnsureLayerObjects();
        ApplyCameraClearFlags();
        UpdateLayers();
    }

    private void LateUpdate()
    {
        UpdateLayers();
    }

    /// <summary>
    /// Создаёт объект фона и три слоя, если в сцене его ещё нет.
    /// Вызывается из Bootstrap (сцена могла быть сохранена без фона).
    /// </summary>
    public static ParallaxBackground EnsureInScene()
    {
        ParallaxBackground existing = FindFirstObjectByType<ParallaxBackground>();
        if (existing != null) return existing;

        var root = new GameObject(RootName);
        ParallaxBackground background = root.AddComponent<ParallaxBackground>();
        background.BuildDefaultLayers();
        background.EnsureLayerObjects();
        return background;
    }

    /// <summary>Стандартный фон: небо, дальние и ближние скалы.</summary>
    private void BuildDefaultLayers()
    {
        layers = new[]
        {
            new Layer
            {
                Sprite = Resources.Load<Sprite>("Background/mars_sky"),
                Parallax = 0.05f,
                SortingOrder = -1003,
                Size = new Vector2(70f, 45f),
                Offset = new Vector2(0f, 2f),
                FallbackColor = new Color(0.42f, 0.2f, 0.24f),
            },
            new Layer
            {
                Sprite = Resources.Load<Sprite>("Background/mars_far"),
                Parallax = 0.2f,
                SortingOrder = -1002,
                Size = new Vector2(90f, 18f),
                Offset = new Vector2(0f, -6f),
                FallbackColor = new Color(0.36f, 0.2f, 0.24f),
            },
            new Layer
            {
                Sprite = Resources.Load<Sprite>("Background/mars_near"),
                Parallax = 0.45f,
                SortingOrder = -1001,
                Size = new Vector2(110f, 16f),
                Offset = new Vector2(0f, -9f),
                FallbackColor = new Color(0.22f, 0.12f, 0.15f),
            },
        };
    }

    private void EnsureLayerObjects()
    {
        if (layers == null) return;

        _layerTransforms = new Transform[layers.Length];

        for (int i = 0; i < layers.Length; i++)
        {
            Layer layer = layers[i];
            Transform child = transform.Find("Layer_" + i);
            if (child == null)
            {
                var go = new GameObject("Layer_" + i);
                child = go.transform;
                child.SetParent(transform, false);
            }

            var renderer = child.GetComponent<SpriteRenderer>();
            if (renderer == null) renderer = child.gameObject.AddComponent<SpriteRenderer>();

            renderer.sprite = layer.Sprite != null ? layer.Sprite : CreateFallbackSprite(layer.FallbackColor);
            renderer.sortingOrder = layer.SortingOrder;
            renderer.drawMode = SpriteDrawMode.Simple;

            child.localScale = Vector3.one;

            // Масштаб считаем от размера спрайта в мировых единицах, чтобы слой
            // занимал ровно Size даже при другом PPU.
            if (layer.Sprite != null)
            {
                Vector2 spriteSize = layer.Sprite.bounds.size;
                if (spriteSize.x > 0.001f && spriteSize.y > 0.001f)
                {
                    child.localScale = new Vector3(layer.Size.x / spriteSize.x, layer.Size.y / spriteSize.y, 1f);
                }
            }

            _layerTransforms[i] = child;
        }
    }

    /// <summary>
    /// Цветной прямоугольник вместо картинки: фон должен быть даже без ассетов.
    /// </summary>
    private static Sprite CreateFallbackSprite(Color color)
    {
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            name = "BackgroundFallback",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };

        texture.SetPixel(0, 0, color);
        texture.Apply();

        return Sprite.Create(texture, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
    }

    /// <summary>
    /// Камера должна заливать фон своим цветом, а не «пустым» чёрным: если спрайты
    /// не загрузились, на экране останется ровный марсианский цвет, а не пустота.
    /// </summary>
    private void ApplyCameraClearFlags()
    {
        if (_camera == null) return;

        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = new Color(0.42f, 0.2f, 0.24f, 1f);
    }

    private void UpdateLayers()
    {
        if (_camera == null || _layerTransforms == null) return;

        Vector3 cameraPosition = _camera.transform.position;

        for (int i = 0; i < _layerTransforms.Length; i++)
        {
            if (_layerTransforms[i] == null) continue;

            Layer layer = layers[i];

            // Слой приколот к камере: смещение = (камера - старт) * параллакс,
            // поэтому фон всегда виден и лишь медленно уезжает.
            float x = cameraPosition.x * layer.Parallax + layer.Offset.x;
            float y = cameraPosition.y * layer.Parallax + layer.Offset.y;

            _layerTransforms[i].position = new Vector3(x, y, cameraPosition.z + depth + i * 0.01f);
        }
    }
}
