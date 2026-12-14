using Avalonia.Controls;
using Avalonia.Interactivity;
using Ordoa.App.Services;
using Ordoa.App.ViewModels.Dialogs;

namespace Ordoa.App.Views;

public partial class FolderCompareWindow : Window
{
    public FolderCompareWindow()
    {
        InitializeComponent();
        WindowAppearance.Apply(this);
        Opened += (_, _) => UiAsync.Run(async () =>
        {
            if (DataContext is FolderCompareDialogViewModel vm)
                await vm.ScanAsync();
        });
        Closed += (_, _) => (DataContext as FolderCompareDialogViewModel)?.Dispose();
    }

    private void OnRescanClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnRescanClickAsync(sender, e));

    private async Task OnRescanClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FolderCompareDialogViewModel vm)
            await vm.ScanAsync();
    }

    private void OnSyncRightClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnSyncRightClickAsync(sender, e));

    private async Task OnSyncRightClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FolderCompareDialogViewModel vm)
            await vm.SyncAsync(toRight: true);
    }

    private void OnSyncLeftClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnSyncLeftClickAsync(sender, e));

    private async Task OnSyncLeftClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FolderCompareDialogViewModel vm)
            await vm.SyncAsync(toRight: false);
    }

    private void OnRowCopyRightClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnRowCopyRightClickAsync(sender, e));

    private async Task OnRowCopyRightClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FolderCompareDialogViewModel vm &&
            sender is Button { DataContext: FolderCompareRowViewModel row })
        {
            await vm.SyncRowAsync(row, toRight: true);
        }
    }

    private void OnRowCopyLeftClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnRowCopyLeftClickAsync(sender, e));

    private async Task OnRowCopyLeftClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FolderCompareDialogViewModel vm &&
            sender is Button { DataContext: FolderCompareRowViewModel row })
        {
            await vm.SyncRowAsync(row, toRight: false);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FolderCompareDialogViewModel vm)
            vm.Cancel();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
