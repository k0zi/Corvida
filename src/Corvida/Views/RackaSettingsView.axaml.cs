using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Corvida.ViewModels;

namespace Corvida.Views;

public partial class RackaSettingsView : UserControl
{
    public RackaSettingsView() => InitializeComponent();

    private async void BrowseRacka_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (await PickFileAsync("Select the racka executable", null) is { } path && DataContext is RackaSettingsViewModel vm)
            vm.RackaExecutable = path;
    }

    private async void BrowseMcpProject_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var filter = new FilePickerFileType("C# project") { Patterns = ["*.csproj"] };
        if (await PickFileAsync("Select Corvida.Mcp.csproj", filter) is { } path && DataContext is RackaSettingsViewModel vm)
            vm.McpProjectPath = path;
    }

    private async System.Threading.Tasks.Task<string?> PickFileAsync(string title, FilePickerFileType? filter)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return null;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = filter is null ? null : [filter],
        });
        return files.Count > 0 ? files[0].Path.LocalPath : null;
    }
}
