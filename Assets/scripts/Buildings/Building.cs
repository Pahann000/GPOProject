using UnityEngine;
using Mirror;

/// <summary>
/// Базовое здание: здоровье, состояние, производство ресурсов, пожар и визуальные эффекты.
/// Производство, урон и горение выполняются только на сервере, а здоровье,
/// состояние и флаг огня синхронизируются клиентам через SyncVar.
/// </summary>
public class Building : NetworkBehaviour
{
    [SerializeField] protected BuildingData _data;

    [SyncVar(hook = nameof(OnStateChanged))]
    private BuildingState _state = BuildingState.Operational;

    [SyncVar]
    private int _currentHealth;

    /// <summary>
    /// Фракция-владелец. Нужна клиентам, чтобы нарисовать здание текстурой своей
    /// фракции: у людей и марсиан разные спрайты зданий.
    /// </summary>
    [SyncVar(hook = nameof(OnFactionChanged))]
    private FactionType _faction = FactionType.None;

    /// <summary>
    /// Здание горит. Флаг — SyncVar, поэтому пожар виден и на сервере, и на всех
    /// клиентах: клиент только рисует огонь, урон считает сервер.
    /// </summary>
    [SyncVar(hook = nameof(OnFireChanged))]
    private bool _isOnFire;

    [SyncVar]
    private float _fireSecondsLeft;

    [Header("Визуальные эффекты")]
    [SerializeField] private GameObject selectionEffect;
    [SerializeField] private GameObject constructionEffect;


    [Header("Пожар")]
    [Tooltip("Урон в секунду, пока здание горит.")]
    [SerializeField] private float burnDamagePerSecond = 8f;

    /// <summary>Владелец здания. Назначается на сервере при постройке.</summary>
    public Player Owner;

    private IResourceProvider _resourceManager;
    private float _productionTimer;
    private bool _isProducing;
    private BuildingFireVisual _fireVisual;

    public BuildingData Data => _data;

    /// <summary>Фракция здания (копия у клиентов).</summary>
    public FactionType Faction => _faction;

    /// <summary>Тип здания — из данных префаба, одинаковый на всех пирах.</summary>
    public BuildingTypeNames TypeName => _data != null ? _data.BuildingTypeName : BuildingTypeNames.House;

    /// <summary>Текущее состояние здания (синхронизируется сервером).</summary>
    public BuildingState State
    {
        get => _state;
        protected set => _state = value;
    }

    /// <summary>Текущее здоровье здания (синхронизируется сервером).</summary>
    public int CurrentHealth
    {
        get => _currentHealth;
        private set => _currentHealth = value;
    }

    /// <summary>Здоровье не полное: здание можно ремонтировать.</summary>
    public bool CanBeRepaired => _data != null && CurrentHealth < _data.MaxHealth;

    /// <summary>Здание горит (синхронизируется).</summary>
    public bool IsOnFire => _isOnFire;

    /// <summary>Сколько секунд ещё гореть.</summary>
    public float FireSecondsLeft => _fireSecondsLeft;

    /// <summary>Длительность одного цикла производства — нужно панели выделения.</summary>
    public float ProductionCycleSeconds => _data != null ? _data.ProductionCycleSeconds : 5f;

    /// <summary>Прогресс текущего цикла производства (0..1) — для UI.</summary>
    public float ProductionProgress01 =>
        _isProducing ? Mathf.Clamp01(_productionTimer / ProductionCycleSeconds) : 0f;

    /// <summary>
    /// Здание может работать: целое или повреждённое, но не горящее и не разрушенное.
    /// Раньше State ни на что не влиял, и «сломанное» здание продолжало производить.
    /// </summary>
    public bool CanOperate => _state == BuildingState.Operational || _state == BuildingState.Damaged;

    /// <summary>
    /// Входные ресурсы цикла производства. Вынесено в свойство, чтобы наследники
    /// могли задать свой источник данных, не дублируя сам цикл производства.
    /// </summary>
    protected virtual ResourcePair[] ProductionInputs => _data != null ? _data.InputResources : null;

    /// <summary>Выходные ресурсы цикла производства.</summary>
    protected virtual ResourcePair[] ProductionOutputs => _data != null ? _data.OutputResources : null;

    /// <summary>
    /// Экономика для наследников (бонусы складов, пассивный доход).
    /// Может быть null, если система недоступна.
    /// </summary>
    protected ResourceSystem Economy { get; private set; }

