using System.Globalization;
using System.Runtime.InteropServices;
using Ordoa.Core.Localization;
using Ordoa.Core.Models;
using Ordoa.Core.Util;

namespace Ordoa.Core.Services;

public sealed partial class TrashService
{
    private static readonly TrashLocation WindowsLocation =
        new(L10n.T("回收站"), string.Empty, string.Empty, string.Empty);

    private Task<TrashEntry> MoveToWindowsTrashAsync(string path, CancellationToken cancellationToken)
    {
        return RunStaAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            path = Path.GetFullPath(path);
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new FileNotFoundException(L10n.T("要删除的项目不存在"), path);

            var startedAt = DateTimeOffset.Now;

            // MoveHere goes through the shell's recycle-bin folder, which is
            // the most reliable way to let Explorer create the $I/$R pair.
            // SHFileOperation is kept as a fallback for sessions where the
            // Shell.Application object is unavailable.
            var shellMoved = TryMoveToRecycleBinViaShell(path);
            if (shellMoved)
                WaitForWindowsRemoval(path, TimeSpan.FromSeconds(4));

            if (File.Exists(path) || Directory.Exists(path))
            {
                var from = path + '\0' + '\0';
                var buffer = Marshal.StringToHGlobalUni(from);
                try
                {
                    var operation = new ShFileOperation
                    {
                        Function = FoDelete,
                        From = buffer,
                        // FOF_SILENT/FOF_NOERRORUI are deliberately not used:
                        // they can make the shell abort an operation without
                        // telling us why. FOF_WANTNUKEWARNING keeps a permanent
                        // fallback visible to the user instead of losing data.
                        Flags = FofAllowUndo | FofNoConfirmation | FofWantNukeWarning,
                    };
                    var result = SHFileOperationW(ref operation);
                    if (result != 0 || operation.Aborted)
                        throw new IOException(L10n.T("无法移到系统回收站"));
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }

            WaitForWindowsRemoval(path, TimeSpan.FromSeconds(8));
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException(L10n.T("无法移到系统回收站"));

            var originalName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entries = ReadWindowsEntries(CancellationToken.None);
                var found = entries.FirstOrDefault(entry => SameWindowsPath(entry.OriginalPath, path));
                if (found is not null)
                    return found;

                found = entries
                    .Where(entry => entry.DeletedAt >= startedAt.AddSeconds(-2) &&
                                    string.Equals(entry.Entry.Name, originalName,
                                        StringComparison.OrdinalIgnoreCase) &&
                                    (File.Exists(entry.TrashPath) || Directory.Exists(entry.TrashPath)))
                    .OrderByDescending(entry => entry.DeletedAt)
                    .FirstOrDefault();
                if (found is not null)
                    return found;

                if (DateTime.UtcNow >= deadline)
                    break;
                Thread.Sleep(150);
            }

            // The shell moved the item, but the recycle-bin metadata could not
            // be matched. Never return the original (now missing) path as the
            // TrashPath; callers would base later restore/delete on it.
            throw new IOException(L10n.T("无法定位移入回收站的项目"));
        }, cancellationToken);
    }

    private static bool TryMoveToRecycleBinViaShell(string path)
    {
        dynamic? shell = null;
        dynamic? bin = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
                return false;
            shell = Activator.CreateInstance(type);
            bin = shell?.NameSpace(10);
            if (bin is null)
                return false;
            bin.MoveHere(path);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseComObject(bin);
            ReleaseComObject(shell);
        }
    }

    private static void WaitForWindowsRemoval(string path, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                return;
            Thread.Sleep(100);
        }
    }

    private Task<IReadOnlyList<TrashEntry>> GetWindowsEntriesAsync(CancellationToken cancellationToken)
    {
        return RunStaAsync<IReadOnlyList<TrashEntry>>(() => ReadWindowsEntries(cancellationToken),
            cancellationToken);
    }

    private static List<TrashEntry> ReadWindowsEntries(CancellationToken cancellationToken)
    {
        var shellEntries = ReadWindowsEntriesViaShell(cancellationToken);

        // Shell.Application uses COM late binding. Reading the documented
        // $Recycle.Bin/$I records directly both complements the shell (older
        // versions occasionally hide the original location) and keeps the
        // trash usable when the Shell or COM late binding is unavailable.
        var directEntries = ReadWindowsEntriesDirectly(cancellationToken);
        if (directEntries.Count == 0)
            return shellEntries;
        if (shellEntries.Count == 0)
            return directEntries;

        var byPath = new Dictionary<string, TrashEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in shellEntries)
            byPath[entry.TrashPath] = entry;
        foreach (var entry in directEntries)
        {
            if (!byPath.TryGetValue(entry.TrashPath, out var existing))
            {
                byPath[entry.TrashPath] = entry;
                continue;
            }

            if (string.IsNullOrEmpty(existing.OriginalPath) && !string.IsNullOrEmpty(entry.OriginalPath))
                byPath[entry.TrashPath] = entry;
        }

        return byPath.Values.OrderByDescending(entry => entry.DeletedAt).ToList();
    }

    private static List<TrashEntry> ReadWindowsEntriesViaShell(CancellationToken cancellationToken)
    {
        var result = new List<TrashEntry>();
        dynamic? shell = null;
        dynamic? bin = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
                return result;
            shell = Activator.CreateInstance(type);
            bin = shell?.NameSpace(10);
            if (bin is null)
                return result;

            foreach (dynamic item in bin.Items())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var path = (string?)item.Path;
                    if (string.IsNullOrEmpty(path))
                        continue;

                    var name = (string?)item.Name ?? Path.GetFileName(path);
                    if (string.IsNullOrEmpty(name))
                        name = Path.GetFileName(path);

                    var deletedFrom = item.ExtendedProperty("System.Recycle.DeletedFrom") as string;
                    if (string.IsNullOrWhiteSpace(deletedFrom))
                        deletedFrom = ReadOriginalLocationFromInfoTip(item);
                    var original = string.IsNullOrWhiteSpace(deletedFrom)
                        ? string.Empty
                        : Path.Combine(deletedFrom, name);

                    var deletedAt = ReadWindowsDate(item, "System.Recycle.DateDeleted");
                    var isDirectory = (bool?)item.IsFolder ?? Directory.Exists(path);
                    long size = 0;
                    try { size = (long?)item.Size ?? 0; }
                    catch { /* the shell may not expose a size */ }

                    var file = new FileEntry
                    {
                        Name = name,
                        Path = path,
                        Kind = isDirectory ? EntryKind.Directory : EntryKind.File,
                        Size = size,
                        Modified = deletedAt,
                        DeletedAt = deletedAt,
                        OriginalPath = original,
                        IsHidden = name.StartsWith('.'),
                    };
                    result.Add(new TrashEntry(file, WindowsLocation, path, string.Empty,
                        original, deletedAt));
                }
                catch
                {
                    // Skip entries that the shell cannot describe.
                }
            }
        }
        catch
        {
            // The shell is unavailable in some restricted sessions.
        }
        finally
        {
            ReleaseComObject(bin);
            ReleaseComObject(shell);
        }

        return result.OrderByDescending(entry => entry.DeletedAt).ToList();
    }

    private static string? ReadOriginalLocationFromInfoTip(dynamic item)
    {
        // Older shell versions only expose the original folder through the
        // localized "Original location" line of the infotip. The extended
        // property above is preferred; this is a best-effort fallback.
        try
        {
            var text = item.ExtendedProperty("infotip") as string;
            if (string.IsNullOrWhiteSpace(text))
                return null;
            foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var index = line.IndexOf(':');
                if (index <= 0)
                    continue;
                var key = line[..index].Trim();
                if (key.Contains("Original", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("原位置", StringComparison.Ordinal) ||
                    key.Contains("原始位置", StringComparison.Ordinal))
                    return line[(index + 1)..].Trim();
            }
        }
        catch
        {
            // Ignore shell property failures.
        }

        return null;
    }

    private static List<TrashEntry> ReadWindowsEntriesDirectly(CancellationToken cancellationToken)
    {
        var result = new List<TrashEntry>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!drive.IsReady ||
                    drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
                    continue;
            }
            catch
            {
                continue;
            }

            var recycleRoot = Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin");
            if (!Directory.Exists(recycleRoot))
                continue;

            List<string> sidDirectories;
            try
            {
                sidDirectories = Directory.EnumerateDirectories(recycleRoot, "*",
                    new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        AttributesToSkip = 0,
                    }).ToList();
            }
            catch
            {
                continue;
            }

            foreach (var sidDirectory in sidDirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var options = new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        AttributesToSkip = 0,
                        RecurseSubdirectories = false,
                        ReturnSpecialDirectories = false,
                        MatchType = MatchType.Simple,
                    };
                    foreach (var infoPath in Directory.EnumerateFiles(sidDirectory, "$I*", options))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var name = Path.GetFileName(infoPath);
                            if (name.Length < 3)
                                continue;
                            var payloadPath = Path.Combine(sidDirectory, "$R" + name[2..]);
                            if (!File.Exists(payloadPath) && !Directory.Exists(payloadPath))
                                continue;

                            if (!WindowsRecycleInfo.TryParse(infoPath, out var originalPath,
                                    out var originalSize, out var deletedAt))
                                continue;

                            var isDirectory = Directory.Exists(payloadPath);
                            var displayName = Path.GetFileName(originalPath.TrimEnd('\\', '/'));
                            if (string.IsNullOrEmpty(displayName))
                                displayName = Path.GetFileName(payloadPath);
                            long size = originalSize;
                            if (isDirectory)
                                size = 0;
                            else if (size <= 0)
                            {
                                try { size = new FileInfo(payloadPath).Length; }
                                catch { /* ignore */ }
                            }

                            var file = new FileEntry
                            {
                                Name = displayName,
                                Path = payloadPath,
                                Kind = isDirectory ? EntryKind.Directory : EntryKind.File,
                                Size = size,
                                Modified = deletedAt,
                                DeletedAt = deletedAt,
                                OriginalPath = originalPath,
                                IsHidden = displayName.StartsWith('.'),
                            };
                            result.Add(new TrashEntry(file, WindowsLocation, payloadPath, infoPath,
                                originalPath, deletedAt));
                        }
                        catch
                        {
                            // Skip malformed or inaccessible records.
                        }
                    }
                }
                catch
                {
                    // Another user's SID folder is normally inaccessible.
                }
            }
        }

        return result.OrderByDescending(entry => entry.DeletedAt).ToList();
    }

    private static bool SameWindowsPath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;
        try
        {
            return string.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    private Task<string> RestoreWindowsEntryAsync(TrashEntry entry, CancellationToken cancellationToken)
        => RestoreWindowsEntryCoreAsync(entry.TrashPath, entry.OriginalPath, cancellationToken);

    private Task<string> RestoreWindowsEntryAsync(string trashPath, CancellationToken cancellationToken)
        => RestoreWindowsEntryCoreAsync(trashPath, string.Empty, cancellationToken);

    private Task<string> RestoreWindowsEntryCoreAsync(string trashPath, string knownOriginalPath,
        CancellationToken cancellationToken)
    {
        return RunStaAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(trashPath))
                throw new FileNotFoundException(L10n.T("无法定位移入回收站的项目"));

            var original = knownOriginalPath;
            if (string.IsNullOrWhiteSpace(original))
            {
                var found = ReadWindowsEntries(CancellationToken.None)
                    .FirstOrDefault(entry => string.Equals(entry.TrashPath, trashPath,
                        StringComparison.OrdinalIgnoreCase));
                original = found?.OriginalPath ?? string.Empty;
            }

            var destination = string.IsNullOrWhiteSpace(original) ? string.Empty : original;
            if (!string.IsNullOrWhiteSpace(destination))
                destination = MoveWindowsItemBack(trashPath, destination);

            if (!string.IsNullOrEmpty(destination) &&
                (File.Exists(destination) || Directory.Exists(destination)))
                return destination;

            var hadOriginal = !string.IsNullOrWhiteSpace(original) &&
                              (File.Exists(original) || Directory.Exists(original));
            HashSet<string>? siblingsBefore = null;
            if (!string.IsNullOrWhiteSpace(original) &&
                !string.IsNullOrWhiteSpace(Path.GetDirectoryName(original)))
            {
                try
                {
                    var parent = Path.GetDirectoryName(original);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        siblingsBefore = Directory.EnumerateFileSystemEntries(parent)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    }
                }
                catch
                {
                    // Best effort snapshot for resolving a shell-restored name.
                }
            }

            // Direct moves can be denied by ACLs on the recycle-bin folder.
            // Fall back to the shell's own Restore verb.
            RestoreViaShellVerb(trashPath);

            var stillInTrash = File.Exists(trashPath) || Directory.Exists(trashPath);
            if (stillInTrash)
                throw new IOException(L10n.T("恢复失败"));

            if (!string.IsNullOrWhiteSpace(original))
            {
                var restored = WaitForWindowsRestoredPath(original, hadOriginal, siblingsBefore,
                    TimeSpan.FromSeconds(2));
                if (!string.IsNullOrEmpty(restored))
                    return restored;
                return string.Empty;
            }

            // The shell restored the item but no original path metadata was
            // available; the payload is gone from the recycle bin, so treat it
            // as restored instead of reporting a false failure.
            return string.Empty;
        }, cancellationToken);
    }

    private static string MoveWindowsItemBack(string trashPath, string destination)
    {
        var parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        if (File.Exists(destination) || Directory.Exists(destination))
        {
            var unique = GlobMatcher.SuggestFileName(Path.GetFileName(destination),
                name =>
                {
                    var candidate = Path.Combine(parent ?? string.Empty, name);
                    return File.Exists(candidate) || Directory.Exists(candidate);
                });
            destination = Path.Combine(parent ?? string.Empty, unique);
        }

        try
        {
            if (Directory.Exists(trashPath) && new DirectoryInfo(trashPath).LinkTarget is null)
                Directory.Move(trashPath, destination);
            else
                File.Move(trashPath, destination);
            DeleteWindowsMetadata(trashPath);
        }
        catch
        {
            // Caller falls back to the shell verb.
        }

        return destination;
    }

    private static void RestoreViaShellVerb(string trashPath)
    {
        dynamic? shell = null;
        dynamic? bin = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
                throw new NotSupportedException(L10n.T("当前平台不支持回收站"));
            shell = Activator.CreateInstance(type);
            bin = shell?.NameSpace(10);
            if (bin is null)
                throw new InvalidDataException(L10n.T("无法读取回收站信息文件"));

            foreach (dynamic item in bin.Items())
            {
                string? path;
                try { path = (string?)item.Path; }
                catch { continue; }
                if (!string.Equals(path, trashPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var verb in new[] { "undelete", "restore" })
                {
                    try
                    {
                        item.InvokeVerb(verb);
                        Thread.Sleep(200);
                        if (!File.Exists(trashPath) && !Directory.Exists(trashPath))
                            return;
                    }
                    catch
                    {
                        // Try the next verb.
                    }
                }

                // Localized shells expose localized names, so inspect the
                // verbs instead of relying on InvokeVerb's canonical names.
                try
                {
                    foreach (dynamic itemVerb in item.Verbs())
                    {
                        var name = (string?)itemVerb.Name ?? string.Empty;
                        if (!IsRestoreVerb(name))
                            continue;
                        itemVerb.DoIt();
                        Thread.Sleep(200);
                        if (!File.Exists(trashPath) && !Directory.Exists(trashPath))
                            return;
                    }
                }
                catch
                {
                    // Fall through to the generic error below.
                }

                throw new IOException(L10n.T("恢复失败"));
            }

            throw new FileNotFoundException(L10n.T("要恢复的项目不存在"), trashPath);
        }
        finally
        {
            ReleaseComObject(bin);
            ReleaseComObject(shell);
        }
    }

    private static bool IsRestoreVerb(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        return name.Contains("restore", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("undelete", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("put back", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("还原", StringComparison.Ordinal) ||
               name.Contains("恢复", StringComparison.Ordinal);
    }

    private static string WaitForWindowsRestoredPath(string original, bool hadOriginal,
        HashSet<string>? siblingsBefore, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (!hadOriginal && (File.Exists(original) || Directory.Exists(original)))
                return original;

            if (siblingsBefore is not null)
            {
                try
                {
                    var parent = Path.GetDirectoryName(original);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        var added = Directory.EnumerateFileSystemEntries(parent)
                            .Where(path => !siblingsBefore.Contains(path))
                            .ToList();
                        if (added.Count == 1)
                            return added[0];
                        if (added.Count > 1)
                        {
                            var stem = Path.GetFileNameWithoutExtension(original);
                            var matching = added
                                .Where(path => Path.GetFileName(path)
                                    .StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                                .ToList();
                            if (matching.Count == 1)
                                return matching[0];
                        }
                    }
                }
                catch
                {
                    // Keep polling until the timeout expires.
                }
            }

            if (DateTime.UtcNow >= deadline)
                return string.Empty;
            Thread.Sleep(100);
        }
    }

    private static void DeleteWindowsMetadata(string trashPath)
    {
        if (string.IsNullOrWhiteSpace(trashPath))
            return;
        var name = Path.GetFileName(trashPath);
        if (!name.StartsWith("$R", StringComparison.OrdinalIgnoreCase))
            return;
        var directory = Path.GetDirectoryName(trashPath);
        if (string.IsNullOrEmpty(directory))
            return;
        var info = Path.Combine(directory, "$I" + name[2..]);
        try { File.Delete(info); } catch { /* ignore */ }
    }

    private static void EmptyWindowsTrash()
    {
        var result = SHEmptyRecycleBinW(IntPtr.Zero, null,
            SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
        if (result < 0)
            throw new IOException(L10n.T("清空回收站失败"));
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is null)
            return;
        try { Marshal.FinalReleaseComObject(value); } catch { /* ignore */ }
    }

    private static DateTimeOffset ReadWindowsDate(dynamic item, string property)
    {
        try
        {
            var value = item.ExtendedProperty(property);
            if (value is DateTime date)
                return new DateTimeOffset(date);
            if (value is string text &&
                DateTimeOffset.TryParse(text, CultureInfo.CurrentCulture,
                    DateTimeStyles.AssumeLocal, out var parsed))
                return parsed;
        }
        catch
        {
            // Fall through to the shell's modification date.
        }

        try
        {
            var value = item.ModifyDate;
            if (value is DateTime date)
                return new DateTimeOffset(date);
        }
        catch
        {
            // Fall through to the current time.
        }

        return DateTimeOffset.Now;
    }

    private static Task<T> RunStaAsync<T>(Func<T> action, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                completion.TrySetResult(action());
            }
            catch (OperationCanceledException ex)
            {
                completion.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Ordoa Shell Trash",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(cancellationToken);
    }

    private const uint FoDelete = 0x0003;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofWantNukeWarning = 0x4000;
    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOperation
    {
        public uint Function;
        public IntPtr From;
        public IntPtr To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Aborted;
        public IntPtr NameMappings;
        public IntPtr ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperationW(ref ShFileOperation operation);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHEmptyRecycleBinW")]
    private static extern int SHEmptyRecycleBinW(IntPtr window, string? rootPath, uint flags);
}
