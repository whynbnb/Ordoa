using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Ordoa.App.Services;
using Ordoa.Core.Abstractions;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Localization;
using Ordoa.Core.Services;
using Ordoa.Core.Util;

namespace Ordoa.App.ViewModels.Dialogs;

public sealed partial class BriefcaseBindingItemViewModel : ObservableObject
{
    private BriefcaseBinding _binding;

    public BriefcaseBindingItemViewModel(BriefcaseBinding binding)
    {
        _binding = binding.Clone();
    }

    public BriefcaseBinding Binding => _binding;
    public string DisplayName => string.IsNullOrWhiteSpace(_binding.Name)
        ? L10n.T("未命名公文包")
        : _binding.Name;
    public string LastSyncText => FormatLastSync(_binding.LastSyncAt);

    public void Update(BriefcaseBinding binding)
    {
        _binding = binding.Clone();
        OnPropertyChanged(nameof(Binding));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(LastSyncText));
    }

    public static string FormatLastSync(DateTimeOffset? value)
        => value is { } stamp
            ? L10n.Format("上次同步：{0}", stamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))
            : L10n.T("尚未同步");
}

public sealed class BriefcaseChangeRowViewModel
{
    private static readonly IBrush UploadBrush = new SolidColorBrush(Color.Parse("#3B7EDB"));
    private static readonly IBrush DownloadBrush = new SolidColorBrush(Color.Parse("#2E9D75"));
    private static readonly IBrush DeleteBrush = new SolidColorBrush(Color.Parse("#D9534F"));
    private static readonly IBrush ConflictBrush = new SolidColorBrush(Color.Parse("#C9862B"));

    public BriefcaseChangeRowViewModel(BriefcaseChange change) => Change = change;

    public BriefcaseChange Change { get; }
    public string RelativePath => Change.RelativePath;

    public string ActionText => Change.Kind switch
    {
        BriefcaseChangeKind.UploadLocal => L10n.T("上传到公文包"),
        BriefcaseChangeKind.DownloadBriefcase => L10n.T("下载到本地"),
        BriefcaseChangeKind.DeleteLocal => L10n.T("删除本地文件"),
        BriefcaseChangeKind.DeleteBriefcase => L10n.T("从公文包删除"),
        BriefcaseChangeKind.ConflictKeepBoth => L10n.T("冲突：保留两者"),
        BriefcaseChangeKind.ConflictUseLocal => L10n.T("冲突：本地优先"),
        BriefcaseChangeKind.ConflictUseBriefcase => L10n.T("冲突：公文包优先"),
        _ => string.Empty,
    };

    public string DetailText => Change.Kind switch
    {
        BriefcaseChangeKind.UploadLocal => L10n.T("工作文件夹 → 公文包"),
        BriefcaseChangeKind.DownloadBriefcase => L10n.T("公文包 → 工作文件夹"),
        BriefcaseChangeKind.DeleteLocal => L10n.T("公文包中已无此文件，同步删除本地副本"),
        BriefcaseChangeKind.DeleteBriefcase => L10n.T("本地已无此文件，同步删除公文包中的副本"),
        BriefcaseChangeKind.ConflictKeepBoth => L10n.Format("本地版本另存为 {0}", Change.ConflictPath),
        BriefcaseChangeKind.ConflictUseLocal => L10n.T("用本地版本覆盖公文包中的版本"),
        BriefcaseChangeKind.ConflictUseBriefcase => L10n.T("用公文包版本覆盖本地版本"),
        _ => string.Empty,
    };

    public IBrush ActionBrush => Change.Kind switch
    {
        BriefcaseChangeKind.UploadLocal => UploadBrush,
        BriefcaseChangeKind.DownloadBriefcase => DownloadBrush,
        BriefcaseChangeKind.DeleteLocal or BriefcaseChangeKind.DeleteBriefcase => DeleteBrush,
        _ => ConflictBrush,
    };
}

public sealed partial class BriefcaseDialogViewModel : ObservableObject, IDisposable
{
    private readonly AppServices _services;
    private readonly BriefcaseLaunchContext? _launchContext;
    private readonly BriefcaseService _service;

