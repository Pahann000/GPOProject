using Mirror;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Фасад для управления генерацией мира. 
/// Скрывает в себе работу с объектами Map, MapChunk и ChunkManager.
/// Предоставляет удобный API для получения информации о блоках на карте.
/// </summary>
public class WorldSystem : NetworkBehaviour, IGameSystem, IDataProvider<SaveData>
{

    private GameKernel _kernel;

    /// <summary>Конфиг мира загружается один раз и переиспользуется.</summary>
    private WorldConfig _worldConfig;

    [SyncVar(hook = nameof(OnSeedChanged))]
    private float _seed; 

    /// <summary>
    /// Kill Switch: Включает или выключает физическое обновление чанков на сцене.
    /// Полезно для отладки производительности.
    /// </summary>
    /// <summary>Сид, для которого на этом пире уже построен мир (NaN — мир ещё не строили).</summary>
    private float _builtSeed = float.NaN;

    public bool IsActive { get; set; } = true;
    public Map WorldMap { get; private set; }
    public ChunkManager WorldChunks { get; private set; }

    public string SystemName => "World System";

    public override void OnStartServer()
    {
        base.OnStartServer();
        // Присвоение SyncVar вызывает хук OnSeedChanged (в том числе на сервере),
        // а EnsureWorld делает повторную генерацию no-op'ом.
        _seed = UnityEngine.Random.Range(0, 100000);
        EnsureWorld(_seed);
        Debug.Log($"server seed: {_seed}");
    }

    public override void OnStopClient()
    {
        base.OnStopClient();

        // WorldSystem живёт на NetworkSystems.prefab, а не на игроке, поэтому
        // isLocalPlayer здесь всегда false и объекты мира никогда не удалялись.
        DestroyWorldObjects();
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        Debug.Log($"client seed: {_seed}");
    }

    private void OnSeedChanged(float oldSeed, float newSeed)
    {
        _seed = newSeed;
        EnsureWorld(_seed);
    }

    /// <summary>
    /// Отдаёт данные мира для сохранения: сид и правки блоков. Полную карту хранить
    /// не нужно — она детерминированно восстанавливается по сиду.
    /// </summary>
    public SaveData GetSaveData()
    {
        if (WorldMap == null) return null;

        return new SaveData
        {
            seed = _seed,
            worldWidth = WorldMap.Width,
            worldHeight = WorldMap.Height,
            chunkSize = WorldMap.ChunkSize,
            changedBlocks = WorldMap.GetChangedBlocks()
        };
    }

    /// <summary>
    /// Восстанавливает мир из сохранения: сначала пересоздаёт его с нужным сидом
    /// (сид — SyncVar, поэтому клиенты пересоберут карту сами), затем накладывает
    /// правки блоков.
    /// </summary>
    public void RestoreFromSaveData(SaveData data)
    {
        if (data == null) return;

        Debug.Log($"[{SystemName}] Загрузка мира: сид {data.seed}, изменённых блоков {data.changedBlocks?.Count ?? 0}.");

        _seed = data.seed;
        EnsureWorld(_seed);

        if (WorldMap == null)
        {
            Debug.LogError($"[{SystemName}] Не удалось создать мир для загруженного сида.");
            return;
        }

        if (data.worldWidth > 0 && (data.worldWidth != WorldMap.Width || data.worldHeight != WorldMap.Height))
        {
            Debug.LogWarning($"[{SystemName}] Сохранение сделано для мира {data.worldWidth}x{data.worldHeight}, "
                + $"текущий {WorldMap.Width}x{WorldMap.Height}: часть блоков может не примениться.");
        }

        // Сначала откатываем правки текущей сессии, иначе они останутся поверх сохранения.
        int reverted = WorldMap.ClearBlockChanges();
        if (reverted > 0)
        {
            Debug.Log($"[{SystemName}] Откатано правок перед загрузкой: {reverted}.");
        }

        WorldMap.ApplyBlockChanges(data.changedBlocks);
    }

