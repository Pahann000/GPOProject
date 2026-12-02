using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Очередь задач юнитов: задачи выполняются по порядку, каждая — свободным
/// юнитом нужного типа, первым освободившимся.
/// </summary>
/// <remarks>
/// Правила:
/// <list type="bullet">
///   <item>кликнули по трём блокам — три задачи встали в очередь;</item>
///   <item>первая уходит первому свободному юниту нужного типа, вторая — второму;</item>
///   <item>освободившийся юнит берёт следующую задачу;</item>
///   <item>юнит держит свою задачу, пока цель не разрушена или он сам не исчез:
///   короткий «Idle» между ударами не означает «свободен».</item>
/// </list>
/// </remarks>
public class TaskQueue
{
    /// <summary>Задача ещё ждёт юнита.</summary>
    private readonly List<Task> _pending = new List<Task>();

    /// <summary>Задача уже у юнита.</summary>
    private readonly List<ActiveTask> _active = new List<ActiveTask>();

    /// <summary>Сколько задач ждёт исполнителя.</summary>
    public int PendingCount => _pending.Count;

    /// <summary>Сколько задач сейчас у юнитов.</summary>
    public int ActiveCount => _active.Count;

    /// <summary>Задачи в очереди (только чтение).</summary>
    public IReadOnlyList<Task> Pending => _pending;

    /// <summary>Задачи у юнитов (только чтение).</summary>
    public IReadOnlyList<ActiveTask> Active => _active;

    /// <summary>Поставить задачу в конец очереди.</summary>
    public void Enqueue(Task task)
    {
        if (task == null) return;
        _pending.Add(task);
    }

    /// <summary>
    /// Занята ли цель задачей этого владельца — в очереди ИЛИ у юнита.
    /// Пока один юнит идёт к блоку, повторный клик по этому же блоку не должен
    /// отправлять к нему второго юнита.
    /// </summary>
    public bool HasTaskForTarget(Player owner, IDamagable target)
    {
        if (target == null) return false;

        if (HasPendingTarget(owner, target)) return true;

        for (int i = 0; i < _active.Count; i++)
        {
            ActiveTask active = _active[i];
            if (active == null || active.Task == null) continue;
            if (owner != null && active.Task.Owner != owner) continue;
            if (!active.Task.IsTargetValid()) continue;

            if (SameTarget(active.Task.Target, target)) return true;
        }

        return false;
    }

    /// <summary>Уже стоит ли в очереди задача этого владельца на эту цель.</summary>
    public bool HasPendingTarget(Player owner, IDamagable target)
    {
        if (target == null) return false;

        for (int i = 0; i < _pending.Count; i++)
        {
            Task task = _pending[i];
            if (task == null) continue;
            if (owner != null && task.Owner != owner) continue;

            if (SameTarget(task.Target, target)) return true;
        }

        return false;
    }

    /// <summary>
    /// Сравнение целей: блоки — по координатам и типу (каждый GetBlockInfo создаёт
    /// новый объект Block), юниты и объекты — по ссылке.
    /// </summary>
    public static bool SameTarget(IDamagable a, IDamagable b)
    {
        if (a == null || b == null) return false;
        if (ReferenceEquals(a, b)) return true;

        if (a is Block blockA && b is Block blockB)
        {
            return blockA.X == blockB.X && blockA.Y == blockB.Y &&
                   blockA.tileData != null && blockB.tileData != null &&
                   blockA.tileData.Type == blockB.tileData.Type;
        }

        return false;
    }

    /// <summary>Убрать все задачи владельца (например, игрок вышел).</summary>
    public void ClearOwner(Player owner)
    {
        _pending.RemoveAll(t => t == null || t.Owner == owner);
        _active.RemoveAll(a => a == null || a.Task == null || a.Task.Owner == owner);
    }

    /// <summary>Очистить очередь целиком.</summary>
    public void Clear()
    {
        _pending.Clear();
        _active.Clear();
    }

    /// <summary>
    /// Раздаёт задачи из очереди свободным юнитам.
    /// </summary>
    /// <param name="owner">Чьи задачи раздаются.</param>
    /// <param name="freeUnits">Свободные юниты владельца с типом и позицией.</param>
    /// <param name="assign">Отдать задачу юниту (вызов SetTarget).</param>
    /// <returns>Сколько задач отдано.</returns>
    public int Distribute(Player owner,
        IReadOnlyList<(Unit Unit, UnitTypeName Type, Vector2 Position)> freeUnits,
        System.Action<Unit, Task> assign)
    {
        if (freeUnits == null || freeUnits.Count == 0) return 0;

        int assigned = 0;
        var busy = new HashSet<Unit>();

        for (int i = 0; i < _pending.Count; i++)
        {
            Task task = _pending[i];

            if (task == null)
            {
                _pending.RemoveAt(i);
                i--;
                continue;
            }

            // Очередь общая для владельцев: чужие задачи пропускаем без удаления.
            if (owner != null && task.Owner != owner) continue;

            if (!task.IsTargetValid())
            {
                _pending.RemoveAt(i);
                i--;
                continue;
            }

            Unit unit = FindFreeUnit(freeUnits, task.RequiredUnitType, busy);
            if (unit == null) break;   // свободных не осталось — остальное ждёт

            busy.Add(unit);
            assign?.Invoke(unit, task);

            _active.Add(new ActiveTask { Unit = unit, Task = task });
            _pending.RemoveAt(i);
            i--;

            assigned++;
        }

        return assigned;
    }

    /// <summary>
    /// Освобождает задачи, которые больше не нужны: юнит исчез или цель уже
    /// разрушена. Юнит в состоянии Idle НЕ освобождается — короткая пауза
    /// между состояниями не означает «свободен».
    /// </summary>
    public void Prune()
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            ActiveTask active = _active[i];

            bool unitGone = active == null || active.Unit == null;
            bool taskGone = active == null || active.Task == null;
            bool targetGone = !taskGone && !active.Task.IsTargetValid();

            if (unitGone || taskGone || targetGone)
            {
                _active.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Юнит, который реально свободен: не занят в этом проходе, статус Idle
    /// и на нём нет активной задачи.
    /// </summary>
    private Unit FindFreeUnit(IReadOnlyList<(Unit Unit, UnitTypeName Type, Vector2 Position)> units,
        UnitTypeName requiredType, HashSet<Unit> busy)
    {
        for (int i = 0; i < units.Count; i++)
        {
            Unit candidate = units[i].Unit;

            if (candidate == null || busy.Contains(candidate)) continue;
            if (units[i].Type != requiredType) continue;
            if (HasActiveTask(candidate)) continue;
            if (candidate.CurrentUnitWork != UnitWork.Idle) continue;

            return candidate;
        }

        return null;
    }

    /// <summary>Есть ли у юнита незавершённая задача.</summary>
    public bool HasActiveTask(Unit unit)
    {
        if (unit == null) return false;

        for (int i = 0; i < _active.Count; i++)
        {
            ActiveTask active = _active[i];
            if (active == null || active.Unit != unit) continue;
            if (active.Task != null && active.Task.IsTargetValid()) return true;
        }

        return false;
    }

    /// <summary>Задача, закреплённая за юнитом (или null).</summary>
    public Task GetActiveTask(Unit unit)
    {
        for (int i = 0; i < _active.Count; i++)
        {
            ActiveTask active = _active[i];
            if (active != null && active.Unit == unit) return active.Task;
        }

        return null;
    }
}
