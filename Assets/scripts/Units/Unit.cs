using Mirror;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Класс юнита, управляемого игроком.
/// Логика (state machine, путь, атака) выполняется только на сервере,
/// а здоровье синхронизируется клиентам.
/// </summary>
public class Unit : NetworkBehaviour, IDamagable, IChunkObserver
{
    /// <summary>Половина высоты коллайдера юнита (в префабе BoxCollider2D 1x1).</summary>
    private const float UnitHalfHeight = 0.5f;

    /// <summary>Запас луча проверки опоры, если в префабе значение не задано.</summary>
    private const float DefaultGroundCheckDistance = 0.15f;

    /// <summary>
    /// Маска опоры по умолчанию: коллайдеры чанков создаются без слоя, то есть на Default.
    /// </summary>
    /// <remarks>
    /// Значение вычисляется лениво: LayerMask.GetMask нельзя вызывать из статического
    /// инициализатора MonoBehaviour — Unity бросает UnityException и тип перестаёт
    /// инициализироваться (TypeInitializationException).
    /// </remarks>
    private static int _defaultGroundMask = -1;

    private static int DefaultGroundMask
    {
        get
        {
            if (_defaultGroundMask < 0)
            {
                _defaultGroundMask = LayerMask.GetMask("Default");
            }

            return _defaultGroundMask;
        }
    }

    private float _speed = 2f;
    private bool _isGrounded = true;

    /// <summary>
    /// На сколько блоков поднимается юнит. Максимум прыжка должен быть на 2 блока:
    /// ступенька в 1–2 блока — не препятствие (пол базы, уступы рельефа).
    /// Держим значение с запасом 2.2, чтобы коллайдер высотой 1 уверенно
    /// оказывался на высоте двух блоков, а не «целился» ровно в кромку.
    /// </summary>
    public const float MaxJumpBlocks = 2f;

    [Tooltip("Высота прыжка в блоках. По умолчанию 2.2 — юнит забирается на 2 блока.")]
    [SerializeField] private float jumpHeight = 2.2f;

    [Tooltip("Горизонтальная скорость в прыжке: от неё зависит ширина перепрыгиваемой ямы.")]
    [SerializeField] private float jumpHorizontalSpeed = 3.5f;

    [Tooltip("Пауза между прыжками, сек.")]
    [SerializeField] private float jumpCooldown = 0.6f;

    private float _jumpCooldownTimer;

    private IDamagable _target;
    private UnitWork _unitWork;
    private Rigidbody2D rb;

    /// <summary>Синхронизируемое здоровье.</summary>
    [SyncVar]
    private int _currentHealth;

    // State Machine для AI
    private UnitStateMachine _stateMachine;
    private bool _observerRegistered;

    /// <summary>Буфер и фильтр проверки опоры (не аллоцируются в FixedUpdate).</summary>
    private readonly List<RaycastHit2D> _groundHits = new List<RaycastHit2D>(4);
    private ContactFilter2D _groundFilter;

    [Header("Проверка опоры")]
    [Tooltip("Слои, на которых лежит земля. Пусто = Default.")]
    [SerializeField] private LayerMask groundMask;
    [Tooltip("Длина луча вниз от нижней грани коллайдера юнита.")]
    [SerializeField] private float groundCheckDistance = 0.15f;

    public UnitType unitType;
    public Player Owner;

    /// <summary>
    /// Фракция юнита. Назначается сервером до спавна: клиентам она нужна,
    /// чтобы нарисовать юнита спрайтами своей фракции (у людей и марсиан
    /// разные текстуры и анимация).
    /// </summary>
    [SyncVar(hook = nameof(OnFactionChanged))]
    private FactionType _faction = FactionType.None;

    /// <summary>
    /// Тип юнита для клиентов. Сам ассет <see cref="UnitType"/> не сериализуется
    /// в префабе, поэтому клиент без этого поля не знал, чей спрайт рисовать.
    /// </summary>
    [SyncVar(hook = nameof(OnTypeNameChanged))]
    private UnitTypeName _networkTypeName = UnitTypeName.Worker;