    /// <summary>
    /// Строит мир, только если для этого сида он ещё не построен на данном пире.
    /// Раньше сервер строил мир дважды (в OnStartServer и в хуке от присвоения сида),
    /// а в режиме Host клиентский хук пересоздавал уже готовый мир сервера,
    /// теряя поставленные блоки.
    /// </summary>
    private void EnsureWorld(float seed)
    {
        if (WorldMap != null && Mathf.Approximately(_builtSeed, seed)) return;

        GenerateWorld(seed);
        _builtSeed = seed;
    }

    void GenerateWorld(float seed)
    {
        // Старые объекты мира обязательно уничтожаем: иначе повторная генерация
        // (смена сида) оставляла висячие Map/ChunkManager, и разные системы
        // читали блоки из разных карт.
        DestroyWorldObjects();

        WorldMap = GenerateMapObject();
        if (WorldMap == null) return;

        WorldChunks = GenerateChunkManager();
    }

    /// <summary>
    /// Уничтожает объекты мира и обнуляет ссылки на них.
    /// </summary>
    private void DestroyWorldObjects()
    {
        if (WorldMap != null) Destroy(WorldMap.gameObject);
        if (WorldChunks != null) Destroy(WorldChunks.gameObject);

        WorldMap = null;
        WorldChunks = null;
    }

    private Map GenerateMapObject()
    {
        if (_worldConfig == null)
        {
            _worldConfig = Resources.Load<WorldConfig>("MainWorldConfig");
        }

        if (_worldConfig == null)
        {
            Debug.LogError($"[{SystemName}] CRITICAL: не найден MainWorldConfig в Resources!");
            return null;
        }

        GameObject MapGameObject = new GameObject("Map");
        Map map = MapGameObject.AddComponent<Map>();

        map.Initialize(_worldConfig, _seed);

        // Карта сообщает о появлении чанков и изменении блоков через шину:
        // это слушает миникарта (клиентская система).
        // Ядро берём и через поле, и через синглтон: WorldSystem создаётся префабом
        // раньше, чем Kernel успевает вызвать Initialize, и поле тогда ещё пустое.
        GameKernel kernel = _kernel != null ? _kernel : GameKernel.Instance;
        map.EventBus = kernel != null ? kernel.EventBus : null;

        return map;
    }

    private ChunkManager GenerateChunkManager()
    {
        GameObject chunkManagerGameObject = new GameObject("ChunkManager");
        ChunkManager chunkManager = chunkManagerGameObject.AddComponent<ChunkManager>();
        chunkManager.Initialize(WorldMap);

        // Чанки знают свой менеджер: после перестройки коллайдеров они отмечают
        // чанк готовым, а смена готовности нужна спавну объектов.
        WorldMap.ChunkManager = chunkManager;
        return chunkManager;
    }

    private void Start()
    {
        if (GameKernel.Instance != null)
        {
            // Регистрация сама вызывает Initialize: сразу, если ядро уже стартовало,
            // либо из GameKernel.Start(). Раньше Initialize вызывался ещё и здесь,
            // поэтому система инициализировалась дважды.
            GameKernel.Instance.RegisterSystem(this);
        }
        else
        {
            Debug.LogError($"[{SystemName}] GameKernel не найден!");
        }
    }

    /// <summary>
    /// Клетки, занятые зданиями. Поиск пути спрашивает этот набор, чтобы не вести
    /// юнита сквозь здание: здание — это GameObject с коллайдером, а не блок карты,
    /// и раньше маршрут строился прямо «сквозь» него.
    /// </summary>
    private readonly HashSet<Vector2Int> _occupiedCells = new HashSet<Vector2Int>();

    /// <summary>Сервер помнит, кем занята клетка, чтобы удаление здания не освобождало чужую.</summary>
    private readonly Dictionary<Vector2Int, Building> _cellOwners = new Dictionary<Vector2Int, Building>();

    /// <summary>Занята ли клетка зданием (для поиска пути).</summary>
    public bool IsCellOccupied(int x, int y) => _occupiedCells.Contains(new Vector2Int(x, y));

