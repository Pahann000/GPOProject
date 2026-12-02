using Mirror;
using UnityEngine;

/// <summary>
/// Событие произошло. Поднимается сервером на локальной шине: на него подписаны
/// синхронизация уведомлений, звук и аналитика.
/// </summary>
public struct IncidentTriggeredEvent : IGameEvent
{
    public GameIncident Incident;
    public string Message;

    /// <summary>
    /// Кому адресовано событие (владелец сгоревшего здания). null — все игроки.
    /// Плашку должен видеть только тот, у кого случилось событие.
    /// </summary>
    public Player Owner;

    public IncidentTriggeredEvent(GameIncident incident, string message, Player owner = null)
    {
        Incident = incident;
        Message = message;
        Owner = owner;
    }
}

/// <summary>
/// Здание загорелось. Отдельное событие нужно для эффектов и звука, у которых
/// нет доступа к <see cref="Building"/>.
/// </summary>
public struct BuildingFireStartedEvent : IGameEvent
{
    public Building Building;
    public Player Owner;

    public BuildingFireStartedEvent(Building building, Player owner)
    {
        Building = building;
        Owner = owner;
    }
}

/// <summary>
/// Пересылает клиентам сообщение о случайном событии: сервер решает, клиент
/// только показывает плашку.
/// </summary>
/// <remarks>
/// Адресация: если у события есть владелец (например, хозяин горящего здания),
/// плашку получает только он; события без владельца (катаклизм для колонии)
/// показываются всем. Раньше <c>ClientRpc</c> показывал пожар всем игрокам.
/// </remarks>
public class IncidentSync : NetworkBehaviour, IGameSystem
{
    public string SystemName => "Incident Sync";
    public bool IsActive { get; set; } = true;

    private GameKernel _kernel;

    private void Start()
    {
        if (GameKernel.Instance == null)
        {
            Debug.LogError($"[{SystemName}] GameKernel не найден!");
            return;
        }

        GameKernel.Instance.RegisterSystem(this);
    }

    public void Initialize(GameKernel kernel)
    {
        _kernel = kernel;
        _kernel.EventBus.Subscribe<IncidentTriggeredEvent>(OnIncidentTriggered);
    }

    public void Shutdown()
    {
        if (_kernel != null) _kernel.EventBus.Unsubscribe<IncidentTriggeredEvent>(OnIncidentTriggered);
    }

    public void Tick(float deltaTime) { }

    public void FixedTick(float fixedDeltaTime) { }

    private void OnIncidentTriggered(IncidentTriggeredEvent evt)
    {
        if (!isServer) return;
        if (evt.Incident == null) return;

        string title = evt.Incident.DisplayName;
        string message = string.IsNullOrEmpty(evt.Message) ? title : evt.Message;

        if (evt.Owner == null)
        {
            // Событие без конкретного хозяина — показываем всем.
            RpcShowIncident(title, message);
            return;
        }

        NetworkIdentity identity = evt.Owner.GetComponent<NetworkIdentity>();
        NetworkConnectionToClient connection = identity != null ? identity.connectionToClient : null;

        if (connection == null)
        {
            // У хоста connectionToClient == null: владелец и есть сервер.
            if (evt.Owner.isLocalPlayer) ShowLocally(title, message);
            return;
        }

        TargetShowIncident(connection, title, message);
    }

    /// <summary>Плашка только одному игроку — хозяину события.</summary>
    [TargetRpc]
    private void TargetShowIncident(NetworkConnectionToClient target, string title, string message)
    {
        ShowLocally(title, message);
    }

    /// <summary>Плашка всем клиентам (событие без конкретного владельца).</summary>
    [ClientRpc]
    private void RpcShowIncident(string title, string message)
    {
        ShowLocally(title, message);
    }

    private void ShowLocally(string title, string message)
    {
        ResolveManager()?.ShowNotification(title, message);
    }

    private UIManager ResolveManager()
    {
        GameKernel kernel = _kernel != null ? _kernel : GameKernel.Instance;
        if (kernel == null || !kernel.TryGetSystem(out UISystem ui)) return null;

        return ui.Manager;
    }
}
