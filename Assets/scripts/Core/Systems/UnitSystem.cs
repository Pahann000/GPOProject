using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Главный контроллер всех юнитов в игре.
/// Принимает задачи от игрока (через EventBus), держит их в очереди и раздаёт
/// свободным юнитам нужного типа.
/// </summary>
/// <remarks>
/// Очередь задач: кликнули по трём блокам — три задачи встали в очередь.
/// Первая уходит первому свободному шахтёру, вторая — второму, третья — третьему,
/// а следующая — тому, кто первым закончит. Раньше новая задача могла
/// перехватить уже занятого юнита (его статус ещё был Idle), и в итоге
/// выполнялась только последняя: предыдущие камни «терялись». Кроме того,
/// задача снималась, как только юнит на миг оказывался Idle между ударами.
/// </remarks>
public class UnitSystem : IGameSystem
{
    public string SystemName => "Unit System";
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Кандидат на выполнение задачи: тип, занятость и позиция.
    /// Отдельная структура нужна, чтобы выбор исполнителя был чистой логикой
    /// и покрывался тестами без сцены.
    /// </summary>
    public readonly struct UnitCandidate
    {
        public readonly UnitTypeName Type;
        public readonly UnitWork Work;
        public readonly Vector2 Position;

        public UnitCandidate(UnitTypeName type, UnitWork work, Vector2 position)
        {
            Type = type;
            Work = work;
            Position = position;
        }
    }

    private GameKernel _kernel;
    private Dictionary<Player, List<Unit>> _allUnitsDict = new Dictionary<Player, List<Unit>>();

    /// <summary>Очередь задач: клики игрока выполняются по порядку.</summary>
    private readonly TaskQueue _queue = new TaskQueue();

    /// <summary>Переиспользуемые буферы: распределение идёт каждый кадр.</summary>
    private readonly List<Player> _ownersBuffer = new List<Player>(2);
    private readonly List<(Unit Unit, UnitTypeName Type, Vector2 Position)> _freeBuffer =
        new List<(Unit, UnitTypeName, Vector2)>(16);

    public int PendingTaskCount => _queue.PendingCount;
    public int ActiveTaskCount => _queue.ActiveCount;

    /// <summary>Очередь задач (для UI и отладки).</summary>
    public TaskQueue Queue => _queue;

    public void Initialize(GameKernel kernel)
    {
        _kernel = kernel;

        // Подписываемся на команды игрока через шину
        _kernel.EventBus.Subscribe<UnitCommandEvent>(OnUnitCommandReceived);

        Debug.Log($"[{SystemName}] Инициализирована.");
    }

    public void Tick(float deltaTime)
    {
        if (!IsActive) return;

        // Сначала освобождаем завершённые задачи, потом раздаём освободившимися юнитами новые.
        _queue.Prune();
        DistributeTasks();
    }

    public void FixedTick(float fixedDeltaTime) { }

    public void Shutdown()
    {
        _kernel.EventBus.Unsubscribe<UnitCommandEvent>(OnUnitCommandReceived);
        _allUnitsDict.Clear();
        _queue.Clear();
    }

    public void RegisterUnit(Unit unit)
    {
        if (unit == null || unit.Owner == null) return;

        var allUnits = GetOrCreateUnitList(unit.Owner);
        if (!allUnits.Contains(unit)) allUnits.Add(unit);
    }

    public void UnregisterUnit(Unit unit)
    {
        if (unit == null || unit.Owner == null) return;

        if (_allUnitsDict.TryGetValue(unit.Owner, out var allUnits) && allUnits != null)
        {
            allUnits.Remove(unit);
        }
    }

    public void RegisterPlayer(Player player)
    {
        if (player == null) return;

        GetOrCreateUnitList(player);
    }

    public void UnregisterPlayer(Player player)
    {
        if (player == null) return;

        _queue.ClearOwner(player);
        _allUnitsDict.Remove(player);
    }

    /// <summary>
    /// Ставит задачу в очередь. Исполнителя подберёт <see cref="DistributeTasks"/>
    /// в этом же кадре: свободный юнит нужного типа, первым в очереди.
    /// </summary>
    public void AddTask(Player owner, IDamagable target, UnitTypeName requiredUnitType)
    {
        if (owner == null || target == null) return;

        // Цель уже закреплена за юнитом или стоит в очереди — второй исполнитель
        // на тот же блок не нужен (раньше на один клик бежали все юниты).
        if (_queue.HasTaskForTarget(owner, target)) return;

        _queue.Enqueue(new Task(owner, target, requiredUnitType));
    }

