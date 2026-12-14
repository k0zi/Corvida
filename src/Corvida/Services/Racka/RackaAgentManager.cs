using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Corvida.Models;

namespace Corvida.Services.Racka;

public interface IRackaAgentManager
{
    /// <summary>One supervisor per AI agent, in agent-name order.</summary>
    IReadOnlyList<RackaAgentSupervisor> Supervisors { get; }

    RackaProfileStore Store { get; }

    /// <summary>The <c>racka</c> executable that will be started, or null when it cannot be found.</summary>
    string? ResolveRackaExecutable();

    /// <summary>Raised (from any thread) when supervisors are added or removed, or racka was (un)installed.</summary>
    event Action? SupervisorsChanged;

    /// <summary>Tells the Racka page that the racka executable may have appeared or gone.</summary>
    void NotifyRackaChanged();

    /// <summary>Re-reads the agents: adds supervisors for new AI agents, stops and drops the others.</summary>
    Task RefreshAgentsAsync();

    /// <summary>Starts the agents marked to start with the app.</summary>
    Task StartAutoStartAgentsAsync();

    Task StopAllAsync();

    /// <summary>Synchronous shutdown for app exit: SIGTERM to every agent, a short wait, then kill.</summary>
    void Shutdown();
}

/// <summary>
/// Owns the <see cref="RackaAgentSupervisor"/>s and wakes them when a board changes. Board changes are seen
/// through the realtime hub in ServerHosted mode, and through a file watcher in LocalFolder mode — the agents
/// write through the separate MCP server process, which nothing else would notice. A poll interval backs both up.
/// </summary>
public sealed class RackaAgentManager : IRackaAgentManager, IDisposable
{
    private readonly IAgentService _agents;
    private readonly ISettingsService _settings;
    private readonly RackaHost _host;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private List<RackaAgentSupervisor> _supervisors = [];
    private FileSystemWatcher? _watcher;
    private string? _watchedPath;
    private Timer? _debounce;

    public RackaAgentManager(
        IAgentService agents, IBoardService boards, ITaskService tasks, ISettingsService settings,
        IRealtimeClient realtime, IMcpInstallerService mcpInstaller, RackaProfileStore store)
    {
        _agents = agents;
        _settings = settings;
        Store = store;
        _host = new RackaHost(boards, tasks, agents, store,
            () => mcpInstaller.ResolveServerCommand(store.Settings.McpProjectPath),
            ResolveRackaExecutable);

        realtime.TaskChanged += (_, task) => WakeAssignee(task.AssignedAgentId);
        realtime.BoardChanged += _ => WakeAll();
        // Agent changes arrive through the app's messenger (App.axaml.cs), which carries both the realtime
        // events and the local edits made on the Agents page.
    }

    public RackaProfileStore Store { get; }

    public IReadOnlyList<RackaAgentSupervisor> Supervisors
    {
        get { lock (_gate) return _supervisors.ToList(); }
    }

    public event Action? SupervisorsChanged;

    public string? ResolveRackaExecutable()
    {
        var configured = Store.Settings.RackaExecutable;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var expanded = RackaAgentDirectory.Expand(configured);
            return File.Exists(expanded) ? expanded : FindOnPath(configured);
        }

        var name = OperatingSystem.IsWindows() ? "racka.exe" : "racka";
        return FindOnPath(name) ?? Existing(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools", name));
    }

    public void NotifyRackaChanged() => SupervisorsChanged?.Invoke();

    public async Task RefreshAgentsAsync()
    {
        await _refreshLock.WaitAsync();
        try
        {
            EnsureWatcher();

            List<Agent> aiAgents;
            try
            {
                aiAgents = (await _agents.GetAgentsAsync())
                    .Where(a => a.IsAiAgent && !ReservedAgents.IsHuman(a.Id))
                    .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch (Exception)
            {
                return;     // storage unreachable; keep what runs and try again on the next change
            }

            List<RackaAgentSupervisor> removed;
            lock (_gate)
            {
                var byId = _supervisors.ToDictionary(s => s.AgentId);
                var next = new List<RackaAgentSupervisor>();
                foreach (var agent in aiAgents)
                {
                    if (byId.Remove(agent.Id, out var existing))
                    {
                        existing.UpdateAgent(agent);
                        next.Add(existing);
                    }
                    else
                    {
                        next.Add(new RackaAgentSupervisor(agent, _host));
                    }
                }
                removed = byId.Values.ToList();
                _supervisors = next;
            }

            // No longer an AI agent, or deleted: it must not keep taking tasks.
            foreach (var supervisor in removed)
                await supervisor.StopAsync();

            SupervisorsChanged?.Invoke();
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task StartAutoStartAgentsAsync()
    {
        await RefreshAgentsAsync();
        foreach (var supervisor in Supervisors)
            if (!supervisor.IsRunning && Store.GetOrCreate(supervisor.Agent).AutoStart)
                supervisor.Start();
    }

    public async Task StopAllAsync()
    {
        // Stopping everything at once (the shell signing out) is not the user turning agents off one by one,
        // so the ones that ran start again next time.
        await Task.WhenAll(Supervisors.Select(s => s.StopAsync(keepAutoStart: true)));
    }

    public void Shutdown()
    {
        var running = Supervisors.Where(s => s.IsRunning).ToList();
        foreach (var supervisor in running) supervisor.BeginShutdown();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        foreach (var supervisor in running)
        {
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !supervisor.WaitForExit(left)) supervisor.Kill();
        }
    }

    private void WakeAssignee(string? agentId)
    {
        if (agentId is null) return;
        foreach (var supervisor in Supervisors)
            if (supervisor.AgentId == agentId) supervisor.Wake();
    }

    private void WakeAll()
    {
        foreach (var supervisor in Supervisors) supervisor.Wake();
    }

    private void EnsureWatcher()
    {
        var settings = _settings.Settings;
        var path = settings.StorageMode == StorageMode.LocalFolder ? Path.Combine(settings.DataPath, "boards") : null;
        if (path == _watchedPath) return;

        _watcher?.Dispose();
        _watcher = null;
        _watchedPath = path;
        if (path is null) return;

        Directory.CreateDirectory(path);
        _debounce ??= new Timer(_ => WakeAll());
        _watcher = new FileSystemWatcher(path)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName,
            EnableRaisingEvents = true,
        };
        // One save writes several files; wake once they have all landed.
        FileSystemEventHandler onChange = (_, _) => _debounce.Change(500, Timeout.Infinite);
        _watcher.Changed += onChange;
        _watcher.Created += onChange;
        _watcher.Deleted += onChange;
        _watcher.Renamed += (_, _) => _debounce.Change(500, Timeout.Infinite);
    }

    private static string? FindOnPath(string name)
    {
        if (Path.IsPathRooted(name)) return Existing(name);
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            if (Existing(Path.Combine(dir, name)) is { } found) return found;
        }
        return null;
    }

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    public void Dispose()
    {
        _watcher?.Dispose();
        _debounce?.Dispose();
    }
}
