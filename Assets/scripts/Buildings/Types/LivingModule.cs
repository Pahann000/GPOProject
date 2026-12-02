using UnityEngine;

/// <summary>
/// Жилой модуль: увеличивает лимит населения колонии.
/// </summary>
/// <remarks>
/// Лимит живёт в <see cref="ResourceSystem"/> (как и склады) и снимается при
/// уничтожении модуля. Раньше здесь был только TODO и общедоступное поле:
/// модуль ничего не делал.
/// </remarks>
public class LivingModule : Building
{
    [Header("Население")]
    [Tooltip("Сколько жителей помещается в модуле.")]
    public int PopulationIncrease = 5;

    private bool _applied;

    /// <summary>Сколько людей модуль дал владельцу (для UI).</summary>
    public int ProvidedPopulation => _applied ? PopulationIncrease : 0;

    public override string WorkLabel => PopulationIncrease > 0
        ? $"+{PopulationIncrease} к пределу населения"
        : "Население: нет эффекта";

    public override bool IsWorking => CanOperate && _applied;

    public override string IdleReason
    {
        get
        {
            if (IsOnFire) return "Пожар";
            if (!CanOperate) return "Повреждено, нужен ремонт";

            return _applied ? string.Empty : "Ждёт регистрации владельца";
        }
    }

    public override void Update()
    {
        base.Update();

        if (!isServer) return;

        // Уничтоженное здание вернуть бонус не может — оно уже удалено.
        if (!_applied) ApplyPopulationBonus();
    }

    private void ApplyPopulationBonus()
    {
        if (_applied || PopulationIncrease <= 0) return;
        if (ResolveEconomy() == null || Owner == null) return;

        ResolveEconomy().IncreasePopulationLimit(Owner, PopulationIncrease);
        _applied = true;

        Debug.Log($"[LivingModule] {name}: предел населения увеличен на {PopulationIncrease}.");
    }

    protected override void DestroyBuilding()
    {
        if (_applied && Economy != null && Owner != null)
        {
            ResolveEconomy().DecreasePopulationLimit(Owner, PopulationIncrease);
            _applied = false;
        }

        base.DestroyBuilding();
    }
}
