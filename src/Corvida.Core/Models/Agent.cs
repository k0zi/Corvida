namespace Corvida.Models;

public class Agent
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Personality { get; set; } = string.Empty;
    public string Color { get; set; } = "#4C6EF5";
    public string? AvatarDataUri { get; set; }

    /// <summary>
    /// True for a member that Racka runs as an autonomous agent (desktop app, Racka page). The machine-specific
    /// run settings (engine, model, working folder) are not here: they live with the desktop that runs it.
    /// </summary>
    public bool IsAiAgent { get; set; }
}
