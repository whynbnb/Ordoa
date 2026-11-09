using System.Runtime.InteropServices;
using System.Text;

namespace Ordoa.Core.Util;

public enum MacPermissionState
{
    Granted,
    Denied,
    NotDetermined,
    Unavailable,
}

/// <summary>
/// Read-only checks for the two macOS permissions used by the trash view.
/// Full Disk Access has no requesting API; Automation can be requested through
/// the public (deprecated) Apple Events API or by sending a minimal event.
/// </summary>
public static class MacPermissions
{
    private const uint TypeApplicationBundleId = 0x62756E64; // 'bund'
    private const uint TypeWildCard = 0x2A2A2A2A;            // '****'
    private const int ErrAEEventNotPermitted = -1743;
    private const int ErrAEEventWouldRequireUserConsent = -1744;

    /// <summary>
    /// Full Disk Access is not queryable directly. Opening the user's Trash is
    /// a reliable proxy: TCC blocks its directory enumeration until access is
    /// granted, regardless of whether the Trash is empty.
    /// </summary>
    public static MacPermissionState CheckFullDiskAccess()
    {
        if (!OperatingSystem.IsMacOS())
            return MacPermissionState.Unavailable;

        var trash = Path.Combine(AppPaths.Home, ".Trash");
        try
        {
            if (!Directory.Exists(trash))
                return MacPermissionState.NotDetermined;

            using var enumerator = Directory.EnumerateFileSystemEntries(trash).GetEnumerator();
            _ = enumerator.MoveNext();
            return MacPermissionState.Granted;
        }
        catch (UnauthorizedAccessException)
        {
            return MacPermissionState.Denied;
        }
        catch (IOException)
        {
            return MacPermissionState.Denied;
        }
        catch
        {
            return MacPermissionState.Unavailable;
        }
    }

    /// <summary>
    /// Asks the Apple Events API for the current Automation consent without
    /// showing a prompt. Finder does not need to be running for the grant
    /// state itself; a missing Finder is reported as unavailable.
    /// </summary>
    public static MacPermissionState CheckFinderAutomation()
    {
        if (!OperatingSystem.IsMacOS())
            return MacPermissionState.Unavailable;

        try
        {
            var bundleId = Encoding.UTF8.GetBytes("com.apple.finder");
            var create = AECreateDesc(TypeApplicationBundleId, bundleId, bundleId.Length, out var target);
            if (create != 0)
                return MacPermissionState.Unavailable;

            try
            {
                var status = AEDeterminePermissionToAutomateTarget(ref target, TypeWildCard,
                    TypeWildCard, askUserIfNeeded: false);
                return status switch
                {
                    0 => MacPermissionState.Granted,
                    ErrAEEventNotPermitted => MacPermissionState.Denied,
                    ErrAEEventWouldRequireUserConsent => MacPermissionState.NotDetermined,
                    _ => MacPermissionState.Unavailable,
                };
            }
            finally
            {
                try { AEDisposeDesc(ref target); } catch { /* ignore */ }
            }
        }
        catch (DllNotFoundException)
        {
            return MacPermissionState.Unavailable;
        }
        catch (EntryPointNotFoundException)
        {
            return MacPermissionState.Unavailable;
        }
        catch
        {
            return MacPermissionState.Unavailable;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AEDesc
    {
        public uint DescriptorType;
        public IntPtr DataHandle;
    }

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern int AECreateDesc(uint typeCode, byte[] dataPtr, int dataSize,
        out AEDesc result);

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern int AEDeterminePermissionToAutomateTarget(ref AEDesc target,
        uint theAEEventClass, uint theAEEventID,
        [MarshalAs(UnmanagedType.U1)] bool askUserIfNeeded);

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern int AEDisposeDesc(ref AEDesc desc);
}
