using UnityEngine;

/// <summary>
/// Данные хранилища: какой ресурс расширяется и на сколько.
/// </summary>
/// <remarks>
/// Раньше настройка склада лежала прямо в префабе (поле класса StorageBuilding),
/// из-за чего здание нельзя было настроить как данные рядом с остальными ассетами.
/// </remarks>
[CreateAssetMenu(menuName = "Buildings/Storage Building", fileName = "StorageBuildingData")]
public class StorageBuildingData : BuildingData
{
    [Tooltip("Лимит какого ресурса расширяется.")]
    public ResourceType StoredResource = ResourceType.Minerals;

    [Tooltip("На сколько увеличивается лимит хранения.")]
    public int StorageIncrease = 250;

    /// <summary>Настройки заданы (а не оставлены значениями по умолчанию).</summary>
    public bool HasStorageSettings => StorageIncrease > 0;
}