    // ------------------------------------------------------------- подпись работы для UI

    /// <summary>Короткое описание работы здания для панели выделения.</summary>
    public virtual string WorkLabel => _data != null && _data.HasProduction ? _data.Production.Describe() : "Нет функции";

    /// <summary>Здание сейчас реально работает (производит, капает доход и т.п.).</summary>
    public virtual bool IsWorking => CanOperate && _isProducing;

    /// <summary>Причина простоя для UI (пусто — простоев нет).</summary>
    public virtual string IdleReason
    {
        get
        {
            if (_isOnFire) return "Пожар";
            if (!CanOperate) return "Повреждено, нужен ремонт";
            if (!_isProducing) return "Производство не настроено";
            return string.Empty;
        }
    }

    /// <summary>
    /// Настроено ли производство. Пустые выходные ресурсы — это «нет функции»,
    /// а не «производит, но медленно»: именно из-за пустых ассетов здания стояли.
    /// </summary>
    public static bool HasConfiguredProduction(BuildingData data)
    {
        return data != null && data.HasProduction;
    }

    // ------------------------------------------------------------- жизненный цикл

    protected virtual void Start()
    {
        if (_data == null)
        {
            Debug.LogError($"[Building] На префабе {name} не назначен BuildingData — здание не будет работать.");
            return;
        }

        if (isServer)
        {
            CurrentHealth = _data.MaxHealth;

            if (GameKernel.Instance != null && GameKernel.Instance.TryGetSystem(out ResourceSystem resourceSystem))
            {
                _resourceManager = resourceSystem;
                Economy = resourceSystem;
            }
            else
            {
                Debug.LogWarning($"[Building] ResourceSystem недоступен: производство {_data.DisplayName} отключено.");
            }

            StartProduction();
        }

        // Эффект постройки — чисто визуальный, на выделенном сервере он не нужен.
        if (isClient && constructionEffect != null)
        {
            GameObject effect = Instantiate(constructionEffect, transform.position, Quaternion.identity);
            Destroy(effect, 3f);
        }

        // Клиент может получить здание уже после того, как в Start пришла
        // фракция: применяем текстуру здесь же, чтобы не ждать хука.
        if (isClient) ApplyFactionVisuals();

        // Пожар мог начаться до того, как объект появился у клиента.
        if (isClient) UpdateFireVisual();
    }

    public virtual void Initialize(BuildingData data)
    {
        if (data == null) return;

        _data = data;
        CurrentHealth = data.MaxHealth;
        State = BuildingState.Operational;

        BoxCollider2D collider = GetComponent<BoxCollider2D>();
        if (collider != null)
        {
            collider.size = new Vector2(data.Width, data.Height);
        }
    }

    /// <summary>
    /// Назначает фракцию здания. Вызывается только сервером, причём до
    /// <see cref="NetworkServer.Spawn"/>: клиентам значение приходит в стартовом
    /// пакете. Проверка идёт по <see cref="NetworkServer.active"/>, а не по isServer:
    /// у ещё не заспавненного объекта isServer ещё false, и раньше присваивание
    /// молча игнорировалось (здание оставалось без фракции).
    /// </summary>
    public void SetFactionServer(FactionType faction)
    {
        if (!NetworkServer.active) return;

        _faction = faction;
    }

    public override void OnStartClient()
    {
        base.OnStartClient();

        ApplyFactionVisuals();
        MarkOccupiedCells(true);
    }

    public override void OnStartServer()
    {
        base.OnStartServer();

        // Клетку здания должен видеть и сервер, и клиент: поиск пути у каждого
        // пира строится по своему миру, но правило одно и то же.
        MarkOccupiedCells(true);
    }

    /// <summary>
    /// Клетки, которые занимает здание (центр — сам объект, размер — из данных).
    /// Нужны поиску пути: без них маршрут юнита идёт сквозь здание.
    /// </summary>
    public Vector2Int CellOrigin => new Vector2Int(
        Mathf.RoundToInt(transform.position.x - 0.5f),
        Mathf.RoundToInt(transform.position.y - 0.5f));

    private void MarkOccupiedCells(bool occupied)
    {
        WorldSystem world = ResolveWorldSystem();
        if (world == null) return;

        Vector2Int origin = CellOrigin;
        int width = _data != null ? Mathf.Max(1, _data.Width) : 1;
        int height = _data != null ? Mathf.Max(1, _data.Height) : 1;

        world.SetCellsOccupied(this, origin.x, origin.y, width, height, occupied);
    }

