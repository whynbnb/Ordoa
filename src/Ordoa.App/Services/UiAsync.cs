using Ordoa.Core.Localization;
using Ordoa.Core.Services;

namespace Ordoa.App.Services;

/// <summary>Runs async UI event handlers with one consistent error boundary.</summary>
public static class UiAsync
{
    public static async void Run(Func<Task> action, string? context = null)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // User cancellation or a closing window is not an error.
        }
        catch (Exception ex)
        {
            Log.Error(context ?? "界面操作失败", ex);
            try
            {
                if (Ordoa.App.App.Services?.Dialogs is { } dialogs)
                    await dialogs.ShowErrorAsync(L10n.T("操作失败"), ex.Message).ConfigureAwait(true);
            }
            catch (Exception notifyError)
            {
                Log.Warn("无法显示错误提示", notifyError);
            }
        }
    }
}
