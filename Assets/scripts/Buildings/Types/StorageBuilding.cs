using UnityEngine;

/// <summary>
/// Здание-хранилище: увеличивает вместимость указанного ресурса, пока существует,
/// и возвращает лимит обратно при уничтожении.
/// </summary>
/// <remarks>
/// Улучшение лимита применяется и на сервере (через <see cref="ResourceSystem"/>),
/// и на клиенте (через <c>Player.Resources</c>): иначе панель ресурсов показывала бы
/// старый лимит. Раньше лимит только уменьшался, поэтому хранилище работало «в минус».
/// </remarks>
public class StorageBuilding : Building
{
    [Header("Склад")]
    [Tooltip("Тип ресурса, который хранит это здание.")]
    public ResourceType StoredResource;

    [Tooltip("На сколько увеличивается лимит хранения.")]
    public int StorageIncrease = 250;

    /// <summary>Применён ли бонус на этом пире.</summary>
    public bool IsApplied { get; private set; }

    public override string WorkLabel => $"+{StorageIncrease} к складу {StoredResource}";

    public override bool IsWorking => IsApplied && CanOperate;

    public override string IdleReason
    {
        get
        {
            if (_noData) return "В данных здания нет StoredResource и StorageIncrease";

            return IsApplied ? string.Empty : "Ждёт владельца";
        }
    }

    private bool _noData;

    protected override void Start()
    {
        // Данные склада лежат в самом классе («StoredResource», «StorageIncrease»),
        // поэтому их берём из данных здания, если в классе значение не задано.
        StorageBuildingData data = _data as StorageBuildingData;
        if (data != null)
        {
            if (!data.HasStorageSettings)
            {
                _noData = true;
            }
            else
            {
                StoredResource = data.StoredResource;
                StorageIncrease = data.StorageIncrease;
            }
        }

        base.Start();
    }

    public override void Update()
    {
        base.Update();

        if (IsApplied || StorageIncrease <= 0) return;

        if (isServer)
        {
            if (ResolveEconomy() == null || Owner == null) return;

            ResolveEconomy().IncreaseStorage(Owner, new ResourcePair(StoredResource, StorageIncrease));
            IsApplied = true;
        }
        else
        {
            Player local = LocalOwner();
            if (local == null) return;

            local.Resources.SetStorageLimit(StoredResource,
                local.Resources.GetStorageLimit(StoredResource) + StorageIncrease);
            IsApplied = true;
        }
    }

    private static Player LocalOwner()
    {
        GameKernel kernel = GameKernel.Instance;
        if (kernel == null || !kernel.TryGetSystem(out UISystem ui)) return null;

        return ui.LocalPlayer;
    }

    protected override void DestroyBuilding()
    {
        if (!isServer) return;

        if (IsApplied && Owner != null && Economy != null)
        {
            ResolveEconomy().DecreaseStorage(Owner, new ResourcePair(StoredResource, StorageIncrease));
        }

        IsApplied = false;
        base.DestroyBuilding();
    }
}
