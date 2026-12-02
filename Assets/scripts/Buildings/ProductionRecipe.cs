using System.Text;

/// <summary>
/// Один цикл производства: входные ресурсы перерабатываются в выходные.
/// Это данные здания (BuildingData) и чистая логика — покрыта тестами без сцены.
/// </summary>
/// <remarks>
/// Раньше у всех производственных зданий <c>OutputResources</c> были пустыми,
/// поэтому цикл просто не запускался, и здание выглядело «неработающим».
/// Теперь расписание задаётся в ассетах <c>Assets/ScriptableObjects/BuildingData</c>.
/// </remarks>
[System.Serializable]
public class ProductionRecipe
{
    /// <summary>Что тратится за цикл (пусто — производство без входа).</summary>
    public ResourcePair[] Inputs;

    /// <summary>Что производится за цикл. Пусто — у здания нет производства.</summary>
    public ResourcePair[] Outputs;

    /// <summary>Длительность цикла в секундах.</summary>
    public float CycleSeconds = 5f;

    /// <summary>Есть ли у рецепта выход (иначе здание не производит).</summary>
    public bool HasOutput => Outputs != null && Outputs.Length > 0;

    /// <summary>
    /// Создаёт рецепт с заданными значениями. Нужен генератору ассетов и тестам.
    /// </summary>
    public static ProductionRecipe Create(ResourcePair[] inputs, ResourcePair[] outputs, float cycleSeconds)
    {
        return new ProductionRecipe
        {
            Inputs = inputs,
            Outputs = outputs,
            CycleSeconds = cycleSeconds > 0f ? cycleSeconds : 5f,
        };
    }

    /// <summary>Человекочитаемая подпись рецепта для UI: «Rock 2 -> Minerals 3 каждые 5 с».</summary>
    public string Describe()
    {
        if (!HasOutput) return "Нет производства";

        return $"{Format(Inputs)} -> {Format(Outputs)} каждые {CycleSeconds:0.#} с";
    }

    private static string Format(ResourcePair[] resources)
    {
        if (resources == null || resources.Length == 0) return "—";

        var builder = new StringBuilder();
        for (int i = 0; i < resources.Length; i++)
        {
            ResourcePair pair = resources[i];
            if (i > 0) builder.Append(" + ");
            builder.Append(pair.Type).Append(' ').Append(pair.Amount);
        }

        return builder.ToString();
    }
}