    private CancellationTokenSource? _cts;
    private int _selectionVersion;
    private bool _suppressSelection;
    private bool _loadingBinding;

    private BriefcaseBinding? _activeBinding;
    private IFileSystem? _activeWorkspaceFileSystem;
    private IFileSystem? _activeBriefcaseFileSystem;
    private BriefcaseConfig? _activeConfig;
    private BriefcasePlan? _activePlan;

    private IFileSystem? _createBriefcaseFileSystem;
    private string? _createBriefcasePath;
    private IFileSystem? _createWorkspaceFileSystem;
    private string? _createWorkspacePath;

    public BriefcaseDialogViewModel(AppServices services, BriefcaseLaunchContext? launchContext = null)
    {
        _services = services;
        _launchContext = launchContext;
        _service = services.Briefcase;

        ConflictPolicies =
        [
            L10n.T("保留两者（推荐）"),
            L10n.T("本地优先"),
            L10n.T("公文包优先"),
        ];

        ReloadBindings(selectId: null, trigger: false);
        if (Bindings.Count > 0)
            SelectedBinding = Bindings[0];
        else
            StatusText = L10n.T("还没有绑定的公文包；可以新建，或打开已有的公文包");
    }

    public ObservableCollection<BriefcaseBindingItemViewModel> Bindings { get; } = [];
    public ObservableCollection<BriefcaseChangeRowViewModel> PlanRows { get; } = [];
    public IReadOnlyList<string> ConflictPolicies { get; }

    [ObservableProperty]
    private bool _isCreating;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isSyncing;

    [ObservableProperty]
    private BriefcaseBindingItemViewModel? _selectedBinding;

    [ObservableProperty]
    private string _statusText = L10n.T("选择或新建一个公文包");

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private string _planSummaryText = string.Empty;

    [ObservableProperty]
    private string _selectedName = string.Empty;

    [ObservableProperty]
    private string _briefcasePathText = string.Empty;

    [ObservableProperty]
    private string _workspacePathText = string.Empty;

    [ObservableProperty]
    private string _configPathText = string.Empty;

    [ObservableProperty]
    private string _lastSyncText = string.Empty;

    [ObservableProperty]
    private string _exclusionsText = string.Empty;

    [ObservableProperty]
    private int _conflictPolicyIndex;

    [ObservableProperty]
    private string _createName = string.Empty;

    [ObservableProperty]
    private string _createBriefcaseLocationText = string.Empty;

    [ObservableProperty]
    private string _createWorkspaceLocationText = string.Empty;

    [ObservableProperty]
    private string _createExclusionsText = string.Join(Environment.NewLine, BriefcaseService.DefaultExclusions);

    public bool ShowCreatePanel => IsCreating;
    public bool ShowBindingPanel => !IsCreating && SelectedBinding is not null;
    public bool ShowEmptyState => !IsCreating && SelectedBinding is null;
    public bool IsBusy => IsScanning || IsSyncing;
    public bool CanSync => !IsBusy && ShowBindingPanel && _activePlan is { HasChanges: true } &&
                          _activeBinding is not null && _activeWorkspaceFileSystem is not null &&
                          _activeBriefcaseFileSystem is not null;
    public bool CanCancel => IsBusy;
    public bool HasPlanRows => PlanRows.Count > 0;
    public bool HasBindings => Bindings.Count > 0;
    public bool CanSelectBinding => !IsBusy && !IsCreating;
    public bool HasLaunchContext => _launchContext is not null;
    public bool CanUsePaneForBriefcase => _launchContext is not null;
    public bool CanUsePaneForWorkspace => _launchContext is not null;

    public bool CanCreate => !IsBusy && _createBriefcaseFileSystem is not null &&
                             _createWorkspaceFileSystem is not null &&
                             !string.IsNullOrWhiteSpace(_createBriefcasePath) &&
                             !string.IsNullOrWhiteSpace(_createWorkspacePath);

    partial void OnIsCreatingChanged(bool value) => NotifyState();

    partial void OnIsScanningChanged(bool value) => NotifyState();

    partial void OnIsSyncingChanged(bool value) => NotifyState();

