using Ordoa.Core.Abstractions;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Models;
using Ordoa.Core.Services;

namespace Ordoa.Core.Tests;

public sealed class CopyVerificationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "ordoa-copy-" + Guid.NewGuid().ToString("N"));

    public CopyVerificationTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "source"));
        Directory.CreateDirectory(Path.Combine(_root, "destination"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
    }

    [Fact]
    public async Task VerifiesCopiedFilesWithSha256()
    {
        var sourcePath = Path.Combine(_root, "source", "data.bin");
        var data = new byte[256 * 1024];
        Random.Shared.NextBytes(data);
        await File.WriteAllBytesAsync(sourcePath, data);

        var settings = new SettingsService();
        settings.Current.CopyVerification = CopyVerificationMode.Sha256;
        using var service = new FileOperationService(new TrashService(), settings: settings);
        var source = new OperationSource(LocalFileSystem.Instance,
            (await LocalFileSystem.Instance.GetEntryAsync(sourcePath))!);

        var operation = service.Copy([source], LocalFileSystem.Instance,
            Path.Combine(_root, "destination"), move: false);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        Assert.Equal(0, operation.FailureCount);
        var destinationPath = Path.Combine(_root, "destination", "data.bin");
        Assert.Equal(data, await File.ReadAllBytesAsync(destinationPath));
        var history = Assert.Single(service.History);
        Assert.Equal(OperationState.Completed, history.State);
        Assert.Equal(1, history.SuccessCount);
        service.ClearHistory();
        Assert.Empty(service.History);
    }

    [Fact]
    public async Task SkipAllLeavesExistingDestinationUntouched()
    {
        var sourcePath = Path.Combine(_root, "source", "same.txt");
        var destinationPath = Path.Combine(_root, "destination", "same.txt");
        await File.WriteAllTextAsync(sourcePath, "new");
        await File.WriteAllTextAsync(destinationPath, "old");

        using var service = new FileOperationService(new TrashService());
        var operation = service.Copy([Source(sourcePath)], LocalFileSystem.Instance,
            Path.Combine(_root, "destination"), move: false, ConflictChoice.SkipAll);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        Assert.Equal("old", await File.ReadAllTextAsync(destinationPath));
    }

    [Fact]
    public async Task RenameAllKeepsBothFiles()
    {
        var sourcePath = Path.Combine(_root, "source", "same.txt");
        var destinationPath = Path.Combine(_root, "destination", "same.txt");
        await File.WriteAllTextAsync(sourcePath, "new");
        await File.WriteAllTextAsync(destinationPath, "old");

        using var service = new FileOperationService(new TrashService());
        var operation = service.Copy([Source(sourcePath)], LocalFileSystem.Instance,
            Path.Combine(_root, "destination"), move: false, ConflictChoice.RenameAll);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        Assert.Equal("old", await File.ReadAllTextAsync(destinationPath));
        Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(_root, "destination", "same (1).txt")));
    }

    [Fact]
    public async Task ReplaceAllOverwritesExistingDestination()
    {
        var sourcePath = Path.Combine(_root, "source", "same.txt");
        var destinationPath = Path.Combine(_root, "destination", "same.txt");
        await File.WriteAllTextAsync(sourcePath, "new");
        await File.WriteAllTextAsync(destinationPath, "old");

        using var service = new FileOperationService(new TrashService());
        var operation = service.Copy([Source(sourcePath)], LocalFileSystem.Instance,
            Path.Combine(_root, "destination"), move: false, ConflictChoice.ReplaceAll);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        Assert.Equal("new", await File.ReadAllTextAsync(destinationPath));
    }

    [Fact]
    public async Task MissingSourceIsReportedAsAFailedTransfer()
    {
        var sourcePath = Path.Combine(_root, "source", "gone.txt");
        await File.WriteAllTextAsync(sourcePath, "hello");
        var entry = (await LocalFileSystem.Instance.GetEntryAsync(sourcePath))!;
        File.Delete(sourcePath);

        var settings = new SettingsService();
        settings.Current.CopyVerification = CopyVerificationMode.None;
        using var service = new FileOperationService(new TrashService(), settings: settings);

        var operation = service.Copy([new OperationSource(LocalFileSystem.Instance, entry)],
            LocalFileSystem.Instance, Path.Combine(_root, "destination"), move: false);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Equal(1, operation.FailureCount);
        Assert.Single(operation.Failures);
        Assert.Equal(1, operation.FailedTransferCount);
        Assert.True(operation.CanRetry);
    }

    [Fact]
    public async Task DirectoryCopyFailureListsFailingFilePathAndReason()
    {
        var sourceDirectory = Path.Combine(_root, "source", "bundle");
        Directory.CreateDirectory(sourceDirectory);
        await File.WriteAllTextAsync(Path.Combine(sourceDirectory, "ok.txt"), "ok");
        var blockedPath = Path.Combine(sourceDirectory, ".DS_Store");
        await File.WriteAllTextAsync(blockedPath, "blocked");

        using var service = new FileOperationService(new TrashService());
        var destinationFileSystem = new BlockedWriteFileSystem(".DS_Store");
        var operation = service.Copy([Source(sourceDirectory)], destinationFileSystem,
            Path.Combine(_root, "destination"), move: false);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Equal(1, operation.FailureCount);
        var failure = Assert.Single(operation.Failures);
        Assert.Contains(blockedPath, failure);
        Assert.Contains(".DS_Store", failure);
        Assert.Contains("denied", failure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("部分项目未能复制", failure);
        Assert.Equal(1, operation.FailedTransferCount);
    }

    private sealed class BlockedWriteFileSystem : IFileSystem
    {
        private readonly LocalFileSystem _inner = LocalFileSystem.Instance;
        private readonly string _blockedName;

        public BlockedWriteFileSystem(string blockedName) => _blockedName = blockedName;

        public string Id => "blocked-write-test";
        public string Scheme => _inner.Scheme;
        public string DisplayName => _inner.DisplayName;
        public bool IsLocal => true;
        public bool IsCaseSensitive => _inner.IsCaseSensitive;
        public FileSystemCapabilities Capabilities => _inner.Capabilities;
        public string RootPath => _inner.RootPath;

        public string NormalizePath(string path) => _inner.NormalizePath(path);
        public string Combine(string directory, string name) => _inner.Combine(directory, name);
        public string GetParent(string path) => _inner.GetParent(path);
        public string GetName(string path) => _inner.GetName(path);
        public bool IsRoot(string path) => _inner.IsRoot(path);
        public string GetDisplayPath(string path) => _inner.GetDisplayPath(path);
        public Task<IReadOnlyList<FileEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
            => _inner.ListAsync(path, cancellationToken);
        public Task<FileEntry?> GetEntryAsync(string path, CancellationToken cancellationToken = default)
            => _inner.GetEntryAsync(path, cancellationToken);
        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
            => _inner.ExistsAsync(path, cancellationToken);
        public Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default)
            => _inner.OpenReadAsync(path, cancellationToken);

        public Task<Stream> OpenWriteAsync(string path, bool overwrite, long? expectedLength = null,
            CancellationToken cancellationToken = default)
        {
            if (string.Equals(_inner.GetName(path), _blockedName, StringComparison.Ordinal))
                throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
            return _inner.OpenWriteAsync(path, overwrite, expectedLength, cancellationToken);
        }

        public Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
            => _inner.CreateDirectoryAsync(path, cancellationToken);
        public Task DeleteAsync(string path, bool recursive, CancellationToken cancellationToken = default)
            => _inner.DeleteAsync(path, recursive, cancellationToken);
        public Task MoveAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
        {
            if (string.Equals(_inner.GetName(destinationPath), _blockedName, StringComparison.Ordinal))
                throw new UnauthorizedAccessException($"Access to the path '{destinationPath}' is denied.");
            return _inner.MoveAsync(sourcePath, destinationPath, cancellationToken);
        }
        public Task CopyFileAsync(string sourcePath, string destinationPath, bool overwrite,
            IProgress<long>? progress = null, CancellationToken cancellationToken = default)
            => _inner.CopyFileAsync(sourcePath, destinationPath, overwrite, progress, cancellationToken);
        public Task SetModifiedAsync(string path, DateTimeOffset modified, CancellationToken cancellationToken = default)
            => _inner.SetModifiedAsync(path, modified, cancellationToken);
        public Task SetUnixModeAsync(string path, UnixFileMode mode, CancellationToken cancellationToken = default)
            => _inner.SetUnixModeAsync(path, mode, cancellationToken);
        public Task<SpaceInfo> GetSpaceAsync(string path, CancellationToken cancellationToken = default)
            => _inner.GetSpaceAsync(path, cancellationToken);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static OperationSource Source(string path)
        => new(LocalFileSystem.Instance, LocalFileSystem.Instance.GetEntryAsync(path).GetAwaiter().GetResult()!);

    private static async Task WaitForCompletionAsync(FileOperationItem item)
    {
        for (var i = 0; i < 500; i++)
        {
            if (item.State is OperationState.Completed or OperationState.Failed or OperationState.Cancelled)
                return;
            await Task.Delay(10);
        }

        Assert.Fail($"Operation did not finish: {item.State}");
    }
}
