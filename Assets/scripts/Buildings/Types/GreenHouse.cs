using System.Collections;
using UnityEngine;

/// <summary>
/// Теплица: перерабатывает лёд в пищу (<see cref="ResourceType.Root"/>).
/// </summary>
/// <remarks>
/// Рецепт задаётся в ассете GreenhouseData. Раньше значения были зашиты
/// в Start(), а данных в ассете не было.
/// </remarks>
public class Greenhouse : ProductionBuilding
{
    protected override IEnumerator ProductionAnimation()
    {
        if (productionAnimator != null) productionAnimator.SetTrigger("Harvest");

        yield return new WaitForSeconds(0.8f);
    }
}
