using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Corvida.Models;

namespace Corvida.Services.Racka;

/// <summary>
/// How this machine runs one AI agent. Machine-specific on purpose — a working folder, a CLI login or a local
/// model server belongs to one desktop — so it is kept beside the app, not on the synced <see cref="Agent"/>.
/// </summary>
public sealed class RackaProfile
{
    public string AgentId { get; set; } = "";

    /// <summary>The agent's name on the Racka bus and the name of its folder; fixed once chosen, so renaming the
    /// Corvida agent keeps its Racka memory and sessions.</summary>
    public string RackaName { get; set; } = "";

    public string Engine { get; set; } = RackaEngines.ClaudeCode;
    public string? Model { get; set; }
    public string? Effort { get; set; }
    public string Workdir { get; set; } = RackaPaths.DefaultWorkdir;

    // claude-code
    public string PermissionMode { get; set; } = "acceptEdits";
    public string AllowedTools { get; set; } = "Read, Grep, Glob, Edit, Write";
    public decimal? MaxBudgetUsd { get; set; }

    // codex
    public string CodexSandbox { get; set; } = "workspace-write";

    // openai (any compatible server: Ollama, LM Studio, vLLM)
    public string? OpenAiBaseUrl { get; set; }
    public string? OpenAiApiKeyEnv { get; set; }

    /// <summary>API engines: tool-loop rounds per task.</summary>
    public int MaxIterations { get; set; } = 40;

    /// <summary>Start with the app. Starting or stopping the agent on the Racka page sets it.</summary>
    public bool AutoStart { get; set; }

    /// <summary>The task this agent took and has not finished, so a restart continues it rather than starting
    /// another one.</summary>
    public string? ActiveTaskId { get; set; }
    public string? ActiveBoardId { get; set; }
}

public static class RackaEngines
{
    public const string ClaudeCode = "claude-code";
    public const string Codex = "codex";
    public const string Anthropic = "anthropic";
    public const string OpenAi = "openai";

    public static readonly IReadOnlyList<string> All = [ClaudeCode, Codex, Anthropic, OpenAi];
}

/// <summary>Settings that apply to every Racka agent of this desktop.</summary>
public sealed class RackaSettings
{
    /// <summary>The <c>racka</c> executable; empty means look it up on PATH and in <c>~/.dotnet/tools</c>.</summary>
    public string? RackaExecutable { get; set; }

    /// <summary>Path to <c>Corvida.Mcp.csproj</c>, for a source build that has no bundled MCP server.</summary>
    public string? McpProjectPath { get; set; }

    /// <summary>How often a sleeping agent looks at the boards without being woken by a change.</summary>
    public int PollIntervalSeconds { get; set; } = 60;

    /// <summary>The longest one task may run before it is cancelled and handed to the Human.</summary>
    public int TaskTimeoutMinutes { get; set; } = 240;

    /// <summary>
    /// The built-in agents were made Racka agents once on this desktop (<c>BuiltInAgentSeeder.AddToRackaAsync</c>).
    /// Kept apart from the settings form, so switching one off afterwards is not undone at the next start.
    /// </summary>
    public bool BuiltInAgentsAdded { get; set; }

    public List<RackaProfile> Profiles { get; set; } = new();
}

public static class RackaPaths
{
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Corvida", "racka");

    public static string AgentsRoot => Path.Combine(Root, "agents");

    public static string SettingsFile => Path.Combine(Root, "racka.json");

    /// <summary>Shared by default, so an agent that takes over a task finds the files the previous one left.</summary>
    public static string DefaultWorkdir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CorvidaWorkspace");

    /// <summary>
    /// The socket folder. Separate from the user's own Racka herd (<c>$XDG_RUNTIME_DIR/racka</c>) so Corvida's
    /// agents cannot collide with theirs by name. A Unix socket path is limited to 107 bytes, hence a short base.
    /// </summary>
    public static string RuntimeDir
    {
        get
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            return !string.IsNullOrEmpty(xdg)
                ? Path.Combine(xdg, "corvida-racka")
                : Path.Combine(Path.GetTempPath(), "corvida-racka-" + Environment.UserName);
        }
    }

    public static string SocketPath(string rackaName) => Path.Combine(RuntimeDir, rackaName + ".sock");
}

