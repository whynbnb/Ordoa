using Avalonia.Controls;
using Avalonia.Interactivity;
using Ordoa.App.Services;
using Ordoa.App.ViewModels.Dialogs;

namespace Ordoa.App.Views;

public partial class NetworkDiscoveryWindow : Window
{
    public NetworkDiscoveryWindow()
    {
        InitializeComponent();
        WindowAppearance.Apply(this);
        Opened += (_, _) => UiAsync.Run(async () =>
        {
            if (DataContext is NetworkDiscoveryDialogViewModel viewModel)
                await viewModel.ScanAsync();
        });
        Closed += (_, _) => (DataContext as NetworkDiscoveryDialogViewModel)?.Dispose();
    }

    private void OnRescanClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnRescanClickAsync(sender, e));

    private async Task OnRescanClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NetworkDiscoveryDialogViewModel viewModel)
            await viewModel.ScanAsync();
    }

    private void OnUseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NetworkDiscoveryDialogViewModel { SelectedService: { CanUse: true } service })
            Close(service);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NetworkDiscoveryDialogViewModel viewModel)
            viewModel.Cancel();
        Close(null);
    }
}