    partial void OnSelectedBindingChanged(BriefcaseBindingItemViewModel? value)
    {
        NotifyState();
        if (_suppressSelection)
            return;
        _ = SelectBindingAsync(value);
    }

    partial void OnConflictPolicyIndexChanged(int value)
    {
        if (_loadingBinding || _activeBinding is not { } activeBinding || IsBusy)
            return;
        var policy = (BriefcaseConflictPolicy)Math.Clamp(value, 0, 2);
        if (activeBinding.ConflictPolicy == policy)
            return;
        activeBinding.ConflictPolicy = policy;
        var stored = _services.BriefcaseStore.Get(activeBinding.BriefcaseId);
        if (stored is not null)
        {
            stored.ConflictPolicy = policy;
            _services.BriefcaseStore.Upsert(stored);
        }
        _ = RescanAsync();
    }

    public void StartCreate()
    {
        CancelOperation(silent: true);
        _createBriefcaseFileSystem = null;
        _createBriefcasePath = null;
        _createWorkspaceFileSystem = null;
        _createWorkspacePath = null;
        CreateName = string.Empty;
        CreateExclusionsText = string.Join(Environment.NewLine, BriefcaseService.DefaultExclusions);

        if (_launchContext is { } context)
        {
            if (context.FileSystem.IsLocal)
                SetCreateWorkspace(context.FileSystem, context.Path);
            else
                SetCreateBriefcase(context.FileSystem, context.Path);
        }
        CreateBriefcaseLocationText = _createBriefcasePath is null ? L10n.T("未选择") : CreateBriefcaseLocationText;
        CreateWorkspaceLocationText = _createWorkspacePath is null ? L10n.T("未选择") : CreateWorkspaceLocationText;
        IsCreating = true;
        StatusText = L10n.T("选择公文包位置和工作文件夹，然后创建或打开公文包");
        NotifyState();
    }

    public void CancelCreate()
    {
        if (!IsCreating)
            return;
        IsCreating = false;
        StatusText = SelectedBinding is null
            ? L10n.T("还没有绑定的公文包；可以新建，或打开已有的公文包")
            : L10n.T("已取消新建");
        if (SelectedBinding is not null)
            _ = SelectBindingAsync(SelectedBinding);
        NotifyState();
    }