    /// <summary>
    /// Положение юнита по X.
    /// </summary>
    public int X => (int)transform.position.x;

    /// <summary>
    /// Положение юнита по Y.
    /// </summary>
    public int Y => (int)transform.position.y;

    /// <summary>
    /// Текущее здоровье юнита.
    /// </summary>
    public int CurrentHealth
    {
        get => _currentHealth;
        private set => _currentHealth = value;
    }

    public bool IsGrounded
    {
        get { return _isGrounded; }
    }

    /// <summary>
    /// Имя типа юнита: по нему задачи подбирают исполнителя (шахтёр, солдат, рабочий).
    /// Юнит без типа считается рабочим и на задачи шахтёра или солдата не претендует.
    /// На клиентах ассет <see cref="unitType"/> пуст, поэтому там используется
    /// значение, пришедшее по сети.
    /// </summary>
    public UnitTypeName TypeName => unitType != null ? unitType.UnitTypeName : _networkTypeName;

    /// <summary>Фракция юнита.</summary>
    public FactionType Faction => _faction;

    /// <summary>
    /// Скорость передвижения. Берётся из <see cref="UnitType"/>, если он задан:
    /// раньше MoveSpeed из ScriptableObject вообще не использовался.
    /// </summary>
    public float Speed => unitType != null && unitType.MoveSpeed > 0f ? unitType.MoveSpeed : _speed;

    public UnitStateMachine StateMachine
    {
        get
        {
            return _stateMachine;
        }
    }

    public IDamagable Target
    {
        get
        {
            return _target;
        }

        set
        {
            _target = value;
        }
    }

    /// <summary>
    /// Текущая работа юнита.
    /// </summary>
    public UnitWork CurrentUnitWork
    {
        get
        {
            return _unitWork;
        }
        set
        {
            _unitWork = value;
        }
    }

    private void Start()
    {
        if (rb == null) rb = GetComponent<Rigidbody2D>();

        // Динамическое тело — единственный источник позиции юнита: её синхронизирует
        // NetworkRigidbodyReliable2D. Второй NetworkTransform (он раньше висел в
        // префабе) дублировал позицию, и клиенты видели рывки и телепорты.
        DisableDuplicateNetworkTransforms();

        // Фильтр опоры: в проекте включён Queries Start In Colliders, поэтому луч
        // начинается в центре юнита, а попадание в собственный коллайдер отбрасывается.
        _groundFilter = new ContactFilter2D();
        _groundFilter.SetLayerMask(groundMask.value != 0 ? groundMask : DefaultGroundMask);
        _groundFilter.useTriggers = false;

        // Инициализация State Machine
        _stateMachine = new UnitStateMachine(this);

        if (isServer)
        {
            // Раньше здоровье никогда не задавалось из UnitType, поэтому юнит
            // начинал с 0 HP и умирал от первого удара. Теперь к нему применяется
            // бонус здоровья от изученных исследований владельца.
            int baseHealth = unitType != null ? unitType.Health : 1;
            CurrentHealth = Mathf.Max(1, Mathf.RoundToInt(baseHealth * HealthMultiplier));

            if (GameKernel.Instance != null && GameKernel.Instance.TryGetSystem(out UnitSystem unitSystem))
            {
                unitSystem.RegisterUnit(this);
            }
        }

        TryRegisterObserver();

        if (isClient) ApplyFactionVisuals();
    }

