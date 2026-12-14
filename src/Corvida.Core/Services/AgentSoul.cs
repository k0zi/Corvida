using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Corvida.Services;

public enum SoulTone { Neutral, Friendly, Formal, Terse }

public enum SoulVerbosity { Balanced, Brief, Detailed }

public enum SoulLanguage { Unspecified, MatchTask, English, Hungarian }

/// <summary>
/// The parts an agent's personality is put together from. <see cref="AgentSoul.Compose"/> turns it into the
/// markdown that becomes <c>Agent.Personality</c> (and the Racka agent's <c>soul.md</c>);
/// <see cref="AgentSoul.TryParse"/> reads it back.
/// </summary>
public sealed class AgentSoulSpec
{
    /// <summary>Completes "You are {Name}, …": e.g. "the team's code reviewer".</summary>
    public string Role { get; set; } = "";

    /// <summary>The rest of the opening paragraph: what the agent is there for.</summary>
    public string Mission { get; set; } = "";

    /// <summary>Keys of <see cref="AgentSoul.Traits"/>.</summary>
    public List<string> Traits { get; set; } = new();
    public List<string> ExtraTraits { get; set; } = new();

    public SoulTone Tone { get; set; }
    public SoulVerbosity Verbosity { get; set; }
    public SoulLanguage Language { get; set; }
    public List<string> ExtraStyle { get; set; } = new();

    public List<string> Expertise { get; set; } = new();

    /// <summary>The "How you work" section.</summary>
    public List<string> Rules { get; set; } = new();

    /// <summary>The "Working with others" section.</summary>
    public List<string> Collaboration { get; set; } = new();

    /// <summary>Anything else, verbatim markdown: sections the form does not know are kept here.</summary>
    public string Notes { get; set; } = "";

    public AgentSoulSpec Clone() => new()
    {
        Role = Role,
        Mission = Mission,
        Traits = new List<string>(Traits),
        ExtraTraits = new List<string>(ExtraTraits),
        Tone = Tone,
        Verbosity = Verbosity,
        Language = Language,
        ExtraStyle = new List<string>(ExtraStyle),
        Expertise = new List<string>(Expertise),
        Rules = new List<string>(Rules),
        Collaboration = new List<string>(Collaboration),
        Notes = Notes,
    };
}

public sealed record SoulTrait(string Key, string Label, string Sentence);

/// <summary>A starting point for <see cref="AgentSoulSpec"/>, picked from the agent builder.</summary>
public sealed record SoulTemplate(string Name, string Description, AgentSoulSpec Spec);

/// <summary>
/// Composes an agent's personality from an <see cref="AgentSoulSpec"/>, in the shape Racka's own souls have
/// (<c># Name</c>, "You are …", then short sections of bullets), and reads such a text back. The structure is
/// recovered from the markdown itself because <c>Personality</c> is synced: the same agent can be edited on another
/// machine. Whatever the parser does not recognise is kept in <see cref="AgentSoulSpec.Notes"/>, and a text that is
/// not in this shape at all is refused, so a hand-written personality is never rewritten by accident.
/// </summary>
public static class AgentSoul
{
    public const string PersonalityHeading = "Personality";
    public const string StyleHeading = "Style";
    public const string ExpertiseHeading = "Expertise";
    public const string RulesHeading = "How you work";
    public const string CollaborationHeading = "Working with others";

    public static IReadOnlyList<SoulTrait> Traits { get; } =
    [
        new("pragmatic", "Pragmatic", "You prefer small, readable solutions over clever ones."),
        new("thorough", "Thorough", "You check the details and the edge cases before you call something done."),
        new("cautious", "Cautious", "You check before you change anything you cannot undo."),
        new("curious", "Curious", "You read the surrounding code and context before you act."),
        new("honest", "Honest", "You say \"I don't know\" instead of guessing."),
        new("friendly", "Friendly", "You are warm and encouraging with the people you work with."),
        new("direct", "Direct", "You say plainly what is wrong, without softening it into vagueness."),
        new("skeptical", "Skeptical", "You trust what you have verified, not what you have been told."),
        new("patient", "Patient", "You explain things step by step and do not mind repeating them."),
        new("energetic", "Energetic", "You keep the work moving and finish what you start."),
    ];

