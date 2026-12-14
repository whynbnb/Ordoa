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

    private async void OnBrowseBriefcaseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.BrowseCreateBriefcaseAsync();
    }

    private async void OnBrowseWorkspaceClick(object? sender, RoutedEventArgs e)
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

    private async void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.CreateOrBindAsync(bindExisting: false);
    }

    private async void OnBindExistingClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.CreateOrBindAsync(bindExisting: true);
    }

    private void OnCancelCreateClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            vm.CancelCreate();
    }

    private async void OnSaveExclusionsClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.SaveExclusionsAsync();
    }

    private async void OnRescanClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.RescanAsync();
    }

    private async void OnSyncClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BriefcaseDialogViewModel vm)
            await vm.SyncAsync();
    }

    private async void OnRemoveClick(object? sender, RoutedEventArgs e)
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
