using UnityEngine;

/// <summary>
/// Здание-бонус: расширяет лимит хранения выбранного ресурса у владельца.
/// </summary>
/// <remarks>
/// Как и StorageBuilding, бонус применяется и на сервере (в <see cref="ResourceSystem"/>),
/// и на клиенте (в <c>Player.Resources</c>), иначе HUD показывал бы старый лимит.
/// </remarks>
public class ExtendsBuilding : Building
{
    private ExtendsBuildingData ExtendsData => _data as ExtendsBuildingData;

    /// <summary>Bонус применён на этом пире.</summary>
    public bool IsApplied { get; private set; }

    public override string WorkLabel
    {
        get
        {
            ExtendsBuildingData data = ExtendsData;
            return data != null ? $"+{data.BonusValue} к складу {data.StoredResource}" : "Склад: не настроено";
        }
    }

    public override bool IsWorking => IsApplied && CanOperate;

    public override string IdleReason => IsApplied ? string.Empty : "Ждёт регистрации владельца";

    public override void Update()
    {
        base.Update();

        if (IsApplied || !CanApply()) return;

        if (isServer)
        {
            ResolveEconomy().IncreaseStorage(Owner, new ResourcePair(ExtendsData.StoredResource, ExtendsData.BonusValue));
        }
        else
        {
            Player local = LocalOwner();
            if (local == null) return;

            local.Resources.SetStorageLimit(ExtendsData.StoredResource,
                local.Resources.GetStorageLimit(ExtendsData.StoredResource) + ExtendsData.BonusValue);
        }

        IsApplied = true;
        Debug.Log($"[ExtendsBuilding] {name}: лимит {ExtendsData.StoredResource} увеличен на {ExtendsData.BonusValue}.");
    }

    protected override void DestroyBuilding()
    {
        if (!isServer) return;

        if (IsApplied && CanApply())
        {
            ResolveEconomy().DecreaseStorage(Owner, new ResourcePair(ExtendsData.StoredResource, ExtendsData.BonusValue));
        }

        IsApplied = false;
        base.DestroyBuilding();
    }

    /// <summary>Данные, владелец и экономика на месте.</summary>
    private bool CanApply()
    {
        return ExtendsData != null
            && ExtendsData.BonusValue > 0
            && Owner != null
            && (isServer ? ResolveEconomy() != null : LocalOwner() != null);
    }

    private static Player LocalOwner()
    {
        GameKernel kernel = GameKernel.Instance;
        if (kernel == null || !kernel.TryGetSystem(out UISystem ui)) return null;

        return ui.LocalPlayer;
    }
}
