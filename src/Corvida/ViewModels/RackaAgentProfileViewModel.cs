using System;
using System.Collections.Generic;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Corvida.Services.Racka;

namespace Corvida.ViewModels;

/// <summary>How this desktop runs one AI agent: engine, model, working folder and permissions.</summary>
public partial class RackaAgentProfileViewModel : ViewModelBase
{
    private readonly RackaAgentSupervisor _supervisor;
    private readonly RackaProfileStore _store;
    private readonly Action _onBack;
    private readonly RackaProfile _profile;

    [ObservableProperty] private string _engine;
    [ObservableProperty] private string _model;
    [ObservableProperty] private string _effort;
    [ObservableProperty] private string _workdir;
    [ObservableProperty] private string _permissionMode;
    [ObservableProperty] private string _allowedTools;
    [ObservableProperty] private string _maxBudgetUsd;
    [ObservableProperty] private string _codexSandbox;
    [ObservableProperty] private string _openAiBaseUrl;
    [ObservableProperty] private string _openAiApiKeyEnv;
    [ObservableProperty] private decimal? _maxIterations;
    [ObservableProperty] private bool _autoStart;
    [ObservableProperty] private string? _errorMessage;

    public RackaAgentProfileViewModel(RackaAgentSupervisor supervisor, RackaProfileStore store, Action onBack)
    {
        _supervisor = supervisor;
        _store = store;
        _onBack = onBack;
        _profile = store.GetOrCreate(supervisor.Agent);

        _engine = _profile.Engine;
        _model = _profile.Model ?? "";
        _effort = _profile.Effort ?? "";
        _workdir = _profile.Workdir;
        _permissionMode = _profile.PermissionMode;
        _allowedTools = _profile.AllowedTools;
        _maxBudgetUsd = _profile.MaxBudgetUsd?.ToString(CultureInfo.InvariantCulture) ?? "";
        _codexSandbox = _profile.CodexSandbox;
        _openAiBaseUrl = _profile.OpenAiBaseUrl ?? "";
        _openAiApiKeyEnv = _profile.OpenAiApiKeyEnv ?? "";
        _maxIterations = _profile.MaxIterations;
        _autoStart = _profile.AutoStart;
    }

    public string AgentName => _supervisor.Agent.Name;
    public string RackaName => _profile.RackaName;
    public string AgentFolder => RackaAgentDirectory.PathFor(_profile);

    public IReadOnlyList<string> Engines => RackaEngines.All;
    public IReadOnlyList<string> Efforts { get; } = ["", "low", "medium", "high", "xhigh", "max"];
    public IReadOnlyList<string> PermissionModes { get; } = ["acceptEdits", "auto", "dontAsk", "bypassPermissions", "plan"];
    public IReadOnlyList<string> CodexSandboxes { get; } = ["read-only", "workspace-write", "danger-full-access"];

    public bool IsClaudeCode => Engine == RackaEngines.ClaudeCode;
    public bool IsCodex => Engine == RackaEngines.Codex;
    public bool IsOpenAi => Engine == RackaEngines.OpenAi;
    public bool IsApiEngine => Engine is RackaEngines.Anthropic or RackaEngines.OpenAi;
    public bool IsRunning => _supervisor.IsRunning;

    partial void OnEngineChanged(string value)
    {
        OnPropertyChanged(nameof(IsClaudeCode));
        OnPropertyChanged(nameof(IsCodex));
        OnPropertyChanged(nameof(IsOpenAi));
        OnPropertyChanged(nameof(IsApiEngine));
    }

    [RelayCommand]
    private void Save()
    {
        decimal? budget = null;
        if (!string.IsNullOrWhiteSpace(MaxBudgetUsd))
        {
            if (!decimal.TryParse(MaxBudgetUsd.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            {
                ErrorMessage = "The budget must be a positive number of dollars, or empty for no limit.";
                return;
            }
            budget = parsed;
        }
        if (Engine == RackaEngines.OpenAi && string.IsNullOrWhiteSpace(Model))
        {
            ErrorMessage = "The openai engine needs a model name (e.g. qwen3:8b for Ollama).";
            return;
        }
        if (string.IsNullOrWhiteSpace(Workdir))
        {
            ErrorMessage = "Choose a working folder.";
            return;
        }

        _profile.Engine = Engine;
        _profile.Model = Blank(Model);
        _profile.Effort = Blank(Effort);
        _profile.Workdir = Workdir.Trim();
        _profile.PermissionMode = PermissionMode;
        _profile.AllowedTools = AllowedTools.Trim();
        _profile.MaxBudgetUsd = budget;
        _profile.CodexSandbox = CodexSandbox;
        _profile.OpenAiBaseUrl = Blank(OpenAiBaseUrl);
        _profile.OpenAiApiKeyEnv = Blank(OpenAiApiKeyEnv);
        _profile.MaxIterations = (int)Math.Clamp(MaxIterations ?? 40, 1, 500);

        // Keep what the supervisor changed meanwhile (the task it is on), take everything else from the form.
        _store.Update(_profile.AgentId, stored =>
        {
            stored.Engine = _profile.Engine;
            stored.Model = _profile.Model;
            stored.Effort = _profile.Effort;
            stored.Workdir = _profile.Workdir;
            stored.PermissionMode = _profile.PermissionMode;
            stored.AllowedTools = _profile.AllowedTools;
            stored.MaxBudgetUsd = _profile.MaxBudgetUsd;
            stored.CodexSandbox = _profile.CodexSandbox;
            stored.OpenAiBaseUrl = _profile.OpenAiBaseUrl;
            stored.OpenAiApiKeyEnv = _profile.OpenAiApiKeyEnv;
            stored.MaxIterations = _profile.MaxIterations;
            stored.AutoStart = AutoStart;
        });
        ErrorMessage = null;
        _onBack();
    }

    [RelayCommand]
    private void GoBack() => _onBack();

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
