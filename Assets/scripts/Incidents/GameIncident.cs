using UnityEngine;

/// <summary>
/// Случайное событие (инцидент) колонии: авария, пожар, метеорит.
/// Это ассет: текст, вес и параметры задаются в инспекторе, код пишет только «что делать».
/// </summary>
/// <remarks>
/// Все инциденты серверные: они меняют состояние игры, клиент только показывает
/// последствия (плашку и визуал). Система перебирает инциденты по весу,
/// поэтому новый инцидент = новый ассет, без правок <see cref="IncidentSystem"/>.
/// </remarks>
public abstract class GameIncident : ScriptableObject
{
    [Header("Идентификация")]
    public string IncidentID = "incident";
    public string DisplayName = "Событие";

    [TextArea]
    public string Description;

    [Header("Настройки")]
    [Tooltip("Вес: чем выше, тем чаще выпадает этот инцидент среди допустимых.")]
    public float Weight = 10f;

    /// <summary>
    /// Владелец события: кому показывать плашку и чьи объекты затронуты.
    /// null — событие общее для колонии (все игроки видят его).
    /// </summary>
    public Player Owner { get; protected set; }

    /// <summary>Текст плашки для игрока.</summary>
    public virtual string BuildMessage() => $"{DisplayName}: {Description}";

    /// <summary>
    /// Может ли событие произойти сейчас (нет зданий — нет пожара; нет рабочих — нет аварии).
    /// </summary>
    public virtual bool CanTrigger(GameKernel kernel) => true;

    /// <summary>
    /// Выполнить событие. Только сервер: здесь меняют состояние игры, а клиенты
    /// получают результат через SyncVar/RPC.
    /// </summary>
    public abstract void Execute(GameKernel kernel);

    /// <summary>Все здания в мире (сервер и клиент). Переиспользуемый буфер не нужен: событие редкое.</summary>
    protected static Building[] FindBuildings()
    {
        return UnityEngine.Object.FindObjectsByType<Building>(UnityEngine.FindObjectsSortMode.None);
    }
}
