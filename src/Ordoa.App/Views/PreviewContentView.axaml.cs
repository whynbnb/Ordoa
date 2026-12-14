using Avalonia.Controls;
using Avalonia.Interactivity;
using Ordoa.App.ViewModels;
using Ordoa.App.Services;

namespace Ordoa.App.Views;

public partial class PreviewContentView : UserControl
{
    public PreviewContentView()
    {
        InitializeComponent();
    }

    private void OnPreviousPageClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnPreviousPageClickAsync(sender, e));

    private async Task OnPreviousPageClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FilePreviewViewModel viewModel)
            await viewModel.PreviousPdfPageAsync();
    }

    private void OnNextPageClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnNextPageClickAsync(sender, e));

    private async Task OnNextPageClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FilePreviewViewModel viewModel)
            await viewModel.NextPdfPageAsync();
    }

    private void OnZoomOutClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnZoomOutClickAsync(sender, e));

    private async Task OnZoomOutClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FilePreviewViewModel viewModel)
            await viewModel.SetPdfZoomAsync(viewModel.PdfZoom - 25);
    }

    private void OnZoomInClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnZoomInClickAsync(sender, e));

    private async Task OnZoomInClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FilePreviewViewModel viewModel)
            await viewModel.SetPdfZoomAsync(viewModel.PdfZoom + 25);
    }
}