    private static WorldSystem ResolveWorldSystem()
    {
        GameKernel kernel = GameKernel.Instance;
        if (kernel == null) return null;

        return kernel.TryGetSystem(out WorldSystem world) ? world : null;
    }

    private void OnDestroy()
    {
        // Сетевой объект уничтожается и на сервере, и на клиенте: клетки
        // освобождаются в обоих местах одним и тем же вызовом.
        MarkOccupiedCells(false);
    }

    private void OnFactionChanged(FactionType oldFaction, FactionType newFaction)
    {
        ApplyFactionVisuals();
    }

    private void OnStateChanged(BuildingState oldState, BuildingState newState)
    {
        if (!isClient) return;

        // Повреждённое здание приглушаем, чтобы проблему было видно без панели.
        // Горящее оставляем в цвете фракции: огонь виден по пламени, а тёмная
        // подсветка делала здание чёрным и нечитаемым.
        Color tint = newState == BuildingState.Damaged
            ? new Color(0.75f, 0.72f, 0.68f)
            : Color.white;

        SpriteRenderer renderer = GetComponent<SpriteRenderer>();
        if (renderer != null && _faction == FactionType.None)
        {
            // Фракция ещё не пришла — цвет задаём сами, FactionVisuals не активен.
            renderer.color = tint;
        }

        FactionVisuals visuals = GetComponent<FactionVisuals>();
        if (visuals != null) visuals.SetTint(_faction == FactionType.None ? Color.white : tint);

        UpdateFireVisual();
    }

    /// <summary>
    /// Подставляет текстуру здания выбранной фракции.
    /// </summary>
    private void ApplyFactionVisuals()
    {
        if (_data == null) return;

        FactionAtlas atlas = FactionAtlas.Cached;
        if (atlas == null) return;

        FactionVisuals.ApplyBuilding(gameObject, atlas.Get(_faction), _data.BuildingTypeName);
    }

    // ------------------------------------------------------------- производство

    public virtual void Update()
    {
        // Производство и пожар — серверные механики.
        if (!isServer) return;

        // Горящее здание не производит и не получает дохода — только горит.
        // Когда пожар потушен, цикл производства начинается заново с нуля.
        if (_isOnFire)
        {
            TickFire(Time.deltaTime);

            // Потушили (Temp: ExtinguishFire меняет State) — сбрасываем таймер.
            if (!_isOnFire) _productionTimer = 0f;
            return;
        }

        if (!_isProducing) return;

        // Состояние теперь реально влияет на работу: повреждённое — работает,
        // руины — нет.
        if (!CanOperate)
        {
            _productionTimer = 0f;
            return;
        }

        _productionTimer += Time.deltaTime;
        if (_productionTimer < ProductionCycleSeconds) return;

        _productionTimer = 0f;

        if (HasInputResources())
        {
            ProduceResources();
        }
    }

    private void StartProduction()
    {
        ResourcePair[] outputs = ProductionOutputs;
        if (outputs == null || outputs.Length == 0)
        {
            // Пустые выходные ресурсы — это ошибка данных, а не штатное состояние:
            // раньше здание молча стояло вообще без единого лога.
            Debug.LogWarning($"[Building] {_data.DisplayName}: в BuildingData не задан Production (Outputs) — здание ничего не производит.");
            _isProducing = false;
            return;
        }

        _isProducing = true;
        Debug.Log($"[Building] {_data.DisplayName}: запущено производство ({_data.Production.Describe()})");
    }

    private bool HasInputResources()
    {
        ResourcePair[] inputs = ProductionInputs;

        // Если входных ресурсов нет, производство ничего не тратит.
        if (inputs == null || inputs.Length == 0) return true;
        if (_resourceManager == null || Owner == null) return false;

        return _resourceManager.HasResources(Owner, inputs);
    }