    /// <summary>
    /// Гасит лишние компоненты, пишущие позицию: у юнита с Rigidbody2D позицию
    /// должен вести только NetworkRigidbody2D. Компоненты не удаляются (удалять
    /// компоненты сетевого объекта из сети рискованно), а отключаются — это
    /// страховка на случай, если дубль снова добавят в префаб.
    /// </summary>
    private void DisableDuplicateNetworkTransforms()
    {
        foreach (Mirror.NetworkTransformBase transformSync in GetComponents<Mirror.NetworkTransformBase>())
        {
            // NetworkRigidbody2D наследует NetworkTransformReliable и является
            // «правильным» компонентом для динамического тела — его не трогаем.
            // Тип проверяем по имени: классы Mirror.Components (NetworkTransform*,
            // NetworkRigidbody*) живут в отдельной сборке, которая игре не подключена.
            string typeName = transformSync.GetType().Name;
            if (!typeName.StartsWith("NetworkTransform")) continue;

            Debug.LogWarning($"[Unit] {name}: у юнита два компонента синхронизации позиции — {typeName} отключён, " +
                             "позицию ведёт NetworkRigidbodyReliable2D.");
            transformSync.enabled = false;
        }
    }

    /// <summary>
    /// Множитель здоровья от изученных исследований владельца.
    /// На клиенте и без <see cref="ResearchSystem"/> равен 1.
    /// </summary>
    public float HealthMultiplier
    {
        get
        {
            ResearchSystem research = GetResearchSystem();
            if (research == null || Owner == null) return 1f;

            return research.GetUnitHealthMultiplier(Owner);
        }
    }

    /// <summary>
    /// Множитель урона от изученных исследований владельца.
    /// </summary>
    public float DamageMultiplier
    {
        get
        {
            ResearchSystem research = GetResearchSystem();
            if (research == null || Owner == null) return 1f;

            return research.GetUnitDamageMultiplier(Owner);
        }
    }

    /// <summary>
    /// Серверная система исследований. На клиенте её нет — возвращается null.
    /// </summary>
    private static ResearchSystem GetResearchSystem()
    {
        var kernel = GameKernel.Instance;
        if (kernel == null) return null;

        return kernel.TryGetSystem(out ResearchSystem research) ? research : null;
    }

    /// <summary>
    /// Назначает тип юнита. Вызывается только сервером (можно до Spawn);
    /// клиенты узнают тип из SyncVar.
    /// </summary>
    public void SetUnitTypeServer(UnitType type)
    {
        if (!NetworkServer.active) return;

        unitType = type;
        _networkTypeName = type != null ? type.UnitTypeName : UnitTypeName.Worker;

        ApplyFactionVisuals();
    }

    /// <summary>
    /// Назначает фракцию юнита. Вызывается только сервером и до
    /// <see cref="NetworkServer.Spawn"/>: у не заспавненного объекта isServer
    /// ещё false, поэтому проверяется <see cref="NetworkServer.active"/>.
    /// </summary>
    public void SetFactionServer(FactionType faction)
    {
        if (!NetworkServer.active) return;

        _faction = faction;

        ApplyFactionVisuals();
    }

    public override void OnStartClient()
    {
        base.OnStartClient();

        ApplyFactionVisuals();
    }

    private void OnFactionChanged(FactionType oldFaction, FactionType newFaction)
    {
        ApplyFactionVisuals();
    }

    private void OnTypeNameChanged(UnitTypeName oldType, UnitTypeName newType)
    {
        ApplyFactionVisuals();
    }

    /// <summary>
    /// Подставляет спрайты и анимацию фракции. Ничего не делает, пока фракция
    /// неизвестна: так префабный спрайт остаётся до назначения фракции.
    /// </summary>
    private void ApplyFactionVisuals()
    {
        if (_faction == FactionType.None) return;

        FactionDefinition definition = FactionAtlas.GetDefinition(_faction);
        if (definition == null) return;

        FactionVisuals.ApplyUnit(gameObject, definition, _networkTypeName);
    }

    private void OnDestroy()
    {
        var kernel = GameKernel.Instance;
        if (kernel == null) return;

        if (kernel.TryGetSystem(out UnitSystem unitSystem))
        {
            unitSystem.UnregisterUnit(this);
        }

        if (_observerRegistered && kernel.TryGetSystem(out WorldSystem worldSystem) &&
            worldSystem.WorldChunks != null)
        {
            worldSystem.WorldChunks.UnregisterObserver(this);
        }
    }

