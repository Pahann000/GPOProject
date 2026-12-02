using System.Collections;
using UnityEngine;

/// <summary>
/// Электростанция: производит энергию из минералов и льда.
/// </summary>
/// <remarks>
/// Рецепт задаётся в ассете PowerPlantData. Раньше на входе и на выходе были
/// одни и те же минералы (2 → 5), то есть ресурс создавался из ничего.
/// </remarks>
public class PowerPlant : ProductionBuilding
{
    protected override IEnumerator ProductionAnimation()
    {
        if (productionAnimator != null) productionAnimator.SetTrigger("EnergySurge");

        yield return new WaitForSeconds(0.5f);
    }
}