    /// <summary>
    /// Помечает или освобождает клетки, которые занимает здание.
    /// Вызывается с обеих сторон (сервер и клиент) из <see cref="Building"/>:
    /// правило детерминировано, поэтому набор получается одинаковым без сети.
    /// </summary>
    public void SetCellsOccupied(Building building, int x, int y, int width, int height, bool occupied)
    {
        if (building == null) return;

        for (int dx = 0; dx < Mathf.Max(1, width); dx++)
        {
            for (int dy = 0; dy < Mathf.Max(1, height); dy++)
            {
                Vector2Int key = new Vector2Int(x + dx, y + dy);

                if (occupied)
                {
                    _occupiedCells.Add(key);
                    _cellOwners[key] = building;
                }
                else
                {
                    // Снимаем отметку только за этим зданием: если клетку уже
                    // занял другой объект, чужую занятость не трогаем.
                    if (_cellOwners.TryGetValue(key, out Building owner) && owner == building)
                    {
                        _cellOwners.Remove(key);
                        _occupiedCells.Remove(key);
                    }
                }
            }
        }
    }

    public void RequestPlaceBlock(int x, int y, BlockType blockType)
    {
        if (isServer)
        {
            if (WorldMap == null) return;

            WorldMap.PlaceBlock(x, y, blockType);
            RpcPlaceBlock(x, y, blockType);
        }
    }

    /// <summary>
    /// Ставит блок только на этом пире, без RPC. Нужно для правок, которые
    /// каждый клиент вычисляет сам: расчистка территории фракций детерминирована
    /// по координатам базы, и гонять по сети каждый блок не нужно.
    /// </summary>
    public void ApplyBlockLocal(int x, int y, BlockType blockType)
    {
        if (WorldMap == null) return;

        // Границы проверяются здесь: расчистка территории может задеть край карты,
        // а PlaceBlock не валидирует координаты и завёл бы блоки вне мира.
        if (x < 0 || y < 0 || x >= WorldMap.Width || y >= WorldMap.Height) return;

        WorldMap.PlaceBlock(x, y, blockType);
    }

    [ClientRpc]
    private void RpcPlaceBlock(int x, int y, BlockType blockType)
    {
        if (WorldMap == null) { return; }
        WorldMap.PlaceBlock(x, y, blockType);
    }

    public void Initialize(GameKernel kernel)
    {
        _kernel = kernel;

        if (_worldConfig == null)
        {
            _worldConfig = Resources.Load<WorldConfig>("MainWorldConfig");
        }

        if (_worldConfig == null)
        {
            Debug.LogError($"[{SystemName}] CRITICAL: Не найден MainWorldConfig в Resources!");
            return;
        }

        Debug.Log($"[{SystemName}] Инициализирована.");
    }

    public void Tick(float deltaTime)
    {
        // TODO: Логика чанков пока крутится в их собственных методах Update/FixedUpdate, что не есть хорошо.
        // В будущем можно перенести вызов ChunkManager.UpdateRequiredChunks() сюда.
    }

    public void FixedTick(float deltaTime) { }

    public void Shutdown() { }

    /// <summary>
    /// Получает тип блока (земля, воздух, камень) по мировым координатам.
    /// </summary>
    public BlockType GetBlockTypeAt(int x, int y)
    {
        if (WorldMap == null) return BlockType.Air;

        Block block = WorldMap.GetBlockInfo(x, y);
        return block != null ? block.tileData.Type : BlockType.Air;
    }

