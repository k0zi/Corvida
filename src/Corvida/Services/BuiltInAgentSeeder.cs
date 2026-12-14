using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Corvida.Models;

namespace Corvida.Services;

public static class BuiltInAgentSeeder
{
    public const string IdPrefix = "builtin-";

    public static bool IsBuiltIn(string? agentId) => agentId?.StartsWith(IdPrefix, StringComparison.Ordinal) == true;

    private static string TemplatesDir => Path.Combine(AppContext.BaseDirectory, "Agents");

    /// <summary>The ids the bundled templates seed, e.g. <c>builtin-developer</c>.</summary>
    public static IReadOnlyList<string> TemplateIds() => Directory.Exists(TemplatesDir)
        ? Directory.GetFiles(TemplatesDir, "*.md").Select(f => IdPrefix + Path.GetFileNameWithoutExtension(f)).Order().ToList()
        : [];

    private static readonly Dictionary<string, string> Colors = new()
    {
        ["developer"] = "#1971C2",
        ["code-reviewer"] = "#0CA678",
        ["orchestrator"] = "#7048E8",
        ["architect"] = "#F59F00",
        ["security-reviewer"] = "#F03E3E",
    };

    public static async Task EnsureSeededAsync(IAgentService agentService)
    {
        var templatesDir = TemplatesDir;
        if (!Directory.Exists(templatesDir)) return;

        var existingIds = (await agentService.GetAgentsAsync()).Select(a => a.Id).ToHashSet();

        foreach (var file in Directory.GetFiles(templatesDir, "*.md"))
        {
            var slug = Path.GetFileNameWithoutExtension(file);
            var id = IdPrefix + slug;
            if (existingIds.Contains(id)) continue;

            var (name, description, body) = SkillMarkdownSerializer.Parse(await File.ReadAllTextAsync(file));

            await agentService.SaveAgentAsync(new Agent
            {
                Id = id,
                Name = name,
                Description = description,
                Personality = body,
                Color = Colors.GetValueOrDefault(slug, "#4C6EF5"),
                // The templates are AI roles; whether one actually runs is still up to the Racka page.
                IsAiAgent = true,
            });
        }
    }

    /// <summary>
    /// True when a bundled agent is missing or not an AI agent, i.e. <see cref="AddToRackaAsync"/> would change
    /// something.
    /// </summary>
    public static bool CanAddToRacka(IReadOnlyCollection<Agent> agents) =>
        TemplateIds().Any(id => agents.FirstOrDefault(a => a.Id == id) is not { IsAiAgent: true });

    /// <summary>
    /// Makes the bundled agents Racka agents: seeds any that are missing (seeded agents already are AI agents) and
    /// switches <see cref="Agent.IsAiAgent"/> on for the ones that exist. Their personality, the template's text, is
    /// left as it is. Returns the agents that changed.
    /// </summary>
    public static async Task<List<Agent>> AddToRackaAsync(IAgentService agentService)
    {
        var before = (await agentService.GetAgentsAsync()).Select(a => a.Id).ToHashSet();
        await EnsureSeededAsync(agentService);

        var changed = new List<Agent>();
        var ids = TemplateIds();
        foreach (var agent in await agentService.GetAgentsAsync())
        {
            if (!ids.Contains(agent.Id)) continue;
            if (!agent.IsAiAgent)
            {
                agent.IsAiAgent = true;
                await agentService.SaveAgentAsync(agent);
                changed.Add(agent);
            }
            else if (!before.Contains(agent.Id))
            {
                changed.Add(agent);
            }
        }
        return changed;
    }
}
