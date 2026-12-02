using UnityEngine;

/// <summary>
/// Главное здание фракции: приносит владельцу пассивный доход и расширяет склады.
/// </summary>
/// <remarks>Доход считается таймером в Update, работа идёт с ResourceSystem на игрока.</remarks>
public class MainBuilding : Building
{
    private MainBuildingData MainData => _data as MainBuildingData;

    private float _incomeTimer;
    private bool _storageApplied;

    public override string WorkLabel
    {
        get
        {
            MainBuildingData data = MainData;
            if (data == null || data.IncomeResources == null || data.IncomeResources.Length == 0) return "Нет дохода";
            return $"Доход: {data.IncomeResources[0].Amount} {data.IncomeResources[0].Type} каждые {data.IncomeInterval:0.#} с";
        }
    }

    public override bool IsWorking => CanOperate && MainData != null && MainData.IncomeInterval > 0f;

    public override string IdleReason
    {
        get
        {
            if (IsOnFire) return "Пожар";
            if (!CanOperate) return "Повреждено, нужен ремонт";

            return MainData == null || MainData.IncomeInterval <= 0f ? "Доход не настроен" : string.Empty;
        }
    }

    /// <summary>
    /// Сколько выплат дохода причитается за прошедшее время.
    /// Чистая функция: при просадке кадров доход не теряется, а нулевой интервал
    /// не приводит к делению на ноль.
    /// </summary>
    public static int ComputeIncomePayouts(float elapsed, float interval)
    {
        if (interval <= 0f || elapsed <= 0f) return 0;

        return Mathf.Max(0, Mathf.FloorToInt(elapsed / interval));
    }

    public override void Update()
    {
        base.Update();

        // Ресурсы живут на сервере, поэтому доход и бонусы считает только он.
        if (!isServer) return;
        if (MainData == null) return;

        // Владелец назначается после спавна, поэтому бонус складов применяем при первой возможности.
        if (!_storageApplied) ApplyStorageBonus();

        // Горящее/разрушенное здание дохода не даёт (огонь уже обработан в base.Update).
        if (!CanOperate) return;
        if (MainData.IncomeInterval <= 0f || MainData.IncomeResources == null) return;

        _incomeTimer += Time.deltaTime;

        int payouts = ComputeIncomePayouts(_incomeTimer, MainData.IncomeInterval);
        if (payouts <= 0) return;

        if (ResolveEconomy() == null || Owner == null) return;

        _incomeTimer -= payouts * MainData.IncomeInterval;

        for (int i = 0; i < payouts; i++)
        {
            ResolveEconomy().AddResources(Owner, MainData.IncomeResources);
        }
    }

    /// <summary>Увеличивает лимиты складов владельца. Повторно не применяется.</summary>
    private void ApplyStorageBonus()
    {
        if (_storageApplied) return;
        if (MainData.InitialStorageCapacity <= 0)
        {
            _storageApplied = true;
            return;
        }

        if (ResolveEconomy() == null || Owner == null) return;

        ResolveEconomy().IncreaseAllStorage(Owner, MainData.InitialStorageCapacity);
        _storageApplied = true;

        Debug.Log($"[MainBuilding] {name}: лимиты складов увеличены на {MainData.InitialStorageCapacity}.");
    }

    protected override void DestroyBuilding()
    {
        // Бонус складов снимаем: иначе он остался бы у игрока навсегда.
        if (_storageApplied && MainData != null && MainData.InitialStorageCapacity > 0
            && Economy != null && Owner != null)
        {
            ResolveEconomy().DecreaseAllStorage(Owner, MainData.InitialStorageCapacity);
            _storageApplied = false;
        }

        base.DestroyBuilding();
    }
}
