using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Ordoa.App.Services;
using Ordoa.App.ViewModels.Dialogs;

namespace Ordoa.App.Views;

public partial class DiskUsageWindow : Window
{
    public DiskUsageWindow()
    {
        InitializeComponent();
        WindowAppearance.Apply(this);
        Opened += (_, _) => UiAsync.Run(async () =>
        {
            if (DataContext is DiskUsageDialogViewModel vm)
                await vm.StartAsync();
        });
        Closed += (_, _) => (DataContext as DiskUsageDialogViewModel)?.Dispose();
    }

    private void OnUpClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnUpClickAsync(sender, e));

    private async Task OnUpClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DiskUsageDialogViewModel vm)
            await vm.GoUpAsync();
    }

    private void OnRescanClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnRescanClickAsync(sender, e));

    private async Task OnRescanClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DiskUsageDialogViewModel vm)
            await vm.RescanAsync();
    }

    private void OnStopClick(object? sender, RoutedEventArgs e)
        => (DataContext as DiskUsageDialogViewModel)?.Cancel();

    private void OnEntryActivated(object? sender, TreemapEntryEventArgs e)
        => UiAsync.Run(() => OnEntryActivatedAsync(sender, e));

    private async Task OnEntryActivatedAsync(object? sender, TreemapEntryEventArgs e)
    {
        if (DataContext is DiskUsageDialogViewModel vm)
            await vm.OpenEntryAsync(e.Entry);
    }

    private void OnItemDoubleTapped(object? sender, TappedEventArgs e)
        => UiAsync.Run(() => OnItemDoubleTappedAsync(sender, e));

    private async Task OnItemDoubleTappedAsync(object? sender, TappedEventArgs e)
    {
        if (DataContext is DiskUsageDialogViewModel vm)
            await vm.OpenSelectedAsync();
    }

    private void OnOpenSelectedClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnOpenSelectedClickAsync(sender, e));

    private async Task OnOpenSelectedClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DiskUsageDialogViewModel vm)
            await vm.OpenSelectedAsync();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DiskUsageDialogViewModel vm)
            vm.Cancel();
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (DataContext is DiskUsageDialogViewModel vm)
                vm.Cancel();
            Close();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }
}