    /// <summary>
    /// Регистрирует юнита как наблюдателя чанков. Вызывается повторно из Update,
    /// пока не сработает: порядок Start у объектов недетерминирован, и раньше
    /// юнит мог молча не подписаться на генерацию чанков.
    /// </summary>
    private void TryRegisterObserver()
    {
        if (_observerRegistered) return;

        var kernel = GameKernel.Instance;
        if (kernel == null) return;

        if (!kernel.TryGetSystem(out WorldSystem worldSystem) || worldSystem.WorldChunks == null) return;

        worldSystem.WorldChunks.RegisterObserver(this);
        _observerRegistered = true;
    }

    private void Update()
    {
        // AI, путь и атака — серверная логика. На клиентах она только жгла CPU
        // и пыталась писать в состояние, которым владеет сервер.
        if (!isServer) return;

        if (_jumpCooldownTimer > 0f)
        {
            _jumpCooldownTimer -= Time.deltaTime;
        }

        TryRegisterObserver();

        // Обновляем State Machine
        _stateMachine?.Update();
    }

    private void FixedUpdate()
    {
        if (!isServer) return;

        // Луч идёт из центра коллайдера вниз на его половину плюс запас: так он
        // достаёт до опоры и не «промахивается» на самой границе коллайдера,
        // из-за чего IsGrounded почти всегда был false и прыжок не срабатывал.
        // Запас берём не меньше значения по умолчанию: в префабе юнита
        // groundCheckDistance выставлен в 0, и луч упирался ровно в границу.
        float checkDistance = groundCheckDistance > 0.01f ? groundCheckDistance : DefaultGroundCheckDistance;

        int hitCount = Physics2D.Raycast(transform.position, Vector2.down, _groundFilter, _groundHits,
            UnitHalfHeight + checkDistance);

        _isGrounded = false;

        for (int i = 0; i < hitCount; i++)
        {
            Collider2D hit = _groundHits[i].collider;
            if (hit == null || hit.gameObject == gameObject) continue;   // своё попадание не считаем

            _isGrounded = true;
            break;
        }

        // Страховка от падения сквозь мир: юнит мог появиться раньше коллайдеров
        // чанка или провалиться в выкопанную шахту. Возвращаем его на поверхностью.
        if (transform.position.y < FallRescueY)
        {
            RescueFromFall();
        }
    }

    /// <summary>Ниже этой высоты юнит считается упавшим за пределы мира.</summary>
    private const float FallRescueY = -2f;

    /// <summary>
    /// Возвращает юнита на ближайшую поверхность. Вызывается только сервером;
    /// позицию клиентам обновляет NetworkTransform.
    /// </summary>
    private void RescueFromFall()
    {
        var kernel = GameKernel.Instance;
        if (kernel == null || !kernel.TryGetSystem(out WorldSystem world) || world.WorldMap == null) return;

        Map map = world.WorldMap;
        int x = Mathf.Clamp(X, 0, map.Width - 1);

        float surfaceY;
        if (!map.TryGetSurfaceWorldY(x, out surfaceY))
        {
            // Колонка без твёрдых блоков: сразу на «потолок+1» координат колонки.
            surfaceY = UnitHalfHeight;
        }

        Debug.LogWarning($"[Unit] Юнит {name} упал ниже мира (y={transform.position.y:F2}): возвращаю на поверхность x={x}, y={surfaceY}.");

        Vector3 rescuePosition = new Vector3(x + 0.5f, surfaceY + UnitHalfHeight + 0.02f, transform.position.z);
        transform.position = rescuePosition;

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }

