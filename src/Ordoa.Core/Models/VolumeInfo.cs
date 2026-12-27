using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Ordoa.Core.Localization;
using Ordoa.Core.Util;

namespace Ordoa.Core.Models;

public enum VolumeKind
{
    Fixed,
    System,
    Removable,
    DiskImage,
    Network,
    Optical,
}

public sealed record VolumeInfo(
    string Name,
    string MountPoint,
    string FileSystemType,
    bool IsRemovable,
    bool IsNetwork,
    bool IsSystem,
    long? FreeBytes,
    long? TotalBytes)
{
    /// <summary>Block device such as /dev/sdb1, or the GIO mount path.</summary>
    public string Device { get; init; } = string.Empty;
    public bool IsMounted { get; init; } = true;
    public bool IsGvfs { get; init; }
    public VolumeKind Kind { get; init; } = VolumeKind.Fixed;
    /// <summary>Raw mount source, such as //user@host/share or /dev/disk3s1.</summary>
    public string Source { get; init; } = string.Empty;
    /// <summary>Backing disk image path for mounted DMG/ISO images.</summary>
    public string ImagePath { get; init; } = string.Empty;

    public string KindLabel => Kind switch
    {
        VolumeKind.Network => L10n.T("网络"),
        VolumeKind.DiskImage => L10n.T("磁盘映像"),
        VolumeKind.Removable => L10n.T("可移动磁盘"),
        VolumeKind.Optical => L10n.T("光盘"),
        VolumeKind.Fixed => L10n.T("本地磁盘"),
        _ => string.Empty,
    };

    public bool CanMount => IsLinux && !IsMounted && Device.StartsWith("/dev/", StringComparison.Ordinal);
    public bool CanUnmount => IsMounted && !IsSystem &&
        (IsMacOS
            ? Kind is VolumeKind.Fixed
            : IsLinux && Kind != VolumeKind.Network &&
              (IsGvfs || Device.StartsWith("/dev/", StringComparison.Ordinal)));
    public bool CanEject => IsMounted && !IsSystem &&
        (IsMacOS
            ? Kind is (VolumeKind.Removable or VolumeKind.DiskImage or VolumeKind.Optical)
            : IsLinux
                ? Kind is (VolumeKind.Removable or VolumeKind.DiskImage or VolumeKind.Optical) &&
                  Device.StartsWith("/dev/", StringComparison.Ordinal)
                : IsWindows &&
                  Kind is (VolumeKind.Removable or VolumeKind.DiskImage or VolumeKind.Optical));
    public bool CanDisconnect => IsMounted && !IsSystem && Kind == VolumeKind.Network &&
        (IsLinux || IsMacOS || IsWindows);
    public string MountStateText => IsMounted ? string.Empty : L10n.T("未挂载");

    public double? UsedFraction => TotalBytes is > 0 && FreeBytes.HasValue
        ? 1d - (double)FreeBytes.Value / TotalBytes.Value
        : null;

    public string SizeText => IsMounted
        ? TotalBytes.HasValue
            ? L10n.Format("{0} 可用 / {1}", Humanize.Size(FreeBytes ?? 0), Humanize.Size(TotalBytes.Value))
            : FileSystemType
        : L10n.T("未挂载");

    private static bool IsLinux => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
    private static bool IsMacOS => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
    private static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
}

public static class VolumeService
{
    private static readonly HashSet<string> RealFileSystems = new(StringComparer.OrdinalIgnoreCase)
    {
        "ext2", "ext3", "ext4", "btrfs", "xfs", "f2fs", "jfs", "reiserfs", "vfat", "exfat", "ntfs", "ntfs3",
        "fuseblk", "zfs", "iso9660", "udf", "hfs", "hfsplus", "apfs", "overlay", "cifs", "smb3", "smbfs",
        "nfs", "nfs4", "sshfs", "davfs", "davfs2", "afpfs", "9p", "fuse.sshfs", "fuse.rclone",
    };

    public static Task<IReadOnlyList<VolumeInfo>> GetVolumesAsync(bool includeHidden = false,
        CancellationToken cancellationToken = default)
        => Task.Run<IReadOnlyList<VolumeInfo>>(() => GetVolumes(includeHidden), cancellationToken);

