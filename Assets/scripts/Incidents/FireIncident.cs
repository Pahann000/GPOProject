using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Пожар в колонии: загорается одно случайное здание. Плашку получает только
/// владелец этого здания (событие адресное), а не все игроки.
/// </summary>
[CreateAssetMenu(menuName = "Incidents/Fire", fileName = "Fire")]
public class FireIncident : GameIncident
{
    [Header("Пожар")]
    public float MinBurnSeconds = 8f;
    public float MaxBurnSeconds = 20f;

    /// <summary>Где случился последний пожар — нужно для текста плашки.</summary>
    public string LastTargetName { get; private set; }

    /// <summary>Куда смотреть — для будущего авто-перехода камеры.</summary>
    public Vector3 LastTargetPosition { get; private set; }

    public override bool CanTrigger(GameKernel kernel)
    {
        return CollectCandidates().Count > 0;
    }

    public override void Execute(GameKernel kernel)
    {
        List<Building> candidates = CollectCandidates();
        if (candidates.Count == 0) return;

        Building target = candidates[Random.Range(0, candidates.Count)];
        target.StartFire(Random.Range(MinBurnSeconds, MaxBurnSeconds));

        // Владелец здания — адресат плашки: пожар показывает только ему.
        Owner = target.Owner;
        LastTargetName = target.Data != null ? target.Data.DisplayName : target.name;
        LastTargetPosition = target.transform.position;
    }

    public override string BuildMessage()
    {
        string what = string.IsNullOrEmpty(LastTargetName) ? "в колонии" : $"в здании «{LastTargetName}»";

        return $"Пожар {what}! Здание горит: потушите его (энергия) или отремонтируйте после.";
    }

    /// <summary>Здания, которые можно поджечь: не горящие и не разрушенные.</summary>
    private static List<Building> CollectCandidates()
    {
        var candidates = new List<Building>();
        Building[] buildings = FindBuildings();

        for (int i = 0; i < buildings.Length; i++)
        {
            Building building = buildings[i];
            if (building == null) continue;
            if (!building.CanOperate || building.IsOnFire) continue;

            candidates.Add(building);
        }

        return candidates;
    }
}