        // У зданий и базы покачивание анимирует FactionVisuals: после телепорта
        // надо пересчитать базовую позицию, иначе объект «отскочит» на старую.
        FactionVisuals visuals = GetComponent<FactionVisuals>();
        if (visuals != null) visuals.RebaseLocalPosition();
    }

    public void Jump(Vector2 direction)
    {
        if (rb == null || !CanJump) return;

        // Скорость прыжка считаем из желаемой высоты в блоках: при жёстко заданной
        // силе (было 4) высота выходила 0.82 блока, и юнит не мог перелезть
        // ступеньку в один блок — упирался в неё и стоял.
        float gravity = Mathf.Abs(Physics2D.gravity.y * rb.gravityScale);
        float jumpVelocity = gravity > 0f ? Mathf.Sqrt(2f * gravity * jumpHeight) : jumpHeight;

        // Горизонтальный импульс нужен для прыжка через яму: при ходьбе скорость
        // всего 1 блок/с, и без разгона юнит не перелетит провал.
        float horizontal = rb.linearVelocity.x;
        if (Mathf.Abs(direction.x) > 0.01f)
        {
            horizontal = Mathf.Sign(direction.x) * jumpHorizontalSpeed;
        }

        // Спящее тело проигнорировало бы прыжок так же, как движение.
        rb.WakeUp();

        rb.linearVelocity = new Vector2(horizontal, jumpVelocity);
        _isGrounded = false;
        _jumpCooldownTimer = jumpCooldown;
    }

    /// <summary>Готов ли юнит прыгнуть: он на земле и пауза между прыжками прошла.</summary>
    public bool CanJump => _isGrounded && _jumpCooldownTimer <= 0f;

    /// <summary>
    /// Правила перемещения для поиска пути, согласованные с физикой юнита:
    /// подъём берётся из высоты прыжка, ширина перепрыгиваемой ямы — из дальности
    /// прыжка (горизонтальная скорость умножается на время полёта).
    /// </summary>
    public GridPathfinder.MoveRules MoveRules
    {
        get
        {
            float gravity = Mathf.Abs(Physics2D.gravity.y);
            if (rb != null) gravity *= Mathf.Abs(rb.gravityScale);
            if (gravity <= 0f) gravity = 9.81f;

            float airTime = 2f * Mathf.Sqrt(2f * jumpHeight / gravity);   // вверх и вниз
            int maxGap = Mathf.Max(0, Mathf.FloorToInt(jumpHorizontalSpeed * airTime) - 1);

            // Прыжок — на 2 блока: поиск пути должен предлагать переходы вверх,
            // которые юнит реально выполняет (раньше maxStepUp считался из 1.25 и
            // ограничивал подъём одним блоком).
            int maxStepUp = Mathf.FloorToInt(MaxJumpBlocks);

            return new GridPathfinder.MoveRules(maxStepUp, 2, maxGap, 10, 8, 3, 35, 10);
        }
    }

    /// <summary>
    /// Задает горизонтальное направление движения (серверная логика).
    /// Движение идёт через Rigidbody2D
    /// </summary>
    public void SetMoveDirection(Vector2 direction)
    {
        if (rb == null) return;

        // WakeUp обязателен: Box2D не будит тело при присваивании скорости,
        // а уснувшее тело её игнорирует — юнит «полз» со скоростью 0.07 вместо 1.
        rb.WakeUp();

        rb.linearVelocity = new Vector2(direction.x * Speed * 2, rb.linearVelocity.y);
    }

    /// <summary>
    /// Останавливает горизонтальное движение, сохраняя вертикальную скорость
    /// (падение или прыжок продолжаются).
    /// </summary>
    public void StopMoving()
    {
        if (rb == null) return;

        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
    }

    /// <summary>
    /// Начать последовательность: движение -> атака
    /// </summary>
    public void SetTarget(IDamagable target)
    {
        if (!isServer) { return; }

        _stateMachine.SetTarget(target);
    }

    /// <summary>
    /// Наносит урон юниту. Значение урона уже итоговое — множители
    /// (солдат бьёт сильнее) считает атакующий в своём состоянии.
    /// </summary>
    /// <param name="amount"> Количество урона </param>
    /// <param name="Damager"> Игрок, нанёсший урон. </param>
    public void TakeDamage(int amount, Player Damager)
    {
        if (!isServer || amount <= 0) return;
        if (CurrentHealth <= 0) return;

        CurrentHealth = Mathf.Max(0, CurrentHealth - amount);

        if (CurrentHealth == 0)
        {
            _stateMachine?.Kill();
        }
    }
}
