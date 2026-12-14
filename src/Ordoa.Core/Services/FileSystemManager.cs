using System.Collections.Concurrent;
using Ordoa.Core.Abstractions;
using Ordoa.Core.FileSystems;
using Ordoa.Core.FileSystems.Remote;
using Ordoa.Core.Models;
using Ordoa.Core.Localization;

namespace Ordoa.Core.Services;

/// <summary>Caches remote sessions and coordinates connection profiles with credentials.</summary>
public sealed class FileSystemManager : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<Task<IFileSystem>>> _sessions = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _manageGate = new(1, 1);
    private readonly SemaphoreSlim _reconnectGate = new(1, 1);

    public FileSystemManager(ConnectionStore? connections = null, ICredentialStore? credentials = null)
    {
        Connections = connections ?? new ConnectionStore();
        Credentials = credentials ?? new CredentialStore();
    }

    public ConnectionStore Connections { get; }
    public ICredentialStore Credentials { get; }
    public IFileSystem Local => LocalFileSystem.Instance;

    public FileSystemCapabilities LocalCapabilities => LocalFileSystem.Instance.Capabilities;

    public async Task<IFileSystem> ConnectAsync(ConnectionProfile profile, string? passwordOverride = null,
        bool savePassword = true, CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? jumpPasswords = null)
    {
        if (profile.Protocol == RemoteProtocol.Ftp || profile.Protocol == RemoteProtocol.Ftps ||
            profile.Protocol == RemoteProtocol.Sftp || profile.Protocol == RemoteProtocol.Smb ||
            profile.Protocol == RemoteProtocol.WebDav || profile.Protocol == RemoteProtocol.S3)
        {
            while (true)
            {
                if (_sessions.TryGetValue(profile.Id, out var existing))
                {
                    try
                    {
                        return await existing.Value.ConfigureAwait(false);
                    }
                    catch
                    {
                        RemoveSession(profile.Id, existing);
                    }
                }

                var lazy = new Lazy<Task<IFileSystem>>(() => ConnectCoreAsync(profile, passwordOverride,
                    savePassword, cancellationToken, jumpPasswords));
                if (!_sessions.TryAdd(profile.Id, lazy))
                    continue;

                try
                {
                    return await lazy.Value.ConfigureAwait(false);
                }
                catch
                {
                    RemoveSession(profile.Id, lazy);
                    throw;
                }
            }
        }

        return Local;
    }

    public Task<IFileSystem> ConnectByIdAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        var profile = Connections.Get(connectionId)
            ?? throw new InvalidOperationException(L10n.T("找不到保存的远程连接"));
        return ConnectAsync(profile, null, profile.SavePassword, cancellationToken);
    }

    public IFileSystem? GetCached(string connectionId)
    {
        if (_sessions.TryGetValue(connectionId, out var lazy) && lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully)
            return lazy.Value.Result;
        return null;
    }

    public bool IsConnected(string connectionId)
        => _sessions.TryGetValue(connectionId, out var lazy) && lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully;

    /// <summary>Replace a broken remote session, reusing a newer one if another pane already reconnected.</summary>
    public async Task<IFileSystem> ReconnectAsync(string connectionId, IFileSystem current,
        CancellationToken cancellationToken = default)
    {
        await _reconnectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ConnectionProfile? profile = null;
            IFileSystem? old = null;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_sessions.TryGetValue(connectionId, out var existing))
                {
                    IFileSystem? existingFileSystem;
                    try
                    {
                        existingFileSystem = await existing.Value.ConfigureAwait(false);
                    }
                    catch
                    {
                        RemoveSession(connectionId, existing);
                        continue;
                    }

                    if (!ReferenceEquals(existingFileSystem, current))
                        return existingFileSystem;

                    profile = Connections.Get(connectionId)
                        ?? throw new InvalidOperationException(L10n.T("找不到保存的远程连接"));
                    if (!RemoveSession(connectionId, existing))
                    {
                        profile = null;
                        continue;
                    }
                    old = existingFileSystem;
                    break;
                }

                profile = Connections.Get(connectionId)
                    ?? throw new InvalidOperationException(L10n.T("找不到保存的远程连接"));
                break;
            }

            var fileSystem = await ConnectAsync(profile, null, profile.SavePassword, cancellationToken)
                .ConfigureAwait(false);
            if (old is not null && !ReferenceEquals(old, fileSystem))
            {
                try { await old.DisposeAsync().ConfigureAwait(false); }
                catch { /* ignore */ }
            }
            return fileSystem;
        }
        finally
        {
            _reconnectGate.Release();
        }
    }

    public async Task DisconnectAsync(string connectionId)
    {
        if (_sessions.TryRemove(connectionId, out var lazy) && lazy.IsValueCreated)
        {
            try
            {
                var fs = await lazy.Value.ConfigureAwait(false);
                await fs.DisposeAsync().ConfigureAwait(false);
            }
            catch { /* ignore */ }
        }
    }

    public async Task TestAsync(ConnectionProfile profile, string password,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? jumpPasswords = null)
    {
        var fs = await OpenAsync(profile, password, cancellationToken, jumpPasswords).ConfigureAwait(false);
        try
        {
            var path = profile.NormalizeInitialPath(profile.InitialPath);
            if (!fs.IsRoot(path) || profile.Protocol is RemoteProtocol.Smb or RemoteProtocol.WebDav or RemoteProtocol.S3)
            {
                try
                {
                    await fs.ListAsync(path, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException && path != fs.RootPath)
                {
                    // Fall back to the root so a wrong start folder does not hide a working connection.
                    await fs.ListAsync(fs.RootPath, cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                await fs.ListAsync(fs.RootPath, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            await fs.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async Task SaveProfileAsync(ConnectionProfile profile, string? password, bool deletePassword = false,
        IReadOnlyDictionary<string, string>? jumpPasswords = null,
        CancellationToken cancellationToken = default)
    {
        await _manageGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (deletePassword || !profile.SavePassword || profile.Anonymous || UsesSshAgent(profile))
            {
                await Credentials.DeletePasswordAsync(profile.Id, cancellationToken).ConfigureAwait(false);
            }
            else if (password is not null)
            {
                if (password.Length == 0)
                    await Credentials.DeletePasswordAsync(profile.Id, cancellationToken).ConfigureAwait(false);
                else
                    await Credentials.SetPasswordAsync(profile.Id, password, cancellationToken).ConfigureAwait(false);
            }

            if (jumpPasswords is not null)
            {
                foreach (var jump in profile.SshJumps ?? [])
                {
                    if (jumpPasswords.TryGetValue(jump.Id, out var secret) && secret.Length > 0)
                        await Credentials.SetPasswordAsync(jump.Id, secret, cancellationToken).ConfigureAwait(false);
                    else
                        await Credentials.DeletePasswordAsync(jump.Id, cancellationToken).ConfigureAwait(false);
                }
            }

            var previous = Connections.Get(profile.Id);
            if (previous is not null)
            {
                var currentIds = (profile.SshJumps ?? [])
                    .Select(jump => jump.Id)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var removed in (previous.SshJumps ?? []).Where(jump => !currentIds.Contains(jump.Id)))
                    await Credentials.DeletePasswordAsync(removed.Id, cancellationToken).ConfigureAwait(false);
            }

            Connections.Save(profile);
        }
        finally
        {
            _manageGate.Release();
        }
    }

    public ConnectionProfile? DuplicateProfile(string connectionId)
    {
        var source = Connections.Get(connectionId);
        if (source is null)
            return null;

        var clone = source.Clone();
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name = UniqueProfileName(source.Name);
        clone.LastError = null;
        clone.SavePassword = false;
        Connections.Save(clone);
        return clone;
    }

    private string UniqueProfileName(string name)
    {
        var baseName = string.IsNullOrWhiteSpace(name)
            ? L10n.T("远程连接")
            : $"{name} {L10n.T("副本")}";
        var candidate = baseName;
        var existing = Connections.GetAll()
            .Select(profile => profile.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var index = 2;
        while (existing.Contains(candidate))
            candidate = $"{baseName} ({index++})";
        return candidate;
    }

    public async Task RemoveProfileAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        var profile = Connections.Get(connectionId);
        await DisconnectAsync(connectionId).ConfigureAwait(false);
        await Credentials.DeletePasswordAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (profile is not null)
        {
            foreach (var jump in profile.SshJumps ?? [])
                await Credentials.DeletePasswordAsync(jump.Id, cancellationToken).ConfigureAwait(false);
        }
        Connections.Remove(connectionId);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var key in _sessions.Keys.ToList())
        {
            if (_sessions.TryRemove(key, out var lazy) && lazy.IsValueCreated)
            {
                try
                {
                    var fs = await lazy.Value.ConfigureAwait(false);
                    await fs.DisposeAsync().ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }
        }
        _manageGate.Dispose();
        _reconnectGate.Dispose();
    }

    private bool RemoveSession(string connectionId, Lazy<Task<IFileSystem>> lazy)
        => ((ICollection<KeyValuePair<string, Lazy<Task<IFileSystem>>>>)_sessions)
            .Remove(new KeyValuePair<string, Lazy<Task<IFileSystem>>>(connectionId, lazy));

    private async Task<IFileSystem> ConnectCoreAsync(ConnectionProfile profile, string? passwordOverride,
        bool savePassword, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? jumpPasswords = null)
    {
        var password = passwordOverride;
        if (password is null && !profile.Anonymous && !UsesSshAgent(profile))
        {
            password = await Credentials.GetPasswordAsync(profile.Id, cancellationToken).ConfigureAwait(false);
        }
        password ??= string.Empty;

        jumpPasswords ??= await LoadJumpPasswordsAsync(profile, cancellationToken).ConfigureAwait(false);
        var fs = await OpenAsync(profile, password, cancellationToken, jumpPasswords).ConfigureAwait(false);
        var effectivePassword = password;

        try
        {
            if (fs is SftpFileSystem sftp)
            {
                var hostKeyChanged = false;
                if (sftp.HostKeyAccepted &&
                    !string.Equals(profile.HostKeyFingerprint, sftp.HostKeyFingerprint, StringComparison.Ordinal))
                {
                    profile.HostKeyFingerprint = sftp.HostKeyFingerprint;
                    hostKeyChanged = true;
                }
                foreach (var jump in profile.SshJumps ?? [])
                {
                    if (!sftp.JumpHostKeyFingerprints.TryGetValue(jump.Id, out var fingerprint) ||
                        string.Equals(jump.HostKeyFingerprint, fingerprint, StringComparison.Ordinal))
                        continue;
                    jump.HostKeyFingerprint = fingerprint;
                    hostKeyChanged = true;
                }
                if (hostKeyChanged && Connections.Get(profile.Id) is not null)
                    Connections.Save(profile);
            }

            try
            {
                if (profile.SavePassword && savePassword && !profile.Anonymous && !UsesSshAgent(profile) &&
                    effectivePassword.Length > 0)
                {
                    await Credentials.SetPasswordAsync(profile.Id, effectivePassword, cancellationToken).ConfigureAwait(false);
                }
                else if (!profile.SavePassword || string.IsNullOrEmpty(effectivePassword))
                    await Credentials.DeletePasswordAsync(profile.Id, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn("保存远程连接密码失败，连接仍然可用", ex);
            }

            Log.Info($"已连接 {profile.ProtocolLabel} {profile.DisplayTarget} ({profile.Name})");
            return fs;
        }
        catch
        {
            await fs.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<Dictionary<string, string>> LoadJumpPasswordsAsync(ConnectionProfile profile,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var jump in profile.SshJumps ?? [])
        {
            if (jump.SshAuth == SshAuthMethod.Agent)
                continue;
            var secret = await Credentials.GetPasswordAsync(jump.Id, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(secret))
                result[jump.Id] = secret;
        }
        return result;
    }

    private static bool UsesSshAgent(ConnectionProfile profile)
        => profile.Protocol == RemoteProtocol.Sftp && profile.SshAuth == SshAuthMethod.Agent;

    private static async Task<IFileSystem> OpenAsync(ConnectionProfile profile, string password,
        CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? jumpPasswords = null)
    {
        var safeProfile = profile.Clone();
        if (string.IsNullOrWhiteSpace(safeProfile.Host))
            throw new ArgumentException(L10n.T("服务器地址不能为空"));
        if (safeProfile.Protocol == RemoteProtocol.S3 &&
            string.IsNullOrWhiteSpace(safeProfile.S3Bucket))
        {
            throw new ArgumentException(L10n.T("S3 Bucket 不能为空"));
        }

        IFileSystem fs = safeProfile.Protocol switch
        {
            RemoteProtocol.Ftp or RemoteProtocol.Ftps => await FtpFileSystem.ConnectAsync(safeProfile, password, cancellationToken)
                .ConfigureAwait(false),
            RemoteProtocol.Sftp => await SftpFileSystem.ConnectAsync(safeProfile, password, cancellationToken,
                    jumpPasswords).ConfigureAwait(false),
            RemoteProtocol.Smb => await SmbFileSystem.ConnectAsync(safeProfile, password, cancellationToken)
                .ConfigureAwait(false),
            RemoteProtocol.WebDav => await WebDavFileSystem.ConnectAsync(safeProfile, password, cancellationToken)
                .ConfigureAwait(false),
            RemoteProtocol.S3 => await S3FileSystem.ConnectAsync(safeProfile, password, cancellationToken)
                .ConfigureAwait(false),
            _ => throw new NotSupportedException($"不支持的协议: {safeProfile.Protocol}"),
        };

        return fs;
    }
}
