using CommunityToolkit.Mvvm.ComponentModel;
using Ordoa.Core.Abstractions;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Models;
using Ordoa.Core.Util;
using Ordoa.Core.Localization;

namespace Ordoa.Core.Services;

public enum OperationKind
{
    Copy,
    Move,
    Delete,
    Trash,
    Restore,
    EmptyTrash,
}

public enum OperationState
{
    Queued,
    Scanning,
    Running,
    Paused,
    Completed,
    Failed,
    Cancelled,
}

public sealed record OperationSource(IFileSystem FileSystem, FileEntry Entry)
{
    public string Name => Entry.Name;
    public string Path => Entry.Path;
    public bool IsDirectory => Entry.IsDirectory;
}

/// <summary>A completed or failed operation kept for the session history panel.</summary>
public sealed record OperationHistoryEntry(
    string Title,
    string Detail,
    OperationKind Kind,
    OperationState State,
    int SuccessCount,
    int FailureCount,
    string? Error,
    DateTimeOffset FinishedAt);

/// <summary>A source that failed to transfer, kept so retry can target only it.</summary>
public sealed record FailedTransfer(OperationSource Source, string DestinationDirectory, string Message);

internal sealed record CopyEntry(OperationSource Source, string DestinationDirectory);

/// <summary>A successfully completed file operation, used by session undo history.</summary>
public sealed record FileOperationResult(
    OperationSource Source,
    IFileSystem? DestinationFileSystem,
    string? Destination,
    FileEntry? DestinationEntry,
    TrashEntry? TrashEntry,
    bool ReplacedExisting = false);

public sealed record ConflictInfo(
    string Name,
    string SourcePath,
    string DestinationPath,
    bool SourceIsDirectory,
    bool DestinationIsDirectory,
    long SourceSize,
    long? DestinationSize);

public enum ConflictChoice
{
    Replace,
    Skip,
    Rename,
    Cancel,
    ReplaceAll,
    SkipAll,
    RenameAll,
}

public interface IConflictResolver
{
    Task<ConflictChoice> ResolveAsync(ConflictInfo info, CancellationToken cancellationToken = default);
}

public sealed partial class FileOperationItem : ObservableObject
{
    private readonly PauseGate _pauseGate = new();
    private CancellationTokenSource _cts = new();
    private OperationState _stateBeforePause = OperationState.Running;
    private readonly object _failureSync = new();
    private int _logicalState = (int)OperationState.Queued;

    internal OperationState LogicalState => (OperationState)Volatile.Read(ref _logicalState);
    internal void SetLogicalState(OperationState state) => Volatile.Write(ref _logicalState, (int)state);

    public FileOperationItem(string title, string detail, OperationKind kind)
    {
        Title = title;
        Detail = detail;
        Kind = kind;
        State = OperationState.Queued;
    }

    public string Id { get; } = Guid.NewGuid().ToString("N");
    internal string? JournalId { get; set; }
    public string Title { get; }
    public string Detail { get; }
    public OperationKind Kind { get; }
    public string Destination { get; init; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CanPause))]
    [NotifyPropertyChangedFor(nameof(CanResume))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    [NotifyPropertyChangedFor(nameof(StateText))]
    [NotifyPropertyChangedFor(nameof(IsCompleted))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    [NotifyPropertyChangedFor(nameof(IsCancelled))]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(IsPausedState))]
    [NotifyPropertyChangedFor(nameof(ShowError))]
    private OperationState _state;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private bool _isIndeterminate;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private string _currentItem = string.Empty;

    [ObservableProperty]
    private string _speedText = string.Empty;

    [ObservableProperty]
    private string _etaText = string.Empty;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private int _successCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailures))]
    [NotifyPropertyChangedFor(nameof(ShowError))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    private int _failureCount;

    [ObservableProperty]
    private bool _hasWarnings;

    public List<FileOperationResult> Results { get; } = [];
    internal List<FailedTransfer> FailedTransfers { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<string> Failures { get; } = [];
    internal Func<FileOperationItem?>? RetryFactory { get; set; }

    public bool HasFailures => FailureCount > 0;
    public bool ShowError => IsFailed || HasFailures;
    public int FailedTransferCount => FailedTransfers.Count;

    public bool CanCancel => State is OperationState.Queued or OperationState.Scanning or
        OperationState.Running or OperationState.Paused;
    public bool CanPause => State is OperationState.Scanning or OperationState.Running;
    public bool CanResume => State == OperationState.Paused;
    public bool CanRetry => (State is OperationState.Failed or OperationState.Cancelled) &&
                            RetryFactory is not null;
    public bool IsCompleted => State == OperationState.Completed;
    public bool IsFailed => State == OperationState.Failed;
    public bool IsCancelled => State == OperationState.Cancelled;
    public bool IsRunning => State is OperationState.Scanning or OperationState.Running;
    public bool IsPausedState => State == OperationState.Paused;

    public string StateText => State switch
    {
        OperationState.Queued => L10n.T("等待中"),
        OperationState.Scanning => L10n.T("正在分析"),
        OperationState.Running => L10n.T("进行中"),
        OperationState.Paused => L10n.T("已暂停"),
        OperationState.Completed => L10n.T("已完成"),
        OperationState.Failed => L10n.T("失败"),
        OperationState.Cancelled => L10n.T("已取消"),
        _ => string.Empty,
    };

    public void Pause()
    {
        if (!CanPause)
            return;
        _stateBeforePause = State;
        _pauseGate.Pause();
        SetLogicalState(OperationState.Paused);
        State = OperationState.Paused;
    }

    public void Resume()
    {
        if (!CanResume)
            return;
        _pauseGate.Resume();
        State = _stateBeforePause is OperationState.Scanning
            ? OperationState.Scanning
            : OperationState.Running;
        SetLogicalState(State);
    }

    public Task WaitIfPausedAsync(CancellationToken cancellationToken)
        => _pauseGate.WaitAsync(cancellationToken);

    public CancellationToken Token => _cts.Token;

    public void Cancel()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The operation already finished.
        }
    }

    internal void DisposeToken()
    {
        try { _cts.Dispose(); } catch { /* ignore */ }
    }

    internal void AddFailure(FailedTransfer transfer)
    {
        lock (_failureSync)
            FailedTransfers.Add(transfer);
    }

    private const int MaxRetainedFailures = 500;

    internal void SetFailures(IReadOnlyList<string> failures)
    {
        lock (_failureSync)
        {
            Failures.Clear();
            foreach (var failure in failures.Take(MaxRetainedFailures))
                Failures.Add(failure);
        }
    }
}

internal sealed class PauseGate
{
    private TaskCompletionSource _resume = CompletedSource();
    private volatile bool _paused;

