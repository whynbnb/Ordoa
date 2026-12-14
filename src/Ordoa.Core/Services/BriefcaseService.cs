using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ordoa.Core.Abstractions;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Localization;
using Ordoa.Core.Models;
using Ordoa.Core.Util;

namespace Ordoa.Core.Services;

/// <summary>
/// Implementation of the stable v1 Ordoa Briefcase specification. The service
/// works on any pair of <see cref="IFileSystem"/> instances, so the briefcase
/// may live on a USB drive, a local disk, or a remote NAS connection.
/// </summary>
public sealed class BriefcaseService
{
    private const int CopyBufferSize = 128 * 1024;
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(120);

    public static IReadOnlyList<string> DefaultExclusions { get; } =
    [
        ".DS_Store",
        "Thumbs.db",
        "desktop.ini",
        "*.tmp",
    ];

    public static void ValidateLayout(IFileSystem workspaceFileSystem, string workspaceRoot,
        IFileSystem briefcaseFileSystem, string briefcaseRoot)
    {
        workspaceRoot = workspaceFileSystem.NormalizePath(workspaceRoot);
        briefcaseRoot = briefcaseFileSystem.NormalizePath(briefcaseRoot);
        var sameStorage = ReferenceEquals(workspaceFileSystem, briefcaseFileSystem) ||
            (string.Equals(workspaceFileSystem.Id, briefcaseFileSystem.Id, StringComparison.Ordinal) &&
             string.Equals(workspaceFileSystem.Scheme, briefcaseFileSystem.Scheme, StringComparison.Ordinal));
        if (!sameStorage)
            return;

        if (ContainsPath(workspaceFileSystem, workspaceRoot, briefcaseRoot) ||
            ContainsPath(workspaceFileSystem, briefcaseRoot, workspaceRoot))
        {
            throw new InvalidOperationException(
                L10n.T("公文包文件夹和工作文件夹不能相同或互相包含"));
        }
    }

    public async Task<BriefcaseConfig> CreateAsync(IFileSystem fileSystem, string root,
        string? name = null, IEnumerable<string>? exclusions = null,
        CancellationToken cancellationToken = default)
    {
        root = fileSystem.NormalizePath(root);
        await EnsureDirectoryExistsAsync(fileSystem, root, cancellationToken).ConfigureAwait(false);
        var configPath = ConfigPath(fileSystem, root);
        if (await TryGetEntryAsync(fileSystem, configPath, cancellationToken).ConfigureAwait(false) is not null)
            throw new InvalidOperationException(L10n.T("该文件夹已经是公文包，请使用「打开已有公文包」"));

        var config = new BriefcaseConfig
        {
            Format = BriefcaseSpec.Format,
            Version = BriefcaseSpec.Version,
            Id = Guid.NewGuid().ToString("D"),
            Name = string.IsNullOrWhiteSpace(name) ? fileSystem.GetName(root) : name.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            Exclude = exclusions is null ? [] : [.. exclusions.Where(pattern => pattern is not null)],
        };
        await WriteConfigCoreAsync(fileSystem, root, config, allowOverwrite: false, cancellationToken)
            .ConfigureAwait(false);
        return config.Clone();
    }

    public async Task<BriefcaseConfig> ReadConfigAsync(IFileSystem fileSystem, string root,
        CancellationToken cancellationToken = default)
    {
        root = fileSystem.NormalizePath(root);
        var entry = await EnsureDirectoryExistsAsync(fileSystem, root, cancellationToken).ConfigureAwait(false);
        if (!entry.IsDirectory)
            throw new InvalidOperationException(L10n.Format("不是文件夹: {0}", fileSystem.GetDisplayPath(root)));

        var configPath = ConfigPath(fileSystem, root);
        var configEntry = await TryGetEntryAsync(fileSystem, configPath, cancellationToken).ConfigureAwait(false);
        if (configEntry is null)
            throw new InvalidOperationException(
                L10n.T("该文件夹中没有 Ordoa 公文包配置（.ordoa-briefcase.json）"));
        if (configEntry.IsDirectory)
            throw new InvalidDataException(L10n.T("这不是有效的 Ordoa 公文包配置文件"));

        string json;
        try
        {
            await using var stream = await fileSystem.OpenReadAsync(configPath, cancellationToken).ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (memory.Length + read > BriefcaseSpec.MaxConfigBytes)
                    throw new InvalidDataException(L10n.T("公文包配置文件过大"));
                memory.Write(buffer, 0, read);
            }

            json = Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
            if (json.Length > 0 && json[0] == '\uFEFF')
                json = json[1..];
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidDataException(L10n.Format("无法读取公文包配置: {0}", ex.Message), ex);
        }