    public static IReadOnlyList<VolumeInfo> GetVolumes(bool includeHidden = false)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return GetLinuxVolumes();
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return GetMacVolumes(includeHidden);
            return GetDriveInfoVolumes(includeHidden);
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Returns the longest matching mount point for a local path.</summary>
    public static string GetMountPointForPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                return "/";
            var full = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows())
                return NormalizeMountPoint(Path.GetPathRoot(full) ?? full);

            if (OperatingSystem.IsLinux() && File.Exists("/proc/self/mounts"))
            {
                string? best = null;
                foreach (var line in File.ReadLines("/proc/self/mounts"))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2)
                        continue;

                    var mountPoint = NormalizeMountPoint(UnescapeMount(parts[1]));
                    if (!IsPathWithinMount(full, mountPoint, StringComparison.Ordinal))
                        continue;
                    if (best is null || mountPoint.Length > best.Length)
                        best = mountPoint;
                }

                return best ?? NormalizeMountPoint(Path.GetPathRoot(full) ?? "/");
            }

            if (OperatingSystem.IsMacOS())
            {
                var comparison = StringComparison.OrdinalIgnoreCase;
                string? best = null;
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        var mountPoint = NormalizeMountPoint(drive.RootDirectory.FullName);
                        if (!IsPathWithinMount(full, mountPoint, comparison))
                            continue;
                        if (best is null || mountPoint.Length > best.Length)
                            best = mountPoint;
                    }
                    catch
                    {
                        // Ignore drives that disappear while enumerating.
                    }
                }

                return best ?? NormalizeMountPoint(Path.GetPathRoot(full) ?? "/");
            }

            return NormalizeMountPoint(Path.GetPathRoot(full) ?? full);
        }
        catch
        {
            return path;
        }
    }

    private static string NormalizeMountPoint(string mountPoint)
    {
        if (string.IsNullOrWhiteSpace(mountPoint))
            return "/";
        if (mountPoint == "/")
            return "/";
        var trimmed = mountPoint.TrimEnd('/', '\\');
        if (trimmed.Length == 0)
            return "/";
        if (OperatingSystem.IsWindows() && trimmed.Length == 2 && trimmed[1] == ':')
            return trimmed + "\\";
        return trimmed;
    }

    private static bool IsPathWithinMount(string path, string mountPoint, StringComparison comparison)
    {
        if (mountPoint == "/")
            return path.StartsWith('/');
        if (!path.StartsWith(mountPoint, comparison))
            return false;
        return path.Length == mountPoint.Length || path[mountPoint.Length] == '/';
    }

    private static IReadOnlyList<VolumeInfo> GetLinuxVolumes()
    {
        const string mountsFile = "/proc/self/mounts";
        if (!File.Exists(mountsFile))
            return GetDriveInfoVolumes(includeHidden: false);

        var volumes = new List<VolumeInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var seenDevices = new HashSet<string>(StringComparer.Ordinal);
        var home = AppPaths.Home;

        foreach (var line in File.ReadLines(mountsFile))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                continue;

            var device = UnescapeMount(parts[0]);
            var mountPoint = UnescapeMount(parts[1]);
            var fsType = parts[2];

            if (!IsInteresting(fsType) || !seen.Add(mountPoint) || IsIgnoredMount(mountPoint))
                continue;

            var isRoot = mountPoint == "/";
            var isRemovable = mountPoint.StartsWith("/media/", StringComparison.Ordinal) ||
                              mountPoint.StartsWith("/run/media/", StringComparison.Ordinal) ||
                              device.StartsWith("/dev/sr", StringComparison.Ordinal) ||
                              fsType.Equals("iso9660", StringComparison.OrdinalIgnoreCase) ||
                              fsType.Equals("udf", StringComparison.OrdinalIgnoreCase);
            var isNetwork = fsType is "cifs" or "smb3" or "smbfs" or "nfs" or "nfs4" or "sshfs" or "davfs" or "davfs2" or "afpfs" or "9p" ||
                            fsType.StartsWith("fuse.sshfs", StringComparison.OrdinalIgnoreCase);

            if (mountPoint.StartsWith(home + "/.snap", StringComparison.Ordinal))
                continue;

            // A single btrfs (or bind-mounted) filesystem often appears many times.
            // Keep only the most useful mount for fixed volumes.
            if (!isRemovable && !isNetwork && fsType is not "overlay" && !seenDevices.Add(device))
                continue;

            var isOptical = isRemovable && (device.StartsWith("/dev/sr", StringComparison.Ordinal) ||
                fsType.Equals("iso9660", StringComparison.OrdinalIgnoreCase) ||
                fsType.Equals("udf", StringComparison.OrdinalIgnoreCase));
            var isDiskImage = !isRemovable && !isNetwork &&
                device.StartsWith("/dev/loop", StringComparison.Ordinal);
            var kind = isRoot
                ? VolumeKind.System
                : isNetwork
                    ? VolumeKind.Network
                    : isOptical
                        ? VolumeKind.Optical
                        : isRemovable
                            ? VolumeKind.Removable
                            : isDiskImage
                                ? VolumeKind.DiskImage
                                : VolumeKind.Fixed;

            var label = GetVolumeLabel(mountPoint);
            var name = isRoot
                ? L10n.T("系统")
                : !string.IsNullOrWhiteSpace(label) ? label : Path.GetFileName(mountPoint.TrimEnd('/'));
            if (string.IsNullOrWhiteSpace(name) || name == "/")
                name = device;

            long? free = null, total = null;
            try
            {
                var drive = new DriveInfo(mountPoint);
                if (drive.IsReady)
                {
                    free = drive.AvailableFreeSpace;
                    total = drive.TotalSize;
                }
            }
            catch { /* no permission or pseudo drive */ }

            volumes.Add(new VolumeInfo(name, mountPoint, fsType,
                isRemovable || kind is VolumeKind.DiskImage or VolumeKind.Optical,
                isNetwork, isRoot, free, total)
            {
                Device = device,
                Kind = kind,
                Source = device,
            });
        }

        AddUnmountedVolumes(volumes, seenDevices);
        AddGvfsVolumes(volumes, seen);

        return volumes
            .OrderBy(v => KindOrder(v.Kind))
            .ThenBy(v => v.IsMounted ? 0 : 1)
            .ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public sealed record VolumeOperationResult(bool Success, string Message, string? MountPoint = null);

    public static Task<VolumeOperationResult> MountAsync(VolumeInfo volume,
        CancellationToken cancellationToken = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return Task.FromResult(new VolumeOperationResult(false, L10n.T("当前平台不支持挂载操作")));
        if (string.IsNullOrWhiteSpace(volume.Device))
            return Task.FromResult(new VolumeOperationResult(false, L10n.T("找不到设备")));

        var tool = FindExecutable("udisksctl");
        if (tool is null)
            return Task.FromResult(new VolumeOperationResult(false, L10n.T("未找到 udisksctl")));

        return RunOperationAsync(tool, ["mount", "-b", volume.Device], cancellationToken);
    }

    public static Task<VolumeOperationResult> UnmountAsync(VolumeInfo volume,
        CancellationToken cancellationToken = default)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return UnmountMacAsync(volume, cancellationToken);
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return Task.FromResult(new VolumeOperationResult(false, L10n.T("当前平台不支持卸载操作")));

        if (volume.IsGvfs)
        {
            var gio = FindExecutable("gio");
            return gio is null
                ? Task.FromResult(new VolumeOperationResult(false, L10n.T("未找到 gio")))
                : RunOperationAsync(gio, ["mount", "-u", volume.MountPoint], cancellationToken);
        }

        if (volume.Device.StartsWith("/dev/", StringComparison.Ordinal) &&
            FindExecutable("udisksctl") is { } udisks)
            return RunOperationAsync(udisks, ["unmount", "-b", volume.Device], cancellationToken);

        var umount = FindExecutable("umount");
        return umount is null
            ? Task.FromResult(new VolumeOperationResult(false, L10n.T("未找到 umount")))
            : RunOperationAsync(umount, [volume.MountPoint], cancellationToken);
    }

    public static Task<VolumeOperationResult> DisconnectAsync(VolumeInfo volume,
        CancellationToken cancellationToken = default)
    {
        if (!volume.IsNetwork)
            return UnmountAsync(volume, cancellationToken);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return UnmountMacAsync(volume, cancellationToken);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return DisconnectWindowsAsync(volume, cancellationToken);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return UnmountAsync(volume, cancellationToken);
        return Task.FromResult(new VolumeOperationResult(false,
            L10n.T("当前平台不支持断开连接操作")));
    }

    public static Task<VolumeOperationResult> EjectAsync(VolumeInfo volume,
        CancellationToken cancellationToken = default)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            if (volume.Kind == VolumeKind.DiskImage || !string.IsNullOrWhiteSpace(volume.ImagePath))
            {
                var hdiutil = FindExecutable("hdiutil");
                return hdiutil is null
                    ? Task.FromResult(new VolumeOperationResult(false, L10n.T("未找到 hdiutil")))
                    : RunOperationAsync(hdiutil, ["detach", volume.MountPoint], cancellationToken);
            }

            var diskutil = FindExecutable("diskutil");
            return diskutil is null
                ? Task.FromResult(new VolumeOperationResult(false, L10n.T("未找到 diskutil")))
                : RunOperationAsync(diskutil, ["eject", volume.MountPoint], cancellationToken);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return EjectWindowsAsync(volume, cancellationToken);

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return Task.FromResult(new VolumeOperationResult(false, L10n.T("当前平台不支持弹出操作")));
        if (string.IsNullOrWhiteSpace(volume.Device))
            return Task.FromResult(new VolumeOperationResult(false, L10n.T("找不到设备")));

        var tool = FindExecutable("udisksctl");
        if (tool is not null)
            return RunOperationAsync(tool, ["power-off", "-b", volume.Device], cancellationToken);
        return UnmountAsync(volume, cancellationToken);
    }

    private static Task<VolumeOperationResult> UnmountMacAsync(VolumeInfo volume,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(volume.MountPoint))
            return Task.FromResult(new VolumeOperationResult(false, L10n.T("找不到已挂载的设备")));

        var diskutil = FindExecutable("diskutil");
        if (diskutil is not null)
            return RunOperationAsync(diskutil, ["unmount", volume.MountPoint], cancellationToken);

        var umount = FindExecutable("umount");
        return umount is null
            ? Task.FromResult(new VolumeOperationResult(false, L10n.T("未找到 umount")))
            : RunOperationAsync(umount, [volume.MountPoint], cancellationToken);
    }

    private static Task<VolumeOperationResult> DisconnectWindowsAsync(VolumeInfo volume,
        CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            try
            {
                var name = volume.MountPoint.TrimEnd('\\');
                if (string.IsNullOrWhiteSpace(name))
                    return new VolumeOperationResult(false, L10n.T("找不到已挂载的设备"));
                var result = WNetCancelConnection2(name, 0, true);
                return result == 0
                    ? new VolumeOperationResult(true, L10n.T("操作完成"))
                    : new VolumeOperationResult(false, new Win32Exception((int)result).Message);
            }
            catch (Exception ex)
            {
                return new VolumeOperationResult(false, ex.Message);
            }
        }, cancellationToken);

    private static Task<VolumeOperationResult> EjectWindowsAsync(VolumeInfo volume,
        CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            try
            {
                var root = volume.MountPoint.TrimEnd('\\');
                if (root.Length < 2)
                    return new VolumeOperationResult(false, L10n.T("找不到设备"));
                var path = @"\\.\" + root;
                using var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid)
                    return new VolumeOperationResult(false,
                        new Win32Exception(Marshal.GetLastWin32Error()).Message);
                if (!DeviceIoControl(handle, IoctlStorageEjectMedia, IntPtr.Zero, 0,
                        IntPtr.Zero, 0, out _, IntPtr.Zero))
                    return new VolumeOperationResult(false,
                        new Win32Exception(Marshal.GetLastWin32Error()).Message);
                return new VolumeOperationResult(true, L10n.T("操作完成"));
            }
            catch (Exception ex)
            {
                return new VolumeOperationResult(false, ex.Message);
            }
        }, cancellationToken);

    private static async Task<VolumeOperationResult> RunOperationAsync(string executable,
        IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        try
        {
            var start = new ProcessStartInfo(executable)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start);
            if (process is null)
                return new VolumeOperationResult(false, L10n.T("无法启动系统工具"));

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                throw;
            }

            var output = (await outputTask.ConfigureAwait(false)).Trim();
            var error = (await errorTask.ConfigureAwait(false)).Trim();
            var success = process.ExitCode == 0;
            var message = !string.IsNullOrWhiteSpace(error)
                ? error
                : !string.IsNullOrWhiteSpace(output) ? output : success ? L10n.T("操作完成") : L10n.T("操作失败");
            return new VolumeOperationResult(success, message);
        }
        catch (OperationCanceledException)
        {
            return new VolumeOperationResult(false, L10n.T("操作已取消"));
        }
        catch (Exception ex)
        {
            return new VolumeOperationResult(false, ex.Message);
        }
    }

    private static string? FindExecutable(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (OperatingSystem.IsMacOS())
            path += ":/usr/sbin:/sbin:/usr/bin:/bin:/usr/local/bin:/opt/homebrew/bin";
        else if (OperatingSystem.IsLinux())
            path += ":/usr/sbin:/sbin:/usr/bin:/bin";
        else
            path += @";C:\\Windows\\System32;C:\\Windows";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }
        return null;
    }

    private static void AddUnmountedVolumes(List<VolumeInfo> volumes, HashSet<string> seenDevices)
    {
        var lsblk = FindExecutable("lsblk");
        if (lsblk is null)
            return;

        try
        {
            var start = new ProcessStartInfo(lsblk)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in new[]
                     {
                         "-J", "-b", "-o",
                         "NAME,PATH,TYPE,FSTYPE,LABEL,MOUNTPOINT,RM,HOTPLUG,SIZE,TRAN",
                     })
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start);
            if (process is null)
                return;
            var json = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(json))
                return;

            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("blockdevices", out var devices))
                return;
            foreach (var device in devices.EnumerateArray())
                AddUnmountedDevice(device, volumes, seenDevices);
        }
        catch
        {
            // lsblk is optional.
        }
    }

    private static void AddUnmountedDevice(JsonElement device, List<VolumeInfo> volumes,
        HashSet<string> seenDevices)
    {
        if (device.TryGetProperty("children", out var children))
        {
            foreach (var child in children.EnumerateArray())
                AddUnmountedDevice(child, volumes, seenDevices);
        }

        var type = GetString(device, "type");
        var mountPoint = GetString(device, "mountpoint");
        var fsType = GetString(device, "fstype");
        var path = GetString(device, "path");
        if (type is not ("part" or "disk" or "crypt") ||
            !string.IsNullOrWhiteSpace(mountPoint) ||
            string.IsNullOrWhiteSpace(fsType) ||
            string.IsNullOrWhiteSpace(path))
            return;

        var removable = GetBool(device, "rm") || GetBool(device, "hotplug") ||
                        string.Equals(GetString(device, "tran"), "usb", StringComparison.OrdinalIgnoreCase);
        if (!removable || volumes.Any(volume => string.Equals(volume.Device, path, StringComparison.Ordinal)))
            return;

        seenDevices.Add(path);
        var label = GetString(device, "label");
        var name = string.IsNullOrWhiteSpace(label) ? GetString(device, "name") : label;
        long? total = device.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes)
            ? bytes
            : null;
        var optical = fsType.Equals("iso9660", StringComparison.OrdinalIgnoreCase) ||
                      fsType.Equals("udf", StringComparison.OrdinalIgnoreCase);
        volumes.Add(new VolumeInfo(name ?? path, string.Empty, fsType, true, false, false, null, total)
        {
            Device = path,
            IsMounted = false,
            Kind = optical ? VolumeKind.Optical : VolumeKind.Removable,
        });
    }

    private static void AddGvfsVolumes(List<VolumeInfo> volumes, HashSet<string> seenMounts)
    {
        try
        {
            var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (string.IsNullOrWhiteSpace(runtime))
                runtime = "/run/user/" + GetUid().ToString();
            var root = Path.Combine(runtime, "gvfs");
            if (!Directory.Exists(root))
                return;

            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                if (!seenMounts.Add(directory))
                    continue;

                var raw = Path.GetFileName(directory);
                var isNetwork = raw.StartsWith("smb-share:", StringComparison.OrdinalIgnoreCase) ||
                                raw.StartsWith("sftp:", StringComparison.OrdinalIgnoreCase) ||
                                raw.StartsWith("ftp:", StringComparison.OrdinalIgnoreCase) ||
                                raw.StartsWith("dav:", StringComparison.OrdinalIgnoreCase) ||
                                raw.StartsWith("davs:", StringComparison.OrdinalIgnoreCase) ||
                                raw.StartsWith("nfs:", StringComparison.OrdinalIgnoreCase);
                var isRemovable = raw.StartsWith("mtp:", StringComparison.OrdinalIgnoreCase) ||
                                  raw.StartsWith("gphoto2:", StringComparison.OrdinalIgnoreCase) ||
                                  raw.StartsWith("afc:", StringComparison.OrdinalIgnoreCase);
                volumes.Add(new VolumeInfo(DescribeGvfs(raw), directory, "gvfs", isRemovable,
                    isNetwork, false, null, null)
                {
                    Device = directory,
                    IsGvfs = true,
                    Kind = isNetwork
                        ? VolumeKind.Network
                        : isRemovable ? VolumeKind.Removable : VolumeKind.Fixed,
                    Source = raw,
                });
            }
        }
        catch
        {
            // GVfs is not running or the runtime directory is restricted.
        }
    }

    private static string DescribeGvfs(string raw)
    {
        try
        {
            var separator = raw.IndexOf(':');
            var kind = separator > 0 ? raw[..separator] : raw;
            var details = separator > 0 ? raw[(separator + 1)..] : string.Empty;
            var values = details.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .Where(pair => pair.Length == 2)
                .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));

            string? value = null;
            if (values.TryGetValue("host", out var host))
                value = host;
            else if (values.TryGetValue("server", out var server))
                value = values.TryGetValue("share", out var share) ? $"{server} / {share}" : server;
            else if (values.TryGetValue("volume", out var volume))
                value = volume;

            value = (value ?? kind).Replace('_', ' ').Trim();
            return string.IsNullOrWhiteSpace(value) ? raw : value;
        }
        catch
        {
            return raw;
        }
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool GetBool(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
            return false;
        return value.ValueKind == JsonValueKind.True ||
               value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number != 0;
    }

    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint GetUid();

    private static bool IsIgnoredMount(string mountPoint)
    {
        if (mountPoint == "/")
            return false;
        ReadOnlySpan<string> ignored =
        [
            "/proc", "/sys", "/dev", "/run", "/var", "/tmp", "/snap", "/efi", "/boot", "/mnt/wsl",
        ];
        foreach (var prefix in ignored)
        {
            if (mountPoint.Equals(prefix, StringComparison.Ordinal) ||
                mountPoint.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                if (prefix == "/run" && mountPoint.StartsWith("/run/media/", StringComparison.Ordinal))
                    return false;
                return true;
            }
        }
        return false;
    }

    private static bool IsInteresting(string fsType)
        => RealFileSystems.Contains(fsType) ||
           fsType.StartsWith("fuse.", StringComparison.OrdinalIgnoreCase);

    private static string GetVolumeLabel(string mountPoint)
    {
        try
        {
            var drive = new DriveInfo(mountPoint);
            return drive.IsReady ? drive.VolumeLabel : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string UnescapeMount(string value)
    {
        if (!value.Contains('\\'))
            return value;
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 3 < value.Length &&
                value[i + 1] is >= '0' and <= '7' &&
                value[i + 2] is >= '0' and <= '7' &&
                value[i + 3] is >= '0' and <= '7')
            {
                var code = (value[i + 1] - '0') * 64 + (value[i + 2] - '0') * 8 + (value[i + 3] - '0');
                builder.Append((char)code);
                i += 3;
            }
            else
            {
                builder.Append(value[i]);
            }
        }
        return builder.ToString();
    }

    private static IReadOnlyList<VolumeInfo> GetDriveInfoVolumes(bool includeHidden)
    {
        var result = new List<VolumeInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                    continue;
                var mountPoint = drive.RootDirectory.FullName;

                if (OperatingSystem.IsMacOS() && !includeHidden && !IsVisibleMacVolume(mountPoint))
                    continue;

                var isNetwork = drive.DriveType == DriveType.Network;
                var isOptical = drive.DriveType == DriveType.CDRom;
                var isRemovable = drive.DriveType == DriveType.Removable || isOptical;
                var isSystem = OperatingSystem.IsWindows()
                    ? IsWindowsSystemVolume(mountPoint)
                    : OperatingSystem.IsMacOS() && mountPoint == "/";
                var kind = isSystem
                    ? VolumeKind.System
                    : isNetwork
                        ? VolumeKind.Network
                        : isOptical
                            ? VolumeKind.Optical
                            : isRemovable ? VolumeKind.Removable : VolumeKind.Fixed;
                var name = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? (drive.Name.TrimEnd('\\', '/') is { Length: > 0 } n ? n : drive.Name)
                    : drive.VolumeLabel;
                result.Add(new VolumeInfo(name, mountPoint, drive.DriveFormat, isRemovable, isNetwork,
                    isSystem, drive.AvailableFreeSpace, drive.TotalSize)
                {
                    Kind = kind,
                    Source = drive.Name,
                    Device = mountPoint,
                });
            }
            catch
            {
                // Ignore drives that disappear while enumerating.
            }
        }

        return result
            .OrderBy(v => KindOrder(v.Kind))
            .ThenBy(v => v.IsMounted ? 0 : 1)
            .ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static bool IsWindowsSystemVolume(string mountPoint)
    {
        try
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var systemRoot = Path.GetPathRoot(windows) ?? Environment.SystemDirectory;
            return string.Equals(NormalizeMountPoint(mountPoint), NormalizeMountPoint(systemRoot),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static IReadOnlyList<VolumeInfo> GetMacVolumes(bool includeHidden)
    {
        var result = new List<VolumeInfo>();
        var driveByMount = new Dictionary<string, DriveInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                    continue;
                var mountPoint = NormalizeMountPoint(drive.RootDirectory.FullName);
                driveByMount[mountPoint] = drive;
            }
            catch
            {
                // Ignore drives that disappear while enumerating.
            }
        }

        var mountEntries = new List<MacMountEntry>();
        try
        {
            var mount = FindExecutable("mount") ?? "/sbin/mount";
            var captured = RunCapture(mount, [], 3000);
            if (captured.ExitCode != 0)
                return RunGetVolumesFallback(includeHidden);
            foreach (var line in captured.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var entry = ParseMacMountEntry(line);
                if (entry is not null)
                    mountEntries.Add(entry);
            }
        }
        catch
        {
            return RunGetVolumesFallback(includeHidden);
        }

        var entriesByMount = new Dictionary<string, MacMountEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in mountEntries)
        {
            var mountPoint = NormalizeMountPoint(entry.MountPoint);
            entriesByMount[mountPoint] = entry;
        }

        var mountPoints = new HashSet<string>(driveByMount.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in mountEntries)
        {
            var mountPoint = NormalizeMountPoint(entry.MountPoint);
            if (mountPoint == "/" || mountPoint.StartsWith("/Volumes/", StringComparison.OrdinalIgnoreCase))
                mountPoints.Add(mountPoint);
        }

        var mountedImages = GetMacMountedImagePaths();
        foreach (var mountPoint in mountPoints)
        {
            if (!IsVisibleMacVolume(mountPoint))
                continue;
            entriesByMount.TryGetValue(mountPoint, out var mountEntry);
            driveByMount.TryGetValue(mountPoint, out var drive);
            if (mountEntry is not null && !includeHidden &&
                mountEntry.Options.Any(option => option.Equals("nobrowse", StringComparison.OrdinalIgnoreCase)))
                continue;
            if (drive is null && !Directory.Exists(mountPoint))
                continue;

            var fsType = !string.IsNullOrWhiteSpace(drive?.DriveFormat)
                ? drive!.DriveFormat
                : mountEntry?.FileSystemType ?? string.Empty;
            var isNetwork = IsNetworkFileSystem(fsType) ||
                            drive?.DriveType == DriveType.Network ||
                            mountEntry?.Source.StartsWith("//", StringComparison.Ordinal) == true;
            mountedImages.TryGetValue(mountPoint, out var imagePath);
            var isSystem = mountPoint == "/";
            var diskInfo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!isNetwork && !isSystem && string.IsNullOrWhiteSpace(imagePath))
                diskInfo = GetMacDiskInfo(mountPoint);
            if (string.IsNullOrWhiteSpace(imagePath) &&
                diskInfo.TryGetValue("Protocol", out var protocol) &&
                protocol.Contains("Disk Image", StringComparison.OrdinalIgnoreCase))
                imagePath = mountPoint;

            var isOptical = !isNetwork &&
                (drive?.DriveType == DriveType.CDRom ||
                 fsType.Equals("iso9660", StringComparison.OrdinalIgnoreCase) ||
                 fsType.Equals("udf", StringComparison.OrdinalIgnoreCase) ||
                 diskInfo.TryGetValue("Protocol", out var opticalProtocol) &&
                 opticalProtocol.Contains("Optical", StringComparison.OrdinalIgnoreCase));
            var removable = !isNetwork && !isSystem &&
                (drive?.DriveType is DriveType.Removable or DriveType.CDRom ||
                 diskInfo.TryGetValue("Removable Media", out var removableText) &&
                 removableText.Contains("Removable", StringComparison.OrdinalIgnoreCase) ||
                 diskInfo.TryGetValue("Device Location", out var location) &&
                 location.Equals("External", StringComparison.OrdinalIgnoreCase) ||
                 diskInfo.TryGetValue("Ejectable", out var ejectable) &&
                 ejectable.Equals("Yes", StringComparison.OrdinalIgnoreCase));
            var kind = isSystem
                ? VolumeKind.System
                : isNetwork
                    ? VolumeKind.Network
                    : !string.IsNullOrWhiteSpace(imagePath)
                        ? VolumeKind.DiskImage
                        : isOptical
                            ? VolumeKind.Optical
                            : removable ? VolumeKind.Removable : VolumeKind.Fixed;

            var volumeLabel = drive?.VolumeLabel;
            if (!IsUsableMacLabel(volumeLabel, mountPoint) &&
                diskInfo.TryGetValue("Volume Name", out var diskName) &&
                IsUsableMacLabel(diskName, mountPoint))
                volumeLabel = diskName;
            else if (!IsUsableMacLabel(volumeLabel, mountPoint))
                volumeLabel = null;
            string name;
            if (isSystem)
                name = string.IsNullOrWhiteSpace(volumeLabel) ? L10n.T("系统") : volumeLabel;
            else if (!string.IsNullOrWhiteSpace(volumeLabel))
                name = volumeLabel;
            else if (mountPoint.StartsWith("/Volumes/", StringComparison.OrdinalIgnoreCase))
                name = Path.GetFileName(mountPoint.TrimEnd('/'));
            else if (drive is not null && !string.IsNullOrWhiteSpace(drive.Name.TrimEnd('\\', '/')))
                name = drive.Name.TrimEnd('\\', '/');
            else
                name = mountPoint;
            if (string.IsNullOrWhiteSpace(name) || name == "/")
                name = L10n.T("系统");

            var device = string.Empty;
            if (diskInfo.TryGetValue("Device Node", out var deviceNode))
                device = deviceNode;
            if (string.IsNullOrWhiteSpace(device) && mountEntry is not null &&
                mountEntry.Source.StartsWith("/dev/", StringComparison.Ordinal))
                device = mountEntry.Source;

            long? free = null, total = null;
            try
            {
                var volumeDrive = drive ?? new DriveInfo(mountPoint);
                if (volumeDrive.IsReady)
                {
                    free = volumeDrive.AvailableFreeSpace;
                    total = volumeDrive.TotalSize;
                }
            }
            catch
            {
                // Some mounts do not expose DriveInfo capacity.
            }

            result.Add(new VolumeInfo(name, mountPoint, fsType,
                kind is VolumeKind.Removable or VolumeKind.DiskImage or VolumeKind.Optical,
                isNetwork, isSystem, free, total)
            {
                Device = device,
                Kind = kind,
                Source = mountEntry?.Source ?? string.Empty,
                ImagePath = imagePath ?? string.Empty,
            });
        }

        return result
            .OrderBy(v => KindOrder(v.Kind))
            .ThenBy(v => v.IsMounted ? 0 : 1)
            .ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<VolumeInfo> RunGetVolumesFallback(bool includeHidden)
    {
        var result = new List<VolumeInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                    continue;
                var mountPoint = drive.RootDirectory.FullName;
                if (!includeHidden && !IsVisibleMacVolume(mountPoint))
                    continue;
                var isNetwork = drive.DriveType == DriveType.Network;
                var isRemovable = drive.DriveType is DriveType.Removable or DriveType.CDRom;
                var isSystem = mountPoint == "/";
                var name = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? Path.GetFileName(mountPoint.TrimEnd('/'))
                    : drive.VolumeLabel;
                result.Add(new VolumeInfo(name, mountPoint, drive.DriveFormat, isRemovable, isNetwork,
                    isSystem, drive.AvailableFreeSpace, drive.TotalSize)
                {
                    Kind = isSystem ? VolumeKind.System : isNetwork
                        ? VolumeKind.Network : isRemovable ? VolumeKind.Removable : VolumeKind.Fixed,
                });
            }
            catch
            {
                // Ignore drives that disappear while enumerating.
            }
        }
        return result;
    }

    private sealed record MacMountEntry(string Source, string MountPoint,
        string FileSystemType, string[] Options);

    private static MacMountEntry? ParseMacMountEntry(string line)
    {
        var onIndex = line.IndexOf(" on ", StringComparison.Ordinal);
        if (onIndex <= 0)
            return null;
        var source = UnescapeMount(line[..onIndex].Trim());
        var rest = line[(onIndex + 4)..];
        var openIndex = rest.LastIndexOf(" (", StringComparison.Ordinal);
        if (openIndex <= 0)
            return null;
        var mountPoint = UnescapeMount(rest[..openIndex].Trim());
        var meta = rest[(openIndex + 2)..].Trim();
        if (meta.EndsWith(')'))
            meta = meta[..^1];
        var parts = meta.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;
        return new MacMountEntry(source, mountPoint, parts[0], parts.Skip(1).ToArray());
    }

    private static bool IsNetworkFileSystem(string fsType)
    {
        if (string.IsNullOrWhiteSpace(fsType))
            return false;
        return fsType.Equals("smbfs", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("cifs", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("smb3", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("nfs", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("nfs4", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("afpfs", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("webdav", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("davfs", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("davfs2", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("sshfs", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("9p", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("osxfuse", StringComparison.OrdinalIgnoreCase) ||
               fsType.Equals("macfuse", StringComparison.OrdinalIgnoreCase) ||
               fsType.StartsWith("fuse.", StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> GetMacDiskInfo(string mountPoint)
    {
        var info = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var diskutil = FindExecutable("diskutil");
            if (diskutil is null)
                return info;
            var captured = RunCapture(diskutil, ["info", mountPoint], 4000);
            if (captured.ExitCode != 0)
                return info;
            foreach (var line in captured.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = line.IndexOf(':');
                if (colon <= 0)
                    continue;
                var key = line[..colon].Trim();
                var value = line[(colon + 1)..].Trim();
                if (key.Length > 0 && value.Length > 0 && !info.ContainsKey(key))
                    info[key] = value;
            }
        }
        catch
        {
            // diskutil metadata is optional.
        }
        return info;
    }

    private static Dictionary<string, string> GetMacMountedImagePaths()
    {
        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var hdiutil = FindExecutable("hdiutil");
            var plutil = FindExecutable("plutil");
            if (hdiutil is null || plutil is null)
                return images;
            var plist = RunCapture(hdiutil, ["info", "-plist"], 4000);
            if (plist.ExitCode != 0 || string.IsNullOrWhiteSpace(plist.Output))
                return images;
            var json = RunCapture(plutil, ["-convert", "json", "-o", "-", "--", "-"], 4000,
                plist.Output);
            if (json.ExitCode != 0 || string.IsNullOrWhiteSpace(json.Output))
                return images;

            using var document = JsonDocument.Parse(json.Output);
            if (!document.RootElement.TryGetProperty("images", out var imageArray))
                return images;
            foreach (var image in imageArray.EnumerateArray())
            {
                var imagePath = GetString(image, "image-path") ?? string.Empty;
                if (!image.TryGetProperty("system-entities", out var entities))
                    continue;
                foreach (var entity in entities.EnumerateArray())
                {
                    var mountPoint = GetString(entity, "mount-point");
                    if (!string.IsNullOrWhiteSpace(mountPoint))
                        images[NormalizeMountPoint(mountPoint)] = imagePath;
                }
            }
        }
        catch
        {
            // hdiutil info is optional; diskutil can still detect disk images.
        }
        return images;
    }

    private static (int ExitCode, string Output, string Error) RunCapture(string executable,
        IReadOnlyList<string> arguments, int timeoutMilliseconds, string? input = null)
    {
        try
        {
            var start = new ProcessStartInfo(executable)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = input is not null,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null)
                return (-1, string.Empty, string.Empty);
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (input is not null)
            {
                process.StandardInput.Write(input);
                process.StandardInput.Close();
            }
            if (!process.WaitForExit(timeoutMilliseconds))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return (-1, string.Empty, "timeout");
            }
            return (process.ExitCode, outputTask.GetAwaiter().GetResult(),
                errorTask.GetAwaiter().GetResult());
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }
    }

    private static bool IsUsableMacLabel(string? label, string mountPoint)
    {
        if (string.IsNullOrWhiteSpace(label))
            return false;
        label = label.Trim();
        if (label == "/" || label.StartsWith("/Volumes/", StringComparison.OrdinalIgnoreCase) ||
            label.Equals(mountPoint, StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    private static int KindOrder(VolumeKind kind) => kind switch
    {
        VolumeKind.System => 0,
        VolumeKind.Fixed => 1,
        VolumeKind.Removable => 2,
        VolumeKind.DiskImage => 3,
        VolumeKind.Optical => 4,
        VolumeKind.Network => 5,
        _ => 6,
    };

    private static bool IsVisibleMacVolume(string mountPoint)
    {
        mountPoint = NormalizeMountPoint(mountPoint);
        if (mountPoint == "/")
            return true;
        if (!mountPoint.StartsWith("/Volumes/", StringComparison.OrdinalIgnoreCase))
            return false;

        // Time Machine's private snapshot volume is not a useful disk entry.
        var name = Path.GetFileName(mountPoint.TrimEnd('/'));
        return !name.Equals(".timemachine", StringComparison.OrdinalIgnoreCase);
    }

    private const uint IoctlStorageEjectMedia = 0x002D4808;

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode,
        SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess,
        uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode,
        IntPtr lpInBuffer, uint nInBufferSize, IntPtr lpOutBuffer, uint nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("mpr.dll", EntryPoint = "WNetCancelConnection2W", CharSet = CharSet.Unicode,
        ExactSpelling = true)]
    private static extern uint WNetCancelConnection2(string lpName, uint dwFlags,
        [MarshalAs(UnmanagedType.Bool)] bool fForce);
}
