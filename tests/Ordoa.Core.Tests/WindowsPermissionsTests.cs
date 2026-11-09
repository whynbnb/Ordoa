using Ordoa.Core.Util;

namespace Ordoa.Core.Tests;

public sealed class WindowsPermissionsTests
{
    [Fact]
    public void NonWindowsHostsReportUnknownInsteadOfThrowing()
    {
        if (OperatingSystem.IsWindows())
            return;

        Assert.Equal(WindowsRecycleBinPolicy.Unknown, WindowsPermissions.CheckRecycleBinPolicy());
        Assert.Equal(WindowsControlledFolderAccess.Unknown,
            WindowsPermissions.CheckControlledFolderAccess());
        Assert.False(WindowsPermissions.IsElevated);
    }
}