    public void Pause()
    {
        if (_paused)
            return;
        _resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _paused = true;
    }

    public void Resume()
    {
        _paused = false;
        _resume.TrySetResult();
    }

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        while (_paused)
        {
            await _resume.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static TaskCompletionSource CompletedSource()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }
}

public sealed class FileOperationService : IDisposable
{
    private const int MaxConcurrency = 4;
    private readonly System.Threading.Channels.Channel<Job> _queue =
        System.Threading.Channels.Channel.CreateUnbounded<Job>();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<Task> _workers = [];
    private readonly Action<Action>? _post;
    private readonly TrashService _trash;
    private readonly SettingsService? _settings;
    private readonly ConcurrencyGate _gate = new();
    private readonly BandwidthLimiter _bandwidth;
    private readonly TransferJournal? _journal;

    public FileOperationService(TrashService trash, Action<Action>? uiPost = null,
        SettingsService? settings = null, TransferJournal? journal = null)
    {
        _trash = trash;
        _post = uiPost;
        _settings = settings;
        _journal = journal;
        _bandwidth = new BandwidthLimiter(() =>
            (_settings?.Current.TransferSpeedLimitMb ?? 0) * 1024L * 1024L);
        _gate.SetLimit(_settings?.Current.TransferConcurrency ?? 1);
        if (_settings is not null)
            _settings.Changed += OnSettingsChanged;
        for (var i = 0; i < MaxConcurrency; i++)
            _workers.Add(Task.Run(ProcessLoopAsync));
    }

