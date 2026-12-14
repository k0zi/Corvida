using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Corvida.ViewModels;

namespace Corvida.Views.Dialogs;

/// <summary>The body of the Racka page's agent builder. It closes only once the agent is saved.</summary>
public partial class RackaAgentBuilderDialog : UserControl, IDialogBody
{
    private readonly RackaAgentBuilderViewModel _vm;
    private readonly Action<bool> _complete;

    public RackaAgentBuilderDialog() : this(null!, _ => { }) { }   // previewer

    public RackaAgentBuilderDialog(RackaAgentBuilderViewModel vm, Action<bool> complete)
    {
        InitializeComponent();
        _vm = vm;
        _complete = complete;
        DataContext = vm;
    }

    public string ConfirmText => _vm.ConfirmText;

    public async void Confirm()
    {
        if (await _vm.SaveAsync()) _complete(true);
    }

    public void UseHostButtons()
    {
        ButtonRow.IsVisible = false;
        Root.Margin = default;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Confirm();

    private void Cancel_Click(object? sender, RoutedEventArgs e) => _complete(false);

    private async void BrowseWorkdir_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Working Folder",
            AllowMultiple = false,
        });
        if (folders.Count > 0) _vm.Workdir = folders[0].Path.LocalPath;
    }
}
