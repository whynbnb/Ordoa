using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Ordoa.App.Services;
using Ordoa.App.ViewModels.Dialogs;
using Ordoa.Core.Localization;

namespace Ordoa.App.Views;

public partial class ConnectionWindow : Window
{
    private CancellationTokenSource? _testCts;

    public ConnectionWindow()
    {
        InitializeComponent();
        WindowAppearance.Apply(this);
        Opened += (_, _) => UiAsync.Run(async () =>
        {
            if (DataContext is ConnectionDialogViewModel viewModel)
                await viewModel.LoadJumpSecretsAsync();
            if (DataContext is ConnectionDialogViewModel { Host.Length: > 0 })
                NameBox?.Focus();
            else
                HostBox.Focus();
        });
        Closed += (_, _) =>
        {
            var cts = Interlocked.Exchange(ref _testCts, null);
            if (cts is null)
                return;
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        };
    }

    private void OnDiscoverClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnDiscoverClickAsync(sender, e));

    private async Task OnDiscoverClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConnectionDialogViewModel viewModel || App.Services is not { } services)
            return;

        var service = await services.Dialogs.ShowNetworkDiscoveryAsync();
        if (service is not null)
            viewModel.ApplyDiscoveredService(service);
    }

    private void OnAddJumpHostClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionDialogViewModel viewModel)
            viewModel.AddJumpHost();
    }

    private void OnRemoveJumpHostClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionDialogViewModel viewModel &&
            sender is Button { DataContext: SshJumpEditorViewModel jump })
        {
            viewModel.RemoveJumpHost(jump);
        }
    }

    private void OnReloadSshProfilesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionDialogViewModel vm)
            vm.ReloadSshProfiles();
    }

    private void OnProtocolClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionDialogViewModel vm && sender is Button { Tag: string protocol })
            vm.SetProtocol(protocol);
    }

    private void OnSshAuthClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionDialogViewModel vm && sender is Button { Tag: string method })
            vm.SetSshAuth(method);
    }

    private void OnBrowsePrivateKeyClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnBrowsePrivateKeyClickAsync(sender, e));

    private async Task OnBrowsePrivateKeyClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConnectionDialogViewModel vm)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L10n.T("选择私钥文件"),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All],
        });
        if (files.Count == 0)
            return;

        var path = files[0].TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            vm.PrivateKeyPath = path;
    }

    private void OnTogglePasswordClick(object? sender, RoutedEventArgs e)
    {
        PasswordBox.PasswordChar = PasswordBox.PasswordChar == '\0' ? '●' : '\0';
    }

    private void OnTestClick(object? sender, RoutedEventArgs e)
        => UiAsync.Run(() => OnTestClickAsync(sender, e));

    private async Task OnTestClickAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConnectionDialogViewModel vm)
            return;

        var previous = Interlocked.Exchange(ref _testCts, null);
        if (previous is not null)
        {
            try { previous.Cancel(); } catch { /* ignore */ }
            previous.Dispose();
        }
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        _testCts = cts;
        try
        {
            await vm.TestAsync(cts.Token);
        }
        finally
        {
            Interlocked.CompareExchange(ref _testCts, null, cts);
            cts.Dispose();
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConnectionDialogViewModel vm)
            return;

        var profile = vm.BuildProfile();
        if (profile is null)
            return;

        Close(new ConnectionDialogResult(profile, vm.Password, vm.SaveProfile, vm.GetJumpPasswords()));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close(null);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
