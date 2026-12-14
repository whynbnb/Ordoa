using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ordoa.Core.Localization;
using Ordoa.Core.Models;
using Ordoa.Core.Util;

namespace Ordoa.Core.Services;

/// <summary>
/// macOS trash support. Since macOS Catalina the user's ~/.Trash is protected
/// by TCC: a plain process cannot enumerate it, and even reading individual
/// items fails until the app is granted Full Disk Access. The system's own
/// <c>/usr/bin/trash</c> helper (macOS 15+) uses NSFileManager, so moving items
/// to the trash keeps working without that permission. When the directory
/// cannot be read we ask Finder for the listing and for move/empty operations,
/// which only needs the one-time Automation consent.
/// </summary>
public sealed partial class TrashService
{
    private const string MacTrashTool = "/usr/bin/trash";
    private const string MacOsascript = "/usr/bin/osascript";

    /// <summary>
    /// Requests the macOS Automation consent needed to let Ordoa ask Finder for
    /// Trash contents. Passing the request through Finder itself (rather than
    /// System Settings) is the only public way to obtain this permission; the
    /// system shows its own one-time consent dialog. Full Disk Access has no
    /// equivalent API and can only be granted manually in System Settings.
    /// </summary>
    public async Task<bool> RequestFinderAutomationAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS())
            return false;

        try
        {
            await RunMacScriptAsync("tell application \"Finder\" to get name", cancellationToken,
                retryWhenFinderBusy: true).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private async Task<IReadOnlyList<TrashEntry>> GetMacEntriesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var entries = await Task.Run(() => ReadMacEntriesDirectly(cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            PruneMacInfoFiles(entries);
            return entries.OrderByDescending(entry => entry.DeletedAt).ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Full Disk Access has not been granted. Finder is allowed to read
            // the trash and can provide the same information over AppleScript.
            var entries = await ReadMacEntriesThroughFinderAsync(cancellationToken).ConfigureAwait(false);
            PruneMacInfoFiles(entries);
            return entries.OrderByDescending(entry => entry.DeletedAt).ToList();
        }
    }

    private List<TrashEntry> ReadMacEntriesDirectly(CancellationToken cancellationToken)
    {
        var result = new List<TrashEntry>();
        if (!Directory.Exists(HomeTrashDirectory))
            return result;

        foreach (var path in Directory.EnumerateFileSystemEntries(HomeTrashDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(path);
            if (fileName is ".DS_Store" or ".localized")
                continue;

            var infoPath = Path.Combine(HomeInfoDirectory, fileName + ".trashinfo");
            var info = ParseInfo(infoPath);
            var isDirectory = false;
            long size = 0;
            DateTimeOffset deletedAt = info?.DeletedAt ?? DateTimeOffset.Now;
            try
            {
                var attributes = File.GetAttributes(path);
                isDirectory = attributes.HasFlag(FileAttributes.Directory);
                if (info is null)
                    deletedAt = File.GetLastWriteTimeUtc(path);
                if (!isDirectory)
                    size = new FileInfo(path).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The item can be locked or owned by another user. Keep it in
                // the list; the name is still useful and Finder can handle it.
            }

            var originalPath = info?.OriginalPath ?? string.Empty;
            var name = string.IsNullOrEmpty(originalPath)
                ? fileName
                : Path.GetFileName(originalPath.TrimEnd('/'));
            if (string.IsNullOrEmpty(name))
                name = fileName;

            var file = new FileEntry
            {
                Name = name,
                Path = path,
                Kind = isDirectory ? EntryKind.Directory : EntryKind.File,
                Size = size,
                Modified = deletedAt,
                DeletedAt = deletedAt,
                OriginalPath = originalPath,
                IsHidden = name.StartsWith('.'),
                UnixMode = TryGetMode(path),
            };

            result.Add(new TrashEntry(file, HomeLocation, path,
                File.Exists(infoPath) ? infoPath : string.Empty, originalPath, deletedAt));
        }

        return result;
    }

    private async Task<IReadOnlyList<TrashEntry>> ReadMacEntriesThroughFinderAsync(
        CancellationToken cancellationToken)
    {
        const string script = """
            set unitSeparator to (ASCII character 31)
            set recordSeparator to (ASCII character 30)
            set output to ""
            tell application "Finder"
              set itemCount to count of items of trash
              repeat with index from 1 to itemCount
                set anItem to item index of trash
                set itemSize to "0"
                try
                  set itemSize to (size of anItem as text)
                end try
                set output to output & (name of anItem) & unitSeparator & ¬
                  (URL of anItem) & unitSeparator & ¬
                  (class of anItem as text) & unitSeparator & ¬
                  itemSize & unitSeparator & ¬
                  ((modification date of anItem) as «class isot» as string) & recordSeparator
              end repeat
            end tell
            return output
            """;

        var output = await RunMacScriptAsync(script, cancellationToken, retryWhenFinderBusy: true)
            .ConfigureAwait(false);
        var result = new List<TrashEntry>();
        foreach (var record in output.Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fields = record.Split('\u001f');
            if (fields.Length < 5)
                continue;

            var name = fields[0];
            var url = fields[1];
            var kind = fields[2];
            var sizeText = fields[3];
            var dateText = fields[4];

            string trashPath;
            try
            {
                var uri = new Uri(url);
                trashPath = Path.TrimEndingDirectorySeparator(uri.LocalPath);
            }
            catch (UriFormatException)
            {
                continue;
            }

            if (string.IsNullOrEmpty(name))
                name = Path.GetFileName(trashPath);

            var isDirectory = kind.Equals("folder", StringComparison.OrdinalIgnoreCase) ||
                              url.EndsWith('/');
            long size = 0;
            if (!isDirectory)
                long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);

            var deletedAt = DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var parsed)
                ? parsed
                : DateTimeOffset.Now;

            // Keep the original location for items Ordoa itself moved to the
            // trash; Finder does not expose Put Back metadata to scripts.
            var infoPath = Path.Combine(HomeInfoDirectory, Path.GetFileName(trashPath) + ".trashinfo");
            var info = ParseInfo(infoPath);
            var originalPath = info?.OriginalPath ?? string.Empty;
            if (!string.IsNullOrEmpty(originalPath))
            {
                var originalName = Path.GetFileName(originalPath.TrimEnd('/'));
                if (!string.IsNullOrEmpty(originalName))
                    name = originalName;
            }

            var file = new FileEntry
            {
                Name = name,
                Path = trashPath,
                Kind = isDirectory ? EntryKind.Directory : EntryKind.File,
                Size = size,
                Modified = deletedAt,
                DeletedAt = deletedAt,
                OriginalPath = originalPath,
                IsHidden = name.StartsWith('.'),
            };

            result.Add(new TrashEntry(file, HomeLocation, trashPath,
                info is not null ? infoPath : string.Empty, originalPath, deletedAt));
        }

        return result;
    }

    private async Task<TrashEntry> MoveToMacTrashAsync(string path, CancellationToken cancellationToken)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path) && !Directory.Exists(path))
            throw new FileNotFoundException(L10n.T("要删除的项目不存在"), path);

        var isDirectory = Directory.Exists(path);
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        long size = 0;
        DateTimeOffset modified = DateTimeOffset.Now;
        if (!isDirectory)
        {
            try
            {
                var info = new FileInfo(path);
                size = info.Length;
                modified = info.LastWriteTimeUtc;
            }
            catch { /* metadata is best effort */ }
        }

        var trashPath = await MoveMacItemToTrashAsync(path, cancellationToken).ConfigureAwait(false);
        var deletedAt = DateTimeOffset.Now;

        var infoPath = Path.Combine(HomeInfoDirectory, Path.GetFileName(trashPath) + ".trashinfo");
        var sidecarWritten = false;
        try
        {
            Directory.CreateDirectory(HomeInfoDirectory);
            await File.WriteAllTextAsync(infoPath, BuildInfo(path, deletedAt),
                new UTF8Encoding(false), CancellationToken.None).ConfigureAwait(false);
            sidecarWritten = true;
        }
        catch (Exception ex)
        {
            // The item has already been moved to Trash; losing the sidecar only
            // affects restores through Ordoa, so never report the move as failed.
            Log.Warn($"写入回收站还原信息失败: {infoPath}", ex);
        }

        var entry = new FileEntry
        {
            Name = name,
            Path = trashPath,
            Kind = isDirectory ? EntryKind.Directory : EntryKind.File,
            Size = size,
            Modified = modified,
            DeletedAt = deletedAt,
            OriginalPath = path,
        };
        return new TrashEntry(entry, HomeLocation, trashPath, sidecarWritten ? infoPath : string.Empty,
            path, deletedAt);
    }

    private async Task<string> MoveMacItemToTrashAsync(string path, CancellationToken cancellationToken)
    {
        string? toolError = null;

        // macOS 15+ ships the same NSFileManager-backed helper Finder uses.
        // It is not blocked by the TCC protection around ~/.Trash.
        if (File.Exists(MacTrashTool))
        {
            HashSet<string>? entriesBefore = null;
            try
            {
                if (Directory.Exists(HomeTrashDirectory))
                {
                    entriesBefore = Directory.EnumerateFileSystemEntries(HomeTrashDirectory)
                        .ToHashSet(StringComparer.Ordinal);
                }
            }
            catch { /* Trash may be protected; fall back to output parsing */ }

            var result = await RunMacProcessAsync(MacTrashTool, ["-v", "-s", path], cancellationToken)
                .ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                var destination = ParseTrashToolDestination(result.StandardOutput);
                if (string.IsNullOrEmpty(destination) && entriesBefore is not null)
                {
                    try
                    {
                        destination = Directory.EnumerateFileSystemEntries(HomeTrashDirectory)
                            .Where(entry => !entriesBefore.Contains(entry))
                            .OrderByDescending(entry => Directory.Exists(entry)
                                ? Directory.GetLastWriteTimeUtc(entry)
                                : File.GetLastWriteTimeUtc(entry))
                            .FirstOrDefault();
                    }
                    catch { /* handled below */ }
                }

                if (!string.IsNullOrEmpty(destination))
                    return destination;
                throw new IOException(L10n.T("无法定位移入回收站的项目"));
            }

            toolError = string.IsNullOrWhiteSpace(result.StandardError)
                ? L10n.T("无法移到系统回收站")
                : result.StandardError.Trim();
        }

        // Older macOS versions have no /usr/bin/trash helper. A direct move
        // only succeeds with Full Disk Access, so ask Finder (which is allowed
        // to write to ~/.Trash) before giving up.
        var fileName = MakeUniqueName(HomeTrashDirectory, Path.GetFileName(path.TrimEnd('/')));
        var trashPath = Path.Combine(HomeTrashDirectory, fileName);
        Exception? directError = null;
        try
        {
            Directory.CreateDirectory(HomeTrashDirectory);
            if (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is null)
                Directory.Move(path, trashPath);
            else
                File.Move(path, trashPath);
            return trashPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            directError = ex;
        }

        try
        {
            return await DeleteMacItemThroughFinderAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var message = toolError ?? directError?.Message ?? ex.Message;
            throw new IOException(message, ex);
        }
    }

    private async Task<string> DeleteMacItemThroughFinderAsync(string path,
        CancellationToken cancellationToken)
    {
        var script = $"""
            tell application "Finder"
              set trashedItem to delete (POSIX file "{EscapeAppleScriptString(path)}" as alias)
              return URL of trashedItem
            end tell
            """;
        var output = await RunMacScriptAsync(script, cancellationToken, retryWhenFinderBusy: true)
            .ConfigureAwait(false);
        var url = output.Trim();
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile)
            return Path.TrimEndingDirectorySeparator(uri.LocalPath);
        throw new IOException(L10n.T("无法移到系统回收站"));
    }

    private static string? ParseTrashToolDestination(string output)
    {
        // "-v" prints: # Moved "/source/path" to "/Users/me/.Trash/name"
        var marker = " to \"";
        var index = output.LastIndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
            return null;

        var start = index + marker.Length;
        var end = output.IndexOf('"', start);
        if (end < 0)
            end = output.IndexOfAny(['\r', '\n'], start);
        if (end < 0)
            end = output.Length;
        var value = output[start..end].Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private async Task<string> RestoreMacEntryAsync(string trashPath, CancellationToken cancellationToken)
    {
        var infoPath = GetInfoPathForTrashFile(trashPath);
        var info = ParseInfo(infoPath) ?? throw new InvalidDataException(L10n.T("无法读取回收站信息文件"));
        var destination = info.OriginalPath;

        var parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        if (File.Exists(destination) || Directory.Exists(destination))
        {
            var unique = GlobMatcher.SuggestFileName(Path.GetFileName(destination),
                name => File.Exists(Path.Combine(parent ?? "/", name)) ||
                        Directory.Exists(Path.Combine(parent ?? "/", name)));
            destination = Path.Combine(parent ?? "/", unique);
        }

        try
        {
            await Task.Run(() =>
            {
                if (Directory.Exists(trashPath) && new DirectoryInfo(trashPath).LinkTarget is null)
                    Directory.Move(trashPath, destination);
                else
                    File.Move(trashPath, destination);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Without Full Disk Access Finder is the only process allowed to
            // move items out of ~/.Trash. Let Finder move the item to a
            // staging folder we own, then rename it to the final destination.
            if (File.Exists(destination) || Directory.Exists(destination))
                throw;
            await RestoreMacEntryThroughFinderAsync(trashPath, destination, cancellationToken)
                .ConfigureAwait(false);
        }

        try { File.Delete(infoPath); } catch { /* ignore */ }

        if (!File.Exists(destination) && !Directory.Exists(destination))
            throw new IOException(L10n.T("恢复失败"));
        return destination;
    }

    private async Task RestoreMacEntryThroughFinderAsync(string trashPath, string destination,
        CancellationToken cancellationToken)
    {
        var staging = Path.Combine(AppPaths.CacheDirectory, "trash-restore",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            await MoveMacTrashItemThroughFinderAsync(trashPath, staging, cancellationToken)
                .ConfigureAwait(false);

            var staged = Path.Combine(staging, Path.GetFileName(trashPath));
            if (!File.Exists(staged) && !Directory.Exists(staged))
            {
                var entries = Directory.EnumerateFileSystemEntries(staging)
                    .Where(path => Path.GetFileName(path) != ".DS_Store")
                    .ToList();
                if (entries.Count != 1)
                    throw new IOException(L10n.T("恢复失败"));
                staged = entries[0];
            }

            if (Directory.Exists(staged) && new DirectoryInfo(staged).LinkTarget is null)
                MoveOrCopyStagedDirectory(staged, destination);
            else
                MoveOrCopyStagedFile(staged, destination);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new IOException(
                L10n.Format("恢复失败；项目仍保留在 {0}：{1}", staging, ex.Message), ex);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging) &&
                    !Directory.EnumerateFileSystemEntries(staging).Any())
                {
                    Directory.Delete(staging, true);
                }
            }
            catch { /* never delete a staging folder that still holds the item */ }
        }
    }

    private static void MoveOrCopyStagedDirectory(string source, string destination)
    {
        try
        {
            Directory.Move(source, destination);
            return;
        }
        catch (IOException)
        {
            // Cross-volume moves fail; copy first and delete only after success.
        }

        CopyDirectoryRecursive(source, destination);
        Directory.Delete(source, true);
    }

    private static void CopyDirectoryRecursive(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(directory);
            CopyDirectoryRecursive(directory, Path.Combine(destination, name));
        }
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: false);
        }
    }

    private static void MoveOrCopyStagedFile(string source, string destination)
    {
        try
        {
            File.Move(source, destination);
            return;
        }
        catch (IOException)
        {
            // Cross-volume moves fail; copy first and delete only after success.
        }

        File.Copy(source, destination, overwrite: false);
        File.Delete(source);
    }

    private async Task DeleteMacPermanentlyAsync(string trashPath, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Run(() =>
            {
                if (Directory.Exists(trashPath) && new DirectoryInfo(trashPath).LinkTarget is null)
                    Directory.Delete(trashPath, true);
                else
                    File.Delete(trashPath);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Move the item out of the protected folder with Finder, then let
            // our own process remove it from an unrestricted directory.
            var purgeRoot = Path.Combine(AppPaths.CacheDirectory, "trash-purge",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(purgeRoot);
            try
            {
                await MoveMacTrashItemThroughFinderAsync(trashPath, purgeRoot, cancellationToken)
                    .ConfigureAwait(false);
                var moved = Directory.EnumerateFileSystemEntries(purgeRoot).ToList();
                foreach (var path in moved)
                {
                    if (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is null)
                        Directory.Delete(path, true);
                    else
                        File.Delete(path);
                }
            }
            finally
            {
                try { Directory.Delete(purgeRoot, true); } catch { /* ignore */ }
            }
        }

        var infoPath = GetInfoPathForTrashFile(trashPath);
        try { File.Delete(infoPath); } catch { /* ignore */ }
    }

    private async Task EmptyMacTrashAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Run(() =>
            {
                if (!Directory.Exists(HomeTrashDirectory))
                    return;
                var failed = false;
                foreach (var path in Directory.EnumerateFileSystemEntries(HomeTrashDirectory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(path);
                    if (name is ".DS_Store" or ".localized")
                        continue;
                    try
                    {
                        if (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is null)
                            Directory.Delete(path, true);
                        else
                            File.Delete(path);
                        try
                        {
                            File.Delete(Path.Combine(HomeInfoDirectory, name + ".trashinfo"));
                        }
                        catch { /* best effort metadata cleanup */ }
                    }
                    catch
                    {
                        failed = true;
                    }
                }

                if (failed)
                    throw new IOException(L10n.T("清空回收站失败"));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            const string script = """
                tell application "Finder"
                  set previousWarning to warns before emptying
                  try
                    set warns before emptying to false
                    empty trash
                    set warns before emptying to previousWarning
                  on error errorMessage number errorNumber
                    try
                      set warns before emptying to previousWarning
                    end try
                    error errorMessage number errorNumber
                  end try
                end tell
                """;
            await RunMacScriptAsync(script, cancellationToken, retryWhenFinderBusy: true)
                .ConfigureAwait(false);
        }

        ClearMacInfoFiles();
    }

    private async Task MoveMacTrashItemThroughFinderAsync(string trashPath, string destinationFolder,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destinationFolder);
        var url = new Uri(trashPath).AbsoluteUri;
        var script = $"""
            set targetURL to "{EscapeAppleScriptString(url)}"
            tell application "Finder"
              set targetItem to missing value
              try
                set targetItem to first item of trash whose URL is targetURL
              end try
              if targetItem is missing value then
                try
                  set targetItem to first item of trash whose URL is (targetURL & "/")
                end try
              end if
              if targetItem is missing value then error "item not found" number -1728
              move targetItem to (POSIX file "{EscapeAppleScriptString(destinationFolder)}" as alias)
            end tell
            """;

        await RunMacScriptAsync(script, cancellationToken, retryWhenFinderBusy: true).ConfigureAwait(false);
    }

    private async Task<string> RunMacScriptAsync(string script, CancellationToken cancellationToken,
        bool retryWhenFinderBusy = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            var result = await RunMacProcessAsync(MacOsascript, ["-e", script], cancellationToken)
                .ConfigureAwait(false);
            if (result.ExitCode == 0)
                return result.StandardOutput;

            var error = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardError;
            var busy = error.Contains("-15260", StringComparison.Ordinal) ||
                       error.Contains("busy", StringComparison.OrdinalIgnoreCase) ||
                       error.Contains("正忙", StringComparison.Ordinal);
            if (retryWhenFinderBusy && busy && attempt < 4)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)), cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            if (error.Contains("-1743", StringComparison.Ordinal) ||
                error.Contains("not authorized", StringComparison.OrdinalIgnoreCase) ||
                error.Contains("未获授权", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException(L10n.T(
                    "无法访问回收站。请授予「完全磁盘访问权限」，或允许 Ordoa 控制 Finder 后重试。"));
            }

            throw new IOException(string.IsNullOrWhiteSpace(error)
                ? L10n.T("无法访问系统回收站")
                : error.Trim());
        }
    }

    private static async Task<MacProcessResult> RunMacProcessAsync(string fileName,
        IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)
            ?? throw new IOException(L10n.Format("无法启动 {0}", fileName));
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { /* ignore */ }
            throw;
        }

        return new MacProcessResult(process.ExitCode, await standardOutput.ConfigureAwait(false),
            await standardError.ConfigureAwait(false));
    }

    private static string EscapeAppleScriptString(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private void PruneMacInfoFiles(IReadOnlyList<TrashEntry> entries)
    {
        if (!Directory.Exists(HomeInfoDirectory) || !Directory.Exists(HomeTrashDirectory))
            return;

        var names = entries.Select(entry => Path.GetFileName(entry.TrashPath))
            .Where(name => !string.IsNullOrEmpty(name))
            .ToHashSet(StringComparer.Ordinal);
        try
        {
            foreach (var infoPath in Directory.EnumerateFiles(HomeInfoDirectory, "*.trashinfo"))
            {
                var name = Path.GetFileNameWithoutExtension(infoPath);
                if (!names.Contains(name))
                {
                    try { File.Delete(infoPath); } catch { /* ignore */ }
                }
            }
        }
        catch { /* info cleanup is best effort */ }
    }

    private void ClearMacInfoFiles()
    {
        if (!Directory.Exists(HomeInfoDirectory))
            return;
        try
        {
            foreach (var infoPath in Directory.EnumerateFiles(HomeInfoDirectory, "*.trashinfo"))
            {
                try { File.Delete(infoPath); } catch { /* ignore */ }
            }
        }
        catch { /* best effort */ }
    }

    private readonly record struct MacProcessResult(int ExitCode, string StandardOutput,
        string StandardError);
}
