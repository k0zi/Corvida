using Corvida.Services;

namespace Corvida.Core.Tests;

public class AgentSoulTests
{
    public static TheoryData<string> TemplateNames()
    {
        var data = new TheoryData<string>();
        foreach (var template in AgentSoul.Templates) data.Add(template.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(TemplateNames))]
    public void Every_template_reads_back_to_the_same_soul(string templateName)
    {
        var spec = AgentSoul.Templates.Single(t => t.Name == templateName).Spec.Clone();
        spec.Tone = SoulTone.Formal;
        spec.Language = SoulLanguage.Hungarian;
        var soul = AgentSoul.Compose("Dolly", spec);

        Assert.True(AgentSoul.TryParse(soul, out var parsed));
        Assert.Equal(soul, AgentSoul.Compose("Dolly", parsed));
        Assert.Equal(spec.Traits.Order(), parsed.Traits.Order());
        Assert.Equal(spec.Rules, parsed.Rules);
        Assert.Equal(SoulTone.Formal, parsed.Tone);
        Assert.Equal(SoulLanguage.Hungarian, parsed.Language);
        Assert.Equal(spec.Verbosity, parsed.Verbosity);
    }

    [Fact]
    public void Compose_writes_the_racka_shape_and_skips_empty_sections()
    {
        var soul = AgentSoul.Compose("Merino", new AgentSoulSpec
        {
            Role = "the builder of the flock",
            Mission = "You turn requests into working code.",
            Traits = ["pragmatic"],
        });

        Assert.Equal(
            "# Merino\n\nYou are Merino, the builder of the flock. You turn requests into working code.\n\n" +
            "## Personality\n- You prefer small, readable solutions over clever ones.\n", soul);
    }

    [Fact]
    public void Unknown_sections_and_hand_written_bullets_are_kept()
    {
        const string soul = """
            # Lamb

            You are Lamb, the writer.

            ## Personality
            - You love puns.
            - You are curious about everything.

            ## The flock
            - Shaun coordinates.

            ## How you work
            Some prose instead of bullets.
            """;

        Assert.True(AgentSoul.TryParse(soul, out var spec));
        Assert.Equal(["You love puns.", "You are curious about everything."], spec.ExtraTraits);
        Assert.Empty(spec.Traits);
        Assert.Empty(spec.Rules);
        Assert.Contains("## The flock\n- Shaun coordinates.", spec.Notes);
        Assert.Contains("## How you work\nSome prose instead of bullets.", spec.Notes);

        var again = AgentSoul.Compose("Lamb", spec);
        Assert.Contains("- You love puns.", again);
        Assert.Contains("Some prose instead of bullets.", again);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Just some text.")]
    [InlineData("# Developer\n\nYou are a pragmatic, detail-oriented software engineer.")]
    [InlineData("# Bob\n\nBob analyses data.\n\n## Style\n- Result first.")]
    public void Text_in_another_shape_is_not_taken_apart(string personality) =>
        Assert.False(AgentSoul.TryParse(personality, out _));

    [Fact]
    public void A_soul_without_role_or_sections_reads_back()
    {
        var soul = AgentSoul.Compose("Bob", new AgentSoulSpec());
        Assert.Equal("# Bob\n\nYou are Bob.\n", soul);
        Assert.True(AgentSoul.TryParse(soul, out var spec));
        Assert.Equal("", spec.Role);
        Assert.Equal("", spec.Mission);
    }

    [Fact]
    public void A_multi_line_mission_survives()
    {
        var spec = new AgentSoulSpec { Role = "the tester", Mission = "First line.\nSecond line." };
        var soul = AgentSoul.Compose("Tess", spec);
        Assert.True(AgentSoul.TryParse(soul, out var parsed));
        Assert.Equal("First line.\nSecond line.", parsed.Mission);
        Assert.Equal("the tester", parsed.Role);
    }
}