    /// <summary>
    /// Выбирает ближайшего подходящего юнита: тип совпадает и юнит свободен.
    /// Чистая логика без сцены — покрыта тестами.
    /// </summary>
    /// <returns>Индекс кандидата или -1, если подходящих нет.</returns>
    public static int SelectNearestFreeUnit(IReadOnlyList<UnitCandidate> candidates, UnitTypeName requiredType, Vector2 targetPosition)
    {
        if (candidates == null) return -1;

        int bestIndex = -1;
        float bestSqrDistance = float.MaxValue;

        for (int i = 0; i < candidates.Count; i++)
        {
            UnitCandidate candidate = candidates[i];

            if (candidate.Work != UnitWork.Idle) continue;
            if (candidate.Type != requiredType) continue;

            float sqrDistance = (candidate.Position - targetPosition).sqrMagnitude;
            if (sqrDistance >= bestSqrDistance) continue;

            bestSqrDistance = sqrDistance;
            bestIndex = i;
        }

        return bestIndex;
    }

    /// <summary>
    /// Возвращает список юнитов игрока, создавая его при необходимости.
    /// Порядок «регистрация игрока → спавн юнита» не гарантирован,
    /// поэтому прямой индексатор бросал KeyNotFoundException.
    /// </summary>
    private List<Unit> GetOrCreateUnitList(Player owner)
    {
        if (_allUnitsDict.TryGetValue(owner, out var allUnits) && allUnits != null)
        {
            return allUnits;
        }

        allUnits = new List<Unit>();
        _allUnitsDict[owner] = allUnits;
        return allUnits;
    }

    /// <summary>
    /// Раздаёт задачи по порядку очереди: первая — первому свободному юниту
    /// нужного типа, вторая — следующему и так далее.
    /// </summary>
    private void DistributeTasks()
    {
        if (_queue.PendingCount == 0) return;

        // Собираем владельцев задач в порядке очереди.
        _ownersBuffer.Clear();
        foreach (Task task in _queue.Pending)
        {
            if (task?.Owner != null && !_ownersBuffer.Contains(task.Owner)) _ownersBuffer.Add(task.Owner);
        }

        for (int i = 0; i < _ownersBuffer.Count; i++)
        {
            Player owner = _ownersBuffer[i];
            if (owner == null) continue;

            CollectFreeUnitsFor(owner);
            if (_freeBuffer.Count == 0) continue;

            _queue.Distribute(owner, _freeBuffer, (unit, task) =>
            {
                unit.SetTarget(task.Target);

                // Юнит сразу считается занятым: до первого Update он ещё Idle,
                // и иначе следующий клик мог бы отдать ему другую задачу.
                if (unit.CurrentUnitWork == UnitWork.Idle) unit.CurrentUnitWork = UnitWork.Moving;

                Debug.Log($"[{SystemName}] Задача {task.TargetLabel} отдана юниту {unit.name} "
                    + $"(в очереди осталось: {_queue.PendingCount}).");
            });
        }
    }

    /// <summary>Свободные юниты конкретного владельца в переиспользуемый буфер.</summary>
    private void CollectFreeUnitsFor(Player owner)
    {
        _freeBuffer.Clear();

        if (!_allUnitsDict.TryGetValue(owner, out var ownerUnits) || ownerUnits == null) return;

        for (int i = 0; i < ownerUnits.Count; i++)
        {
            Unit unit = ownerUnits[i];
            if (unit == null) continue;
            if (unit.CurrentUnitWork != UnitWork.Idle) continue;
            if (_queue.HasActiveTask(unit)) continue;

            _freeBuffer.Add((unit, unit.TypeName, unit.transform.position));
        }
    }

    private void OnUnitCommandReceived(UnitCommandEvent evt)
    {
        if (evt.Owner == null || evt.Target == null) return;

        if (!_allUnitsDict.TryGetValue(evt.Owner, out var allUnits) || allUnits == null)
        {
            Debug.LogWarning($"[{SystemName}] Приказ проигнорирован: игрок не зарегистрирован.");
            return;
        }

        // Кому по силам: блок добывает шахтёр, чужого юнита атакует солдат.
        UnitTypeName requiredType = evt.Target is Block ? UnitTypeName.Miner : UnitTypeName.Soldier;

        AddTask(evt.Owner, evt.Target, requiredType);

        Debug.Log($"[{SystemName}] Задача для {requiredType} на цель ({evt.Target.X},{evt.Target.Y}) "
            + $"поставлена в очередь (в очереди: {_queue.PendingCount}).");
    }
}
