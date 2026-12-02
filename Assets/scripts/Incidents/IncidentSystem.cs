using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Серверная система случайных событий колонии.
/// </summary>
/// <remarks>
/// Раз в <see cref="CheckInterval"/> секунд сервер бросает кубик: если выпало,
/// среди допустимых инцидентов выбирается один по весу и выполняется.
/// Система зарегистрирована в <see cref="GameKernel.OnStartServer"/>, то есть
/// существует только на сервере; клиенты узнают о событии по SyncVar зданий
/// и по уведомлению <see cref="IncidentSync"/>.
/// </remarks>
public class IncidentSystem : IGameSystem
{
    public string SystemName => "Incident System";
    public bool IsActive { get; set; } = true;

    /// <summary>Ресурсы инцидентов: каждый инцидент — ассет в Resources/Incidents.</summary>
    public const string ResourceFolder = "Incidents";

    private GameKernel _kernel;
    private readonly List<GameIncident> _incidents = new List<GameIncident>();
    private string[] _incidentPaths = Array.Empty<string>();

    private float _timer;
    private float _checkInterval = 60f;
    private float _chance = 0.35f;

    /// <summary>Сколько секунд между проверками.</summary>
    public float CheckInterval
    {
        get => _checkInterval;
        set => _checkInterval = Mathf.Max(1f, value);
    }

    /// <summary>Вероятность того, что при проверке событие всё-таки случится (0..1).</summary>
    public float Chance
    {
        get => _chance;
        set => _chance = Mathf.Clamp01(value);
    }

    /// <summary>Сколько секунд осталось до следующей проверки.</summary>
    public float TimeToNextCheck => Mathf.Max(0f, _timer);

    /// <summary>Загруженные события.</summary>
    public IReadOnlyList<GameIncident> Incidents => _incidents;

    /// <summary>Пути событий в Resources: нужны, чтобы клиент знал номер выпавшего события.</summary>
    public IReadOnlyList<string> IncidentPaths => _incidentPaths;

    /// <summary>Последнее событие (для лога и отладки).</summary>
    public GameIncident LastIncident { get; private set; }

    public void Initialize(GameKernel kernel)
    {
        _kernel = kernel;

        LoadIncidents();

        // Первое событие — не с первого кадра: игрок должен успеть осмотреться.
        _timer = _checkInterval;

        Debug.Log($"[{SystemName}] Инициализирована: событий {_incidents.Count}, проверка раз в {_checkInterval} с, шанс {_chance:P0}.");
    }

    /// <summary>Загружает все инциденты из Resources/Incidents (один раз при старте сервера).</summary>
    private void LoadIncidents()
    {
        _incidents.Clear();

        GameIncident[] loaded = Resources.LoadAll<GameIncident>(ResourceFolder);
        var paths = new List<string>(loaded.Length);

        for (int i = 0; i < loaded.Length; i++)
        {
            GameIncident incident = loaded[i];
            if (incident == null) continue;

            _incidents.Add(incident);
            paths.Add($"{ResourceFolder}/{incident.name}");
        }

        _incidentPaths = paths.ToArray();

        if (_incidents.Count == 0)
        {
            Debug.LogWarning($"[{SystemName}] В Resources/{ResourceFolder} нет событий: случайных событий не будет.");
        }
    }

    public void Tick(float deltaTime)
    {
        if (!IsActive || _incidents.Count == 0) return;

        _timer -= deltaTime;
        if (_timer > 0f) return;

        _timer = _checkInterval;
        TryTriggerRandomIncident();
    }

    public void FixedTick(float fixedDeltaTime) { }

    public void Shutdown()
    {
        _incidents.Clear();
        _incidentPaths = Array.Empty<string>();
    }

    /// <summary>
    /// Проверка и выпадение события. Чистая часть (шанс и вес) вынесена в
    /// статические методы — их легко покрыть тестами без сцены.
    /// </summary>
    public void TryTriggerRandomIncident()
    {
        if (_kernel == null) return;

        if (!RollChance(UnityEngine.Random.value, _chance)) return;

        var valid = new List<GameIncident>();
        for (int i = 0; i < _incidents.Count; i++)
        {
            GameIncident incident = _incidents[i];
            if (incident != null && incident.CanTrigger(_kernel)) valid.Add(incident);
        }

        if (valid.Count == 0) return;

        GameIncident chosen = PickByWeight(valid, UnityEngine.Random.value);
        if (chosen == null) return;

        Debug.Log($"[{SystemName}] Произошло событие: {chosen.DisplayName}.");
        chosen.Execute(_kernel);
        LastIncident = chosen;

        _kernel.EventBus.Raise(new IncidentTriggeredEvent(chosen, chosen.BuildMessage(), chosen.Owner));
    }

    /// <summary>Случилось ли событие при броске.</summary>
    public static bool RollChance(float roll, float chance)
    {
        return roll < Mathf.Clamp01(chance);
    }

    /// <summary>
    /// Выбор события по весу. <paramref name="roll"/> — случайное число 0..1.
    /// События с весом ≤ 0 не выпадают; если все веса нулевые — берётся первое
    /// допустимое, чтобы система не «залипла».
    /// </summary>
    public static GameIncident PickByWeight(IReadOnlyList<GameIncident> incidents, float roll)
    {
        if (incidents == null || incidents.Count == 0) return null;

        float total = 0f;
        for (int i = 0; i < incidents.Count; i++)
        {
            if (incidents[i] != null) total += Mathf.Max(0f, incidents[i].Weight);
        }

        if (total <= 0f)
        {
            for (int i = 0; i < incidents.Count; i++)
            {
                if (incidents[i] != null) return incidents[i];
            }

            return null;
        }

        float target = Mathf.Clamp01(roll) * total;
        float accumulated = 0f;

        for (int i = 0; i < incidents.Count; i++)
        {
            GameIncident incident = incidents[i];
            if (incident == null) continue;

            accumulated += Mathf.Max(0f, incident.Weight);
            if (target < accumulated) return incident;
        }

        // Из-за округления float могли выйти за границу — отдаём последний положительный.
        for (int i = incidents.Count - 1; i >= 0; i--)
        {
            if (incidents[i] != null && incidents[i].Weight > 0f) return incidents[i];
        }

        return null;
    }
}
