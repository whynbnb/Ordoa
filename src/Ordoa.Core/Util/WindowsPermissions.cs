using System.Security.Principal;

namespace Ordoa.Core.Util;

public enum WindowsRecycleBinPolicy
{
    Enabled,
    SomeDrivesBypass,
    Disabled,
    Unknown,
}

public enum WindowsControlledFolderAccess
{
    Disabled,
    Enabled,
    Audit,
    Unknown,
}

/// <summary>
/// Windows has no single file-access permission to request: ACLs are checked
/// per object and UAC only appears when an operation is elevated. These checks
/// expose the state that commonly makes deletion or saving fail so Settings can
/// point the user at the right Windows Security page.
/// </summary>
public static class WindowsPermissions
{
    public static bool IsElevated
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    public static WindowsRecycleBinPolicy CheckRecycleBinPolicy()
    {
        if (!OperatingSystem.IsWindows())
            return WindowsRecycleBinPolicy.Unknown;

        try
        {
            // Group Policy can disable the Recycle Bin entirely.
            foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
            {
                using var explorer = root.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer");
                if (IsTruthy(explorer?.GetValue("NoRecycleFiles")))
                    return WindowsRecycleBinPolicy.Disabled;
            }

            // Per-volume "Don't move files to the Recycle Bin" setting.
            using var volumes = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume");
            if (volumes is not null)
            {
                foreach (var name in volumes.GetSubKeyNames())
                {
                    using var volume = volumes.OpenSubKey(name);
                    if (IsTruthy(volume?.GetValue("NukeOnDelete")))
                        return WindowsRecycleBinPolicy.SomeDrivesBypass;
                }
            }

            return WindowsRecycleBinPolicy.Enabled;
        }
        catch
        {
            return WindowsRecycleBinPolicy.Unknown;
        }
    }

    private static bool IsTruthy(object? value)
        => value switch
        {
            int number => number != 0,
            long number => number != 0,
            string text => text == "1" ||
                           bool.TryParse(text, out var parsed) && parsed,
            _ => false,
        };

    public static WindowsControlledFolderAccess CheckControlledFolderAccess()
    {
        if (!OperatingSystem.IsWindows())
            return WindowsControlledFolderAccess.Unknown;

        try
        {
            var paths = new[]
            {
                @"SOFTWARE\Microsoft\Windows Defender\Windows Defender Exploit Guard\Controlled Folder Access",
                @"SOFTWARE\Policies\Microsoft\Windows Defender\Windows Defender Exploit Guard\Controlled Folder Access",
            };

            foreach (var path in paths)
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path);
                var raw = key?.GetValue("EnableControlledFolderAccess");
                if (raw is null)
                    continue;
                var value = raw is int number ? number : int.TryParse(raw.ToString(), out var parsed) ? parsed : 0;
                return value switch
                {
                    1 => WindowsControlledFolderAccess.Enabled,
                    2 => WindowsControlledFolderAccess.Audit,
                    _ => WindowsControlledFolderAccess.Disabled,
                };
            }

            return WindowsControlledFolderAccess.Disabled;
        }
        catch
        {
            return WindowsControlledFolderAccess.Unknown;
        }
    }
}
