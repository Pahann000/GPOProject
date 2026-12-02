using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Запуск игровых подсистем сцены, которые не привязаны к префабам
/// (фон) — чтобы сцена оставалась простой и не зависела от ручной сборки.
/// </summary>
/// <remarks>
/// Компонент висит на <c>NetworkManager</c> в SampleScene. Если объект
/// <c>Background</c> в сцене потерялся (например, после пересборки), он
/// создаётся здесь заново.
/// </remarks>
public class SceneBootstrap : MonoBehaviour
{
    private void Awake()
    {
        // Фон не должен создаваться в пустых сценах (меню, настройки).
        if (SceneManager.GetActiveScene().name != "SampleScene") return;

        ParallaxBackground.EnsureInScene();
    }
}