    /// <summary>
    /// Один цикл производства. Наследники могут переопределить метод,
    /// чтобы добавить визуальные эффекты, вызвав base.ProduceResources().
    /// </summary>
    /// <returns>True, если цикл действительно произвёл ресурсы.</returns>
    protected virtual bool ProduceResources()
    {
        ResourcePair[] inputs = ProductionInputs;
        ResourcePair[] outputs = ProductionOutputs;

        if (inputs != null && inputs.Length > 0)
        {
            if (_resourceManager == null || Owner == null) return false;

            if (!_resourceManager.TrySpendResources(Owner, inputs))
            {
                Debug.Log($"[Building] {_data.DisplayName}: недостаточно ресурсов для производства");
                return false;
            }
        }

        if (outputs == null || outputs.Length == 0) return false;

        // Изученные технологии увеличивают выход производства владельца.
        _resourceManager?.AddResources(Owner, ScaleResources(outputs, ProductionMultiplier));
        return true;
    }

    /// <summary>
    /// Множитель производства с учётом изученных исследований владельца.
    /// На клиенте и без <see cref="ResearchSystem"/> равен 1.
    /// </summary>
    protected float ProductionMultiplier
    {
        get
        {
            if (!isServer || Owner == null) return 1f;

            var kernel = GameKernel.Instance;
            if (kernel == null || !kernel.TryGetSystem(out ResearchSystem research)) return 1f;

            return research.GetProductionMultiplier(Owner);
        }
    }

    /// <summary>
    /// Умножает количество ресурсов на множитель (минимум 1 для ненулевых значений).
    /// Чистая функция — покрыта тестами.
    /// </summary>
    public static ResourcePair[] ScaleResources(ResourcePair[] resources, float multiplier)
    {
        if (resources == null || resources.Length == 0) return resources;
        if (multiplier <= 0f) multiplier = 0f;

        var scaled = new ResourcePair[resources.Length];

        for (int i = 0; i < resources.Length; i++)
        {
            ResourcePair source = resources[i];
            int amount = Mathf.RoundToInt(source.Amount * multiplier);

            // Ненулевой ресурс не должен обнуляться округлением, но нулевой
            // множитель (производство отключено) обязан давать ноль.
            if (amount <= 0 && source.Amount > 0 && multiplier > 0f) amount = 1;

            scaled[i] = new ResourcePair(source.Type, amount);
        }

        return scaled;
    }

    // ------------------------------------------------------------- урон и ремонт

    /// <summary>
    /// Наносит урон зданию. Выполняется только на сервере: клиент не может
    /// инициировать уничтожение и возврат ресурсов.
    /// </summary>
    public virtual void TakeDamage(int damage)
    {
        if (!isServer || damage <= 0) return;

        // Защита от повторного «уничтожения» в одном кадре.
        if (CurrentHealth <= 0) return;

        CurrentHealth = Mathf.Max(0, CurrentHealth - damage);

        // Волна повреждений: пока здание живо, оно переходит в «повреждено»
        // (работает, но медленнее), а не ждёт, пока его снесут до нуля.
        if (CurrentHealth > 0 && CurrentHealth < MaxHealthValue && !_isOnFire)
        {
            State = BuildingState.Damaged;
        }

        if (CurrentHealth == 0)
        {
            DestroyBuilding();
        }
    }

    private int MaxHealthValue => _data != null ? Mathf.Max(1, _data.MaxHealth) : 1;

    protected virtual void DestroyBuilding()
    {
        if (!isServer) return;

        State = BuildingState.Destroyed;

        // Возвращаем часть стоимости только на сервере
        ReturnResourcesOnDestroy();

        // Сетевой объект уничтожаем через NetworkServer, а не GameObject.Destroy,
        // иначе остаются «висячие» спавны и предупреждения Mirror.
        NetworkServer.Destroy(gameObject);
    }

    private void ReturnResourcesOnDestroy()
    {
        if (_resourceManager == null || Owner == null) return;

        ResourcePair[] cost = _data != null ? _data.ConstructionCost : null;
        if (cost == null || cost.Length == 0) return;

        // Возвращаем 50% стоимости постройки
        ResourcePair[] returnCost = new ResourcePair[cost.Length];
        for (int i = 0; i < cost.Length; i++)
        {
            returnCost[i] = new ResourcePair(cost[i].Type, cost[i].Amount / 2);
        }

        _resourceManager.AddResources(Owner, returnCost);
    }