/// <summary>Reads and writes <see cref="RackaSettings"/>; safe to call from the supervisors' threads.</summary>
public sealed class RackaProfileStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly Regex RackaNamePattern = new("^[a-z0-9][a-z0-9_-]{0,31}$");

    private readonly object _gate = new();
    private RackaSettings _settings;

    public RackaProfileStore()
    {
        _settings = Load();
    }

    /// <summary>A copy of the global settings, without the profiles.</summary>
    public RackaSettings Settings
    {
        get
        {
            lock (_gate)
                return new RackaSettings
                {
                    RackaExecutable = _settings.RackaExecutable,
                    McpProjectPath = _settings.McpProjectPath,
                    PollIntervalSeconds = _settings.PollIntervalSeconds,
                    TaskTimeoutMinutes = _settings.TaskTimeoutMinutes,
                };
        }
    }

    public void SaveSettings(RackaSettings settings)
    {
        lock (_gate)
        {
            _settings.RackaExecutable = string.IsNullOrWhiteSpace(settings.RackaExecutable) ? null : settings.RackaExecutable.Trim();
            _settings.McpProjectPath = string.IsNullOrWhiteSpace(settings.McpProjectPath) ? null : settings.McpProjectPath.Trim();
            _settings.PollIntervalSeconds = Math.Clamp(settings.PollIntervalSeconds, 5, 3600);
            _settings.TaskTimeoutMinutes = Math.Clamp(settings.TaskTimeoutMinutes, 1, 24 * 60);
            Write();
        }
    }

    public bool BuiltInAgentsAdded
    {
        get { lock (_gate) return _settings.BuiltInAgentsAdded; }
    }

    public void MarkBuiltInAgentsAdded()
    {
        lock (_gate)
        {
            _settings.BuiltInAgentsAdded = true;
            Write();
        }
    }

    /// <summary>The agent's profile (a copy), created with defaults and a unique Racka name the first time.</summary>
    public RackaProfile GetOrCreate(Agent agent)
    {
        lock (_gate)
        {
            var profile = _settings.Profiles.FirstOrDefault(p => p.AgentId == agent.Id);
            if (profile is null)
            {
                profile = new RackaProfile { AgentId = agent.Id, RackaName = UniqueName(agent) };
                _settings.Profiles.Add(profile);
                Write();
            }
            return Clone(profile);
        }
    }

    /// <summary>Replaces the stored profile; the Racka name is never changed here.</summary>
    public void Save(RackaProfile profile)
    {
        lock (_gate)
        {
            var index = _settings.Profiles.FindIndex(p => p.AgentId == profile.AgentId);
            var copy = Clone(profile);
            if (index < 0)
                _settings.Profiles.Add(copy);
            else
            {
                copy.RackaName = _settings.Profiles[index].RackaName;
                _settings.Profiles[index] = copy;
            }
            Write();
        }
    }

    /// <summary>Changes one field of the stored profile without overwriting edits made elsewhere meanwhile.</summary>
    public void Update(string agentId, Action<RackaProfile> change)
    {
        lock (_gate)
        {
            var profile = _settings.Profiles.FirstOrDefault(p => p.AgentId == agentId);
            if (profile is null) return;
            change(profile);
            Write();
        }
    }

    private string UniqueName(Agent agent)
    {
        var taken = _settings.Profiles.Select(p => p.RackaName).ToHashSet();
        var slug = Fit(AgentSlug.For(agent), 32);
        if (RackaNamePattern.IsMatch(slug) && !taken.Contains(slug)) return slug;

        var disambiguated = AgentSlug.Disambiguate("x", agent)[2..];      // the stable hash alone
        var name = $"{Fit(slug, 31 - disambiguated.Length)}-{disambiguated}".TrimStart('-');
        return RackaNamePattern.IsMatch(name) && !taken.Contains(name) ? name : "agent-" + disambiguated;
    }

    private static string Fit(string value, int max) => (value.Length <= max ? value : value[..max]).Trim('-');

    private static RackaProfile Clone(RackaProfile p) =>
        JsonSerializer.Deserialize<RackaProfile>(JsonSerializer.Serialize(p, JsonOpts), JsonOpts)!;

    private static RackaSettings Load()
    {
        try
        {
            if (File.Exists(RackaPaths.SettingsFile))
                return JsonSerializer.Deserialize<RackaSettings>(File.ReadAllText(RackaPaths.SettingsFile), JsonOpts)
                       ?? new RackaSettings();
        }
        catch (JsonException)
        {
            // A damaged file is replaced on the next save rather than stopping the app.
        }
        return new RackaSettings();
    }

    private void Write()
    {
        Directory.CreateDirectory(RackaPaths.Root);
        var tmp = RackaPaths.SettingsFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_settings, JsonOpts));
        File.Move(tmp, RackaPaths.SettingsFile, overwrite: true);
    }
}
