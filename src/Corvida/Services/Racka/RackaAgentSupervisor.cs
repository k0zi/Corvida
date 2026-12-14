using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Corvida.Models;

namespace Corvida.Services.Racka;

public enum RackaAgentState
{
    Stopped,
    Starting,
    /// <summary>Running, no task to do; waits for a board change or the poll interval.</summary>
    Sleeping,
    Working,
    /// <summary>Running, but takes no new task (it may still be finishing one).</summary>
    Paused,
    Stopping,
    Error,
}

/// <summary>What one supervisor needs from the app.</summary>
public sealed record RackaHost(
    IBoardService Boards,
    ITaskService Tasks,
    IAgentService Agents,
    RackaProfileStore Store,
    Func<(string Command, string[] Args)> McpServer,
    Func<string?> RackaExecutable);

/// <summary>
/// Runs one Corvida AI agent as a <c>racka run</c> process and feeds it work from the boards.
/// </summary>
/// <remarks>
/// <para>The board watching is done here, deterministically, rather than by the agent: a sleeping agent costs
/// no model calls. Corvida claims a task by moving it to In Progress before handing it over, so the board shows
/// at once who is on it; the agent ends it through the Corvida MCP server (<c>complete_task</c> or
/// <c>handoff_task</c>). Whatever it leaves behind still In Progress and assigned to itself — a failure, a timeout,
/// an answer without either call — is handed to the Human, so one task can never loop.</para>
/// <para>Pause only stops new tasks from being taken. Stop cancels the running task and ends the process; the task
/// stays In Progress and <see cref="RackaProfile.ActiveTaskId"/> brings the agent back to it on the next start,
/// in the same Racka conversation.</para>
/// </remarks>
public sealed class RackaAgentSupervisor
{
    private const int MaxRestarts = 3;
    private const int LogCapacity = 500;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan GracefulStopTimeout = TimeSpan.FromSeconds(10);

    private readonly RackaHost _host;
    private readonly object _gate = new();
    private readonly Queue<string> _log = new();
    private readonly SemaphoreSlim _wake = new(0, 1);

    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private Process? _process;
    private TaskCompletionSource _processExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private RackaBusClient? _bus;
    private volatile bool _paused;

    public RackaAgentSupervisor(Agent agent, RackaHost host)
    {
        Agent = agent;
        _host = host;
    }

    public string AgentId => Agent.Id;
    public Agent Agent { get; private set; }

    public RackaAgentState State { get; private set; } = RackaAgentState.Stopped;
    public bool IsPaused => _paused;
    public bool IsRunning => _runTask is { IsCompleted: false };

    /// <summary>The task being worked on, while <see cref="State"/> is Working (or Paused while finishing it).</summary>
    public string? CurrentTaskTitle { get; private set; }
    public string? CurrentBoardName { get; private set; }

    public string? LastError { get; private set; }
    public RackaStatus? LastStatus { get; private set; }

    /// <summary>Raised from a background thread whenever the state or the log changes.</summary>
    public event Action? Changed;

    public IReadOnlyList<string> LogLines
    {
        get { lock (_log) return _log.ToList(); }
    }

    public void UpdateAgent(Agent agent) => Agent = agent;

    public void Start()
    {
        lock (_gate)
        {
            if (IsRunning) return;
            _paused = false;
            LastError = null;
            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;
            _runTask = Task.Run(() => RunAsync(ct));
        }
        _host.Store.Update(AgentId, p => p.AutoStart = true);
    }

    public void Pause()
    {
        _paused = true;
        Wake();
        Raise();
    }

    public void Resume()
    {
        _paused = false;
        Wake();
        Raise();
    }

