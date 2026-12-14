using Avalonia.Data.Converters;
using Corvida.Services;

namespace Corvida.Converters;

public static class AgentConverters
{
    /// <summary>True for any agent id except the built-in Human's: it can be neither deleted nor removed from a board.</summary>
    public static readonly IValueConverter IsNotHumanId =
        new FuncValueConverter<string?, bool>(id => !ReservedAgents.IsHuman(id));
}