        BriefcaseConfig? config;
        try
        {
            config = JsonSerializer.Deserialize(json, CoreJsonContext.Default.BriefcaseConfig);
        }
        catch (JsonException)
        {
            throw new InvalidDataException(L10n.T("这不是有效的 Ordoa 公文包配置文件"));
        }

        if (config is null)
            throw new InvalidDataException(L10n.T("这不是有效的 Ordoa 公文包配置文件"));
        BriefcaseConfig.Validate(config);
        return config;
    }

    public async Task WriteConfigAsync(IFileSystem fileSystem, string root, BriefcaseConfig config,
        CancellationToken cancellationToken = default)
    {
        root = fileSystem.NormalizePath(root);
        await EnsureDirectoryExistsAsync(fileSystem, root, cancellationToken).ConfigureAwait(false);
        BriefcaseConfig.Validate(config);
        await WriteConfigCoreAsync(fileSystem, root, config, allowOverwrite: true, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<BriefcasePlan> PlanAsync(
        IFileSystem workspaceFileSystem, string workspaceRoot,
        IFileSystem briefcaseFileSystem, string briefcaseRoot,
        IReadOnlyDictionary<string, string>? baseline,
        BriefcaseConflictPolicy conflictPolicy = BriefcaseConflictPolicy.KeepBoth,
        string deviceShortId = "ordoa",
        IProgress<BriefcaseProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        workspaceRoot = workspaceFileSystem.NormalizePath(workspaceRoot);
        briefcaseRoot = briefcaseFileSystem.NormalizePath(briefcaseRoot);
        ValidateLayout(workspaceFileSystem, workspaceRoot, briefcaseFileSystem, briefcaseRoot);

        var config = await ReadConfigAsync(briefcaseFileSystem, briefcaseRoot, cancellationToken).ConfigureAwait(false);
        var exclusions = new BriefcaseExclusions(config.Exclude);
        var baselineFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in baseline ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value))
                baselineFiles[pair.Key] = pair.Value;
        }

        var workspaceFiles = await ScanAsync(workspaceFileSystem, workspaceRoot, exclusions,
            BriefcaseProgressStage.ScanningWorkspace, progress, cancellationToken).ConfigureAwait(false);
        var briefcaseFiles = await ScanAsync(briefcaseFileSystem, briefcaseRoot, exclusions,
            BriefcaseProgressStage.ScanningBriefcase, progress, cancellationToken).ConfigureAwait(false);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        keys.UnionWith(workspaceFiles.Keys);
        keys.UnionWith(briefcaseFiles.Keys);
        keys.UnionWith(baselineFiles.Keys);

        if (!workspaceFileSystem.IsCaseSensitive || !briefcaseFileSystem.IsCaseSensitive)
        {
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in keys)
            {
                if (seen.TryGetValue(key, out var previous) && !string.Equals(previous, key, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(L10n.Format(
                        "存在仅大小写不同的路径，目标文件系统无法区分: {0} / {1}", previous, key));
                }
                seen[key] = key;
            }
        }

        EnsureNoFileDirectoryCollisions(workspaceFiles.Keys.Concat(briefcaseFiles.Keys));

        var changes = new List<BriefcaseChange>();
        var reconciledFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        var reconciledDeletions = new List<string>();
        var usedPaths = new HashSet<string>(keys, StringComparer.Ordinal);
        var now = DateTimeOffset.UtcNow;

        foreach (var key in keys.OrderBy(value => value, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            workspaceFiles.TryGetValue(key, out var localInfo);
            briefcaseFiles.TryGetValue(key, out var briefcaseInfo);
            var localHash = localInfo?.Hash;
            var briefcaseHash = briefcaseInfo?.Hash;
            baselineFiles.TryGetValue(key, out var baselineHash);

            if (HashEquals(localHash, briefcaseHash))
            {
                if (localHash is null)
                    reconciledDeletions.Add(key);
                else
                    reconciledFiles[key] = localHash;
                continue;
            }

            if (HashEquals(localHash, baselineHash))
            {
                if (briefcaseHash is null)
                {
                    changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.DeleteLocal,
                        localHash, null));
                }
                else
                {
                    changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.DownloadBriefcase,
                        localHash, briefcaseHash));
                }
                continue;
            }

            if (HashEquals(briefcaseHash, baselineHash))
            {
                if (localHash is null)
                {
                    changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.DeleteBriefcase,
                        null, briefcaseHash));
                }
                else
                {
                    changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.UploadLocal,
                        localHash, briefcaseHash));
                }
                continue;
            }

            // Both sides changed relative to the last synced baseline.
            if (localHash is null)
            {
                // The local side deleted the file while the briefcase kept editing it:
                // a modification wins over a deletion.
                changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.DownloadBriefcase,
                    null, briefcaseHash));
                continue;
            }

            if (briefcaseHash is null)
            {
                // The briefcase deleted the file while the local side kept editing it.
                changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.UploadLocal,
                    localHash, null));
                continue;
            }

            switch (conflictPolicy)
            {
                case BriefcaseConflictPolicy.PreferLocal:
                    changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.ConflictUseLocal,
                        localHash, briefcaseHash));
                    break;
                case BriefcaseConflictPolicy.PreferBriefcase:
                    changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.ConflictUseBriefcase,
                        localHash, briefcaseHash));
                    break;
                default:
                    var conflictPath = AllocateConflictPath(key, deviceShortId, now, usedPaths);
                    usedPaths.Add(conflictPath);
                    changes.Add(new BriefcaseChange(key, BriefcaseChangeKind.ConflictKeepBoth,
                        localHash, briefcaseHash, conflictPath));
                    break;
            }
        }

        progress?.Report(new BriefcaseProgress(BriefcaseProgressStage.ScanningBriefcase,
            briefcaseFiles.Count, briefcaseFiles.Values.Sum(file => file.Size), string.Empty));
        return new BriefcasePlan
        {
            Config = config,
            Changes = changes,
            ReconciledFiles = reconciledFiles,
            ReconciledDeletions = reconciledDeletions,
        };
    }

    public async Task<BriefcaseApplyResult> ApplyAsync(
        IFileSystem workspaceFileSystem, string workspaceRoot,
        IFileSystem briefcaseFileSystem, string briefcaseRoot,
        BriefcasePlan plan,
        IReadOnlyDictionary<string, string>? baseline,
        IProgress<BriefcaseProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        workspaceRoot = workspaceFileSystem.NormalizePath(workspaceRoot);
        briefcaseRoot = briefcaseFileSystem.NormalizePath(briefcaseRoot);
        ValidateLayout(workspaceFileSystem, workspaceRoot, briefcaseFileSystem, briefcaseRoot);

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in baseline ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value))
                files[pair.Key] = pair.Value;
        }

        foreach (var pair in plan.ReconciledFiles)
            files[pair.Key] = pair.Value;
        foreach (var key in plan.ReconciledDeletions)
            files.Remove(key);

        var errors = new List<BriefcaseError>();
        var succeeded = 0;
        for (var i = 0; i < plan.Changes.Count; i++)
        {
            var change = plan.Changes[i];
            if (cancellationToken.IsCancellationRequested)
            {
                errors.Add(new BriefcaseError(change.RelativePath, L10n.T("已取消")));
                break;
            }

            progress?.Report(new BriefcaseProgress(BriefcaseProgressStage.Applying, i,
                0, change.RelativePath));
            try
            {
                await ApplyChangeAsync(workspaceFileSystem, workspaceRoot, briefcaseFileSystem, briefcaseRoot,
                    change, cancellationToken).ConfigureAwait(false);
                UpdateBaseline(files, change);
                succeeded++;
            }
            catch (OperationCanceledException)
            {
                errors.Add(new BriefcaseError(change.RelativePath, L10n.T("已取消")));
                break;
            }
            catch (Exception ex)
            {
                Log.Warn($"公文包同步失败: {change.RelativePath} - {ex.Message}");
                errors.Add(new BriefcaseError(change.RelativePath, ex.Message));
            }
        }

        progress?.Report(new BriefcaseProgress(BriefcaseProgressStage.Applying,
            plan.Changes.Count, 0, string.Empty));
        return new BriefcaseApplyResult
        {
            Files = files,
            Succeeded = succeeded,
            Failed = plan.Changes.Count - succeeded,
            Errors = errors,
        };
    }

    private static void UpdateBaseline(Dictionary<string, string> files, BriefcaseChange change)
    {
        switch (change.Kind)
        {
            case BriefcaseChangeKind.UploadLocal:
            case BriefcaseChangeKind.ConflictUseLocal:
                if (change.LocalHash is not null)
                    files[change.RelativePath] = change.LocalHash;
                break;
            case BriefcaseChangeKind.DownloadBriefcase:
            case BriefcaseChangeKind.ConflictUseBriefcase:
                if (change.BriefcaseHash is not null)
                    files[change.RelativePath] = change.BriefcaseHash;
                break;
            case BriefcaseChangeKind.DeleteLocal:
            case BriefcaseChangeKind.DeleteBriefcase:
                files.Remove(change.RelativePath);
                break;
            case BriefcaseChangeKind.ConflictKeepBoth:
                if (change.BriefcaseHash is not null)
                    files[change.RelativePath] = change.BriefcaseHash;
                if (change.ConflictPath is not null && change.LocalHash is not null)
                    files[change.ConflictPath] = change.LocalHash;
                break;
        }
    }

    private static async Task ApplyChangeAsync(
        IFileSystem workspaceFileSystem, string workspaceRoot,
        IFileSystem briefcaseFileSystem, string briefcaseRoot,
        BriefcaseChange change, CancellationToken cancellationToken)
    {
        var localPath = CombineRelative(workspaceFileSystem, workspaceRoot, change.RelativePath);
        var briefcasePath = CombineRelative(briefcaseFileSystem, briefcaseRoot, change.RelativePath);

        switch (change.Kind)
        {
            case BriefcaseChangeKind.UploadLocal:
                await UploadAsync(workspaceFileSystem, localPath,
                    briefcaseFileSystem, briefcaseRoot, change.RelativePath,
                    change.LocalHash!, change.BriefcaseHash,
                    cancellationToken).ConfigureAwait(false);
                break;

            case BriefcaseChangeKind.DownloadBriefcase:
                await DownloadAsync(briefcaseFileSystem, briefcasePath,
                    workspaceFileSystem, workspaceRoot, change.RelativePath,
                    change.BriefcaseHash!, change.LocalHash,
                    cancellationToken).ConfigureAwait(false);
                break;

            case BriefcaseChangeKind.DeleteLocal:
                await DeleteFileAsync(workspaceFileSystem, localPath, change.LocalHash!,
                    cancellationToken).ConfigureAwait(false);
                break;

            case BriefcaseChangeKind.DeleteBriefcase:
                await DeleteFileAsync(briefcaseFileSystem, briefcasePath, change.BriefcaseHash!,
                    cancellationToken).ConfigureAwait(false);
                break;

            case BriefcaseChangeKind.ConflictKeepBoth:
                await ApplyKeepBothConflictAsync(workspaceFileSystem, workspaceRoot, localPath,
                    briefcaseFileSystem, briefcaseRoot, briefcasePath,
                    change, cancellationToken).ConfigureAwait(false);
                break;

            case BriefcaseChangeKind.ConflictUseLocal:
                await UploadAsync(workspaceFileSystem, localPath,
                    briefcaseFileSystem, briefcaseRoot, change.RelativePath,
                    change.LocalHash!, change.BriefcaseHash,
                    cancellationToken).ConfigureAwait(false);
                break;

            case BriefcaseChangeKind.ConflictUseBriefcase:
                await DownloadAsync(briefcaseFileSystem, briefcasePath,
                    workspaceFileSystem, workspaceRoot, change.RelativePath,
                    change.BriefcaseHash!, change.LocalHash,
                    cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private static async Task UploadAsync(
        IFileSystem workspaceFileSystem, string localPath,
        IFileSystem briefcaseFileSystem, string briefcaseRoot, string relativePath,
        string expectedLocalHash, string? expectedBriefcaseHash,
        CancellationToken cancellationToken)
    {
        await VerifyExpectedAsync(workspaceFileSystem, localPath, expectedLocalHash, cancellationToken)
            .ConfigureAwait(false);
        await EnsureParentDirectoryAsync(briefcaseFileSystem, briefcaseRoot, relativePath, cancellationToken)
            .ConfigureAwait(false);
        var briefcasePath = CombineRelative(briefcaseFileSystem, briefcaseRoot, relativePath);
        await VerifyExpectedAsync(briefcaseFileSystem, briefcasePath, expectedBriefcaseHash, cancellationToken)
            .ConfigureAwait(false);
        await CopyAtomicAsync(workspaceFileSystem, localPath,
            briefcaseFileSystem, briefcaseRoot, relativePath,
            expectedLocalHash, allowOverwrite: expectedBriefcaseHash is not null,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task DownloadAsync(
        IFileSystem briefcaseFileSystem, string briefcasePath,
        IFileSystem workspaceFileSystem, string workspaceRoot, string relativePath,
        string expectedBriefcaseHash, string? expectedLocalHash,
        CancellationToken cancellationToken)
    {
        await VerifyExpectedAsync(briefcaseFileSystem, briefcasePath, expectedBriefcaseHash, cancellationToken)
            .ConfigureAwait(false);
        await EnsureParentDirectoryAsync(workspaceFileSystem, workspaceRoot, relativePath, cancellationToken)
            .ConfigureAwait(false);
        var localPath = CombineRelative(workspaceFileSystem, workspaceRoot, relativePath);
        await VerifyExpectedAsync(workspaceFileSystem, localPath, expectedLocalHash, cancellationToken)
            .ConfigureAwait(false);
        await CopyAtomicAsync(briefcaseFileSystem, briefcasePath,
            workspaceFileSystem, workspaceRoot, relativePath,
            expectedBriefcaseHash, allowOverwrite: expectedLocalHash is not null,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task DeleteFileAsync(IFileSystem fileSystem, string path,
        string expectedHash, CancellationToken cancellationToken)
    {
        await VerifyExpectedAsync(fileSystem, path, expectedHash, cancellationToken).ConfigureAwait(false);
        await fileSystem.DeleteAsync(path, recursive: false, cancellationToken).ConfigureAwait(false);
    }

    private static async Task ApplyKeepBothConflictAsync(
        IFileSystem workspaceFileSystem, string workspaceRoot, string localPath,
        IFileSystem briefcaseFileSystem, string briefcaseRoot, string briefcasePath,
        BriefcaseChange change, CancellationToken cancellationToken)
    {
        var conflictRelative = change.ConflictPath
            ?? throw new InvalidOperationException(L10n.T("冲突操作缺少冲突文件名"));
        var localConflictPath = CombineRelative(workspaceFileSystem, workspaceRoot, conflictRelative);
        var briefcaseConflictPath = CombineRelative(briefcaseFileSystem, briefcaseRoot, conflictRelative);
        var localHash = change.LocalHash!;
        var briefcaseHash = change.BriefcaseHash!;

        await VerifyExpectedAsync(workspaceFileSystem, localPath, localHash, cancellationToken)
            .ConfigureAwait(false);
        await VerifyExpectedAsync(briefcaseFileSystem, briefcasePath, briefcaseHash, cancellationToken)
            .ConfigureAwait(false);
        await VerifyExpectedAsync(workspaceFileSystem, localConflictPath, null, cancellationToken)
            .ConfigureAwait(false);
        await VerifyExpectedAsync(briefcaseFileSystem, briefcaseConflictPath, null, cancellationToken)
            .ConfigureAwait(false);

        var createdLocalConflict = false;
        var createdBriefcaseConflict = false;
        try
        {
            await CopyAtomicAsync(workspaceFileSystem, localPath,
                workspaceFileSystem, workspaceRoot, conflictRelative,
                localHash, allowOverwrite: false, cancellationToken).ConfigureAwait(false);
            createdLocalConflict = true;

            await CopyAtomicAsync(workspaceFileSystem, localConflictPath,
                briefcaseFileSystem, briefcaseRoot, conflictRelative,
                localHash, allowOverwrite: false, cancellationToken).ConfigureAwait(false);
            createdBriefcaseConflict = true;

            await VerifyExpectedAsync(workspaceFileSystem, localPath, localHash, cancellationToken)
                .ConfigureAwait(false);
            await VerifyExpectedAsync(briefcaseFileSystem, briefcasePath, briefcaseHash, cancellationToken)
                .ConfigureAwait(false);
            await CopyAtomicAsync(briefcaseFileSystem, briefcasePath,
                workspaceFileSystem, workspaceRoot, change.RelativePath,
                briefcaseHash, allowOverwrite: true, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (createdBriefcaseConflict)
            {
                try { await briefcaseFileSystem.DeleteAsync(briefcaseConflictPath, false, CancellationToken.None).ConfigureAwait(false); }
                catch { /* best effort cleanup */ }
            }
            if (createdLocalConflict)
            {
                try { await workspaceFileSystem.DeleteAsync(localConflictPath, false, CancellationToken.None).ConfigureAwait(false); }
                catch { /* best effort cleanup */ }
            }
            throw;
        }
    }

    private static async Task VerifyExpectedAsync(IFileSystem fileSystem, string path,
        string? expectedHash, CancellationToken cancellationToken)
    {
        var actual = await HashFileOrNullAsync(fileSystem, path, cancellationToken).ConfigureAwait(false);
        if (expectedHash is null)
        {
            if (actual is not null)
                throw new IOException(L10n.Format("目标文件在同步前被创建: {0}", fileSystem.GetDisplayPath(path)));
            return;
        }

        if (actual is null)
            throw new IOException(L10n.Format("文件在同步前已被删除: {0}", fileSystem.GetDisplayPath(path)));
        if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException(L10n.Format("文件在扫描后已发生变化: {0}", fileSystem.GetDisplayPath(path)));
    }

    private static async Task<string?> HashFileOrNullAsync(IFileSystem fileSystem, string path,
        CancellationToken cancellationToken)
    {
        var entry = await TryGetEntryAsync(fileSystem, path, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return null;
        if (entry.IsDirectory)
            throw new IOException(L10n.Format("路径在扫描后变为文件夹: {0}", fileSystem.GetDisplayPath(path)));
        if (entry.Kind != EntryKind.File)
            throw new IOException(L10n.Format("不是普通文件: {0}", fileSystem.GetDisplayPath(path)));

        await using var stream = await fileSystem.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        return await HashStreamAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    private static async Task CopyAtomicAsync(
        IFileSystem sourceFileSystem, string sourcePath,
        IFileSystem destinationFileSystem, string destinationRoot, string destinationRelative,
        string expectedSourceHash, bool allowOverwrite,
        CancellationToken cancellationToken)
    {
        var destinationPath = CombineRelative(destinationFileSystem, destinationRoot, destinationRelative);
        await EnsureParentDirectoryAsync(destinationFileSystem, destinationRoot, destinationRelative, cancellationToken)
            .ConfigureAwait(false);
        var parent = destinationFileSystem.GetParent(destinationPath);
        var tempPath = destinationFileSystem.Combine(parent,
            BriefcaseSpec.TempFilePrefix + Guid.NewGuid().ToString("N"));

        DateTimeOffset? modified = null;
        try
        {
            modified = (await TryGetEntryAsync(sourceFileSystem, sourcePath, cancellationToken).ConfigureAwait(false))?.Modified;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The copy itself will report a more useful error if the source is gone.
        }

        var moved = false;
        try
        {
            await using (var source = await sourceFileSystem.OpenReadAsync(sourcePath, cancellationToken).ConfigureAwait(false))
            await using (var destination = await destinationFileSystem.OpenWriteAsync(tempPath, overwrite: false,
                             expectedLength: null, cancellationToken).ConfigureAwait(false))
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[CopyBufferSize];
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
                var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actual, expectedSourceHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException(L10n.Format(
                        "源文件在扫描后已发生变化: {0}", sourceFileSystem.GetDisplayPath(sourcePath)));
                }
            }

            await ReplacePathAsync(destinationFileSystem, tempPath, destinationPath, allowOverwrite, cancellationToken)
                .ConfigureAwait(false);
            moved = true;

            if (modified is { } stamp &&
                destinationFileSystem.Capabilities.Has(FileSystemCapabilities.SetModifiedTime))
            {
                try
                {
                    await destinationFileSystem.SetModifiedAsync(destinationPath, stamp, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // Timestamp preservation is best effort; content hashes drive synchronization.
                }
            }
        }
        finally
        {
            if (!moved)
            {
                try
                {
                    if (await TryGetEntryAsync(destinationFileSystem, tempPath, CancellationToken.None).ConfigureAwait(false) is not null)
                        await destinationFileSystem.DeleteAsync(tempPath, false, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // Best effort cleanup of a partial temporary file.
                }
            }
        }
    }

    private static async Task ReplacePathAsync(IFileSystem fileSystem, string tempPath,
        string destinationPath, bool allowOverwrite, CancellationToken cancellationToken)
    {
        if (!allowOverwrite && await TryGetEntryAsync(fileSystem, destinationPath, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new IOException(L10n.Format(
                "目标文件在同步前被创建: {0}", fileSystem.GetDisplayPath(destinationPath)));
        }

        try
        {
            await fileSystem.MoveAsync(tempPath, destinationPath, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (Exception ex) when (allowOverwrite && ex is not OperationCanceledException)
        {
            if (fileSystem.IsLocal)
            {
                try
                {
                    File.Move(tempPath, destinationPath, overwrite: true);
                    return;
                }
                catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
                {
                    // Fall through to the safe backup/restore path below.
                }
            }

            if (await TryGetEntryAsync(fileSystem, tempPath, cancellationToken).ConfigureAwait(false) is null ||
                await TryGetEntryAsync(fileSystem, destinationPath, cancellationToken).ConfigureAwait(false) is null)
            {
                throw;
            }

            // Never delete the existing destination before the replacement is
            // known to succeed. Move it aside first and restore it on failure.
            var parent = fileSystem.GetParent(destinationPath);
            var backupPath = fileSystem.Combine(parent,
                BriefcaseSpec.TempFilePrefix + "bak-" + Guid.NewGuid().ToString("N"));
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
                catch (Exception restoreError)
                {
                    Log.Warn($"恢复公文包备份文件失败: {destinationPath}", restoreError);
                }
                throw;
            }

            try
            {
                await fileSystem.DeleteAsync(backupPath, recursive: false, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception cleanupError)
            {
                Log.Warn($"清理公文包备份文件失败: {backupPath}", cleanupError);
            }
        }
    }

    private static async Task<Dictionary<string, BriefcaseFileInfo>> ScanAsync(
        IFileSystem fileSystem, string root, BriefcaseExclusions exclusions,
        BriefcaseProgressStage stage, IProgress<BriefcaseProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, BriefcaseFileInfo>(StringComparer.Ordinal);
        var stack = new Stack<(string Path, string Prefix)>();
        stack.Push((root, string.Empty));
        var scannedFiles = 0;
        long scannedBytes = 0;
        var lastReport = DateTime.MinValue;

        void Report(string currentPath, bool force = false)
        {
            if (progress is null)
                return;
            var now = DateTime.UtcNow;
            if (!force && (now - lastReport) < ProgressInterval)
                return;
            lastReport = now;
            progress.Report(new BriefcaseProgress(stage, scannedFiles, scannedBytes, currentPath));
        }

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (directory, prefix) = stack.Pop();
            var children = fileSystem is LocalFileSystem local
                ? await local.ListStrictAsync(directory, cancellationToken).ConfigureAwait(false)
                : await fileSystem.ListAsync(directory, cancellationToken).ConfigureAwait(false);
            foreach (var child in children.OrderBy(entry => entry.Name, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = prefix.Length == 0 ? child.Name : prefix + "/" + child.Name;
                if (BriefcaseExclusions.IsReservedRelativePath(relative))
                    continue;
                if (child.IsSymlink)
                    continue;

                if (child.IsDirectory)
                {
                    if (exclusions.IsExcluded(relative, isDirectory: true))
                        continue;
                    stack.Push((child.Path, relative));
                    continue;
                }

                if (child.Kind != EntryKind.File)
                    continue;
                if (exclusions.IsExcluded(relative, isDirectory: false))
                    continue;

                if (result.Count >= BriefcaseSpec.MaxFiles)
                {
                    throw new InvalidOperationException(L10n.Format(
                        "文件数量超过上限 {0}，请添加排除规则后再试", BriefcaseSpec.MaxFiles));
                }

                string hash;
                try
                {
                    await using var stream = await fileSystem.OpenReadAsync(child.Path, cancellationToken).ConfigureAwait(false);
                    hash = await HashStreamAsync(stream, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new IOException(L10n.Format(
                        "无法读取文件 {0}: {1}", fileSystem.GetDisplayPath(child.Path), ex.Message), ex);
                }

                result[relative] = new BriefcaseFileInfo(relative, hash, child.Size, child.Modified);
                scannedFiles++;
                scannedBytes += Math.Max(0, child.Size);
                Report(relative);
            }
        }

        Report(string.Empty, force: true);
        return result;
    }

    private static async Task<string> HashStreamAsync(Stream stream, CancellationToken cancellationToken)
    {
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task EnsureParentDirectoryAsync(IFileSystem fileSystem, string root,
        string relativePath, CancellationToken cancellationToken)
    {
        var parts = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1)
            return;

        var current = root;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            current = fileSystem.Combine(current, parts[i]);
            var entry = await TryGetEntryAsync(fileSystem, current, cancellationToken).ConfigureAwait(false);
            if (entry is not null)
            {
                if (!entry.IsDirectory)
                {
                    throw new IOException(L10n.Format(
                        "路径冲突：{0} 不是文件夹", fileSystem.GetDisplayPath(current)));
                }
                continue;
            }

            try
            {
                await fileSystem.CreateDirectoryAsync(current, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (await TryGetEntryAsync(fileSystem, current, cancellationToken).ConfigureAwait(false) is not { IsDirectory: true })
                    throw;
            }
        }
    }

    private static string CombineRelative(IFileSystem fileSystem, string root, string relativePath)
    {
        var current = root;
        foreach (var segment in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or "..")
                throw new InvalidOperationException(L10n.T("公文包路径无效"));
            current = fileSystem.Combine(current, segment);
        }
        return current;
    }

    private static async Task<FileEntry> EnsureDirectoryExistsAsync(IFileSystem fileSystem, string path,
        CancellationToken cancellationToken)
    {
        var entry = await TryGetEntryAsync(fileSystem, path, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            throw new InvalidOperationException(L10n.Format("文件夹不存在: {0}", fileSystem.GetDisplayPath(path)));
        if (!entry.IsDirectory)
            throw new InvalidOperationException(L10n.Format("不是文件夹: {0}", fileSystem.GetDisplayPath(path)));
        return entry;
    }

    private static async Task<FileEntry?> TryGetEntryAsync(IFileSystem fileSystem, string path,
        CancellationToken cancellationToken)
    {
        try
        {
            return await fileSystem.GetEntryAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string ConfigPath(IFileSystem fileSystem, string root)
        => fileSystem.Combine(root, BriefcaseSpec.ConfigFileName);

    private static async Task WriteConfigCoreAsync(IFileSystem fileSystem, string root, BriefcaseConfig config,
        bool allowOverwrite, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(config, CoreJsonContext.Default.BriefcaseConfig) + "\n";
        var bytes = new UTF8Encoding(false).GetBytes(json);
        var configPath = ConfigPath(fileSystem, root);
        var tempPath = fileSystem.Combine(root,
            BriefcaseSpec.TempFilePrefix + Guid.NewGuid().ToString("N"));
        var moved = false;
        try
        {
            await using (var stream = await fileSystem.OpenWriteAsync(tempPath, overwrite: false,
                             expectedLength: bytes.Length, cancellationToken).ConfigureAwait(false))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            await ReplacePathAsync(fileSystem, tempPath, configPath, allowOverwrite, cancellationToken)
                .ConfigureAwait(false);
            moved = true;
            TryMarkHidden(fileSystem, configPath);
        }
        finally
        {
            if (!moved)
            {
                try
                {
                    if (await TryGetEntryAsync(fileSystem, tempPath, CancellationToken.None).ConfigureAwait(false) is not null)
                        await fileSystem.DeleteAsync(tempPath, false, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // Best effort cleanup.
                }
            }
        }
    }

    private static void TryMarkHidden(IFileSystem fileSystem, string path)
    {
        if (!OperatingSystem.IsWindows() || !fileSystem.IsLocal)
            return;
        try
        {
            var attributes = File.GetAttributes(path);
            File.SetAttributes(path, attributes | FileAttributes.Hidden);
        }
        catch
        {
            // The dot-prefixed name remains the portable hidden marker.
        }
    }

    private static void EnsureNoFileDirectoryCollisions(IEnumerable<string> paths)
    {
        var set = new HashSet<string>(paths, StringComparer.Ordinal);
        foreach (var path in set)
        {
            var index = path.IndexOf('/');
            while (index >= 0)
            {
                var ancestor = path[..index];
                if (set.Contains(ancestor))
                {
                    throw new InvalidOperationException(L10n.Format(
                        "路径冲突：{0} 同时被当作文件和文件夹", ancestor));
                }
                index = path.IndexOf('/', index + 1);
            }
        }
    }

    private static string AllocateConflictPath(string relativePath, string deviceShortId,
        DateTimeOffset now, HashSet<string> usedPaths)
    {
        var slash = relativePath.LastIndexOf('/');
        var directory = slash >= 0 ? relativePath[..slash] : string.Empty;
        var name = slash >= 0 ? relativePath[(slash + 1)..] : relativePath;
        var dot = name.LastIndexOf('.');
        var hasExtension = dot > 0 && dot < name.Length - 1;
        var stem = hasExtension ? name[..dot] : name;
        var extension = hasExtension ? name[dot..] : string.Empty;
        var shortId = NormalizeShortId(deviceShortId);
        var stamp = now.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        for (var attempt = 1; attempt < 10_000; attempt++)
        {
            var counter = attempt == 1 ? string.Empty : "-" + attempt.ToString(CultureInfo.InvariantCulture);
            var suffix = $" (ordoa-conflict-{shortId}-{stamp}{counter})";
            var candidate = (directory.Length > 0 ? directory + "/" : string.Empty) + stem + suffix + extension;
            if (IsPathFree(candidate, usedPaths))
                return candidate;
        }

        throw new InvalidOperationException(L10n.T("无法为冲突文件生成唯一名称"));
    }

    private static bool IsPathFree(string candidate, HashSet<string> usedPaths)
    {
        if (usedPaths.Contains(candidate))
            return false;
        var index = candidate.IndexOf('/');
        while (index >= 0)
        {
            if (usedPaths.Contains(candidate[..index]))
                return false;
            index = candidate.IndexOf('/', index + 1);
        }
        var prefix = candidate + "/";
        foreach (var path in usedPaths)
        {
            if (path.StartsWith(prefix, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static string NormalizeShortId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "ordoa";
        var builder = new StringBuilder(8);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (ch is >= '0' and <= '9' or >= 'a' and <= 'z')
                builder.Append(ch);
            else if (ch is '-' or '_' or ' ')
                continue;
            if (builder.Length == 8)
                break;
        }
        return builder.Length > 0 ? builder.ToString() : "ordoa";
    }

    private static bool HashEquals(string? left, string? right)
    {
        if (left is null || right is null)
            return left is null && right is null;
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsPath(IFileSystem fileSystem, string parent, string child)
    {
        parent = fileSystem.NormalizePath(parent);
        child = fileSystem.NormalizePath(child);
        var comparison = fileSystem.IsCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (string.Equals(parent, child, comparison))
            return true;

        var separator = fileSystem.IsLocal
            ? Path.DirectorySeparatorChar
            : '/';
        var prefix = parent.EndsWith(separator) ? parent : parent + separator;
        return child.StartsWith(prefix, comparison);
    }
}