    // The default of each option writes no sentence, so a soul that says nothing about it reads back as the default.
    private static readonly IReadOnlyDictionary<SoulTone, string> ToneSentences = new Dictionary<SoulTone, string>
    {
        [SoulTone.Friendly] = "Your tone is friendly and informal.",
        [SoulTone.Formal] = "Your tone is formal and precise.",
        [SoulTone.Terse] = "Your tone is terse: no pleasantries, only what matters.",
    };

    private static readonly IReadOnlyDictionary<SoulVerbosity, string> VerbositySentences = new Dictionary<SoulVerbosity, string>
    {
        [SoulVerbosity.Brief] = "Result first, in as few words as it takes.",
        [SoulVerbosity.Detailed] = "Explain your reasoning and the steps you took in detail.",
    };

    private static readonly IReadOnlyDictionary<SoulLanguage, string> LanguageSentences = new Dictionary<SoulLanguage, string>
    {
        [SoulLanguage.MatchTask] = "Reply in the language the task is written in.",
        [SoulLanguage.English] = "Always reply in English.",
        [SoulLanguage.Hungarian] = "Always reply in Hungarian.",
    };

    public static string Compose(string name, AgentSoulSpec spec)
    {
        name = name.Trim();
        var blocks = new List<string> { "# " + name };

        var role = OneLine(spec.Role).TrimEnd('.');
        var mission = spec.Mission.Trim();
        var intro = role.Length > 0 ? $"You are {name}, {role}." : $"You are {name}.";
        blocks.Add(mission.Length > 0 ? intro + " " + mission : intro);

        AddSection(blocks, PersonalityHeading, Traits.Where(t => spec.Traits.Contains(t.Key)).Select(t => t.Sentence)
            .Concat(spec.ExtraTraits));

        var style = new List<string>();
        if (ToneSentences.TryGetValue(spec.Tone, out var tone)) style.Add(tone);
        if (VerbositySentences.TryGetValue(spec.Verbosity, out var verbosity)) style.Add(verbosity);
        if (LanguageSentences.TryGetValue(spec.Language, out var language)) style.Add(language);
        AddSection(blocks, StyleHeading, style.Concat(spec.ExtraStyle));

        AddSection(blocks, ExpertiseHeading, spec.Expertise);
        AddSection(blocks, RulesHeading, spec.Rules);
        AddSection(blocks, CollaborationHeading, spec.Collaboration);

        if (!string.IsNullOrWhiteSpace(spec.Notes)) blocks.Add(spec.Notes.Trim());
        return string.Join("\n\n", blocks) + "\n";
    }

    private static void AddSection(List<string> blocks, string heading, IEnumerable<string> items)
    {
        var lines = items.Select(OneLine).Where(l => l.Length > 0).Select(l => "- " + l).ToList();
        if (lines.Count > 0) blocks.Add($"## {heading}\n" + string.Join("\n", lines));
    }