    /// <summary>
    /// Стоимость ремонта: доля стоимости постройки пропорциональна недостающему
    /// здоровью, но не меньше одной единицы каждого ресурса.
    /// Чистая функция — покрыта тестами.
    /// </summary>
    /// <returns>Массив расходов или null, если ремонт не нужен/невозможен.</returns>
    public static ResourcePair[] ComputeRepairCost(ResourcePair[] constructionCost, int currentHealth, int maxHealth)
    {
        if (constructionCost == null || constructionCost.Length == 0) return null;
        if (maxHealth <= 0) return null;
        if (currentHealth >= maxHealth) return null;
        if (currentHealth < 0) currentHealth = 0;

        float missingFraction = (maxHealth - currentHealth) / (float)maxHealth;

        var cost = new ResourcePair[constructionCost.Length];
        for (int i = 0; i < constructionCost.Length; i++)
        {
            ResourcePair source = constructionCost[i];
            int amount = Mathf.CeilToInt(source.Amount * missingFraction);

            // Хоть один ресурс, но ремонт должен стоить: иначе починка бесплатна.
            if (amount <= 0 && source.Amount > 0) amount = 1;

            cost[i] = new ResourcePair(source.Type, amount);
        }

        return cost;
    }

    /// <summary>
    /// Просит сервер разобрать здание. Вызывается кнопкой «Снести» в панели выделения.
    /// </summary>
    [Command(requiresAuthority = false)]
    public void CmdDemolish(NetworkConnectionToClient sender = null)
    {
        if (!isServer) return;

        Player caller = ResolveCaller(sender);
        if (!IsOwnedBy(caller))
        {
            Debug.LogWarning($"[Building] {name}: снос отклонён — здание принадлежит другому игроку.");
            return;
        }

        Debug.Log($"[Building] {name}: снесено владельцем.");
        DestroyBuilding();
    }

    /// <summary>
    /// Просит сервер отремонтировать здание за ресурсы владельца.
    /// </summary>
    [Command(requiresAuthority = false)]
    public void CmdRepair(NetworkConnectionToClient sender = null)
    {
        if (!isServer) return;
        if (_data == null) return;

        Player caller = ResolveCaller(sender);
        if (!IsOwnedBy(caller))
        {
            Debug.LogWarning($"[Building] {name}: ремонт отклонён — здание принадлежит другому игроку.");
            return;
        }

        if (!CanBeRepaired) return;

        if (Economy == null)
        {
            Debug.LogWarning($"[Building] {name}: ремонт невозможен, ResourceSystem недоступен.");
            return;
        }

        ResourcePair[] cost = ComputeRepairCost(_data.ConstructionCost, CurrentHealth, _data.MaxHealth);
        if (cost != null && !ResolveEconomy().TrySpendResources(Owner, cost))
        {
            Debug.Log($"[Building] {name}: ремонт отклонён — недостаточно ресурсов.");
            return;
        }

        CurrentHealth = _data.MaxHealth;

        // Отремонтированное здание снова рабочее; огонь остаётся — его тушат отдельно.
        if (!_isOnFire) State = BuildingState.Operational;

        Debug.Log($"[Building] {name}: отремонтировано владельцем.");
    }

    // ------------------------------------------------------------- пожар

    /// <summary>Сколько урона наносит огонь за прошедшее время. Чистая функция.</summary>
    public static int FireDamage(float damagePerSecond, float deltaTime)
    {
        if (damagePerSecond <= 0f || deltaTime <= 0f) return 0;

        return Mathf.Max(0, Mathf.RoundToInt(damagePerSecond * deltaTime));
    }

    /// <summary>
    /// Безопасно находит экономику, если поле ещё не заполнено: при тестах и в
    /// редких порядках инициализации <see cref="Economy"/> остаётся null, а
    /// обращение к нему прямо дало бы NullReferenceException.
    /// </summary>
    protected ResourceSystem ResolveEconomy()
    {
        if (Economy != null) return Economy;

        var kernel = GameKernel.Instance;
        return kernel != null && kernel.TryGetSystem(out ResourceSystem resources) ? resources : null;
    }

    /// <summary>
    /// Поджигает здание. Только сервер: клиенты получают флаг по SyncVar и рисуют огонь.
    /// </summary>
    /// <param name="seconds">Сколько секунд здание будет гореть.</param>
    public void StartFire(float seconds = 12f)
    {
        if (!isServer) return;
        if (State == BuildingState.Destroyed) return;

        if (_isOnFire)
        {
            // Повторный пожар не сбрасывает таймер, а только продлевает горение.
            _fireSecondsLeft = Mathf.Max(_fireSecondsLeft, seconds);
            return;
        }

        _isOnFire = true;
        _fireSecondsLeft = Mathf.Max(1f, seconds);
        State = BuildingState.OnFire;

        GameKernel kernel = GameKernel.Instance;
        kernel?.EventBus.Raise(new BuildingFireStartedEvent(this, Owner));

        Debug.Log($"[Building] {_data?.DisplayName ?? name}: пожар! Горит {_fireSecondsLeft:F0} с.");
    }