    public async Task BrowseCreateBriefcaseAsync()
    {
        var initial = _createBriefcasePath ??
                      (_launchContext?.FileSystem.IsLocal == true ? _launchContext.Path : null);
        var selected = await _services.Dialogs.PickFolderAsync(
            L10n.T("选择公文包文件夹"), initial).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(selected))
            SetCreateBriefcase(LocalFileSystem.Instance, selected);
    }

    public async Task BrowseCreateWorkspaceAsync()
    {
        var initial = _createWorkspacePath ??
                      (_launchContext?.FileSystem.IsLocal == true ? _launchContext.Path : null);
        var selected = await _services.Dialogs.PickFolderAsync(
            L10n.T("选择工作文件夹"), initial).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(selected))
            SetCreateWorkspace(LocalFileSystem.Instance, selected);
    }

    public void UseCurrentPaneForBriefcase()
    {
        if (_launchContext is not null)
            SetCreateBriefcase(_launchContext.FileSystem, _launchContext.Path);
    }

    public void UseCurrentPaneForWorkspace()
    {
        if (_launchContext is not null)
            SetCreateWorkspace(_launchContext.FileSystem, _launchContext.Path);
    }

    public async Task CreateOrBindAsync(bool bindExisting)
    {
        if (IsBusy)
            return;
        if (!CanCreate || _createBriefcaseFileSystem is null || _createWorkspaceFileSystem is null ||
            _createBriefcasePath is null || _createWorkspacePath is null)
        {
            StatusText = L10n.T("请先选择公文包位置和工作文件夹");
            return;
        }

        IsScanning = true;
        NotifyState();
        try
        {
            BriefcaseService.ValidateLayout(_createWorkspaceFileSystem, _createWorkspacePath,
                _createBriefcaseFileSystem, _createBriefcasePath);
            var config = bindExisting
                ? await _service.ReadConfigAsync(_createBriefcaseFileSystem, _createBriefcasePath).ConfigureAwait(true)
                : await _service.CreateAsync(_createBriefcaseFileSystem, _createBriefcasePath,
                    CreateName, ParseExclusionLines(CreateExclusionsText)).ConfigureAwait(true);

            var briefcaseId = config.Id ?? throw new InvalidDataException(L10n.T("公文包配置缺少有效的 id"));
            var briefcaseEndpoint = MakeEndpoint(_createBriefcaseFileSystem, _createBriefcasePath);
            var workspaceEndpoint = MakeEndpoint(_createWorkspaceFileSystem, _createWorkspacePath);
            var existing = _services.BriefcaseStore.Get(briefcaseId);
            var keepBaseline = existing is not null &&
                               EndpointEquals(existing.Briefcase, briefcaseEndpoint) &&
                               EndpointEquals(existing.Workspace, workspaceEndpoint);
            var binding = new BriefcaseBinding
            {
                BriefcaseId = briefcaseId,
                Name = !string.IsNullOrWhiteSpace(config.Name)
                    ? config.Name!
                    : _createBriefcaseFileSystem.GetName(_createBriefcasePath),
                Briefcase = briefcaseEndpoint,
                Workspace = workspaceEndpoint,
                ConflictPolicy = existing?.ConflictPolicy ?? BriefcaseConflictPolicy.KeepBoth,
                LastSyncAt = keepBaseline ? existing!.LastSyncAt : null,
                Files = keepBaseline
                    ? new Dictionary<string, string>(existing!.Files, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal),
            };
            _services.BriefcaseStore.Upsert(binding);

            IsScanning = false;
            IsCreating = false;
            StatusText = bindExisting
                ? L10n.T("已打开已有公文包，正在扫描…")
                : L10n.T("公文包已创建，正在扫描…");
            ReloadBindings(briefcaseId, trigger: true);
            NotifyState();
        }
        catch (Exception ex)
        {
            IsScanning = false;
            StatusText = ex.Message;
            NotifyState();
        }
    }

    public async Task SaveExclusionsAsync()
    {
        if (IsBusy || _activeBinding is null || _activeBriefcaseFileSystem is null)
            return;
        try
        {
            var config = await _service.ReadConfigAsync(_activeBriefcaseFileSystem,
                _activeBinding.Briefcase.Path).ConfigureAwait(true);
            var patterns = ParseExclusionLines(ExclusionsText);
            config.Exclude = patterns;
            await _service.WriteConfigAsync(_activeBriefcaseFileSystem,
                _activeBinding.Briefcase.Path, config).ConfigureAwait(true);
            _activeConfig = config;
            ExclusionsText = string.Join(Environment.NewLine, patterns);
            await RescanAsync().ConfigureAwait(true);
            StatusText = L10n.T("排除规则已保存到公文包的隐藏文件 .ordoa-briefcase.json");
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    public async Task RescanAsync()
    {
        if (IsBusy || _activeBinding is null || _activeWorkspaceFileSystem is null ||
            _activeBriefcaseFileSystem is null)
            return;

        StartOperation(out var token, out var version);
        IsScanning = true;
        NotifyState();
        PlanRows.Clear();
        _activePlan = null;
        OnPropertyChanged(nameof(HasPlanRows));
        NotifyState();
        try
        {
            var config = await _service.ReadConfigAsync(_activeBriefcaseFileSystem,
                _activeBinding.Briefcase.Path, token).ConfigureAwait(true);
            if (token.IsCancellationRequested || version != _selectionVersion)
                return;
            _activeConfig = config;
            await ScanCoreAsync(_activeBinding, _activeWorkspaceFileSystem, _activeBriefcaseFileSystem,
                config, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The newer operation or the cancel button owns the status line.
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                StatusText = ex.Message;
                PlanSummaryText = L10n.T("无法读取公文包");
            }
        }
        finally
        {
            if (version == _selectionVersion)
            {
                IsScanning = false;
                ProgressText = string.Empty;
                NotifyState();
            }
        }
    }

    public async Task SyncAsync()
    {
        if (!CanSync || _activeBinding is null || _activeWorkspaceFileSystem is null ||
            _activeBriefcaseFileSystem is null || _activePlan is not { } plan)
            return;

        if (plan.DeleteCount > 0 || plan.ConflictCount > 0)
        {
            var confirmed = await _services.Dialogs.ConfirmAsync(
                L10n.T("开始同步公文包？"),
                L10n.Format(
                    "本次同步包含删除 {0} 项、冲突 {1} 项。同步会修改本地和公文包中的文件，但不会动被排除的文件。",
                    plan.DeleteCount, plan.ConflictCount),
                L10n.T("同步"),
                destructive: true).ConfigureAwait(true);
            if (!confirmed)
                return;
        }

        var binding = _activeBinding;
        var workspaceFileSystem = _activeWorkspaceFileSystem;
        var briefcaseFileSystem = _activeBriefcaseFileSystem;
        StartOperation(out var token, out _);
        IsSyncing = true;
        StatusText = L10n.T("正在同步…");
        ProgressText = L10n.T("正在同步…");
        NotifyState();
        try
        {
            var progress = new Progress<BriefcaseProgress>(value =>
            {
                if (token.IsCancellationRequested)
                    return;
                ProgressText = value.Stage == BriefcaseProgressStage.Applying && value.CurrentPath.Length > 0
                    ? L10n.Format("正在同步：{0}", value.CurrentPath)
                    : value.CurrentPath.Length > 0
                        ? L10n.Format("{0} · {1} 个文件 · {2}", StageLabel(value.Stage), value.Files, value.CurrentPath)
                        : string.Empty;
            });

            var result = await _service.ApplyAsync(
                workspaceFileSystem, binding.Workspace.Path,
                briefcaseFileSystem, binding.Briefcase.Path,
                plan, binding.Files, progress, token).ConfigureAwait(true);

            binding.Files = new Dictionary<string, string>(result.Files, StringComparer.Ordinal);
            binding.LastSyncAt = DateTimeOffset.UtcNow;
            _services.BriefcaseStore.Upsert(binding);
            _activeBinding = binding;
            SelectedBinding?.Update(binding);
            LastSyncText = BriefcaseBindingItemViewModel.FormatLastSync(binding.LastSyncAt);

            var message = result.Failed == 0
                ? L10n.Format("同步完成：成功 {0} 项", result.Succeeded)
                : L10n.Format("同步完成：成功 {0} 项，失败 {1} 项", result.Succeeded, result.Failed);
            if (result.Errors.Count > 0)
            {
                message += Environment.NewLine + string.Join(Environment.NewLine,
                    result.Errors.Take(3).Select(error =>
                        error.RelativePath.Length > 0
                            ? $"{error.RelativePath}: {error.Message}"
                            : error.Message));
            }

            IsSyncing = false;
            if (token.IsCancellationRequested)
            {
                NotifyState();
                await RescanAsync().ConfigureAwait(true);
                StatusText = L10n.T("已取消同步");
            }
            else if (result.Failed == 0)
            {
                PlanRows.Clear();
                _activePlan = null;
                PlanSummaryText = L10n.T("没有需要同步的变化");
                OnPropertyChanged(nameof(HasPlanRows));
                StatusText = message;
                NotifyState();
            }
            else
            {
                NotifyState();
                await RescanAsync().ConfigureAwait(true);
                StatusText = message;
            }
        }
        catch (OperationCanceledException)
        {
            IsSyncing = false;
            StatusText = L10n.T("已取消同步");
            NotifyState();
        }
        catch (Exception ex)
        {
            IsSyncing = false;
            StatusText = ex.Message;
            NotifyState();
        }
        finally
        {
            if (IsSyncing)
            {
                IsSyncing = false;
                NotifyState();
            }
            ProgressText = string.Empty;
        }
    }

    public async Task RemoveBindingAsync()
    {
        if (IsBusy || SelectedBinding is not { } selected)
            return;

        var confirmed = await _services.Dialogs.ConfirmAsync(
            L10n.T("移除公文包绑定？"),
            L10n.Format("将移除本机对「{0}」的同步记录，不会删除公文包或工作文件夹中的任何文件。",
                selected.DisplayName),
            L10n.T("移除"),
            destructive: true).ConfigureAwait(true);
        if (!confirmed)
            return;

        var id = selected.Binding.BriefcaseId;
        _services.BriefcaseStore.Remove(id);
        CancelOperation(silent: true);
        _activeBinding = null;
        _activeWorkspaceFileSystem = null;
        _activeBriefcaseFileSystem = null;
        _activeConfig = null;
        _activePlan = null;
        PlanRows.Clear();
        PlanSummaryText = string.Empty;
        ProgressText = string.Empty;
        _suppressSelection = true;
        SelectedBinding = null;
        _suppressSelection = false;
        ClearSelectedFields();
        ReloadBindings(selectId: null, trigger: false);
        StatusText = L10n.T("已移除绑定；文件未被修改");
        NotifyState();
    }

    public void CancelOperation(bool silent = false)
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        if (!silent && IsBusy)
            StatusText = IsSyncing ? L10n.T("正在取消同步…") : L10n.T("正在取消扫描…");
    }

    private async Task SelectBindingAsync(BriefcaseBindingItemViewModel? item)
    {
        StartOperation(out var token, out var version);
        ResetActiveState();
        IsScanning = item is not null;
        NotifyState();
        if (item is null)
        {
            ClearSelectedFields();
            StatusText = L10n.T("还没有绑定的公文包；可以新建，或打开已有的公文包");
            NotifyState();
            return;
        }

        var stored = _services.BriefcaseStore.Get(item.Binding.BriefcaseId);
        if (stored is null)
        {
            StatusText = L10n.T("找不到这个公文包的本地同步状态，请重新绑定");
            NotifyState();
            return;
        }

        _activeBinding = stored;
        SelectedName = string.IsNullOrWhiteSpace(stored.Name) ? L10n.T("未命名公文包") : stored.Name;
        BriefcasePathText = DescribeEndpoint(stored.Briefcase);
        WorkspacePathText = DescribeEndpoint(stored.Workspace);
        ConfigPathText = $"{DescribeEndpoint(stored.Briefcase)}/{BriefcaseSpec.ConfigFileName}";
        LastSyncText = BriefcaseBindingItemViewModel.FormatLastSync(stored.LastSyncAt);
        ExclusionsText = string.Empty;
        _loadingBinding = true;
        ConflictPolicyIndex = (int)stored.ConflictPolicy;
        _loadingBinding = false;
        PlanSummaryText = L10n.T("正在准备…");
        StatusText = L10n.T("正在连接并读取公文包…");
        NotifyState();

        try
        {
            var workspaceFileSystem = await ResolveEndpointAsync(stored.Workspace, token).ConfigureAwait(true);
            var briefcaseFileSystem = await ResolveEndpointAsync(stored.Briefcase, token).ConfigureAwait(true);
            if (token.IsCancellationRequested || version != _selectionVersion)
                return;

            var config = await _service.ReadConfigAsync(briefcaseFileSystem, stored.Briefcase.Path, token)
                .ConfigureAwait(true);
            if (token.IsCancellationRequested || version != _selectionVersion)
                return;

            _activeWorkspaceFileSystem = workspaceFileSystem;
            _activeBriefcaseFileSystem = briefcaseFileSystem;
            _activeConfig = config;
            BriefcasePathText = DescribeLocation(briefcaseFileSystem, stored.Briefcase.Path);
            WorkspacePathText = DescribeLocation(workspaceFileSystem, stored.Workspace.Path);
            ConfigPathText = DescribeLocation(briefcaseFileSystem,
                briefcaseFileSystem.Combine(stored.Briefcase.Path, BriefcaseSpec.ConfigFileName));
            ExclusionsText = string.Join(Environment.NewLine, config.Exclude ?? []);

            if (!string.IsNullOrWhiteSpace(config.Name) &&
                !string.Equals(config.Name, stored.Name, StringComparison.Ordinal))
            {
                stored.Name = config.Name;
                _services.BriefcaseStore.Upsert(stored);
                SelectedBinding?.Update(stored);
                SelectedName = stored.Name;
                OnPropertyChanged(nameof(SelectedBinding));
            }

            await ScanCoreAsync(stored, workspaceFileSystem, briefcaseFileSystem, config, token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by another operation or the cancel button.
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && version == _selectionVersion)
            {
                StatusText = ex.Message;
                PlanSummaryText = L10n.T("无法读取公文包");
            }
        }
        finally
        {
            if (version == _selectionVersion)
            {
                IsScanning = false;
                ProgressText = string.Empty;
                NotifyState();
            }
        }
    }

    private async Task ScanCoreAsync(BriefcaseBinding binding,
        IFileSystem workspaceFileSystem, IFileSystem briefcaseFileSystem,
        BriefcaseConfig config, CancellationToken token)
    {
        PlanRows.Clear();
        _activePlan = null;
        PlanSummaryText = L10n.T("正在扫描…");
        ProgressText = L10n.T("正在扫描工作文件夹和公文包…");
        OnPropertyChanged(nameof(HasPlanRows));
        NotifyState();

        var progress = new Progress<BriefcaseProgress>(value =>
        {
            if (token.IsCancellationRequested)
                return;
            ProgressText = value.CurrentPath.Length > 0
                ? L10n.Format("{0} · {1} 个文件 · {2}",
                    StageLabel(value.Stage), value.Files, value.CurrentPath)
                : L10n.Format("{0} · {1} 个文件", StageLabel(value.Stage), value.Files);
        });

        var plan = await _service.PlanAsync(
            workspaceFileSystem, binding.Workspace.Path,
            briefcaseFileSystem, binding.Briefcase.Path,
            binding.Files, binding.ConflictPolicy,
            _services.BriefcaseStore.DeviceShortId,
            progress, token).ConfigureAwait(true);
        if (token.IsCancellationRequested)
            return;

        _activePlan = plan;
        foreach (var change in plan.Changes)
            PlanRows.Add(new BriefcaseChangeRowViewModel(change));
        PlanSummaryText = DescribePlan(plan);
        StatusText = plan.HasChanges
            ? L10n.T("扫描完成，确认后点击「开始同步」")
            : L10n.T("没有需要同步的变化");
        OnPropertyChanged(nameof(HasPlanRows));
        NotifyState();
    }

    private async Task<IFileSystem> ResolveEndpointAsync(BriefcaseEndpoint endpoint,
        CancellationToken cancellationToken)
    {
        if (string.Equals(endpoint.Kind, BriefcaseSpec.EndpointLocal, StringComparison.OrdinalIgnoreCase))
            return LocalFileSystem.Instance;
        if (!string.Equals(endpoint.Kind, BriefcaseSpec.EndpointConnection, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L10n.T("不支持的公文包位置类型"));
        if (string.IsNullOrWhiteSpace(endpoint.ConnectionId))
            throw new InvalidOperationException(L10n.T("公文包位置缺少远程连接信息"));
        return await _services.FileSystems.ConnectByIdAsync(endpoint.ConnectionId, cancellationToken)
            .ConfigureAwait(true);
    }

    private static BriefcaseEndpoint MakeEndpoint(IFileSystem fileSystem, string path)
        => fileSystem.IsLocal
            ? new BriefcaseEndpoint
            {
                Kind = BriefcaseSpec.EndpointLocal,
                Path = fileSystem.NormalizePath(path),
            }
            : new BriefcaseEndpoint
            {
                Kind = BriefcaseSpec.EndpointConnection,
                ConnectionId = fileSystem.Id,
                Path = fileSystem.NormalizePath(path),
            };

    private static bool EndpointEquals(BriefcaseEndpoint left, BriefcaseEndpoint right)
        => string.Equals(left.Kind, right.Kind, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(left.ConnectionId ?? string.Empty, right.ConnectionId ?? string.Empty,
               StringComparison.OrdinalIgnoreCase) &&
           string.Equals(left.Path, right.Path, StringComparison.Ordinal);

    private string DescribeEndpoint(BriefcaseEndpoint endpoint)
    {
        if (string.Equals(endpoint.Kind, BriefcaseSpec.EndpointConnection, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(endpoint.ConnectionId))
        {
            var profile = _services.FileSystems.Connections.Get(endpoint.ConnectionId);
            if (profile is not null)
                return $"{profile.Name} · {endpoint.Path}";
        }
        return endpoint.Path;
    }

    private static string DescribeLocation(IFileSystem fileSystem, string path)
        => fileSystem.IsLocal ? path : $"{fileSystem.DisplayName} · {fileSystem.GetDisplayPath(path)}";

    private static string StageLabel(BriefcaseProgressStage stage) => stage switch
    {
        BriefcaseProgressStage.ScanningWorkspace => L10n.T("扫描工作文件夹"),
        BriefcaseProgressStage.ScanningBriefcase => L10n.T("扫描公文包"),
        _ => L10n.T("正在同步"),
    };

    private static string DescribePlan(BriefcasePlan plan)
        => plan.HasChanges
            ? L10n.Format("发现 {0} 项变化：上传 {1} · 下载 {2} · 删除 {3} · 冲突 {4}",
                plan.Changes.Count, plan.UploadCount, plan.DownloadCount, plan.DeleteCount, plan.ConflictCount)
            : L10n.T("没有需要同步的变化");

    private static List<string> ParseExclusionLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];
        return text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private void ReloadBindings(string? selectId, bool trigger)
    {
        _suppressSelection = true;
        Bindings.Clear();
        foreach (var binding in _services.BriefcaseStore.GetBindings())
            Bindings.Add(new BriefcaseBindingItemViewModel(binding));

        var match = selectId is null
            ? null
            : Bindings.FirstOrDefault(item =>
                string.Equals(item.Binding.BriefcaseId, selectId, StringComparison.OrdinalIgnoreCase));
        SelectedBinding = match;
        _suppressSelection = false;
        if (!trigger && match is null)
        {
            ClearSelectedFields();
            PlanRows.Clear();
            PlanSummaryText = string.Empty;
        }
        OnPropertyChanged(nameof(HasBindings));
        NotifyState();
        if (trigger && match is not null)
            _ = SelectBindingAsync(match);
    }

    private void ResetActiveState()
    {
        _activeBinding = null;
        _activeWorkspaceFileSystem = null;
        _activeBriefcaseFileSystem = null;
        _activeConfig = null;
        _activePlan = null;
        PlanRows.Clear();
        PlanSummaryText = string.Empty;
        ProgressText = string.Empty;
        OnPropertyChanged(nameof(HasPlanRows));
        NotifyState();
    }

    private void ClearSelectedFields()
    {
        SelectedName = string.Empty;
        BriefcasePathText = string.Empty;
        WorkspacePathText = string.Empty;
        ConfigPathText = string.Empty;
        LastSyncText = string.Empty;
        ExclusionsText = string.Empty;
        _loadingBinding = true;
        ConflictPolicyIndex = 0;
        _loadingBinding = false;
    }

    private void SetCreateBriefcase(IFileSystem fileSystem, string path)
    {
        _createBriefcaseFileSystem = fileSystem;
        _createBriefcasePath = fileSystem.NormalizePath(path);
        CreateBriefcaseLocationText = DescribeLocation(fileSystem, _createBriefcasePath);
        NotifyState();
    }

    private void SetCreateWorkspace(IFileSystem fileSystem, string path)
    {
        _createWorkspaceFileSystem = fileSystem;
        _createWorkspacePath = fileSystem.NormalizePath(path);
        CreateWorkspaceLocationText = DescribeLocation(fileSystem, _createWorkspacePath);
        NotifyState();
    }

    private void StartOperation(out CancellationToken token, out int version)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        version = ++_selectionVersion;
        token = _cts.Token;
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(ShowCreatePanel));
        OnPropertyChanged(nameof(ShowBindingPanel));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanSync));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(HasPlanRows));
        OnPropertyChanged(nameof(HasBindings));
        OnPropertyChanged(nameof(CanSelectBinding));
        OnPropertyChanged(nameof(CanCreate));
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        _cts?.Dispose();
        _activePlan = null;
        PlanRows.Clear();
    }
}