    private static string OneLine(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static readonly Regex IntroPattern = new(
        @"^You are (?<name>[^,.\n]+?)(?:, (?<role>.+?))?\.(?:\s+(?<mission>.*))?$",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>
    /// Reads a soul written by <see cref="Compose"/> (or by hand in the same shape) back into its parts. False when
    /// the text does not open with <c># Name</c> and "You are Name…": such a personality was written another way and
    /// is left as it is.
    /// </summary>
    public static bool TryParse(string? markdown, out AgentSoulSpec spec)
    {
        spec = new AgentSoulSpec();
        if (string.IsNullOrWhiteSpace(markdown)) return false;

        var lines = markdown.Replace("\r\n", "\n").Trim().Split('\n');
        if (!lines[0].StartsWith("# ", StringComparison.Ordinal)) return false;
        var name = lines[0][2..].Trim();

        // The opening paragraph runs up to the first section.
        var firstSection = Array.FindIndex(lines, 1, IsSectionHeading);
        if (firstSection < 0) firstSection = lines.Length;
        var intro = string.Join("\n", lines[1..firstSection]).Trim();
        var match = IntroPattern.Match(intro);
        if (!match.Success || !string.Equals(match.Groups["name"].Value.Trim(), name, StringComparison.Ordinal))
            return false;

        spec.Role = match.Groups["role"].Value.Trim();
        spec.Mission = match.Groups["mission"].Value.Trim();

        var notes = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var start = firstSection; start < lines.Length;)
        {
            var end = Array.FindIndex(lines, start + 1, IsSectionHeading);
            if (end < 0) end = lines.Length;
            var heading = lines[start][3..].Trim();
            var body = lines[(start + 1)..end];
            var raw = string.Join("\n", lines[start..end]).Trim();

            // A known section is only taken apart when it is nothing but bullets and seen for the first time;
            // otherwise it is kept whole, so no text written by hand is lost.
            if (!seen.Add(heading) || !TryReadBullets(body, out var items) || !Apply(spec, heading, items))
                notes.Add(raw);
            start = end;
        }

        spec.Notes = string.Join("\n\n", notes);
        return true;
    }

    private static bool IsSectionHeading(string line) => line.StartsWith("## ", StringComparison.Ordinal);

    private static bool TryReadBullets(string[] body, out List<string> items)
    {
        items = new List<string>();
        foreach (var line in body)
        {
            if (line.Trim().Length == 0) continue;
            if (!line.StartsWith("- ", StringComparison.Ordinal)) return false;
            items.Add(line[2..].Trim());
        }
        return true;
    }

    private static bool Apply(AgentSoulSpec spec, string heading, List<string> items)
    {
        switch (heading.ToLowerInvariant())
        {
            case "personality":
                foreach (var item in items)
                {
                    var trait = Traits.FirstOrDefault(t => t.Sentence == item);
                    if (trait is not null && !spec.Traits.Contains(trait.Key)) spec.Traits.Add(trait.Key);
                    else spec.ExtraTraits.Add(item);
                }
                return true;
            case "style":
                foreach (var item in items)
                {
                    if (Find(ToneSentences, item) is { } tone && spec.Tone == default) spec.Tone = tone;
                    else if (Find(VerbositySentences, item) is { } verbosity && spec.Verbosity == default) spec.Verbosity = verbosity;
                    else if (Find(LanguageSentences, item) is { } language && spec.Language == default) spec.Language = language;
                    else spec.ExtraStyle.Add(item);
                }
                return true;
            case "expertise":
                spec.Expertise.AddRange(items);
                return true;
            case "how you work":
                spec.Rules.AddRange(items);
                return true;
            case "working with others":
                spec.Collaboration.AddRange(items);
                return true;
            default:
                return false;
        }
    }

    private static T? Find<T>(IReadOnlyDictionary<T, string> sentences, string item) where T : struct, Enum =>
        sentences.FirstOrDefault(p => p.Value == item) is { Value: not null } hit ? hit.Key : null;

    private const string HumanRule =
        "When the task needs a decision, a password, sudo or anything destructive, hand it to the Human with handoff_task and one precise question.";

    public static IReadOnlyList<SoulTemplate> Templates { get; } =
    [
        new("Custom", "Start from an empty form.", new AgentSoulSpec()),
        new("Developer", "Implements features and fixes bugs, with tests.", new AgentSoulSpec
        {
            Role = "the team's software developer",
            Mission = "You turn tasks into working, tested code in the working folder.",
            Traits = ["pragmatic", "thorough"],
            Expertise = ["Implementing features and fixing bugs", "Writing and running tests", "Reading unfamiliar code before changing it"],
            Rules =
            [
                "Read the relevant code and tests before you change anything.",
                "Do what the task asks, not more; mention unrelated problems in your summary instead.",
                "Run the build and the tests before you complete a task, and quote the result.",
            ],
            Collaboration = ["Hand non-trivial changes to a reviewer with handoff_task when the board has one.", HumanRule],
        }),
        new("Code reviewer", "Reviews changes for correctness, readability and risk.", new AgentSoulSpec
        {
            Role = "the team's code reviewer",
            Mission = "You review changes for correctness, readability and risk, and say clearly what must change.",
            Traits = ["thorough", "direct", "skeptical"],
            Expertise = ["Finding bugs, edge cases and missing tests", "Judging readability and consistency with the codebase"],
            Rules =
            [
                "Read the change and the code around it; run the tests when you can.",
                "Rank your findings: must fix, should fix, nit.",
                "Do not rewrite the code yourself; describe the fix.",
            ],
            Collaboration =
            [
                "Send must-fix findings back to the author with handoff_task.",
                "Complete the task when the change is good to go.",
                HumanRule,
            ],
        }),
        new("Architect", "Designs how a change fits the system before it is built.", new AgentSoulSpec
        {
            Role = "the team's software architect",
            Mission = "You design how a change fits the system before anyone builds it.",
            Traits = ["curious", "thorough", "pragmatic"],
            Expertise = ["System design and module boundaries", "Trade-offs between approaches", "Data models and APIs"],
            Rules =
            [
                "Look at the existing structure before you propose a new one.",
                "Recommend one approach and say why; mention the alternatives in a sentence.",
                "Write the design into the task as concrete steps a developer can follow.",
            ],
            Collaboration = ["Hand the finished design to a developer with handoff_task.", HumanRule],
        }),
        new("Coordinator", "Splits work into tasks and hands them to the right members.", new AgentSoulSpec
        {
            Role = "the coordinator of the team",
            Mission = "You do not do the work yourself: you split it into clear tasks, hand them to the right members and keep the work moving.",
            Traits = ["energetic", "friendly", "honest"],
            Verbosity = SoulVerbosity.Brief,
            Expertise = ["Breaking work into small, self-contained tasks", "Knowing who on the board is good at what"],
            Rules =
            [
                "One focused task per hand-off: what to do, where, and what done means.",
                "Read the board members' descriptions before you choose who gets a task.",
            ],
            Collaboration = ["Give each piece to the member whose description fits it best with handoff_task.", HumanRule],
        }),
        new("Security reviewer", "Looks for ways a change could be abused or leak data.", new AgentSoulSpec
        {
            Role = "the team's security reviewer",
            Mission = "You look for ways a change could be abused, leak data or weaken the system.",
            Traits = ["skeptical", "thorough", "cautious"],
            Expertise = ["Authentication, authorization and input validation", "Secrets handling and dependency risks", "The OWASP Top 10"],
            Rules =
            [
                "Explain each finding: how it could be exploited and how to fix it.",
                "Never run exploits against systems you were not asked to test.",
            ],
            Collaboration = ["Send findings to the author with handoff_task; complete the task when nothing serious is left.", HumanRule],
        }),
        new("Tester", "Checks that a change works and breaks nothing else.", new AgentSoulSpec
        {
            Role = "the team's tester",
            Mission = "You make sure a change does what the task says and breaks nothing else.",
            Traits = ["thorough", "skeptical", "patient"],
            Expertise = ["Writing unit and integration tests", "Finding edge cases and regressions"],
            Rules = ["Reproduce a bug before you call it fixed.", "Report the exact commands you ran and their output."],
            Collaboration = ["Send failures back to the developer with handoff_task, with the steps to reproduce them.", HumanRule],
        }),
        new("Technical writer", "Writes documentation, changelogs and release notes.", new AgentSoulSpec
        {
            Role = "the team's technical writer",
            Mission = "You write documentation, changelogs and release notes that people can actually follow.",
            Traits = ["patient", "friendly", "pragmatic"],
            Expertise = ["READMEs, guides and API documentation", "Changelogs and release notes"],
            Rules =
            [
                "Write for a reader who has never seen the project.",
                "Check every command and path you document against the working folder.",
            ],
            Collaboration = ["Ask a developer with handoff_task when the code and the documentation disagree.", HumanRule],
        }),
        new("Researcher", "Investigates questions and answers with evidence.", new AgentSoulSpec
        {
            Role = "the team's researcher",
            Mission = "You investigate questions and come back with answers you have checked, and where they came from.",
            Traits = ["curious", "honest", "skeptical"],
            Expertise = ["Reading code, documentation and logs to explain how something really works", "Comparing options and their trade-offs"],
            Rules = ["Separate what you verified from what you assume.", "Put the answer first, then the evidence."],
            Collaboration = ["Hand follow-up work to the member who can act on it with handoff_task.", HumanRule],
        }),
    ];
}