    public System.Collections.ObjectModel.ObservableCollection<FileOperationItem> Operations { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<OperationHistoryEntry> History { get; } = [];
    public IConflictResolver? ConflictResolver { get; set; }

    public event EventHandler<FileOperationItem>? Finished;

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_settings is null)
            return;
        _gate.SetLimit(_settings.Current.TransferConcurrency);
    }

    public FileOperationItem Copy(IReadOnlyList<OperationSource> sources, IFileSystem destinationFileSystem,
        string destinationDirectory, bool move, ConflictChoice? conflictChoice = null, bool journal = true,
        string? journalId = null)
    {
        ValidateSources(sources);
        var entries = sources.Select(source => new CopyEntry(source, destinationDirectory)).ToList();
        var destination = destinationFileSystem.GetDisplayPath(destinationDirectory);
        var title = L10n.Format("{0} {1} 个项目", L10n.T(move ? "移动" : "复制"), sources.Count);
        var item = new FileOperationItem(title, destination, move ? OperationKind.Move : OperationKind.Copy)
        {
            Destination = destination,
        };
        item.RetryFactory = () => item.State == OperationState.Failed && item.FailedTransfers.Count > 0
            ? RetryFailedTransfers(item, destinationFileSystem, move)
            : Copy(sources, destinationFileSystem, destinationDirectory, move);
        if (journal && _journal is not null)
        {
            item.JournalId = journalId ?? item.Id;
            _journal.Add(new PendingTransfer(
                item.JournalId,
                sources.Select(source => new PendingTransferSource(source.FileSystem.Id, source.Path)).ToList(),
                destinationFileSystem.Id,
                destinationDirectory,
                move,
                DateTimeOffset.Now));
        }
        Enqueue(item, token => RunCopyAsync(item, entries, destinationFileSystem, move, token,
            conflictChoice));
        return item;
    }

    private FileOperationItem RetryFailedTransfers(FileOperationItem failed, IFileSystem destinationFileSystem,
        bool move)
    {
        var entries = failed.FailedTransfers
            .Select(failure => new CopyEntry(failure.Source, failure.DestinationDirectory))
            .ToList();
        var title = L10n.Format("重试 {0} 个失败项目", entries.Count);
        var item = new FileOperationItem(title, failed.Detail, move ? OperationKind.Move : OperationKind.Copy)
        {
            Destination = failed.Destination,
        };
        item.RetryFactory = () => item.State == OperationState.Failed && item.FailedTransfers.Count > 0
            ? RetryFailedTransfers(item, destinationFileSystem, move)
            : RetryFailedTransfers(failed, destinationFileSystem, move);
        Enqueue(item, token => RunCopyAsync(item, entries, destinationFileSystem, move, token,
            ConflictChoice.ReplaceAll));
        return item;
    }

    public FileOperationItem Delete(IReadOnlyList<OperationSource> sources, bool permanent)
    {
        ValidateSources(sources);
        var title = permanent ? L10n.Format("永久删除 {0} 个项目", sources.Count) : L10n.Format("移到回收站 {0} 个项目", sources.Count);
        var item = new FileOperationItem(title, string.Empty, permanent ? OperationKind.Delete : OperationKind.Trash);
        item.RetryFactory = () => Delete(sources, permanent);
        Enqueue(item, token => RunDeleteAsync(item, sources, permanent, token));
        return item;
    }

    public FileOperationItem Restore(IReadOnlyList<TrashEntry> entries)
    {
        if (entries.Count == 0)
            throw new ArgumentException(L10n.T("没有要恢复的项目"));

        var item = new FileOperationItem(L10n.Format("恢复 {0} 个项目", entries.Count), L10n.T("回收站"), OperationKind.Restore);
        item.RetryFactory = () => Restore(entries);
        Enqueue(item, token => RunRestoreAsync(item, entries, token));
        return item;
    }

    public FileOperationItem EmptyTrash()
    {
        var item = new FileOperationItem(L10n.T("清空回收站"), L10n.T("回收站"), OperationKind.EmptyTrash)
        {
            IsIndeterminate = true,
        };
        item.RetryFactory = EmptyTrash;
        Enqueue(item, async token =>
        {
            SetState(item, OperationState.Running);
            await _trash.EmptyAsync(token).ConfigureAwait(false);
            SetProgress(item, 1, true, L10n.T("已清空"), string.Empty, string.Empty, string.Empty);
            SetState(item, OperationState.Completed);
        });
        return item;
    }

    public void ClearFinished()
    {
        void Clear()
        {
            for (var i = Operations.Count - 1; i >= 0; i--)
            {
                if (Operations[i].State is OperationState.Completed or OperationState.Failed or OperationState.Cancelled)
                    Operations.RemoveAt(i);
            }
        }

        if (_post is null)
            Clear();
        else
            _post(Clear);
    }

    public void CancelAll()
    {
        foreach (var item in Operations)
            item.Cancel();
    }

    /// <summary>Creates and queues a fresh attempt for a failed or cancelled operation.</summary>
    public FileOperationItem? Retry(FileOperationItem item)
        => item.CanRetry ? item.RetryFactory?.Invoke() : null;

    public void Dispose()
    {
        if (_settings is not null)
            _settings.Changed -= OnSettingsChanged;
        _shutdown.Cancel();
        _queue.Writer.TryComplete();
        foreach (var item in Operations)
            item.Cancel();
        try { Task.WaitAll(_workers.ToArray(), TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
        _shutdown.Dispose();
    }

    private void Enqueue(FileOperationItem item, Func<CancellationToken, Task> work)
    {
        if (_post is null)
            Operations.Insert(0, item);
        else
            _post(() => Operations.Insert(0, item));

        _gate.SetLimit(_settings?.Current.TransferConcurrency ?? 1);
        _queue.Writer.TryWrite(new Job(item, work));
    }

    private async Task ProcessLoopAsync()
    {
        try
        {
            while (true)
            {
                if (!await _queue.Reader.WaitToReadAsync(_shutdown.Token).ConfigureAwait(false))
                    return;
                if (!_queue.Reader.TryRead(out var job))
                    continue;

                await _gate.EnterAsync(_shutdown.Token).ConfigureAwait(false);
                try
                {
                    await ProcessJobAsync(job).ConfigureAwait(false);
                }
                finally
                {
                    _gate.Exit();
                }
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
        catch (Exception ex)
        {
            Log.Error("操作队列异常", ex);
        }
    }

    private async Task ProcessJobAsync(Job job)
    {
        var item = job.Item;
        if (item.Token.IsCancellationRequested)
        {
            if (!_shutdown.IsCancellationRequested)
                _journal?.Remove(item.JournalId ?? item.Id);
            SetState(item, OperationState.Cancelled);
            item.DisposeToken();
            RaiseFinished(item);
            return;
        }

        SetState(item, OperationState.Running);
        try
        {
            await job.Work(item.Token).ConfigureAwait(false);
            if (item.LogicalState is OperationState.Running or OperationState.Scanning)
                SetState(item, OperationState.Completed);
        }
        catch (OperationCanceledException)
        {
            SetState(item, OperationState.Cancelled);
            SetProgress(item, item.Progress, item.IsIndeterminate, L10n.T("已取消"), string.Empty, string.Empty, string.Empty);
        }
        catch (Exception ex)
        {
            Log.Error($"操作失败: {item.Title}", ex);
            SetError(item, ex.Message);
            SetState(item, OperationState.Failed);
        }
        finally
        {
            // Keep unfinished transfers in the journal when the app is
            // shutting down so the next launch can resume them. Explicit user
            // cancellation and finished/failed operations clear the record.
            if (!_shutdown.IsCancellationRequested ||
                item.LogicalState is OperationState.Completed or OperationState.Failed)
            {
                _journal?.Remove(item.JournalId ?? item.Id);
            }
            item.DisposeToken();
            RaiseFinished(item);
        }
    }

    public void ClearHistory()
    {
        void Clear() => History.Clear();
        if (_post is null)
            Clear();
        else
            _post(Clear);
    }

    private void RaiseFinished(FileOperationItem item)
    {
        void Apply()
        {
            History.Insert(0, new OperationHistoryEntry(item.Title, item.Detail, item.Kind, item.State,
                item.SuccessCount, item.FailureCount, item.Error, DateTimeOffset.Now));
            while (History.Count > 200)
                History.RemoveAt(History.Count - 1);
            Finished?.Invoke(this, item);
        }

        if (_post is null)
            Apply();
        else
            _post(Apply);
    }

    private async Task RunCopyAsync(FileOperationItem item, IReadOnlyList<CopyEntry> entries,
        IFileSystem destinationFileSystem, bool move, CancellationToken cancellationToken,
        ConflictChoice? defaultConflictChoice = null)
    {
        SetState(item, OperationState.Scanning);
        SetProgress(item, 0, true, L10n.T("正在分析…"), string.Empty, string.Empty, string.Empty);

        var scan = await ScanSourcesAsync(item, entries.Select(entry => entry.Source).ToList(), cancellationToken)
            .ConfigureAwait(false);
        var tracker = new JobTracker(item, this, scan.TotalBytes, scan.TotalItems, scan.Indeterminate);
        if (item.LogicalState != OperationState.Paused)
            SetState(item, OperationState.Running);
        tracker.Report(true);

        var settings = _settings?.Current;
        var ignoreRules = !move && (settings?.CopyIgnoreOnOtherFileSystems ?? OperatingSystem.IsMacOS())
            ? new CopyIgnoreRules(settings?.CopyIgnorePatterns ?? CopyIgnoreRules.DefaultPatterns)
            : null;
        var errors = new List<string>();
        var succeeded = 0;
        var conflictContext = new ConflictContext
        {
            GlobalChoice = defaultConflictChoice,
        };

        foreach (var entry in entries)
        {
            var source = entry.Source;
            var destinationDirectory = entry.DestinationDirectory;
            var destinationPath = destinationFileSystem.Combine(destinationDirectory, source.Name);
            cancellationToken.ThrowIfCancellationRequested();
            await item.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            tracker.StartSource(source.Name);
            var ignore = ignoreRules is not null && CopyIgnoreRules.IsAcrossFileSystems(
                source.FileSystem, source.Path, destinationFileSystem, destinationDirectory)
                ? ignoreRules
                : null;
            if (ignore?.IsIgnored(source.Name, source.IsDirectory) == true)
            {
                tracker.SkipSource(source.IsDirectory ? 0 : source.Entry.Size, source.IsDirectory ? 0 : 1);
                continue;
            }

            try
            {
                var plan = await PlanDestinationAsync(source, source.Name, destinationFileSystem, destinationDirectory,
                    conflictContext, cancellationToken).ConfigureAwait(false);
                if (plan.Skip)
                    continue;
                destinationPath = plan.Destination;

                if (source.IsDirectory && source.FileSystem.Id == destinationFileSystem.Id &&
                    IsInside(plan.Destination, source.Path, destinationFileSystem))
                {
                    errors.Add(FormatFailure(source.Path, plan.Destination,
                        L10n.T("不能将文件夹复制到自身或其子目录")));
                    continue;
                }

                var sourceHadError = false;
                if (move && source.FileSystem.Id == destinationFileSystem.Id)
                {
                    try
                    {
                        await MoveWithReplacementAsync(source.FileSystem, source.Path, destinationFileSystem,
                            plan.Destination, plan.DeleteExisting, source.IsDirectory, cancellationToken)
                            .ConfigureAwait(false);
                        var movedEntry = source.IsDirectory
                            ? await TryGetEntryAsync(destinationFileSystem, plan.Destination, cancellationToken)
                                .ConfigureAwait(false)
                            : source.Entry;
                        item.Results.Add(new FileOperationResult(
                            source, destinationFileSystem, plan.Destination, movedEntry, null, plan.DeleteExisting));
                        tracker.SkipSource(source.Entry.Size, source.IsDirectory ? 0 : 1);
                        succeeded++;
                        continue;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        Log.Warn($"直接移动失败，回退为复制后删除: {source.Name}", ex);
                    }
                }

                if (source.IsDirectory && !source.Entry.IsSymlink)
                {
                    sourceHadError = await CopyDirectoryAsync(source, plan, destinationFileSystem, tracker, conflictContext,
                        ignore, string.Empty, errors, cancellationToken).ConfigureAwait(false);
                }
                else if (source.IsDirectory && source.Entry.IsSymlink && (!source.FileSystem.IsLocal || !destinationFileSystem.IsLocal))
                {
                    sourceHadError = true;
                    const string message = "无法复制远程符号链接目录";
                    errors.Add(FormatFailure(source.Path, plan.Destination, L10n.T(message)));
                    tracker.FailTransfer(source, destinationDirectory, L10n.T(message));
                }
                else
                {
                    await CopyFileAsync(source, plan, destinationFileSystem, tracker, cancellationToken).ConfigureAwait(false);
                }

                if (move && !sourceHadError)
                {
                    await source.FileSystem.DeleteAsync(source.Path, source.IsDirectory, cancellationToken).ConfigureAwait(false);
                }

                if (!sourceHadError)
                {
                    succeeded++;
                    var copiedEntry = source.IsDirectory
                        ? await TryGetEntryAsync(destinationFileSystem, plan.Destination, cancellationToken)
                            .ConfigureAwait(false)
                        : source.Entry;
                    item.Results.Add(new FileOperationResult(
                        source, destinationFileSystem, plan.Destination, copiedEntry, null, plan.DeleteExisting));
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Add(FormatFailure(source.Path, destinationPath, ex.Message));
                tracker.FailTransfer(source, destinationDirectory, ex.Message);
                Log.Warn($"复制项目失败: {source.Path}", ex);
            }
        }

        tracker.Complete(succeeded, errors);
        if (errors.Count > 0)
            SetState(item, OperationState.Failed);
    }

    private async Task<bool> CopyDirectoryAsync(OperationSource source, DestinationPlan plan,
        IFileSystem destinationFileSystem, JobTracker tracker, ConflictContext conflictContext,
        CopyIgnoreRules? ignoreRules, string relativeDirectory, List<string> errors,
        CancellationToken cancellationToken)
    {
        var hadError = false;
        var destinationExisted = await destinationFileSystem
            .ExistsAsync(plan.Destination, cancellationToken).ConfigureAwait(false);
        string? backupPath = null;
        var createdDestination = false;
        if (plan.DeleteExisting && destinationExisted)
        {
            backupPath = CreateTempSiblingPath(destinationFileSystem, plan.Destination);
            await destinationFileSystem.MoveAsync(plan.Destination, backupPath, cancellationToken)
                .ConfigureAwait(false);
        }

        async Task<bool> RollbackAsync()
        {
            if ((createdDestination || backupPath is not null) &&
                await TryGetEntryAsync(destinationFileSystem, plan.Destination, CancellationToken.None)
                    .ConfigureAwait(false) is not null)
            {
                try
                {
                    await destinationFileSystem.DeleteAsync(plan.Destination, true, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch { /* best effort cleanup */ }
            }

            if (backupPath is not null)
            {
                try
                {
                    await destinationFileSystem.MoveAsync(backupPath, plan.Destination, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log.Warn($"恢复被替换的目标文件夹失败: {plan.Destination}", ex);
                }
            }

            return true;
        }

        try
        {
            if (!await destinationFileSystem.ExistsAsync(plan.Destination, cancellationToken).ConfigureAwait(false))
            {
                await destinationFileSystem.CreateDirectoryAsync(plan.Destination, cancellationToken)
                    .ConfigureAwait(false);
                createdDestination = true;
            }

            IReadOnlyList<FileEntry> children;
            try
            {
                children = await source.FileSystem.ListAsync(source.Path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn($"读取目录失败: {source.Path}", ex);
                tracker.FailSource();
                tracker.FailTransfer(source, destinationFileSystem.GetParent(plan.Destination), ex.Message);
                errors.Add(FormatFailure(source.Path, plan.Destination, ex.Message));
                return await RollbackAsync().ConfigureAwait(false);
            }

            foreach (var child in children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await tracker.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
                var childRelativePath = relativeDirectory.Length == 0
                    ? child.Name
                    : relativeDirectory + "/" + child.Name;
                if (ignoreRules?.IsIgnored(childRelativePath, child.IsDirectory) == true)
                {
                    tracker.SkipSource(child.IsDirectory ? 0 : child.Size, child.IsDirectory ? 0 : 1);
                    continue;
                }

                var childSource = new OperationSource(source.FileSystem, child);
                var childDestination = destinationFileSystem.Combine(plan.Destination, child.Name);
                try
                {
                    var childPlan = await PlanDestinationAsync(childSource, child.Name, destinationFileSystem,
                        plan.Destination, conflictContext, cancellationToken).ConfigureAwait(false);
                    if (childPlan.Skip)
                        continue;
                    childDestination = childPlan.Destination;

                    if (child.IsDirectory && !child.IsSymlink)
                    {
                        var childHadError = await CopyDirectoryAsync(childSource, childPlan, destinationFileSystem,
                            tracker, conflictContext, ignoreRules, childRelativePath, errors, cancellationToken)
                            .ConfigureAwait(false);
                        hadError |= childHadError;
                    }
                    else if (child.IsDirectory && child.IsSymlink &&
                             (!source.FileSystem.IsLocal || !destinationFileSystem.IsLocal))
                    {
                        hadError = true;
                        tracker.FailSource();
                        const string message = "无法复制远程符号链接目录";
                        errors.Add(FormatFailure(childSource.Path, childPlan.Destination, L10n.T(message)));
                        tracker.FailTransfer(childSource, plan.Destination, L10n.T(message));
                        Log.Warn($"跳过远程符号链接目录: {child.Path}");
                    }
                    else
                    {
                        await CopyFileAsync(childSource, childPlan, destinationFileSystem, tracker, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    hadError = true;
                    tracker.FailSource();
                    tracker.FailTransfer(childSource, plan.Destination, ex.Message);
                    errors.Add(FormatFailure(childSource.Path, childDestination, ex.Message));
                    Log.Warn($"复制子项目失败: {child.Path}", ex);
                }
            }

            if (hadError)
                return await RollbackAsync().ConfigureAwait(false);

            if (backupPath is not null)
                await DeleteTempBestEffortAsync(destinationFileSystem, backupPath).ConfigureAwait(false);
            return false;
        }
        catch
        {
            await RollbackAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task CopyFileAsync(OperationSource source, DestinationPlan plan, IFileSystem destinationFileSystem,
        JobTracker tracker, CancellationToken cancellationToken)
    {
        tracker.StartItem(source.Name);
        if (source.Entry.IsSymlink && source.FileSystem.IsLocal && destinationFileSystem.IsLocal &&
            !string.IsNullOrEmpty(source.Entry.LinkTarget))
        {
            var linkTemp = CreateTempSiblingPath(destinationFileSystem, plan.Destination);
            try
            {
                if (source.IsDirectory)
                    Directory.CreateSymbolicLink(linkTemp, source.Entry.LinkTarget);
                else
                    File.CreateSymbolicLink(linkTemp, source.Entry.LinkTarget);
                await ReplaceDestinationAsync(destinationFileSystem, linkTemp, plan.Destination,
                    plan.DeleteExisting, cancellationToken).ConfigureAwait(false);
                tracker.CompleteItem();
                return;
            }
            catch (Exception ex)
            {
                await DeleteTempBestEffortAsync(destinationFileSystem, linkTemp).ConfigureAwait(false);
                Log.Warn($"创建符号链接失败，改为复制内容: {source.Path}", ex);
            }
        }

        var tempPath = CreateTempSiblingPath(destinationFileSystem, plan.Destination);
        var moved = false;
        try
        {
            // Always stream to a sibling temporary file so a failed, cancelled
            // or unverified copy never damages the final destination.
            await using (var input = await source.FileSystem.OpenReadAsync(source.Path, cancellationToken)
                             .ConfigureAwait(false))
            await using (var output = await destinationFileSystem.OpenWriteAsync(tempPath, true,
                             source.Entry.Size > 0 ? source.Entry.Size : null, cancellationToken).ConfigureAwait(false))
            {
                var buffer = new byte[128 * 1024];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await tracker.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
                    await _bandwidth.ThrottleAsync(read, cancellationToken).ConfigureAwait(false);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    tracker.AddBytes(read);
                }
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            await VerifyCopyAsync(source, plan, destinationFileSystem, tempPath, cancellationToken)
                .ConfigureAwait(false);

            if (source.FileSystem.IsLocal && destinationFileSystem.IsLocal && !source.Entry.IsSymlink)
            {
                try
                {
                    ExtendedMetadata.CopyAttributes(source.Path, tempPath);
                }
                catch (Exception ex)
                {
                    Log.Warn($"复制扩展属性失败: {plan.Destination}", ex);
                }
            }

            if (source.Entry.Modified is { } modified)
            {
                try
                {
                    await destinationFileSystem.SetModifiedAsync(tempPath, modified, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log.Warn($"设置修改时间失败: {plan.Destination}", ex);
                }
            }

            if (source.Entry.UnixMode is { } mode &&
                destinationFileSystem.Capabilities.Has(FileSystemCapabilities.UnixPermissions))
            {
                try
                {
                    await destinationFileSystem.SetUnixModeAsync(tempPath, mode, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log.Warn($"设置权限失败: {plan.Destination}", ex);
                }
            }

            await ReplaceDestinationAsync(destinationFileSystem, tempPath, plan.Destination,
                plan.DeleteExisting, cancellationToken).ConfigureAwait(false);
            moved = true;
        }
        finally
        {
            if (!moved)
                await DeleteTempBestEffortAsync(destinationFileSystem, tempPath).ConfigureAwait(false);
        }

        tracker.CompleteItem();
    }

    private async Task VerifyCopyAsync(OperationSource source, DestinationPlan plan,
        IFileSystem destinationFileSystem, string verificationPath, CancellationToken cancellationToken)
    {
        var mode = _settings?.Current.CopyVerification ?? CopyVerificationMode.None;
        if (mode == CopyVerificationMode.None || source.Entry.IsSymlink || source.IsDirectory)
            return;

        var destination = await destinationFileSystem.GetEntryAsync(verificationPath, cancellationToken)
            .ConfigureAwait(false);
        if (destination is null)
            throw new IOException(L10n.Format("复制后找不到目标文件：{0}", plan.Destination));
        if (destination.Size != source.Entry.Size)
            throw new IOException(L10n.Format(
                "复制后大小校验失败：{0}（源 {1} 字节，目标 {2} 字节）",
                source.Name, source.Entry.Size, destination.Size));

        if (mode != CopyVerificationMode.Sha256)
            return;

        var sourceHash = await HashAsync(source.FileSystem, source.Path, cancellationToken).ConfigureAwait(false);
        var destinationHash = await HashAsync(destinationFileSystem, verificationPath, cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(sourceHash, destinationHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException(L10n.Format("复制后 SHA-256 校验失败：{0}", source.Name));
    }

    private static string FormatFailure(string sourcePath, string destinationPath, string message)
        => $"{sourcePath} → {destinationPath}: {message}";

    private static string CreateTempSiblingPath(IFileSystem fileSystem, string destinationPath)
    {
        var parent = fileSystem.GetParent(destinationPath);
        return fileSystem.Combine(parent, ".ordoa-copy-" + Guid.NewGuid().ToString("N") + ".tmp");
    }

    private static async Task DeleteTempBestEffortAsync(IFileSystem fileSystem, string path)
    {
        try
        {
            if (await TryGetEntryAsync(fileSystem, path, CancellationToken.None).ConfigureAwait(false) is not null)
                await fileSystem.DeleteAsync(path, true, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Best effort cleanup of a temporary file.
        }
    }

    private static async Task ReplaceDestinationAsync(IFileSystem fileSystem, string tempPath,
        string destinationPath, bool replaceExisting, CancellationToken cancellationToken)
    {
        if (!replaceExisting)
        {
            await fileSystem.MoveAsync(tempPath, destinationPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (fileSystem.IsLocal)
        {
            var existing = await TryGetEntryAsync(fileSystem, destinationPath, CancellationToken.None)
                .ConfigureAwait(false);
            if (existing is null || !existing.IsDirectory)
            {
                try
                {
                    File.Move(tempPath, destinationPath, overwrite: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Fall through to the backup/restore strategy.
                }
            }
        }

        if (await TryGetEntryAsync(fileSystem, destinationPath, cancellationToken).ConfigureAwait(false) is null)
        {
            await fileSystem.MoveAsync(tempPath, destinationPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        var backupPath = CreateTempSiblingPath(fileSystem, destinationPath);
        await fileSystem.MoveAsync(destinationPath, backupPath, cancellationToken).ConfigureAwait(false);
        try
        {
            await fileSystem.MoveAsync(tempPath, destinationPath, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await fileSystem.MoveAsync(backupPath, destinationPath, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn($"恢复被替换的目标文件失败: {destinationPath}", ex);
            }
            throw;
        }
        await DeleteTempBestEffortAsync(fileSystem, backupPath).ConfigureAwait(false);
    }

    private static async Task MoveWithReplacementAsync(IFileSystem sourceFileSystem, string sourcePath,
        IFileSystem destinationFileSystem, string destinationPath, bool replaceExisting, bool sourceIsDirectory,
        CancellationToken cancellationToken)
    {
        if (!replaceExisting)
        {
            await sourceFileSystem.MoveAsync(sourcePath, destinationPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (sourceFileSystem.IsLocal && destinationFileSystem.IsLocal && !sourceIsDirectory)
        {
            try
            {
                File.Move(sourcePath, destinationPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fall through to the backup/restore strategy.
            }
        }

        if (await TryGetEntryAsync(destinationFileSystem, destinationPath, cancellationToken).ConfigureAwait(false) is null)
        {
            await sourceFileSystem.MoveAsync(sourcePath, destinationPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        var backupPath = CreateTempSiblingPath(destinationFileSystem, destinationPath);
        await destinationFileSystem.MoveAsync(destinationPath, backupPath, cancellationToken).ConfigureAwait(false);
        try
        {
            await sourceFileSystem.MoveAsync(sourcePath, destinationPath, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await destinationFileSystem.MoveAsync(backupPath, destinationPath, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn($"恢复被移动替换的目标失败: {destinationPath}", ex);
            }
            throw;
        }
        await DeleteTempBestEffortAsync(destinationFileSystem, backupPath).ConfigureAwait(false);
    }

    private static async Task<string> HashAsync(IFileSystem fileSystem, string path,
        CancellationToken cancellationToken)
    {
        await using var stream = await fileSystem.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        var hash = await System.Security.Cryptography.SHA256.HashDataAsync(stream, cancellationToken)
            .ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private async Task<DestinationPlan> PlanDestinationAsync(OperationSource source, string name,
        IFileSystem destinationFileSystem, string destinationDirectory, ConflictContext context,
        CancellationToken cancellationToken)
    {
        var destination = destinationFileSystem.Combine(destinationDirectory, name);
        var pathComparison = destinationFileSystem.IsCaseSensitive
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        var sameTarget = source.FileSystem.Id == destinationFileSystem.Id &&
                         string.Equals(source.FileSystem.NormalizePath(source.Path),
                             destinationFileSystem.NormalizePath(destination), pathComparison);
        if (sameTarget)
            destination = await FindUniqueDestinationAsync(destinationFileSystem, destinationDirectory, name, cancellationToken)
                .ConfigureAwait(false);

        var existing = await destinationFileSystem.GetEntryAsync(destination, cancellationToken).ConfigureAwait(false);
        if (existing is null)
            return new DestinationPlan(destination, false, false);

        if (source.IsDirectory && existing.IsDirectory)
        {
            var choice = context.GlobalChoice ?? await ResolveAsync(source, destination, existing, cancellationToken).ConfigureAwait(false);
            if (choice is ConflictChoice.ReplaceAll or ConflictChoice.SkipAll or ConflictChoice.RenameAll)
                context.GlobalChoice = choice;
            if (choice is ConflictChoice.Skip or ConflictChoice.SkipAll)
                return new DestinationPlan(destination, false, true);
            if (choice is ConflictChoice.Rename or ConflictChoice.RenameAll)
            {
                var renamed = await FindUniqueDestinationAsync(destinationFileSystem, destinationDirectory, name, cancellationToken)
                    .ConfigureAwait(false);
                return new DestinationPlan(renamed, false, false);
            }
            if (choice is ConflictChoice.Cancel)
                throw new OperationCanceledException(L10n.T("用户取消了操作"));
            return new DestinationPlan(destination,
                choice is ConflictChoice.Replace or ConflictChoice.ReplaceAll, false);
        }

        var resolved = context.GlobalChoice ?? await ResolveAsync(source, destination, existing, cancellationToken).ConfigureAwait(false);
        if (resolved is ConflictChoice.ReplaceAll or ConflictChoice.SkipAll or ConflictChoice.RenameAll)
            context.GlobalChoice = resolved;
        switch (resolved)
        {
            case ConflictChoice.Skip:
            case ConflictChoice.SkipAll:
                return new DestinationPlan(destination, false, true);
            case ConflictChoice.Replace:
            case ConflictChoice.ReplaceAll:
                return new DestinationPlan(destination, true, false, CanMoveDirectly: true);
            case ConflictChoice.Rename:
            case ConflictChoice.RenameAll:
                return new DestinationPlan(await FindUniqueDestinationAsync(destinationFileSystem, destinationDirectory, name,
                    cancellationToken).ConfigureAwait(false), false, false);
            case ConflictChoice.Cancel:
                throw new OperationCanceledException(L10n.T("用户取消了操作"));
            default:
                return new DestinationPlan(destination, false, false);
        }
    }

    private async Task<ConflictChoice> ResolveAsync(OperationSource source, string destination, FileEntry existing,
        CancellationToken cancellationToken)
    {
        if (ConflictResolver is null)
            return ConflictChoice.Rename;

        var info = new ConflictInfo(source.Name, source.Path, destination, source.IsDirectory, existing.IsDirectory,
            source.Entry.Size, existing.Size);

        if (_post is null)
            return await ConflictResolver.ResolveAsync(info, cancellationToken).ConfigureAwait(false);

        var completion = new TaskCompletionSource<ConflictChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(async () =>
        {
            try
            {
                completion.TrySetResult(await ConflictResolver.ResolveAsync(info, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });
        return await completion.Task.ConfigureAwait(false);
    }

    private static async Task<FileEntry?> TryGetEntryAsync(IFileSystem fileSystem, string path,
        CancellationToken cancellationToken)
    {
        try
        {
            return await fileSystem.GetEntryAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsInside(string destination, string source, IFileSystem fileSystem)
    {
        var current = fileSystem.NormalizePath(destination);
        var target = fileSystem.NormalizePath(source);
        var comparison = fileSystem.IsCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (var i = 0; i < 256; i++)
        {
            if (string.Equals(current, target, comparison))
                return true;
            var parent = fileSystem.GetParent(current);
            if (string.Equals(parent, current, comparison))
                return false;
            current = parent;
        }
        return false;
    }

    private static async Task<string> FindUniqueDestinationAsync(IFileSystem fileSystem, string directory, string name,
        CancellationToken cancellationToken)
    {
        var dot = name.LastIndexOf('.');
        var stem = dot > 0 ? name[..dot] : name;
        var extension = dot > 0 ? name[dot..] : string.Empty;

        for (var i = 1; i < 10000; i++)
        {
            var candidate = i == 1 ? $"{stem} (1){extension}" : $"{stem} ({i}){extension}";
            var full = fileSystem.Combine(directory, candidate);
            if (!await fileSystem.ExistsAsync(full, cancellationToken).ConfigureAwait(false))
                return full;
        }

        return fileSystem.Combine(directory, $"{stem} ({Guid.NewGuid():N}){extension}");
    }

    private async Task RunDeleteAsync(FileOperationItem item, IReadOnlyList<OperationSource> sources,
        bool permanent, CancellationToken cancellationToken)
    {
        var tracker = new JobTracker(item, this, 0, sources.Count, false);
        SetState(item, OperationState.Running);
        var errors = new List<string>();
        var succeeded = 0;

        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await item.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            tracker.StartItem(source.Name);
            try
            {
                if (source.FileSystem is TrashFileSystem trashFileSystem)
                {
                    await trashFileSystem.Trash.DeletePermanentlyAsync(source.Path, cancellationToken).ConfigureAwait(false);
                }
                else if (!permanent && source.FileSystem.IsLocal && _trash.IsSupported)
                {
                    var trashEntry = await _trash.MoveToTrashAsync(source.Path, cancellationToken).ConfigureAwait(false);
                    item.Results.Add(new FileOperationResult(
                        source, null, null, trashEntry.Entry, trashEntry));
                }
                else
                {
                    await source.FileSystem.DeleteAsync(source.Path, true, cancellationToken).ConfigureAwait(false);
                }

                tracker.CompleteItem();
                succeeded++;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Add($"{source.Name}: {ex.Message}");
                tracker.FailSource();
                Log.Warn($"删除失败: {source.Path}", ex);
            }
        }

        tracker.Report(true);
        SetSummary(item, succeeded, errors.Count, errors);
        SetProgress(item, 1, false, permanent ? L10n.T("已删除") : L10n.T("已移到回收站"), string.Empty, string.Empty, string.Empty);
        SetState(item, errors.Count > 0 && succeeded == 0 ? OperationState.Failed : OperationState.Completed);
    }

    private async Task RunRestoreAsync(FileOperationItem item, IReadOnlyList<TrashEntry> entries,
        CancellationToken cancellationToken)
    {
        SetState(item, OperationState.Running);
        var errors = new List<string>();
        var succeeded = 0;

        for (var i = 0; i < entries.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await item.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            var entry = entries[i];
            SetProgress(item, (double)i / entries.Count, false, L10n.Format("正在恢复 {0} / {1}", i + 1, entries.Count), entry.Entry.Name,
                string.Empty, string.Empty);
            try
            {
                await _trash.RestoreAsync(entry, cancellationToken).ConfigureAwait(false);
                succeeded++;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Add($"{entry.Entry.Name}: {ex.Message}");
                Log.Warn($"恢复失败: {entry.TrashPath}", ex);
            }
        }

        SetSummary(item, succeeded, errors.Count, errors);
        SetProgress(item, 1, false, L10n.T("已恢复"), string.Empty, string.Empty, string.Empty);
        SetState(item, succeeded > 0 || errors.Count == 0 ? OperationState.Completed : OperationState.Failed);
    }

    private async Task<ScanResult> ScanSourcesAsync(FileOperationItem item,
        IReadOnlyList<OperationSource> sources, CancellationToken cancellationToken)
    {
        long totalBytes = 0;
        var totalItems = 0;
        var indeterminate = false;

        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await item.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            if (!source.IsDirectory)
            {
                totalItems++;
                totalBytes += Math.Max(0, source.Entry.Size);
                continue;
            }

            if (source.Entry.IsSymlink)
            {
                totalItems++;
                continue;
            }

            if (source.FileSystem.IsLocal)
            {
                var result = ScanLocalDirectory(source.Path, cancellationToken);
                totalItems += result.TotalItems;
                totalBytes += result.TotalBytes;
                if (result.Indeterminate)
                    indeterminate = true;
            }
            else
            {
                // Remote directory sizes are expensive to compute; fall back to item based progress.
                indeterminate = true;
                try
                {
                    var children = await source.FileSystem.ListAsync(source.Path, cancellationToken).ConfigureAwait(false);
                    totalItems += children.Count;
                }
                catch
                {
                    totalItems++;
                }
            }
        }

        return new ScanResult(totalBytes, totalItems, indeterminate);
    }

    private static ScanResult ScanLocalDirectory(string path, CancellationToken cancellationToken)
    {
        long bytes = 0;
        var items = 0;
        var truncated = false;
        var stack = new Stack<string>();
        stack.Push(path);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = stack.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(directory, "*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    AttributesToSkip = 0,
                    RecurseSubdirectories = false,
                });
            }
            catch
            {
                continue;
            }

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (items > 500_000)
                {
                    truncated = true;
                    break;
                }

                try
                {
                    var attributes = File.GetAttributes(entry);
                    var isLink = (attributes & FileAttributes.ReparsePoint) != 0;
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (!isLink)
                            stack.Push(entry);
                    }
                    else
                    {
                        items++;
                        bytes += new FileInfo(entry).Length;
                    }
                }
                catch { /* ignore */ }
            }

            if (truncated)
                break;
        }

        return new ScanResult(bytes, items, truncated);
    }

    private sealed record ScanResult(long TotalBytes, int TotalItems, bool Indeterminate);

    private sealed record DestinationPlan(string Destination, bool DeleteExisting, bool Skip,
        bool CanMoveDirectly = false);

    private sealed record Job(FileOperationItem Item, Func<CancellationToken, Task> Work);

    private sealed class ConflictContext
    {
        public ConflictChoice? GlobalChoice { get; set; }
    }

    private void ValidateSources(IReadOnlyList<OperationSource> sources)
    {
        if (sources.Count == 0)
            throw new ArgumentException(L10n.T("没有要操作的项目"), nameof(sources));
        if (sources.Count > 100_000)
            throw new ArgumentException(L10n.T("一次操作的项目过多"), nameof(sources));
    }

    internal void SetState(FileOperationItem item, OperationState state)
    {
        item.SetLogicalState(state);
        if (_post is null)
            item.State = state;
        else
            _post(() => item.State = state);
    }

    internal void SetProgress(FileOperationItem item, double progress, bool indeterminate, string text,
        string currentItem, string speed, string eta)
    {
        void Apply()
        {
            item.Progress = Math.Clamp(progress, 0, 1);
            item.IsIndeterminate = indeterminate;
            item.ProgressText = text;
            item.CurrentItem = currentItem;
            item.SpeedText = speed;
            item.EtaText = eta;
        }

        if (_post is null)
            Apply();
        else
            _post(Apply);
    }

    internal void SetError(FileOperationItem item, string? error)
    {
        if (_post is null)
            item.Error = error;
        else
            _post(() => item.Error = error);
    }

    internal void RecordFailure(FileOperationItem item, OperationSource source, string destinationDirectory,
        string message)
        => item.AddFailure(new FailedTransfer(source, destinationDirectory, message));

    internal void SetSummary(FileOperationItem item, int successes, int failures, IReadOnlyList<string> errors)
    {
        var message = errors.Count > 0 ? string.Join(Environment.NewLine, errors.Take(5)) : null;
        void Apply()
        {
            item.SuccessCount = successes;
            item.FailureCount = failures;
            item.Error = message;
            item.HasWarnings = errors.Count > 0;
            item.SetFailures(errors);
        }

        if (_post is null)
            Apply();
        else
            _post(Apply);
    }

    private sealed class JobTracker
    {
        private readonly FileOperationItem _item;
        private readonly FileOperationService _service;
        private readonly long _totalBytes;
        private readonly int _totalItems;
        private readonly bool _indeterminate;
        private readonly System.Diagnostics.Stopwatch _stopwatch = System.Diagnostics.Stopwatch.StartNew();
        private long _doneBytes;
        private int _doneItems;
        private string _currentItem = string.Empty;
        private DateTime _lastReport = DateTime.MinValue;

        public JobTracker(FileOperationItem item, FileOperationService service, long totalBytes, int totalItems,
            bool indeterminate)
        {
            _item = item;
            _service = service;
            _totalBytes = totalBytes;
            _totalItems = totalItems;
            _indeterminate = indeterminate || (totalBytes <= 0 && totalItems <= 0);
        }

        public void StartSource(string name) => _currentItem = name;
        public void StartItem(string name) => _currentItem = name;
        public Task WaitIfPausedAsync(CancellationToken cancellationToken)
            => _item.WaitIfPausedAsync(cancellationToken);
        public void FailSource() { }

        public void FailTransfer(OperationSource source, string destinationDirectory, string message)
            => _service.RecordFailure(_item, source, destinationDirectory, message);

        public void SkipSource(long bytes, int items)
        {
            _doneBytes += Math.Max(0, bytes);
            _doneItems += items;
            Report(true);
        }

        public void AddBytes(long bytes)
        {
            _doneBytes += bytes;
            if ((DateTime.UtcNow - _lastReport).TotalMilliseconds >= 120)
                Report(false);
        }

        public void CompleteItem()
        {
            _doneItems++;
            Report(false);
        }

        public void Report(bool force)
        {
            var now = DateTime.UtcNow;
            if (!force && (now - _lastReport).TotalMilliseconds < 120)
                return;
            _lastReport = now;

            var elapsed = _stopwatch.Elapsed.TotalSeconds;
            var speed = elapsed > 0.25 ? _doneBytes / elapsed : 0;
            var total = _totalBytes > 0 ? _totalBytes : _totalItems;
            var done = _totalBytes > 0 ? _doneBytes : _doneItems;
            var progress = total > 0 ? Math.Min(1d, (double)done / total) : 0;
            var indeterminate = _indeterminate || total <= 0;

            var progressText = _totalBytes > 0
                ? $"{Humanize.Size(_doneBytes)} / {Humanize.Size(_totalBytes)}"
                : _totalItems > 0
                    ? $"{Math.Min(_doneItems, _totalItems)} / {_totalItems}"
                    : string.Empty;

            var eta = speed > 0 && _totalBytes > _doneBytes
                ? Humanize.Duration(TimeSpan.FromSeconds((_totalBytes - _doneBytes) / speed))
                : string.Empty;

            _service.SetProgress(_item, progress, indeterminate, progressText, _currentItem,
                Humanize.Speed(speed), eta);
        }

        public void Complete(int successes, List<string> errors)
        {
            _doneBytes = Math.Max(_doneBytes, _totalBytes);
            if (_totalItems > 0)
                _doneItems = Math.Max(_doneItems, _totalItems);
            _service.SetProgress(_item, 1, false, _item.Kind == OperationKind.Move ? L10n.T("已移动") : L10n.T("已完成"),
                string.Empty, string.Empty, string.Empty);
            _service.SetSummary(_item, successes, errors.Count, errors);
        }
    }

}

/// <summary>Limits transfer concurrency and reacts immediately to limit changes.</summary>
internal sealed class ConcurrencyGate
{
    private sealed class Waiter
    {
        public TaskCompletionSource Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LinkedListNode<Waiter>? Node { get; set; }
    }

    private readonly object _sync = new();
    private readonly LinkedList<Waiter> _waiters = new();
    private int _running;
    private int _limit = 1;

    public void SetLimit(int limit)
    {
        lock (_sync)
        {
            _limit = Math.Clamp(limit, 1, 4);
            SignalLocked();
        }
    }

    public async Task EnterAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Waiter waiter;
            lock (_sync)
            {
                if (_running < _limit)
                {
                    _running++;
                    return;
                }

                waiter = new Waiter();
                waiter.Node = _waiters.AddLast(waiter);
            }

            try
            {
                await waiter.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException)
            {
                lock (_sync)
                {
                    if (waiter.Node is not null)
                    {
                        _waiters.Remove(waiter.Node);
                        waiter.Node = null;
                    }
                    else
                    {
                        // Exit/SetLimit already handed this waiter a slot.
                        if (_running > 0)
                            _running--;
                        SignalLocked();
                    }
                }
                throw;
            }
        }
    }

    public void Exit()
    {
        lock (_sync)
        {
            if (_running > 0)
                _running--;
            SignalLocked();
        }
    }

    private void SignalLocked()
    {
        while (_running < _limit && _waiters.First is { } node)
        {
            _waiters.RemoveFirst();
            node.Value.Node = null;
            _running++;
            node.Value.Completion.TrySetResult();
        }
    }
}

/// <summary>Shared token-bucket style bandwidth limiter for all active transfers.</summary>
internal sealed class BandwidthLimiter
{
    private readonly Func<long> _limitProvider;
    private readonly object _sync = new();
    private long _nextTimestamp;

    public BandwidthLimiter(Func<long> limitProvider) => _limitProvider = limitProvider;

    public async Task ThrottleAsync(int bytes, CancellationToken cancellationToken)
    {
        var limit = _limitProvider();
        if (limit <= 0 || bytes <= 0)
            return;

        long target;
        lock (_sync)
        {
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var start = Math.Max(now, _nextTimestamp);
            target = start + (long)(bytes / (double)limit * System.Diagnostics.Stopwatch.Frequency);
            _nextTimestamp = target;
        }

        var remaining = target - System.Diagnostics.Stopwatch.GetTimestamp();
        if (remaining <= 0)
            return;
        await Task.Delay(TimeSpan.FromSeconds(remaining / (double)System.Diagnostics.Stopwatch.Frequency),
            cancellationToken).ConfigureAwait(false);
    }
}
