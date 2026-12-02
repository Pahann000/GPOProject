using UnityEngine;

/// <summary>
/// Описание здания: название, иконка, цена, прочность, размер, рецепт производства.
/// </summary>
/// <remarks>
/// Все «работающие» здания задают производство здесь, а не в коде класса:
/// раньше Mine/Greenhouse/PowerPlant подставляли значения в Start(), а
/// BuildingData оставались пустыми, поэтому ни настройки, ни валидации не было.
/// </remarks>
[CreateAssetMenu(fileName = "NewBuilding", menuName = "Buildings/Building Data")]
public class BuildingData : ScriptableObject
{
    public string DisplayName;
    public Sprite Icon;

    [Tooltip("Что стоит постройка. Пусто — здание бесплатное.")]
    public ResourcePair[] ConstructionCost;

    [Tooltip("Тип здания: по нему BuilderSystem выбирает префаб из BuildingAtlas.")]
    public BuildingTypeNames BuildingTypeName;

    [Tooltip("Дополнительные условия размещения. Пусто — достаточно обычной проверки опоры и препятствий.")]
    public PlacementRule[] PlacementRules;

    public int MaxHealth;
    public int Width = 1;
    public int Height = 1;

    [Header("Производство")]
    [Tooltip("Цикл производства: вход, выход и длительность. Пустой выход — здание ничего не производит.")]
    public ProductionRecipe Production;

    /// <summary>Вход цикла (копия массива для UI и наследников; может быть пустым).</summary>
    public ResourcePair[] InputResources => Production != null ? Production.Inputs : null;

    /// <summary>Выход цикла (пустой — производства нет).</summary>
    public ResourcePair[] OutputResources => Production != null ? Production.Outputs : null;

    /// <summary>Есть ли у здания производство.</summary>
    public bool HasProduction => Production != null && Production.HasOutput;

    /// <summary>Длительность цикла производства в секундах.</summary>
    public float ProductionCycleSeconds => Production != null ? Mathf.Max(0.1f, Production.CycleSeconds) : 5f;

    /// <summary>
    /// Проверяет дополнительные правила размещения. Пустой или незаполненный
    /// список правил считается удовлетворённым: правило — это ограничение,
    /// а не обязательное условие постройки.
    /// </summary>
    /// <param name="position">Центр здания в мировых координатах.</param>
    public bool SatisfiesPlacementRules(Vector2 position)
    {
        if (PlacementRules == null || PlacementRules.Length == 0) return true;

        for (int i = 0; i < PlacementRules.Length; i++)
        {
            PlacementRule rule = PlacementRules[i];
            if (rule == null) continue;

            if (!rule.IsSatisfied(position)) return false;
        }

        return true;
    }

    /// <summary>
    /// Проверка конфигурации в редакторе: производственное здание без рецепта
    /// молча ничего не делает — лучше сказать об этом сразу.
    /// </summary>
    private void OnValidate()
    {
        if (BuildingTypeName is BuildingTypeNames.Mine or BuildingTypeNames.Greenhouse or BuildingTypeNames.PowerPlant)
        {
            if (Production == null || !Production.HasOutput)
            {
                Debug.LogWarning($"[BuildingData] {name}: производственное здание без Outputs — оно ничего не будет производить.", this);
            }
        }

        if (MaxHealth <= 0)
        {
            Debug.LogWarning($"[BuildingData] {name}: MaxHealth <= 0 — здание исчезнет от первого удара.", this);
        }
    }
}