    /// <summary>
    /// Проверяет, можно ли разместить здание заданного размера в указанной позиции.
    /// </summary>
    /// <param name="position">Центр здания.</param>
    /// <param name="size">Ширина и высота здания.</param>
    /// <param name="minPercentage">Какой процент блоков фундамента должен быть твердым (0.5 = 50%).</param>
    /// <returns>True, если место пригодно для стройки.</returns>
    public bool IsSurfaceBuildable(Vector2 position, Vector2 size, float minPercentage = 0.5f)
    {
        if (WorldMap == null) return false;

        // Проверяем, что ВНУТРИ самого здания (в его центре) находится воздух.
        // Это предотвращает постройку зданий прямо внутри скалы.
        // TODO: Доработать, чтобы проверял все блоки занимаемые зданием.
        BlockType blockInside = GetBlockTypeAt(Mathf.RoundToInt(position.x), Mathf.RoundToInt(position.y));
        if (blockInside != BlockType.Air)
        {
            return false;
        }

        // Проверяем ФУНДАМЕНТ (блоки ровно под зданием).
        // TODO: Доработать так как может быть на половину на блоке, то есть пловоина здания свисает.
        float bottomY = position.y - (size.y / 2f) - 0.5f;
        float leftX = position.x - (size.x / 2f);
        float rightX = position.x + (size.x / 2f);

        int validGroundBlocks = 0;
        int totalGroundBlocks = 0;

        // Проходим с шагом 1 по всей ширине фундамента
        for (float x = leftX + 0.5f; x < rightX; x += 1f)
        {
            totalGroundBlocks++;
            BlockType blockUnder = GetBlockTypeAt(Mathf.FloorToInt(x), Mathf.FloorToInt(bottomY));

            if (IsBuildableBlockType(blockUnder))
            {
                validGroundBlocks++;
            }
        }

        float supportPercentage = totalGroundBlocks > 0 ? (float)validGroundBlocks / totalGroundBlocks : 0f;
        return supportPercentage >= minPercentage;
    }

    /// <summary>
    /// Блоки, на которых строить нельзя: их нужно сначала добыть.
    /// Раньше тип определялся сравнением blockType.ToString().ToLower() с подстроками
    /// ("gold", "mineral", "ice", "root") — это аллоцировало две строки на каждый блок
    /// фундамента в цикле и молча ломалось при переименовании enum.
    /// </summary>
    private static readonly HashSet<BlockType> UnbuildableBlocks = new HashSet<BlockType>
    {
        BlockType.Air,
        BlockType.Gold,
        BlockType.Minerals,
        BlockType.Ice,
        BlockType.Root
    };

    /// <summary>
    /// Определяет, является ли конкретный тип блока пригодным для установки на него зданий.
    /// </summary>
    private bool IsBuildableBlockType(BlockType blockType)
    {
        return !UnbuildableBlocks.Contains(blockType);
    }

    //временная штука для тестов
    [SerializeField] private GameObject unitPrefab;
    [SerializeField] private UnitAtlas unitAtlas;
    [Tooltip("Смещение колонки появления юнита по X относительно игрока.")]
    [SerializeField] private int unitSpawnOffsetX = 2;
    [Tooltip("На сколько колонок в сторону можно отойти, если в нужной нет земли.")]
    [SerializeField] private int unitSpawnSearchRadius = 6;

    [Tooltip("Сколько секунд ждём готовности чанка под точкой появления юнита.")]
    [SerializeField] private float spawnChunkTimeout = 3f;

    [Tooltip("Сколько юнитов получает фракция при подключении игрока (не больше предела населения).")]
    [SerializeField] private int startingUnitsPerPlayer = 3;

    [Command(requiresAuthority = false)]
    public void CmdSpawnUnit(Player player)
    {
        if (!isServer) return;

        if (player == null)
        {
            Debug.LogWarning($"[{SystemName}] CmdSpawnUnit: игрок не передан.");
            return;
        }

        if (unitPrefab == null || unitAtlas == null)
        {
            Debug.LogError($"[{SystemName}] CmdSpawnUnit: не заданы unitPrefab или unitAtlas.");
            return;
        }

        if (WorldMap == null)
        {
            Debug.LogWarning($"[{SystemName}] CmdSpawnUnit: мир ещё не создан.");
            return;
        }

        // Юнит ставится НА поверхность фракции: у людей это поверхность планеты,
        // у марсиан — пол вырубленной пещеры. Раньше юнит появлялся в точке
        // «игрок + (2,1)», то есть внутри породы: ходить там некуда, путь не
        // строился, и юнит просто стоял, молча теряя приказ.
        if (!TryFindFactionSpawn(player, out Vector3 spawnPosition))
        {
            Debug.LogWarning($"[{SystemName}] CmdSpawnUnit: рядом с базой фракции нет места для появления юнита.");
            return;
        }

        // Спавн откладывается до готовности чанка: опора юнита — коллайдеры MapChunk,
        // а они появляются только после перестройки чанка, то есть на кадр-два позже.
        // Раньше юнит спавнился раньше коллайдеров и падал сквозь мир.
        StartCoroutine(SpawnUnitWhenGroundedCoroutine(player, spawnPosition));
    }