    /// <summary>Тушит здание. Только сервер.</summary>
    public void ExtinguishFire()
    {
        if (!isServer || !_isOnFire) return;

        _isOnFire = false;
        _fireSecondsLeft = 0f;

        if (State != BuildingState.Destroyed)
        {
            State = CurrentHealth < MaxHealthValue ? BuildingState.Damaged : BuildingState.Operational;
        }

        Debug.Log($"[Building] {_data?.DisplayName ?? name}: пожар потушен.");
    }

    /// <summary>Команда клиента: потушить своё здание за энергию.</summary>
    [Command(requiresAuthority = false)]
    public void CmdExtinguish(NetworkConnectionToClient sender = null)
    {
        if (!isServer || !_isOnFire) return;

        Player caller = ResolveCaller(sender);
        if (!IsOwnedBy(caller))
        {
            Debug.LogWarning($"[Building] {name}: тушение отклонено — здание принадлежит другому игроку.");
            return;
        }

        if (Economy == null || Owner == null) return;

        var cost = new[] { new ResourcePair(ResourceType.Energy, ExtinguishEnergyCost) };
        if (!ResolveEconomy().TrySpendResources(Owner, cost))
        {
            Debug.Log($"[Building] {name}: тушить нечем — нужно {ExtinguishEnergyCost} Energy.");
            return;
        }

        ExtinguishFire();
    }

    /// <summary>Цена тушения одного здания в энергии.</summary>
    public const int ExtinguishEnergyCost = 5;

    private void TickFire(float deltaTime)
    {
        _fireSecondsLeft -= deltaTime;

        int damage = FireDamage(burnDamagePerSecond, deltaTime);
        if (damage > 0)
        {
            TakeDamage(damage);        // до 0 HP — разрушает здание уже существующим путём
            if (State == BuildingState.Destroyed) return;
        }

        if (_fireSecondsLeft > 0f) return;

        // Здание прогорело: дальше оно повреждено, но продолжает стоять.
        _fireSecondsLeft = 0f;
        ExtinguishFire();

        Debug.Log($"[Building] {_data?.DisplayName ?? name}: пожар закончился сам.");
    }

    private void OnFireChanged(bool oldValue, bool newValue)
    {
        if (!isClient) return;

        UpdateFireVisual();

        if (newValue)
        {
            // Плашку для игрока ставит IncidentSystem (у неё есть текст события),
            // а здесь только визуал и предупреждение в локальный лог.
            Debug.LogWarning($"[Building] Горит: {_data?.DisplayName ?? name}");
        }
    }

    private BuildingFireVisual FireVisual
    {
        get
        {
            if (_fireVisual == null) _fireVisual = BuildingFireVisual.Ensure(gameObject);
            return _fireVisual;
        }
    }

    private void UpdateFireVisual()
    {
        if (!isClient) return;

        if (_isOnFire) FireVisual.Show();
        else FireVisual.Hide();
    }

    // ------------------------------------------------------------- выделение

    /// <summary>
    /// Определяет игрока, отправившего команду. sender == null — прямой вызов на сервере.
    /// </summary>
    private static Player ResolveCaller(NetworkConnectionToClient sender)
    {
        return sender != null && sender.identity != null
            ? sender.identity.GetComponent<Player>()
            : null;
    }

    /// <summary>
    /// True, если здание принадлежит игроку. Выделенный сервер не имеет
    /// локального игрока, поэтому для прямого вызова на сервере владелец
    /// проверяется отдельно (см. ServerAuthorityTests).
    /// </summary>
    public bool IsOwnedBy(Player player)
    {
        return Owner != null && player != null && Owner == player;
    }

    public void Select()
    {
        if (selectionEffect != null)
        {
            selectionEffect.SetActive(true);
        }
    }

    public void Deselect()
    {
        if (selectionEffect != null)
        {
            selectionEffect.SetActive(false);
        }
    }

    private void OnDrawGizmosSelected()
    {
        if (_data == null) return;

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireCube(transform.position, new Vector3(_data.Width, _data.Height, 0.1f));
    }
}
