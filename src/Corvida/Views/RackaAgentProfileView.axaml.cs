using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Corvida.ViewModels;

namespace Corvida.Views;

public partial class RackaAgentProfileView : UserControl
{
    public RackaAgentProfileView() => InitializeComponent();

    private async void BrowseWorkdir_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Working Folder",
            AllowMultiple = false,
        });

        if (folders.Count > 0 && DataContext is RackaAgentProfileViewModel vm)
            vm.Workdir = folders[0].Path.LocalPath;
    }
}
