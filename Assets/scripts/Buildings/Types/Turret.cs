using UnityEngine;

/// <summary>
/// Оборонительное сооружение: ищет врагов в радиусе действия и атакует их.
/// Работает только на сервере — как и вся боевая логика.
/// </summary>
/// <remarks>
/// Турель не производит ресурсы, поэтому её «работа» — это оборона.
/// <see cref="IsWorking"/> показывает игроку, стреляет ли башня или почему молчит:
/// нет целей, здание горит/повреждено до руин.
/// </remarks>
public class Turret : Building
{
    [Header("Турель")]
    [Tooltip("Радиус обнаружения целей.")]
    [SerializeField] private float defenseRange = 6f;

    [Tooltip("Урон за одну атаку.")]
    [SerializeField] private int damage = 5;

    [Tooltip("Время между атаками в секундах.")]
    [SerializeField] private float attackCooldown = 1f;

    [Tooltip("Слои, на которых ищутся цели. Пусто = Default.")]
    [SerializeField] private LayerMask targetLayers;

    /// <summary>
    /// Юниты и препятствия лежат на Default — это маска по умолчанию.
    /// Вычисляется лениво: LayerMask.GetMask нельзя вызывать из статического
    /// инициализатора MonoBehaviour (Unity бросает UnityException).
    /// </summary>
    private static int _defaultTargetMask = -1;

    private static int DefaultTargetMask
    {
        get
        {
            if (_defaultTargetMask < 0)
            {
                _defaultTargetMask = LayerMask.GetMask("Default");
            }

            return _defaultTargetMask;
        }
    }

    private readonly System.Collections.Generic.List<Collider2D> _overlapResults = new System.Collections.Generic.List<Collider2D>();
    private ContactFilter2D _targetFilter;
    private float _lastAttackTime;
    private Unit _currentTarget;

    /// <summary>Радиус действия (для UI).</summary>
    public float DefenseRange => defenseRange;

    /// <summary>Есть цель в радиусе.</summary>
    public bool HasTarget => _currentTarget != null && _currentTarget.CurrentHealth > 0;

    public override string WorkLabel => $"Оборона: радиус {defenseRange}, урон {damage}";

    public override bool IsWorking => CanOperate && HasTarget;

    public override string IdleReason
    {
        get
        {
            if (IsOnFire) return "Пожар";
            if (!CanOperate) return "Повреждено, нужен ремонт";

            return HasTarget ? string.Empty : "Целей нет";
        }
    }

    protected override void Start()
    {
        base.Start();

        _targetFilter = new ContactFilter2D();
        _targetFilter.SetLayerMask(targetLayers.value != 0 ? targetLayers : DefaultTargetMask);
        _targetFilter.useTriggers = false;
    }

    /// <summary>
    /// Обновляет состояние турели каждый кадр.
    /// Если турель функционирует (<see cref="Building.State"/> == <see cref="BuildingState.Operational"/>),
    /// ищет цели и атакует их при соблюдении условий.
    /// </summary>
    public override void Update()
    {
        if (!isServer) return;

        // Производство базового класса, если оно есть у данных здания.
        base.Update();

        if (!CanOperate) return;

        if (!HasValidTarget())
        {
            _currentTarget = FindTarget();
        }

        if (_currentTarget == null) return;
        if (Time.time - _lastAttackTime < attackCooldown) return;

        Attack(_currentTarget);
        _lastAttackTime = Time.time;
    }

    private bool HasValidTarget()
    {
        if (_currentTarget == null) return false;
        if (_currentTarget.CurrentHealth <= 0) return false;

        return Vector2.Distance(transform.position, _currentTarget.transform.position) <= defenseRange;
    }

    /// <summary>
    /// Поиск ближайшего врага в радиусе действия турели (<see cref="defenseRange"/>).
    /// </summary>
    /// <remarks>
    /// Свои юниты целью не становятся. Буфер коллайдеров переиспользуется,
    /// чтобы не аллоцировать массив каждый кадр.
    /// </remarks>
    private Unit FindTarget()
    {
        int count = Physics2D.OverlapCircle(transform.position, defenseRange, _targetFilter, _overlapResults);

        Unit best = null;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Unit candidate = _overlapResults[i].GetComponentInParent<Unit>();
            if (candidate == null) continue;
            if (candidate.CurrentHealth <= 0) continue;
            if (candidate.Owner != null && candidate.Owner == Owner) continue;

            float distance = Vector2.Distance(transform.position, candidate.transform.position);
            if (distance >= bestDistance) continue;

            best = candidate;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>
    /// Производит атаку текущей цели.
    /// </summary>
    private void Attack(Unit target)
    {
        target.TakeDamage(damage, Owner);
    }
}