    /// <summary>Cancels the running task, ends the process and waits for both.</summary>
    public async Task StopAsync(bool keepAutoStart = false)
    {
        Task? run;
        lock (_gate)
        {
            run = _runTask;
            _runCts?.Cancel();
        }
        if (!keepAutoStart) _host.Store.Update(AgentId, p => p.AutoStart = false);
        if (run is not null)
        {
            try { await run; }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>
    /// For app shutdown, where nothing can be awaited: asks the process to stop (SIGTERM) and returns. The caller
    /// waits for <see cref="WaitForExit"/> and then <see cref="Kill"/>s what is left.
    /// </summary>
    public void BeginShutdown()
    {
        lock (_gate) _runCts?.Cancel();
        var process = _process;
        if (process is { HasExited: false }) Terminate(process);
    }

    public bool WaitForExit(TimeSpan timeout) => _process is not { HasExited: false } process || process.WaitForExit(timeout);

    public void Kill()
    {
        try
        {
            if (_process is { HasExited: false } process) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
    }

    /// <summary>Makes a sleeping agent look at the boards now.</summary>
    public void Wake()
    {
        try
        {
            if (_wake.CurrentCount == 0) _wake.Release();
        }
        catch (SemaphoreFullException) { }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var restarts = 0;
        var failed = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await StartProcessAsync(ct);
                    var startedAt = DateTime.UtcNow;
                    await WorkLoopAsync(ct);
                    if (DateTime.UtcNow - startedAt > TimeSpan.FromMinutes(5)) restarts = 0;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    AppendLog($"[corvida] {ex.Message}");
                    await EndProcessAsync();
                    if (++restarts > MaxRestarts)
                    {
                        failed = true;
                        break;
                    }

                    SetState(RackaAgentState.Error);
                    AppendLog($"[corvida] restarting ({restarts}/{MaxRestarts})");
                    await Task.Delay(TimeSpan.FromSeconds(5 * Math.Pow(2, restarts - 1)), ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            SetState(RackaAgentState.Stopping);
            await EndProcessAsync();
            CurrentTaskTitle = null;
            CurrentBoardName = null;
            SetState(failed ? RackaAgentState.Error : RackaAgentState.Stopped);
        }
    }

    private async Task StartProcessAsync(CancellationToken ct)
    {
        SetState(RackaAgentState.Starting);

        var executable = _host.RackaExecutable()
            ?? throw new InvalidOperationException(
                "The racka command was not found. Install it on the Settings page (Install tab), or set its path in the Racka settings.");

        var profile = _host.Store.GetOrCreate(Agent);
        var dir = RackaAgentDirectory.Write(Agent, profile, _host.McpServer());

        _bus?.Dispose();
        _bus = new RackaBusClient(profile.RackaName, RackaPaths.SocketPath(profile.RackaName));
        await TakeOverOrphanAsync(ct);

        var psi = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = dir,
        };
        foreach (var arg in new[] { "run", dir, "--no-chat" }) psi.ArgumentList.Add(arg);
        psi.Environment["RACKA_RUNTIME_DIR"] = RackaPaths.RuntimeDir;

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) AppendLog(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) AppendLog(e.Data); };
        process.Exited += (_, _) => exited.TrySetResult();

        AppendLog($"[corvida] starting {executable} run {dir}");
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not start {executable}: {ex.Message}");
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        _processExited = exited;

        var deadline = DateTime.UtcNow + StartupTimeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited)
                throw new InvalidOperationException($"racka exited with code {process.ExitCode} while starting; see the log.");
            if (await _bus.TryGetStatusAsync(TimeSpan.FromSeconds(2), ct) is { } status)
            {
                LastStatus = status;
                AppendLog($"[corvida] {status.Name} is up ({status.Engine}{(status.Model is null ? "" : ", " + status.Model)})");
                return;
            }
            await Task.Delay(500, ct);
        }
        throw new InvalidOperationException("racka did not answer on its socket within a minute.");
    }

    // A previous Corvida that crashed leaves its agent running; Racka refuses a second instance on the same
    // socket, so end the old one first.
    private async Task TakeOverOrphanAsync(CancellationToken ct)
    {
        if (await _bus!.TryGetStatusAsync(TimeSpan.FromSeconds(2), ct) is not { } orphan) return;

        AppendLog($"[corvida] stopping a leftover instance (pid {orphan.ProcessId})");
        await _bus.CancelAsync(TimeSpan.FromSeconds(5));
        try
        {
            using var old = Process.GetProcessById(orphan.ProcessId);
            Terminate(old);
            if (!old.WaitForExit(GracefulStopTimeout)) old.Kill(entireProcessTree: true);
        }
        catch (ArgumentException) { }          // already gone
        catch (InvalidOperationException) { }
    }

    private async Task WorkLoopAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            ThrowIfProcessExited();
            await RefreshStatusAsync(ct);

            if (_paused)
            {
                SetState(RackaAgentState.Paused);
                await WaitAsync(ct);
                continue;
            }

            var work = await FindWorkAsync();
            if (work is null)
            {
                SetState(RackaAgentState.Sleeping);
                await WaitAsync(ct);
                continue;
            }

            await WorkOnAsync(work.Value.Item, work.Value.Resuming, ct);
        }
    }

    private async Task WaitAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(_host.Store.Settings.PollIntervalSeconds);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var wake = _wake.WaitAsync(cts.Token);
        var delay = Task.Delay(interval, cts.Token);
        await Task.WhenAny(wake, delay, _processExited.Task);
        cts.Cancel();
        try { await wake; } catch (OperationCanceledException) { }
        ct.ThrowIfCancellationRequested();
    }

    private async Task<(AgentWorkItem Item, bool Resuming)?> FindWorkAsync()
    {
        var snapshots = await BoardSnapshot.LoadAllAsync(_host.Boards, _host.Tasks);
        var profile = _host.Store.GetOrCreate(Agent);

        if (profile.ActiveTaskId is { } activeId)
        {
            var active = AgentWorkQueue.ListFor(AgentId, snapshots).FirstOrDefault(i =>
                i.Task.Id == activeId && i.Board.Id == profile.ActiveBoardId &&
                i.Group.Id == (BoardColumns.FindInProgress(i.Board) ?? BoardColumns.FindTodo(i.Board))?.Id);
            if (active is not null) return (active, true);

            // Finished, moved or reassigned while the agent was away: nothing to resume.
            _host.Store.Update(AgentId, p => { p.ActiveTaskId = null; p.ActiveBoardId = null; });
        }

        return AgentWorkQueue.NextTodo(AgentId, snapshots) is { } next ? (next, false) : null;
    }

    private async Task WorkOnAsync(AgentWorkItem item, bool resuming, CancellationToken ct)
    {
        var board = item.Board;
        var task = item.Task;
        var claimedGroup = BoardColumns.FindInProgress(board) ?? item.Group;

        if (!resuming && claimedGroup.Id != task.GroupId)
            await TaskPlacement.MoveAsync(_host.Boards, _host.Tasks, board, task, claimedGroup.Id, AgentId);
        _host.Store.Update(AgentId, p => { p.ActiveTaskId = task.Id; p.ActiveBoardId = board.Id; });

        CurrentTaskTitle = task.Title;
        CurrentBoardName = board.Name;
        SetState(RackaAgentState.Working);
        AppendLog($"[corvida] {(resuming ? "resuming" : "starting")} \"{task.Title}\" on {board.Name}");

        var members = await MembersAsync(board);
        var prompt = RackaPrompt.Build(Agent, board, task, members, resuming);
        var timeoutSeconds = _host.Store.Settings.TaskTimeoutMinutes * 60;

        RackaReply reply;
        try
        {
            reply = await _bus!.AskAsync(
                Guid.NewGuid().ToString("n")[..12], prompt, $"corvida:task:{task.Id}", timeoutSeconds, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stop: the task stays In Progress and ActiveTaskId brings the agent back to it.
            await _bus!.CancelAsync(TimeSpan.FromSeconds(5));
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            ThrowIfProcessExited();
            throw new InvalidOperationException($"Lost the connection to racka: {ex.Message}");
        }

        if (!reply.Success)
        {
            // A timed-out ask keeps running inside Racka; stop it before anyone else gets the task.
            await _bus!.CancelAsync(TimeSpan.FromSeconds(5));
            AppendLog($"[corvida] \"{task.Title}\" failed: {reply.Error}");
        }

        await SettleAsync(board.Id, task.Id, claimedGroup.Id, reply);
        _host.Store.Update(AgentId, p => { p.ActiveTaskId = null; p.ActiveBoardId = null; });
        CurrentTaskTitle = null;
        CurrentBoardName = null;
        await RefreshStatusAsync(ct);
    }

    // The agent should have completed the task or handed it on; if it is still where Corvida put it, a person
    // has to look at it.
    private async Task SettleAsync(string boardId, string taskId, string claimedGroupId, RackaReply reply)
    {
        var board = (await _host.Boards.GetBoardsAsync()).FirstOrDefault(b => b.Id == boardId);
        var task = board is null ? null : await _host.Tasks.GetTaskAsync(boardId, taskId);
        if (board is null || task is null) return;
        if (task.AssignedAgentId != AgentId || task.GroupId != claimedGroupId) return;

        var todo = BoardColumns.FindTodo(board);
        if (todo is null) return;

        var note = reply.Success
            ? "The agent ended without completing the task or handing it on. Its last answer:\n\n" + Quote(reply.Output)
            : "The agent could not finish the task: " + (reply.Error ?? "unknown error") +
              (string.IsNullOrWhiteSpace(reply.Output) ? "" : "\n\n" + Quote(reply.Output));
        task.Description = TaskPlacement.AppendSection(
            task.Description, $"Handoff from {Agent.Name} to {ReservedAgents.HumanName}", note);
        await TaskPlacement.MoveAsync(_host.Boards, _host.Tasks, board, task, todo.Id, ReservedAgents.HumanId);
        AppendLog($"[corvida] \"{task.Title}\" handed to {ReservedAgents.HumanName}");
    }

    private static string Quote(string text) =>
        string.Join('\n', text.Trim().Split('\n').Select(l => "> " + l));

    private async Task<List<Agent>> MembersAsync(Board board)
    {
        var all = await _host.Agents.GetAgentsAsync();
        var members = all.Where(a => ReservedAgents.IsMember(board, a.Id)).ToList();
        if (members.All(a => !ReservedAgents.IsHuman(a.Id))) members.Insert(0, ReservedAgents.CreateHuman());
        return members;
    }

    private async Task RefreshStatusAsync(CancellationToken ct)
    {
        if (_bus is not null && await _bus.TryGetStatusAsync(TimeSpan.FromSeconds(2), ct) is { } status)
        {
            LastStatus = status;
            Raise();
        }
    }

    private void ThrowIfProcessExited()
    {
        if (_process is { HasExited: true } process)
            throw new InvalidOperationException($"racka exited unexpectedly (code {process.ExitCode}); see the log.");
    }

    private async Task EndProcessAsync()
    {
        var process = _process;
        _process = null;
        if (process is null) return;

        try
        {
            if (!process.HasExited)
            {
                if (_bus is not null) await _bus.CancelAsync(TimeSpan.FromSeconds(3));
                Terminate(process);
                using var cts = new CancellationTokenSource(GracefulStopTimeout);
                try { await process.WaitForExitAsync(cts.Token); }
                catch (OperationCanceledException) { process.Kill(entireProcessTree: true); }
            }
            AppendLog($"[corvida] racka stopped (code {process.ExitCode})");
        }
        catch (InvalidOperationException) { }
        finally
        {
            process.Dispose();
        }
    }

    // SIGTERM lets Racka finish its requests, cancel the task (and the claude/codex child it runs) and remove its
    // socket; Process.Kill would leave the socket and the CLI child behind.
    private static void Terminate(Process process)
    {
        try
        {
            if (!OperatingSystem.IsWindows() && SysKill(process.Id, SigTerm) == 0) return;
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
    }

    private const int SigTerm = 15;

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int SysKill(int pid, int sig);

    private void SetState(RackaAgentState state)
    {
        State = state;
        Raise();
    }

    private void AppendLog(string line)
    {
        lock (_log)
        {
            _log.Enqueue(line);
            while (_log.Count > LogCapacity) _log.Dequeue();
        }
        Raise();
    }

    private void Raise() => Changed?.Invoke();
}
