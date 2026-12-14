using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Ordoa.App.Services;
using Ordoa.App.ViewModels.Dialogs;

namespace Ordoa.App.Views;

public partial class BriefcaseWindow : Window
{
    public BriefcaseWindow()
    {
        InitializeComponent();
        WindowAppearance.Apply(this);
        Closed += (_, _) => (DataContext as BriefcaseDialogViewModel)?.Dispose();
    }

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            vm.StartCreate();
    }

    private void OnBrowseBriefcaseClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnBrowseBriefcaseClickAsync(sender, e));

    private async Task OnBrowseBriefcaseClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.BrowseCreateBriefcaseAsync();
    }

    private void OnBrowseWorkspaceClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnBrowseWorkspaceClickAsync(sender, e));

    private async Task OnBrowseWorkspaceClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.BrowseCreateWorkspaceAsync();
    }

    private void OnUsePaneBriefcaseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            vm.UseCurrentPaneForBriefcase();
    }

    private void OnUsePaneWorkspaceClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            vm.UseCurrentPaneForWorkspace();
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnCreateClickAsync(sender, e));

    private async Task OnCreateClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.CreateOrBindAsync(bindExisting: false);
    }

    private void OnBindExistingClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnBindExistingClickAsync(sender, e));

    private async Task OnBindExistingClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.CreateOrBindAsync(bindExisting: true);
    }

    private void OnCancelCreateClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            vm.CancelCreate();
    }

    private void OnSaveExclusionsClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnSaveExclusionsClickAsync(sender, e));

    private async Task OnSaveExclusionsClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.SaveExclusionsAsync();
    }

    private void OnRescanClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnRescanClickAsync(sender, e));

    private async Task OnRescanClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.RescanAsync();
    }

    private void OnSyncClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnSyncClickAsync(sender, e));

    private async Task OnSyncClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.SyncAsync();
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnRemoveClickAsync(sender, e));

    private async Task OnRemoveClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.RemoveBindingAsync();
    }

    private void OnCancelOperationClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            vm.CancelOperation();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
