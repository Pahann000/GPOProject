using UnityEngine;

/// <summary>
/// Чистые правила спавна юнитов у базы фракции: где искать свободную клетку
/// на полу, сколько юнитов давать фракции на старте.
/// Вынесено из <see cref="WorldSystem"/> и <see cref="FactionSystem"/>, чтобы
/// покрыть тестами без сцены (раньше юниты марсиан не спавнились из-за того,
/// что точка их появления приходилась на стену пещеры).
/// </summary>
public static class UnitSpawnRules
{
    /// <summary>Сколько юнитов получает фракция в начале игры (до жилых модулей).</summary>
    public const int StartingUnitsPerFaction = 3;

    /// <summary>
    /// Точка появления юнита на полу базы: идём от центра базы наружу
    /// (x0, x0-1, x0+1, x0-2, x0+2, ...) и берём первую свободную клетку с опорой.
    /// </summary>
    /// <param name="baseX">Колонка центра базы.</param>
    /// <param name="floorY">Уровень пола базы (воздух начинается с floorY).</param>
    /// <param name="searchRadius">На сколько колонок отходить от центра.</param>
    /// <param name="isFree">Свободна ли клетка (воздух + опора + не занята зданием/юнитом).</param>
    /// <param name="column">Найденная колонка.</param>
    /// <returns>Центр клетки появления или null, если места нет.</returns>
    public static Vector2? FindFloorSpawn(int baseX, int floorY, int searchRadius,
        System.Func<int, int, bool> isFree, out int column)
    {
        column = baseX;
        if (isFree == null) return null;

        for (int offset = 0; offset <= Mathf.Max(0, searchRadius); offset++)
        {
            if (isFree(baseX - offset, floorY))
            {
                column = baseX - offset;
                return new Vector2(column + 0.5f, floorY + 0.5f);
            }

            if (offset > 0 && isFree(baseX + offset, floorY))
            {
                column = baseX + offset;
                return new Vector2(column + 0.5f, floorY + 0.5f);
            }
        }

        return null;
    }

    /// <summary>
    /// Сколько юнитов можно всего иметь при заданном пределе населения.
    /// Ограничение по пределу нужно, чтобы старт не давал больше, чем позволяет колония.
    /// </summary>
    public static int ClampToPopulationLimit(int requested, int populationLimit)
    {
        if (requested < 0) requested = 0;
        if (populationLimit < 0) populationLimit = 0;

        return Mathf.Min(requested, populationLimit);
    }
}