    /// <summary>
    /// Ждёт готовности чанка под точкой появления (или таймаута) и спавнит юнита.
    /// Если нужного коллайдера всё равно нет — поднимает точку на найденную поверхность.
    /// </summary>
    private IEnumerator SpawnUnitWhenGroundedCoroutine(Player player, Vector3 spawnPosition)
    {
        Vector2Int chunk = WorldMap != null
            ? WorldMap.GetChunkPosition(Mathf.FloorToInt(spawnPosition.x), Mathf.FloorToInt(spawnPosition.y))
            : Vector2Int.zero;

        if (WorldChunks != null)
        {
            for (float elapsed = 0f; elapsed < spawnChunkTimeout; elapsed += Time.deltaTime)
            {
                if (WorldChunks.IsChunkReady(chunk)) break;
                yield return null;
            }
        }

        // Коллайдеры могли быть созданы в этом же кадре — синхронизируем физику,
        // чтобы OverlapPoint увидел их сразу.
        Physics2D.SyncTransforms();

        yield return null;

        if (player == null)
        {
            Debug.LogWarning($"[{SystemName}] CmdSpawnUnit: игрок отключился до спавна юнита.");
            yield break;
        }

        Vector3 finalPosition = EnsureSpawnOnGround(spawnPosition);
        SpawnUnit(player, finalPosition);
    }

    /// <summary>Страховка от «спавна в пустоте»: если в точке нет коллайдера, поднять на поверхность.</summary>
    private Vector3 EnsureSpawnOnGround(Vector3 position)
    {
        if (WorldMap == null) return position;

        Vector2 point = new Vector2(position.x, position.y);
        if (Physics2D.OverlapPoint(point) != null) return position;

        int x = Mathf.Clamp(Mathf.FloorToInt(position.x), 0, WorldMap.Width - 1);
        if (!WorldMap.TryGetSurfaceWorldY(x, out float surfaceY))
        {
            Debug.LogWarning($"[{SystemName}] В колонке {x} нет твёрдых блоков: ищу соседнюю.");
            bool found = false;
            for (int offset = 1; offset <= unitSpawnSearchRadius && !found; offset++)
            {
                if (TryColumnSurface(x - offset, out surfaceY, out int leftX)) { x = leftX; found = true; }
                else if (TryColumnSurface(x + offset, out surfaceY, out int rightX)) { x = rightX; found = true; }
            }

            if (!found) return position;

            // Найденная «поверхность» может оказаться кровлей пещеры без опоры под
            // точкой — тогда ставим юнита на неё, а не на исходную пустоту.
        }

        Debug.LogWarning($"[{SystemName}] Под точкой появления ({position.x:F1},{position.y:F1}) нет опоры — поднимаю на поверхность.");
        return new Vector3(x + 0.5f, surfaceY + 0.5f, position.z);
    }

    private bool TryColumnSurface(int x, out float surfaceY, out int column)
    {
        column = x;
        surfaceY = 0f;

        if (x < 0 || x >= WorldMap.Width) return false;
        return WorldMap.TryGetSurfaceWorldY(x, out surfaceY);
    }

    private void SpawnUnit(Player player, Vector3 spawnPosition)
    {
        GameObject unitObj = Instantiate(unitPrefab, spawnPosition, transform.rotation);
        Unit unit = unitObj.GetComponent<Unit>();

        if (unit == null)
        {
            Debug.LogError($"[{SystemName}] CmdSpawnUnit: на префабе юнита нет компонента Unit.");
            Destroy(unitObj);
            return;
        }

        unit.Owner = player;

        // Фракция и тип задаются до Spawn: клиенты получают их в стартовом
        // пакете и рисуют юнита своими текстурами.
        unit.SetFactionServer(player.Faction);
        unit.SetUnitTypeServer(unitAtlas.Miner);

        NetworkServer.Spawn(unitObj);
    }

