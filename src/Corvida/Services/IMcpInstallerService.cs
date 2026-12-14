namespace Corvida.Services;

public interface IMcpInstallerService
{
    /// <summary>
    /// The MCP server shipped with this app (<c>/usr/bin/corvida-mcp</c> from the corvida package, or
    /// <c>mcp/Corvida.Mcp</c> beside the app), or null when running from a source build without one.
    /// </summary>
    string? BundledServerPath { get; }

    bool IsInstalled(McpTarget target, string configPath);

    /// <summary>
    /// The command that starts the server: <c>dotnet run</c> on <paramref name="mcpProjectPath"/> when it is given,
    /// otherwise <see cref="BundledServerPath"/>. Throws <see cref="System.InvalidOperationException"/> when neither exists.
    /// </summary>
    (string Command, string[] Args) ResolveServerCommand(string? mcpProjectPath);

    /// <summary>
    /// Registers the server with <paramref name="target"/>. With a blank <paramref name="mcpProjectPath"/>
    /// the <see cref="BundledServerPath"/> is registered; otherwise <c>dotnet run</c> on that project.
    /// </summary>
    void Install(McpTarget target, string configPath, string mcpProjectPath);
    void Uninstall(McpTarget target, string configPath);
}
