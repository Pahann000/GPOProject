using UnityEngine;
using System.Collections;

/// <summary>
/// Производственное здание: цикл выпуска ресурсов с визуальными эффектами.
/// Сам цикл (таймер, списание входа, начисление выхода) живёт в <see cref="Building"/>
/// и берёт данные из <see cref="BuildingData.Production"/>.
/// </summary>
/// <remarks>
/// Раньше здесь были собственные поля inputResources/outputResources и наследники
/// (Mine, Greenhouse, PowerPlant) подставляли в них значения в Start(). Теперь
/// рецепт один и лежит в ассете — здание настраивается в инспекторе, а не в коде.
/// </remarks>
public class ProductionBuilding : Building
{
    [Header("Визуальные эффекты")]
    [SerializeField] protected ParticleSystem productionParticles;
    [SerializeField] protected Animator productionAnimator;

    /// <summary>Фактические входные ресурсы производства (для UI).</summary>
    public ResourcePair[] InputResources => ProductionInputs;

    /// <summary>Фактические выходные ресурсы производства (для UI).</summary>
    public ResourcePair[] OutputResources => ProductionOutputs;

    /// <summary>Рецепт производства из данных здания.</summary>
    public ProductionRecipe Recipe => Data != null ? Data.Production : null;

    /// <summary>Подпись работы: рецепт здания.</summary>
    public override string WorkLabel => Recipe != null && Recipe.HasOutput ? Recipe.Describe() : "Нет производства";

    /// <summary>Работает: есть рецепт, состояние позволяет и хватает входа.</summary>
    public override bool IsWorking => base.IsWorking && HasInputResourcesForUi();

    /// <summary>Почему стоит.</summary>
    public override string IdleReason
    {
        get
        {
            if (IsOnFire) return "Пожар";
            if (!CanOperate) return "Повреждено, нужен ремонт";
            if (Recipe == null || !Recipe.HasOutput) return "Производство не настроено";
            if (!HasInputResourcesForUi()) return "Не хватает ресурсов для входа";

            return string.Empty;
        }
    }

    protected override bool ProduceResources()
    {
        if (!base.ProduceResources()) return false;

        PlayProductionEffects();
        return true;
    }

    private void PlayProductionEffects()
    {
        if (productionParticles != null) productionParticles.Play();

        if (productionAnimator != null) StartCoroutine(ProductionAnimation());
    }

    protected virtual IEnumerator ProductionAnimation()
    {
        productionAnimator.SetBool("Producing", true);
        yield return new WaitForSeconds(1f);
        productionAnimator.SetBool("Producing", false);
    }

    /// <summary>Хватает ли входа. Клиент проверяет по своим ресурсам (для UI-статуса).</summary>
    private bool HasInputResourcesForUi()
    {
        ResourcePair[] inputs = ProductionInputs;
        if (inputs == null || inputs.Length == 0) return true;

        // На сервере правда в ResourceSystem; на клиенте — в локальной копии Player.Resources.
        Player owner = Owner != null ? Owner : LocalOwner();
        if (owner == null) return true;

        if (isServer && Economy != null) return Economy.HasResources(owner, inputs);

        return owner.Resources.HasResources(inputs);
    }

    private static Player LocalOwner()
    {
        GameKernel kernel = GameKernel.Instance;
        if (kernel == null || !kernel.TryGetSystem(out UISystem ui)) return null;

        return ui.LocalPlayer;
    }
}