    /// <summary>
    /// Спавнит стартовую группу юнитов игрока (по одному на «жителя» из предела
    /// населения). Раньше выдавался ровно один юнит, причём марсиане его не
    /// получали: точка появления попадала в стену пещеры.
    /// </summary>
    /// <returns>Сколько юнитов запланировано к появлению.</returns>
    public int SpawnStartingUnits(Player player)
    {
        if (player == null || unitPrefab == null || unitAtlas == null || WorldMap == null) return 0;

        int limit = startingUnitsPerPlayer;

        var kernel = GameKernel.Instance;
        if (kernel != null && kernel.TryGetSystem(out ResourceSystem resources))
        {
            limit = UnitSpawnRules.ClampToPopulationLimit(startingUnitsPerPlayer, resources.GetPopulationLimit(player));
        }

        if (limit <= 0) return 0;

        StartCoroutine(SpawnStartingUnitsCoroutine(player, limit));
        return limit;
    }

    private IEnumerator SpawnStartingUnitsCoroutine(Player player, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (player == null) yield break;

            if (!TryFindFactionSpawn(player, out Vector3 spawnPosition))
            {
                Debug.LogWarning($"[{SystemName}] Стартовые юниты: найдено место только для {i} из {count}.");
                yield break;
            }

            StartCoroutine(SpawnUnitWhenGroundedCoroutine(player, spawnPosition));

            // Каждый следующий юнит ищет уже другую свободную клетку: предыдущий
            // должен успеть появиться и занять свою.
            yield return new WaitForSeconds(0.15f);
        }
    }

    /// <summary>
    /// Ищет точку появления юнита: сначала база фракции игрока (поверхность или
    /// пещера), затем — обычный поиск поверхности рядом с игроком.
    /// </summary>
    private bool TryFindFactionSpawn(Player player, out Vector3 spawnPosition)
    {
        spawnPosition = Vector3.zero;

        var kernel = GameKernel.Instance;
        if (kernel != null && player != null
            && kernel.TryGetSystem(out FactionSystem factionSystem)
            && factionSystem.TryGetUnitSpawnPoint(player.Faction, out Vector2 factionPoint))
        {
            // Центр колонки базы: юнит стоит на полу расчищенной площадки.
            spawnPosition = new Vector3(factionPoint.x, factionPoint.y, 0f);
            return true;
        }

        float preferredX = player != null ? player.transform.position.x + unitSpawnOffsetX : 0f;

        return TryFindSurfaceSpawn(preferredX, out spawnPosition);
    }

    /// <summary>
    /// Ищет точку на поверхности рядом с указанной колонкой: сначала саму колонку,
    /// затем соседние в пределах <see cref="unitSpawnSearchRadius"/>.
    /// </summary>
    private bool TryFindSurfaceSpawn(float preferredX, out Vector3 spawnPosition)
    {
        spawnPosition = Vector3.zero;

        int startX = Mathf.RoundToInt(preferredX);
        if (TryBuildSpawnPosition(startX, out spawnPosition)) return true;

        for (int offset = 1; offset <= unitSpawnSearchRadius; offset++)
        {
            if (TryBuildSpawnPosition(startX - offset, out spawnPosition)) return true;
            if (TryBuildSpawnPosition(startX + offset, out spawnPosition)) return true;
        }

        return false;
    }

    private bool TryBuildSpawnPosition(int x, out Vector3 spawnPosition)
    {
        spawnPosition = Vector3.zero;
        if (WorldMap == null || !WorldMap.TryGetSurfaceWorldY(x, out float surfaceY)) return false;

        // Коллайдер юнита высотой 1, значит его центр стоит на полблока выше поверхности.
        spawnPosition = new Vector3(x + 0.5f, surfaceY + 0.5f, 0f);
        return true;
    }
}
