using Ordoa.Core.Abstractions;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Models;
using Ordoa.Core.Services;

namespace Ordoa.Core.Tests;

public sealed class CopyIgnoreRulesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "ordoa-ignore-" + Guid.NewGuid().ToString("N"));

    public CopyIgnoreRulesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
    }

    [Fact]
    public void DefaultSettingsFollowPlatformAndIncludeMacMetadata()
    {
        var settings = new AppSettings();

        Assert.Equal(OperatingSystem.IsMacOS(), settings.CopyIgnoreOnOtherFileSystems);
        Assert.Contains(".DS_Store", settings.CopyIgnorePatterns);
        Assert.Contains("._*", settings.CopyIgnorePatterns);
    }

    [Fact]
    public async Task CrossFileSystemCopySkipsMatchingFilesAndDirectories()
    {
        var source = Path.Combine(_root, "source", "bundle");
        Directory.CreateDirectory(Path.Combine(source, "cache"));
        await File.WriteAllTextAsync(Path.Combine(source, "keep.txt"), "keep");
        await File.WriteAllTextAsync(Path.Combine(source, ".DS_Store"), "meta");
        await File.WriteAllTextAsync(Path.Combine(source, "._resource"), "meta");
        await File.WriteAllTextAsync(Path.Combine(source, "skip.tmp"), "tmp");
        await File.WriteAllTextAsync(Path.Combine(source, "cache", "item.txt"), "cached");

        var settings = new SettingsService();
        settings.Current.CopyIgnoreOnOtherFileSystems = true;
        settings.Current.CopyIgnorePatterns = [".DS_Store", "._*", "*.tmp", "cache/"];
        using var service = new FileOperationService(new TrashService(), settings: settings);
        var destinationRoot = Path.Combine(_root, "destination");
        var operation = service.Copy([Source(source)], new OtherFileSystem(), destinationRoot, move: false);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        Assert.Equal(0, operation.FailureCount);
        var destination = Path.Combine(destinationRoot, "bundle");
        Assert.True(File.Exists(Path.Combine(destination, "keep.txt")));
        Assert.False(File.Exists(Path.Combine(destination, ".DS_Store")));
        Assert.False(File.Exists(Path.Combine(destination, "._resource")));
        Assert.False(File.Exists(Path.Combine(destination, "skip.tmp")));
        Assert.False(Directory.Exists(Path.Combine(destination, "cache")));
    }

    [Fact]
    public async Task SameFileSystemCopyKeepsIgnoredNames()
    {
        var source = Path.Combine(_root, "source", "bundle");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "keep.txt"), "keep");
        await File.WriteAllTextAsync(Path.Combine(source, ".DS_Store"), "meta");

        var settings = new SettingsService();
        settings.Current.CopyIgnoreOnOtherFileSystems = true;
        settings.Current.CopyIgnorePatterns = [".DS_Store"];
        using var service = new FileOperationService(new TrashService(), settings: settings);
        var destinationRoot = Path.Combine(_root, "destination");
        var operation = service.Copy([Source(source)], LocalFileSystem.Instance, destinationRoot, move: false);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        var destination = Path.Combine(destinationRoot, "bundle");
        Assert.True(File.Exists(Path.Combine(destination, "keep.txt")));
        Assert.True(File.Exists(Path.Combine(destination, ".DS_Store")));
    }

    [Fact]
    public async Task DisabledIgnoreSettingCopiesIgnoredNames()
    {
        var sourceDirectory = Path.Combine(_root, "source");
        Directory.CreateDirectory(sourceDirectory);
        var sourcePath = Path.Combine(sourceDirectory, ".DS_Store");
        await File.WriteAllTextAsync(sourcePath, "meta");

        var settings = new SettingsService();
        settings.Current.CopyIgnoreOnOtherFileSystems = false;
        settings.Current.CopyIgnorePatterns = [".DS_Store"];
        using var service = new FileOperationService(new TrashService(), settings: settings);
        var destinationRoot = Path.Combine(_root, "destination");
        var operation = service.Copy([Source(sourcePath)], new OtherFileSystem(), destinationRoot, move: false);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        Assert.True(File.Exists(Path.Combine(destinationRoot, ".DS_Store")));
    }

    [Fact]
    public async Task CustomRuleSkipsSelectedTopLevelFile()
    {
        var sourceDirectory = Path.Combine(_root, "source");
        Directory.CreateDirectory(sourceDirectory);
        var sourcePath = Path.Combine(sourceDirectory, "notes.tmp");
        await File.WriteAllTextAsync(sourcePath, "temporary");

        var settings = new SettingsService();
        settings.Current.CopyIgnoreOnOtherFileSystems = true;
        settings.Current.CopyIgnorePatterns = ["*.tmp"];
        using var service = new FileOperationService(new TrashService(), settings: settings);
        var destinationRoot = Path.Combine(_root, "destination");
        var operation = service.Copy([Source(sourcePath)], new OtherFileSystem(), destinationRoot, move: false);

        await WaitForCompletionAsync(operation);

        Assert.Equal(OperationState.Completed, operation.State);
        Assert.False(File.Exists(Path.Combine(destinationRoot, "notes.tmp")));
    }

    private static OperationSource Source(string path)
        => new(LocalFileSystem.Instance,
            LocalFileSystem.Instance.GetEntryAsync(path).GetAwaiter().GetResult()!);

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

    /// <summary>Delegates local storage while presenting a different filesystem provider.</summary>
    private sealed class OtherFileSystem : IFileSystem
    {
        private readonly LocalFileSystem _inner = LocalFileSystem.Instance;

        public string Id => "other-filesystem";
        public string Scheme => "other";
        public string DisplayName => "Other";
        public bool IsLocal => false;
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
            => _inner.OpenWriteAsync(path, overwrite, expectedLength, cancellationToken);
        public Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
            => _inner.CreateDirectoryAsync(path, cancellationToken);
        public Task DeleteAsync(string path, bool recursive, CancellationToken cancellationToken = default)
            => _inner.DeleteAsync(path, recursive, cancellationToken);
        public Task MoveAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
            => _inner.MoveAsync(sourcePath, destinationPath, cancellationToken);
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
}
