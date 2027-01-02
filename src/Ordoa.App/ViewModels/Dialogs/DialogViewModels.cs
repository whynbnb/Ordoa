using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Ordoa.App.Services;
using Ordoa.Core.Models;
using Ordoa.Core.Services;
using Ordoa.Core.Util;
using Ordoa.Core.Localization;

namespace Ordoa.App.ViewModels.Dialogs;

public sealed class ConfirmDialogViewModel
{
    public required string TitleText { get; init; }
    public required string Message { get; init; }
    public string ConfirmText { get; init; } = L10n.T("确定");
    public string CancelText { get; init; } = L10n.T("取消");
    public bool Destructive { get; init; }
    public bool ShowCancel { get; init; } = true;
}

public sealed partial class PromptDialogViewModel : ObservableObject
{
    private readonly Func<string, string?>? _validate;

    public PromptDialogViewModel(string title, string label, string initial, Func<string, string?>? validate)
    {
        TitleText = title;
        Label = label;
        _value = initial;
        _validate = validate;
        Validate();
    }

    public string TitleText { get; }
    public string Label { get; }
    public string ConfirmText { get; init; } = L10n.T("确定");
    public string CancelText { get; init; } = L10n.T("取消");

    [ObservableProperty]
    private string _value;

    [ObservableProperty]
    private string? _validationError;

    public bool CanConfirm => string.IsNullOrEmpty(ValidationError);

    partial void OnValueChanged(string value) => Validate();

    private void Validate()
    {
        ValidationError = _validate?.Invoke(Value);
        OnPropertyChanged(nameof(CanConfirm));
    }
}

public sealed partial class SshJumpEditorViewModel : ObservableObject
{
    public SshJumpEditorViewModel(SshJumpProfile? profile = null, string? defaultUser = null)
    {
        Id = profile?.Id ?? Guid.NewGuid().ToString("N");
        _host = profile?.Host ?? string.Empty;
        _portText = profile is { Port: > 0 and not 22 } ? profile.Port.ToString() : string.Empty;
        _username = string.IsNullOrWhiteSpace(profile?.Username) ? defaultUser ?? string.Empty : profile.Username;
        _authIndex = (int)(profile?.SshAuth ?? SshAuthMethod.Agent);
        _privateKeyPath = profile?.PrivateKeyPath ?? string.Empty;
        HostKeyFingerprint = profile?.HostKeyFingerprint;
    }

    public string Id { get; }
    public string? HostKeyFingerprint { get; }

    [ObservableProperty]
    private string _host = string.Empty;

    [ObservableProperty]
    private string _portText = string.Empty;

    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPrivateKey))]
    [NotifyPropertyChangedFor(nameof(ShowPassword))]
    private int _authIndex;

    [ObservableProperty]
    private string _privateKeyPath = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    public IReadOnlyList<string> AuthModes { get; } =
        [L10n.T("密码"), L10n.T("私钥"), L10n.T("SSH Agent")];

    public bool ShowPrivateKey => AuthIndex == (int)SshAuthMethod.PrivateKey;
    public bool ShowPassword => AuthIndex != (int)SshAuthMethod.Agent;

    public SshJumpProfile ToProfile()
    {
        var port = int.TryParse(PortText, out var parsed) && parsed is > 0 and <= 65535 ? parsed : 22;
        return new SshJumpProfile
        {
            Id = Id,
            Host = Host.Trim(),
            Port = port,
            Username = Username.Trim(),
            SshAuth = (SshAuthMethod)Math.Clamp(AuthIndex, 0, 2),
            PrivateKeyPath = (PrivateKeyPath ?? string.Empty).Trim(),
            HostKeyFingerprint = HostKeyFingerprint,
        };
    }
}

public sealed partial class ConnectionDialogViewModel : ObservableObject
{
    private readonly ConnectionProfile _source;
    private readonly FileSystemManager _fileSystems;

    public ConnectionDialogViewModel(ConnectionProfile? preset, string? password, FileSystemManager fileSystems)
    {
        _source = preset?.Clone() ?? new ConnectionProfile
        {
            Protocol = RemoteProtocol.Sftp,
            InitialPath = "/",
            Secure = true,
            SavePassword = true,
        };
        _fileSystems = fileSystems;
        IsEditing = preset is not null;

        _name = _source.Name;
        _protocol = _source.Protocol;
        _host = _source.Host;
        _portText = _source.Port > 0 ? _source.Port.ToString() : string.Empty;
        _username = _source.Username;
        _password = password ?? string.Empty;
        _domain = _source.Domain;
        _initialPath = _source.NormalizeInitialPath(_source.InitialPath);
        _anonymous = _source.Anonymous;
        _savePassword = _source.SavePassword;
        _sshAuth = _source.SshAuth;
        _privateKeyPath = _source.PrivateKeyPath;
        _proxyJump = _source.ProxyJump;
        _secure = _source.Secure;
        _allowInvalidCertificate = _source.AllowInvalidCertificate;
        _s3Bucket = _source.S3Bucket;
        _s3Region = _source.S3Region;
        _s3UsePathStyle = _source.S3UsePathStyle;
        _s3SessionToken = _source.S3SessionToken;
        _saveProfile = true;
        foreach (var jump in _source.SshJumps)
            JumpHosts.Add(new SshJumpEditorViewModel(jump, _source.Username));
        if (JumpHosts.Count == 0 && !string.IsNullOrWhiteSpace(_source.ProxyJump))
            SyncJumpsFromProxyJump(_source.Username);
        ReloadSshProfiles();
    }

    public System.Collections.ObjectModel.ObservableCollection<SshConfigEntry> SshProfiles { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<SshJumpEditorViewModel> JumpHosts { get; } = [];
    public string SshConfigPath => SshConfigParser.DefaultPath;
    public bool HasSshProfiles => SshProfiles.Count > 0;

    [ObservableProperty]
    private SshConfigEntry? _selectedSshProfile;

    public void ReloadSshProfiles()
    {
        var selected = SelectedSshProfile?.Alias;
        SshProfiles.Clear();
        foreach (var entry in SshConfigParser.Load())
            SshProfiles.Add(entry);
        SelectedSshProfile = selected is null
            ? null
            : SshProfiles.FirstOrDefault(item => string.Equals(item.Alias, selected,
                StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(HasSshProfiles));
    }

    public void AddJumpHost()
    {
        if (JumpHosts.Count == 0 && !string.IsNullOrWhiteSpace(ProxyJump))
        {
            SyncJumpsFromProxyJump(Username);
            return;
        }
        JumpHosts.Add(new SshJumpEditorViewModel(defaultUser: Username));
    }

    public void RemoveJumpHost(SshJumpEditorViewModel? jump)
    {
        if (jump is not null)
            JumpHosts.Remove(jump);
    }

    public async Task LoadJumpSecretsAsync()
    {
        foreach (var jump in JumpHosts)
        {
            if ((SshAuthMethod)jump.AuthIndex == SshAuthMethod.Agent)
                continue;
            try
            {
                var secret = await _fileSystems.Credentials.GetPasswordAsync(jump.Id).ConfigureAwait(true);
                if (!string.IsNullOrEmpty(secret))
                    jump.Password = secret;
            }
            catch
            {
                // A missing keyring should not block editing the connection.
            }
        }
    }

    public Dictionary<string, string> GetJumpPasswords()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var jump in JumpHosts)
        {
            if ((SshAuthMethod)jump.AuthIndex == SshAuthMethod.Agent)
                continue;
            if (!string.IsNullOrEmpty(jump.Password))
                result[jump.Id] = jump.Password;
        }
        return result;
    }

    private void SyncJumpsFromProxyJump(string defaultUser)
    {
        JumpHosts.Clear();
        foreach (var hop in SshProxyJump.Parse(ProxyJump, defaultUser))
        {
            JumpHosts.Add(new SshJumpEditorViewModel(new SshJumpProfile
            {
                Host = hop.Host,
                Port = hop.Port,
                Username = hop.User,
                SshAuth = SshAuth,
                PrivateKeyPath = SshAuth == SshAuthMethod.PrivateKey ? PrivateKeyPath : string.Empty,
            }, defaultUser));
        }
    }

    partial void OnSelectedSshProfileChanged(SshConfigEntry? value)
    {
        if (value is null)
            return;

        Protocol = RemoteProtocol.Sftp;
        Host = value.HostName;
        PortText = value.Port == 22 ? string.Empty : value.Port.ToString();
        Username = value.User;
        if (string.IsNullOrWhiteSpace(Name) || Name.StartsWith("sftp://", StringComparison.OrdinalIgnoreCase))
            Name = value.Alias;
        InitialPath = "/";
        Anonymous = false;
        Secure = true;
        if (!string.IsNullOrWhiteSpace(value.IdentityFile) && File.Exists(value.IdentityFile))
        {
            SshAuth = SshAuthMethod.PrivateKey;
            PrivateKeyPath = value.IdentityFile;
        }
        else
        {
            SshAuth = SshAuthMethod.Agent;
            PrivateKeyPath = string.Empty;
        }
        ProxyJump = value.ProxyJump ?? string.Empty;
        JumpHosts.Clear();
        if (!string.IsNullOrWhiteSpace(ProxyJump))
            SyncJumpsFromProxyJump(value.User);
        ValidationMessage = null;
    }

    public bool IsEditing { get; }
    public string HeaderTitle => IsEditing ? L10n.T("编辑远程连接") : L10n.T("新建远程连接");
    public string HeaderSubtitle => Protocol switch
    {
        RemoteProtocol.Ftp => L10n.T("FTP · 文件传输协议"),
        RemoteProtocol.Ftps => L10n.T("FTPS · 加密 FTP"),
        RemoteProtocol.Sftp => L10n.T("SFTP · SSH 文件传输"),
        RemoteProtocol.Smb => L10n.T("SMB · Windows 共享"),
        RemoteProtocol.WebDav => L10n.T("WebDAV · 基于 HTTP 的文件访问"),
        RemoteProtocol.S3 => L10n.T("S3 · 对象存储"),
        _ => string.Empty,
    };

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderSubtitle))]
    [NotifyPropertyChangedFor(nameof(IsFtp))]
    [NotifyPropertyChangedFor(nameof(IsSmb))]
    [NotifyPropertyChangedFor(nameof(IsWebDav))]
    [NotifyPropertyChangedFor(nameof(DefaultPortText))]
    [NotifyPropertyChangedFor(nameof(HostLabel))]
    [NotifyPropertyChangedFor(nameof(UsernameLabel))]
    [NotifyPropertyChangedFor(nameof(SecureLabel))]
    [NotifyPropertyChangedFor(nameof(CanDiscover))]
    [NotifyPropertyChangedFor(nameof(ShowSecureToggle))]
    [NotifyPropertyChangedFor(nameof(ShowAnonymous))]
    [NotifyPropertyChangedFor(nameof(ShowTlsOptions))]
    [NotifyPropertyChangedFor(nameof(IsSftp))]
    [NotifyPropertyChangedFor(nameof(IsS3))]
    [NotifyPropertyChangedFor(nameof(ShowS3Fields))]
    [NotifyPropertyChangedFor(nameof(ShowSshAuth))]
    [NotifyPropertyChangedFor(nameof(ShowSecretField))]
    [NotifyPropertyChangedFor(nameof(ShowPrivateKeyField))]
    [NotifyPropertyChangedFor(nameof(ShowProxyJump))]
    [NotifyPropertyChangedFor(nameof(ShowAgentHint))]
    [NotifyPropertyChangedFor(nameof(ShowSaveSecret))]
    [NotifyPropertyChangedFor(nameof(ShowKnownHostsHint))]
    [NotifyPropertyChangedFor(nameof(SecretLabel))]
    [NotifyPropertyChangedFor(nameof(SecretPlaceholder))]
    [NotifyPropertyChangedFor(nameof(SaveSecretLabel))]
    [NotifyPropertyChangedFor(nameof(CanTest))]
    private RemoteProtocol _protocol;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTest))]
    private string _host;

    [ObservableProperty]
    private string _portText;

    [ObservableProperty]
    private string _username;

    [ObservableProperty]
    private string _password;

    [ObservableProperty]
    private string _domain;

    [ObservableProperty]
    private string _initialPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAuthFields))]
    [NotifyPropertyChangedFor(nameof(ShowSshAuth))]
    [NotifyPropertyChangedFor(nameof(ShowSecretField))]
    [NotifyPropertyChangedFor(nameof(ShowPrivateKeyField))]
    [NotifyPropertyChangedFor(nameof(ShowAgentHint))]
    [NotifyPropertyChangedFor(nameof(ShowSaveSecret))]
    private bool _anonymous;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSecretField))]
    [NotifyPropertyChangedFor(nameof(ShowPrivateKeyField))]
    [NotifyPropertyChangedFor(nameof(ShowAgentHint))]
    [NotifyPropertyChangedFor(nameof(ShowSaveSecret))]
    [NotifyPropertyChangedFor(nameof(SecretLabel))]
    [NotifyPropertyChangedFor(nameof(SecretPlaceholder))]
    [NotifyPropertyChangedFor(nameof(SaveSecretLabel))]
    private SshAuthMethod _sshAuth;

    [ObservableProperty]
    private string _privateKeyPath;

    [ObservableProperty]
    private string _proxyJump = string.Empty;

    [ObservableProperty]
    private bool _savePassword;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultPortText))]
    private bool _secure;

    [ObservableProperty]
    private bool _allowInvalidCertificate;

    [ObservableProperty]
    private string _s3Bucket = string.Empty;

    [ObservableProperty]
    private string _s3Region = "us-east-1";

    [ObservableProperty]
    private bool _s3UsePathStyle = true;

    [ObservableProperty]
    private string _s3SessionToken = string.Empty;

    [ObservableProperty]
    private bool _saveProfile;

    [ObservableProperty]
    private string _testStatus = string.Empty;

    [ObservableProperty]
    private bool _isTestError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTest))]
    private bool _isTesting;

    [ObservableProperty]
    private string? _validationMessage;

    public bool IsFtp => Protocol is RemoteProtocol.Ftp or RemoteProtocol.Ftps;
    public bool IsSmb => Protocol == RemoteProtocol.Smb;
    public bool IsWebDav => Protocol == RemoteProtocol.WebDav;
    public bool IsSftp => Protocol == RemoteProtocol.Sftp;
    public bool IsS3 => Protocol == RemoteProtocol.S3;
    public bool ShowS3Fields => IsS3;
    public bool ShowAnonymous => IsFtp;
    public bool ShowAuthFields => !Anonymous;
    public bool ShowTlsOptions => Protocol is RemoteProtocol.Ftps or RemoteProtocol.WebDav or RemoteProtocol.S3;
    public bool ShowSshAuth => IsSftp && !Anonymous;
    public bool ShowSecretField => ShowAuthFields && (!IsSftp || SshAuth != SshAuthMethod.Agent);
    public bool ShowPrivateKeyField => IsSftp && SshAuth == SshAuthMethod.PrivateKey;
    public bool ShowProxyJump => IsSftp;
    public bool ShowAgentHint => IsSftp && SshAuth == SshAuthMethod.Agent;
    public bool ShowSaveSecret => ShowSecretField;
    public bool ShowKnownHostsHint => IsSftp;
    public string SecretLabel => IsS3
        ? L10n.T("Secret Access Key")
        : IsSftp && SshAuth == SshAuthMethod.PrivateKey
            ? L10n.T("私钥密码（可选）")
            : L10n.T("密码");
    public string SecretPlaceholder => IsS3
        ? L10n.T("S3 Secret Access Key")
        : IsSftp && SshAuth == SshAuthMethod.PrivateKey
            ? L10n.T("私钥未加密时留空")
            : L10n.T("登录密码");
    public string SaveSecretLabel => IsS3
        ? L10n.T("保存 Secret Key 到系统密钥环")
        : IsSftp && SshAuth == SshAuthMethod.PrivateKey
            ? L10n.T("保存私钥密码到系统密钥环")
            : L10n.T("保存密码到系统密钥环");
    public bool CanTest => !IsTesting && !string.IsNullOrWhiteSpace(Host);
    public string DefaultPortText => new ConnectionProfile { Protocol = Protocol, Secure = Secure }.EffectivePort.ToString();
    public string HostLabel => IsS3 ? L10n.T("S3 端点") : L10n.T("服务器");
    public string UsernameLabel => IsS3 ? L10n.T("Access Key") : L10n.T("用户名");
    public string SecureLabel => IsS3 ? L10n.T("使用 HTTPS") : L10n.T("使用 HTTPS（WebDAV）");
    public bool ShowSecureToggle => IsWebDav || IsS3;
    public bool CanDiscover => Protocol is RemoteProtocol.Ftp or RemoteProtocol.Ftps or
        RemoteProtocol.Sftp or RemoteProtocol.Smb or RemoteProtocol.WebDav;

    partial void OnProtocolChanged(RemoteProtocol value)
    {
        PortText = string.Empty;
    }

    public void SetProtocol(string protocol)
    {
        if (Enum.TryParse<RemoteProtocol>(protocol, true, out var value))
        {
            Protocol = value;
            if (value == RemoteProtocol.Ftps)
                Secure = true;
        }
    }

    public void SetSshAuth(string method)
    {
        if (Enum.TryParse<SshAuthMethod>(method, true, out var value))
            SshAuth = value;
    }

    public void ApplyDiscoveredService(DiscoveredService service)
    {
        if (service.Protocol is not { } protocol || !service.CanUse)
            return;

        Protocol = protocol;
        Host = service.Host;
        PortText = service.Port.ToString();
        if (string.IsNullOrWhiteSpace(Name))
            Name = service.Name;
        InitialPath = "/";
        if (protocol == RemoteProtocol.WebDav)
            Secure = service.Port == 443;
        ValidationMessage = null;
    }

    public async Task TestAsync(CancellationToken cancellationToken = default)
    {
        if (IsTesting)
            return;

        var profile = BuildProfile();
        if (profile is null)
        {
            IsTestError = true;
            TestStatus = ValidationMessage ?? L10n.T("请检查填写内容");
            return;
        }

        IsTesting = true;
        IsTestError = false;
        TestStatus = L10n.T("正在连接…");
        try
        {
            await _fileSystems.TestAsync(profile, Password, cancellationToken, GetJumpPasswords())
                .ConfigureAwait(true);
            TestStatus = L10n.T("连接成功");
            IsTestError = false;
        }
        catch (Exception ex)
        {
            TestStatus = ex.Message;
            IsTestError = true;
        }
        finally
        {
            IsTesting = false;
        }
    }

    public ConnectionProfile? BuildProfile()
    {
        ValidationMessage = null;
        if (string.IsNullOrWhiteSpace(Host))
        {
            ValidationMessage = L10n.T("服务器地址不能为空");
            return null;
        }

        var port = 0;
        if (!string.IsNullOrWhiteSpace(PortText) &&
            (!int.TryParse(PortText, out port) || port is < 1 or > 65535))
        {
            ValidationMessage = L10n.T("端口必须是 1-65535 之间的数字");
            return null;
        }

        var username = Anonymous ? "anonymous" : Username.Trim();
        if (!Anonymous && string.IsNullOrWhiteSpace(username) &&
            Protocol is RemoteProtocol.Sftp or RemoteProtocol.Smb or RemoteProtocol.S3)
        {
            ValidationMessage = Protocol == RemoteProtocol.S3
                ? L10n.T("Access Key 不能为空")
                : L10n.T("请输入用户名");
            return null;
        }
        if (Protocol == RemoteProtocol.S3 && string.IsNullOrWhiteSpace(S3Bucket))
        {
            ValidationMessage = L10n.T("S3 Bucket 不能为空");
            return null;
        }

        if (Protocol == RemoteProtocol.Sftp && SshAuth == SshAuthMethod.PrivateKey &&
            string.IsNullOrWhiteSpace(PrivateKeyPath))
        {
            ValidationMessage = L10n.T("请选择私钥文件");
            return null;
        }

        var path = string.IsNullOrWhiteSpace(InitialPath) ? "/" : InitialPath.Trim();
        if (path.StartsWith("~/", StringComparison.Ordinal) || path == "~")
            path = path[1..];
        if (!path.StartsWith('/'))
            path = "/" + path;

        var profile = _source.Clone();
        profile.Protocol = Protocol;
        profile.Host = Host.Trim();
        profile.Port = port;
        profile.Name = string.IsNullOrWhiteSpace(Name) ? ConnectionStore.DefaultName(profile) : Name.Trim();
        profile.Username = username;
        profile.Domain = Domain.Trim();
        profile.InitialPath = path;
        profile.Anonymous = Anonymous;
        profile.SavePassword = SavePassword && !Anonymous &&
                               !(Protocol == RemoteProtocol.Sftp && SshAuth == SshAuthMethod.Agent);
        profile.SshAuth = SshAuth;
        profile.PrivateKeyPath = (PrivateKeyPath ?? string.Empty).Trim();
        profile.ProxyJump = (ProxyJump ?? string.Empty).Trim();
        var jumps = JumpHosts
            .Where(jump => !string.IsNullOrWhiteSpace(jump.Host))
            .Select(jump => jump.ToProfile())
            .ToList();
        if (jumps.Count == 0 && !string.IsNullOrWhiteSpace(profile.ProxyJump))
        {
            jumps = SshProxyJump.Parse(profile.ProxyJump, profile.Username)
                .Select(hop => new SshJumpProfile
                {
                    Host = hop.Host,
                    Port = hop.Port,
                    Username = hop.User,
                    SshAuth = profile.SshAuth,
                    PrivateKeyPath = profile.PrivateKeyPath,
                })
                .ToList();
        }
        profile.SshJumps = jumps;
        if (jumps.Count > 0)
            profile.ProxyJump = string.Join(",", jumps.Select(jump =>
                string.IsNullOrWhiteSpace(jump.Username)
                    ? $"{jump.Host}:{jump.Port}"
                    : $"{jump.Username}@{jump.Host}:{jump.Port}"));
        profile.Secure = Secure;
        profile.AllowInvalidCertificate = AllowInvalidCertificate;
        profile.S3Bucket = S3Bucket.Trim();
        profile.S3Region = string.IsNullOrWhiteSpace(S3Region) ? "us-east-1" : S3Region.Trim();
        profile.S3UsePathStyle = S3UsePathStyle;
        profile.S3SessionToken = (S3SessionToken ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(profile.Name))
            profile.Name = ConnectionStore.DefaultName(profile);
        return profile;
    }

    public bool Validate()
    {
        var profile = BuildProfile();
        return profile is not null;
    }
}

public sealed partial class PlaceVisibilityViewModel : ObservableObject
{
    public required string Key { get; init; }
    public required string Label { get; init; }

    [ObservableProperty]
    private bool _isVisible;
}

public sealed partial class SidebarSectionSettingViewModel : ObservableObject
{
    public required string Key { get; init; }
    public required string Label { get; init; }

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    private int _pinPlacementIndex;
}

public sealed partial class ContextMenuAdvancedItemViewModel : ObservableObject
{
    public required string Key { get; init; }
    public required string Label { get; init; }

    /// <summary>0 = hidden, 1 = Advanced submenu, 2 = top level.</summary>
    [ObservableProperty]
    private int _placementIndex;
}

public sealed partial class VolumeVisibilityViewModel : ObservableObject
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Detail { get; init; }

    [ObservableProperty]
    private bool _isVisible;
}

public sealed class CustomPathViewModel
{
    public required string Path { get; init; }
    public string Label => KnownFolders.DisplayNameForPath(Path);
    public string Detail => KnownFolders.ShortenForDisplay(Path);
}

public sealed class SettingsCategoryViewModel
{
    public required string Title { get; init; }
    public Geometry? Icon { get; init; }
}

public sealed partial class ShortcutSettingViewModel : ObservableObject
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required string DefaultGesture { get; init; }

    private string _gesture = string.Empty;
    public string Gesture
    {
        get => _gesture;
        set
        {
            if (!SetProperty(ref _gesture, value))
                return;
            Error = string.IsNullOrWhiteSpace(value) || ShortcutService.TryParse(value, out _)
                ? null
                : L10n.T("无法识别这个快捷键，请使用 Ctrl+Shift+T 这样的格式。");
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(HasError));
            OnPropertyChanged(nameof(IsDefault));
        }
    }

    public string? Error { get; private set; }
    public bool HasError => Error is not null;
    public bool IsDefault => string.Equals(
        ShortcutService.Normalize(Gesture),
        ShortcutService.Normalize(DefaultGesture),
        StringComparison.Ordinal);
}

public sealed partial class ConnectionSettingViewModel : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Detail { get; init; }
    public string? Error { get; init; }
    public bool IsFailed => !string.IsNullOrEmpty(Error);

    [ObservableProperty]
    private bool _isVisible;
}

public sealed partial class TerminalSettingViewModel : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Detail { get; init; }
    public bool IsHerdr { get; init; }
    public bool CanBeDefault => !IsHerdr;

    [ObservableProperty]
    private bool _isDefault;

    [ObservableProperty]
    private bool _showInContextMenu;
}

public sealed partial class CustomCommandViewModel : ObservableObject
{
    public required string Id { get; init; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _command = string.Empty;

    [ObservableProperty]
    private string _workingDirectory = "%d";

    [ObservableProperty]
    private bool _showInContextMenu = true;

    [ObservableProperty]
    private bool _runInTerminal;

    [ObservableProperty]
    private bool _requiresSelection;

    [ObservableProperty]
    private bool _confirmBeforeRun;

    [ObservableProperty]
    private bool _pipeSelectionToStdin;

    [ObservableProperty]
    private string _environmentVariables = string.Empty;

    [ObservableProperty]
    private bool _pinnedToToolbar;
}

public sealed partial class SettingsDialogViewModel : ObservableObject
{
    private readonly AppSettings _original;
    private readonly Dictionary<string, string> _openWithDefaults;
    private readonly FileSystemManager? _fileSystems;
    private readonly TerminalService? _terminals;

    public SettingsDialogViewModel(AppSettings settings, FileSystemManager? fileSystems = null,
        TerminalService? terminals = null)
    {
        _original = settings;
        _fileSystems = fileSystems;
        _terminals = terminals;
        _openWithDefaults = new Dictionary<string, string>(
            settings.OpenWithDefaults ?? [], StringComparer.Ordinal);
        _language = settings.Language;
        _theme = settings.Theme;
        _accent = settings.Accent;
        _darkBackground = settings.DarkBackground;
        _compactMode = settings.CompactMode;
        _collapseHints = settings.CollapseHints;
        _macAppBundles = settings.MacAppBundles;
        _showHidden = settings.ShowHidden;
        _foldersFirst = settings.FoldersFirst;
        _view = settings.View;
        _confirmPermanentDelete = settings.ConfirmPermanentDelete;
        _restoreSession = settings.RestoreSession;
        _showSidebar = settings.ShowSidebar;
        _showVolumes = settings.ShowVolumes;
        _showHiddenVolumes = settings.ShowHiddenVolumes;
        _showThumbnails = settings.ShowThumbnails;
        _showTransferPanel = settings.ShowTransferPanel;
        _showSizeColumn = settings.ShowSizeColumn;
        _showModifiedColumn = settings.ShowModifiedColumn;
        _showTypeColumn = settings.ShowTypeColumn;
        _showPermissionColumn = settings.ShowPermissionColumn;
        _showOwnerColumn = settings.ShowOwnerColumn;
        _showTagsColumn = settings.ShowTagsColumn;
        _gridThumbnailSize = settings.GridThumbnailSize;
        _listDensity = settings.ListDensity;
        _groupBy = settings.GroupBy;
        _showPreviewPanel = settings.ShowPreviewPanel;
        _previewPanelPlacementIndex = settings.PreviewPanelPlacement == PreviewPanelPlacement.Bottom ? 1 : 0;
        _autoFormatPreview = settings.PreviewAutoFormat;
        _searchDepth = settings.SearchDepth;
        _maxSearchResults = settings.MaxSearchResults;
        _searchIndexEnabled = settings.SearchIndexEnabled;
        _searchIndexMode = settings.SearchIndexMode;
        _searchIndexRootsText = string.Join(Environment.NewLine, settings.SearchIndexRoots);
        _searchIndexExcludesText = string.Join(Environment.NewLine, settings.SearchIndexExcludes);
        _windowsShellIntegrationEnabled = settings.WindowsShellIntegrationEnabled;
        _macFinderServiceEnabled = settings.MacFinderServiceEnabled;
        _enableElevatedOperations = settings.EnableElevatedOperations;
        _transferConcurrency = settings.TransferConcurrency;
        _transferSpeedLimit = settings.TransferSpeedLimitMb;
        _copyVerificationIndex = (int)settings.CopyVerification;
        _copyIgnoreOnOtherFileSystems = settings.CopyIgnoreOnOtherFileSystems;
        _copyIgnorePatternsText = string.Join(Environment.NewLine,
            settings.CopyIgnorePatterns ?? CopyIgnoreRules.DefaultPatterns);
        _showTransferPreview = settings.ShowTransferPreview;
        _uploadRemoteEdits = settings.UploadRemoteEdits;
        _archiveCompressionLevel = settings.ArchiveCompressionLevel;
        _archiveEncodingIndex = (int)settings.ArchiveLegacyEncoding;
        _archiveSplitMb = settings.ArchiveSplitMb;
        _ffmpegPath = settings.FfmpegPath;
        _useSystemWindowFrame = settings.UseSystemWindowFrame;
        _showWindowShadow = settings.ShowWindowShadow;
        _showWindowBorder = settings.ShowWindowBorder;
        _windowButtonMode = settings.WindowButtonMode;
        _singleInstance = settings.SingleInstance;
        _allowMultipleWindows = settings.AllowMultipleWindows;
        _folderOpenIndex = settings.FolderOpenMode == FolderOpenMode.NewWindow ? 1 : 0;
        _undoBehaviorIndex = (int)settings.UndoBehavior;
        _enableGitIntegration = settings.EnableGitIntegration;
        _showGitStatusBar = settings.ShowGitStatusBar;
        _showGitPreview = settings.ShowGitPreview;
        _showGitFileBadges = settings.ShowGitFileBadges;
        _showGitCleanCheck = settings.ShowGitCleanCheck;
        _showGitRepositoryBadges = settings.ShowGitRepositoryBadges;
        _showGitSubmoduleBadges = settings.ShowGitSubmoduleBadges;
        _dimGitIgnored = settings.DimGitIgnored;
        _useWindows11ContextMenu = settings.UseWindows11ContextMenu;
        _contextMenuShowQuickActionLabels = settings.ContextMenuShowQuickActionLabels;
        _contextMenuHeightPercent = settings.ContextMenuHeightPercent;
        _contextMenuShowOpenWith = settings.ContextMenuShowOpenWith;
        _contextMenuShowQuickPreview = settings.ContextMenuShowQuickPreview;
        _contextMenuShowReveal = settings.ContextMenuShowReveal;
        _contextMenuShowOpenIn = settings.ContextMenuShowOpenIn;
        _contextMenuShowCopyTo = settings.ContextMenuShowCopyTo;
        _contextMenuShowCompress = settings.ContextMenuShowCompress;
        _contextMenuShowTerminal = settings.ContextMenuShowTerminal;

        var promo = new HashSet<string>(
            settings.ContextMenuTopLevelAdvancedItems ?? [], StringComparer.Ordinal);
        void AddAdvancedItem(string key, bool visible)
        {
            ContextMenuAdvancedItems.Add(new ContextMenuAdvancedItemViewModel
            {
                Key = key,
                Label = ContextMenuAdvancedCatalog.Label(key),
                PlacementIndex = !visible ? 0 : promo.Contains(key) ? 2 : 1,
            });
        }
        AddAdvancedItem(ContextMenuAdvancedCatalog.PasteLink, settings.ContextMenuShowPasteLink);
        AddAdvancedItem(ContextMenuAdvancedCatalog.BatchRename, settings.ContextMenuShowBatchRename);
        AddAdvancedItem(ContextMenuAdvancedCatalog.Tags, settings.ContextMenuShowTags);
        AddAdvancedItem(ContextMenuAdvancedCatalog.Links, settings.ContextMenuShowLinks);
        AddAdvancedItem(ContextMenuAdvancedCatalog.Tools, settings.ContextMenuShowTools);
        AddAdvancedItem(ContextMenuAdvancedCatalog.Compare, settings.ContextMenuShowCompare);
        AddAdvancedItem(ContextMenuAdvancedCatalog.ImageConvert, settings.ContextMenuShowImageConvert);
        AddAdvancedItem(ContextMenuAdvancedCatalog.Admin, settings.ContextMenuShowAdmin);
        AddAdvancedItem(ContextMenuAdvancedCatalog.Properties, settings.ContextMenuShowProperties);
        _terminalMode = settings.TerminalMode;
        _manualTerminalName = settings.ManualTerminalName;
        _manualTerminalPath = settings.ManualTerminalPath;
        _manualTerminalArguments = settings.ManualTerminalArguments;
        _manualTerminalCommandArguments = settings.ManualTerminalCommandArguments;
        FolderOpenModes =
        [
            L10n.T("当前窗口"),
            L10n.T("新窗口"),
        ];
        UndoBehaviors =
        [
            L10n.T("跟随系统"),
            L10n.T("完整（包括复制）"),
            L10n.T("仅结构操作"),
            L10n.T("关闭"),
        ];
        PreviewPanelPlacements =
        [
            L10n.T("右侧"),
            L10n.T("底部"),
        ];
        CopyVerificationModes =
        [
            L10n.T("不校验"),
            L10n.T("校验大小"),
            L10n.T("SHA-256"),
        ];

        Categories =
        [
            new SettingsCategoryViewModel { Title = L10n.T("外观"), Icon = FileIconCatalog.Resource("IconApps") },
            new SettingsCategoryViewModel { Title = L10n.T("浏览"), Icon = FileIconCatalog.Resource("IconFolder") },
            new SettingsCategoryViewModel { Title = L10n.T("侧栏"), Icon = FileIconCatalog.Resource("IconPanel") },
            new SettingsCategoryViewModel { Title = L10n.T("预览"), Icon = FileIconCatalog.Resource("IconEye") },
            new SettingsCategoryViewModel { Title = L10n.T("终端"), Icon = FileIconCatalog.Resource("IconTerminal") },
            new SettingsCategoryViewModel { Title = L10n.T("命令"), Icon = FileIconCatalog.Resource("IconCommand") },
            new SettingsCategoryViewModel { Title = L10n.T("网络"), Icon = FileIconCatalog.Resource("IconCloud") },
            new SettingsCategoryViewModel { Title = L10n.T("行为与撤销"), Icon = FileIconCatalog.Resource("IconUndo") },
            new SettingsCategoryViewModel { Title = L10n.T("系统与集成"), Icon = FileIconCatalog.Resource("IconSettings") },
            new SettingsCategoryViewModel { Title = L10n.T("快捷键"), Icon = FileIconCatalog.Resource("IconKeyboard") },
            new SettingsCategoryViewModel { Title = L10n.T("Git"), Icon = FileIconCatalog.Resource("IconCode") },
            new SettingsCategoryViewModel { Title = L10n.T("右键菜单"), Icon = FileIconCatalog.Resource("IconDots") },
        ];

        foreach (var definition in ShortcutService.Definitions)
        {
            var gesture = settings.ShortcutOverrides.TryGetValue(definition.Id, out var custom)
                ? custom
                : definition.DefaultGesture;
            var shortcut = new ShortcutSettingViewModel
            {
                Id = definition.Id,
                Label = definition.Label,
                DefaultGesture = definition.DefaultGesture,
                Gesture = gesture,
            };
            shortcut.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ShortcutSettingViewModel.Gesture))
                    UpdateShortcutConflicts();
            };
            Shortcuts.Add(shortcut);
        }

        UpdateShortcutConflicts();
        ReloadConnections();
        ReloadTerminals();
        RefreshMacPermissions();
        RefreshWindowsPermissions();

        foreach (var path in settings.CustomSidebarPaths ?? [])
            CustomPaths.Add(new CustomPathViewModel { Path = path });

        foreach (var command in settings.CustomCommands ?? [])
        {
            CustomCommands.Add(new CustomCommandViewModel
            {
                Id = command.Id,
                Name = command.Name,
                Command = command.Command,
                WorkingDirectory = string.IsNullOrWhiteSpace(command.WorkingDirectory) ? "%d" : command.WorkingDirectory,
                ShowInContextMenu = command.ShowInContextMenu,
                RunInTerminal = command.RunInTerminal,
                RequiresSelection = command.RequiresSelection,
                ConfirmBeforeRun = command.ConfirmBeforeRun,
                PipeSelectionToStdin = command.PipeSelectionToStdin,
                EnvironmentVariables = command.EnvironmentVariables,
                PinnedToToolbar = command.PinnedToToolbar,
            });
        }

        var hidden = new HashSet<string>(settings.HiddenPlaces ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var place in KnownFolders.GetPlaces())
        {
            Places.Add(new PlaceVisibilityViewModel
            {
                Key = place.Key,
                Label = place.Label,
                IsVisible = !hidden.Contains(place.Key),
            });
        }

        var hiddenSections = new HashSet<string>(
            settings.HiddenSidebarSections ?? [], StringComparer.Ordinal);
        var topPinned = new HashSet<string>(
            settings.TopPinnedSidebarSections ?? [], StringComparer.Ordinal);
        var bottomPinned = new HashSet<string>(
            settings.BottomPinnedSidebarSections ?? [], StringComparer.Ordinal);
        foreach (var key in SidebarSectionCatalog.NormalizeOrder(settings.SidebarSectionOrder))
        {
            SidebarSections.Add(new SidebarSectionSettingViewModel
            {
                Key = key,
                Label = SidebarSectionCatalog.Label(key),
                IsVisible = !hiddenSections.Contains(key),
                PinPlacementIndex = topPinned.Contains(key) ? 1
                    : bottomPinned.Contains(key) ? 2
                    : 0,
            });
        }
    }

    public System.Collections.ObjectModel.ObservableCollection<PlaceVisibilityViewModel> Places { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<ContextMenuAdvancedItemViewModel> ContextMenuAdvancedItems { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<SidebarSectionSettingViewModel> SidebarSections { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<VolumeVisibilityViewModel> Volumes { get; } = [];

    public bool HasVolumes => Volumes.Count > 0;

    private bool _volumesLoaded;
    private bool _volumesLoadedSuccessfully;

    public async Task LoadVolumesAsync(bool force = false)
    {
        if (_volumesLoaded && !force)
            return;
        _volumesLoaded = true;
        _volumesLoadedSuccessfully = false;

        // Keep unsaved checkbox changes when reloading (for example after
        // toggling macOS hidden volumes).
        var current = Volumes.ToDictionary(volume => volume.Key, volume => volume.IsVisible,
            StringComparer.OrdinalIgnoreCase);
        var hidden = new HashSet<string>(_original.HiddenVolumes ?? [], StringComparer.OrdinalIgnoreCase);

        try
        {
            var volumes = await VolumeService.GetVolumesAsync(ShowHiddenVolumes).ConfigureAwait(true);
            Volumes.Clear();
            foreach (var volume in volumes)
            {
                var label = volume.IsSystem
                    ? L10n.T("系统")
                    : string.IsNullOrWhiteSpace(volume.Name) ? volume.MountPoint : volume.Name;
                var kindLabel = volume.KindLabel;
                Volumes.Add(new VolumeVisibilityViewModel
                {
                    Key = volume.MountPoint,
                    Label = label,
                    Detail = string.IsNullOrEmpty(kindLabel)
                        ? volume.MountPoint
                        : $"{kindLabel} · {volume.MountPoint}",
                    IsVisible = current.TryGetValue(volume.MountPoint, out var visible)
                        ? visible
                        : !hidden.Contains(volume.MountPoint),
                });
            }
            _volumesLoadedSuccessfully = true;
        }
        catch
        {
            // Keep the previous list if enumeration fails.
        }

        OnPropertyChanged(nameof(HasVolumes));
    }

    public System.Collections.ObjectModel.ObservableCollection<CustomPathViewModel> CustomPaths { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<ConnectionSettingViewModel> Connections { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<TerminalSettingViewModel> Terminals { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<CustomCommandViewModel> CustomCommands { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<ShortcutSettingViewModel> Shortcuts { get; } = [];

    private string? _shortcutConflictText;
    public string? ShortcutConflictText
    {
        get => _shortcutConflictText;
        private set
        {
            if (SetProperty(ref _shortcutConflictText, value))
                OnPropertyChanged(nameof(HasShortcutConflicts));
        }
    }

    public bool HasShortcutConflicts => ShortcutConflictText is not null;

    private void UpdateShortcutConflicts()
    {
        var groups = Shortcuts
            .Where(shortcut => !string.IsNullOrWhiteSpace(shortcut.Gesture))
            .GroupBy(shortcut => ShortcutService.Normalize(shortcut.Gesture), StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .ToList();
        ShortcutConflictText = groups.Count == 0
            ? null
            : L10n.Format("快捷键冲突：{0}", string.Join("；", groups.Select(group =>
                $"{group.Key} → {string.Join(L10n.T("、"), group.Select(shortcut => shortcut.Label))}")));
    }

    public bool HasConnections => Connections.Count > 0;

    public bool HasTerminals => Terminals.Count > 0;

    public bool HasCustomCommands => CustomCommands.Count > 0;

    public string TerminalScanSummary
    {
        get
        {
            var detected = Terminals.Count(item => !item.IsHerdr);
            return detected == 0
                ? L10n.T("未检测到终端")
                : L10n.Format("已检测到 {0} 个终端", detected);
        }
    }

    public IReadOnlyList<SettingsCategoryViewModel> Categories { get; }

    [ObservableProperty]
    private int _selectedCategoryIndex;

    public bool ShowAppearance => SelectedCategoryIndex == 0;
    public bool ShowBrowsing => SelectedCategoryIndex == 1;
    public bool ShowSidebarCategory => SelectedCategoryIndex == 2;
    public bool ShowPreview => SelectedCategoryIndex == 3;
    public bool ShowTerminal => SelectedCategoryIndex == 4;
    public bool ShowCommands => SelectedCategoryIndex == 5;
    public bool ShowNetwork => SelectedCategoryIndex == 6;
    public bool ShowBehavior => SelectedCategoryIndex == 7;
    public bool ShowSystem => SelectedCategoryIndex == 8;
    public bool ShowShortcuts => SelectedCategoryIndex == 9;
    public bool ShowGit => SelectedCategoryIndex == 10;
    public bool ShowContextMenu => SelectedCategoryIndex == 11;

    partial void OnSelectedCategoryIndexChanged(int value)
    {
        if (Categories.Count > 0 && (value < 0 || value >= Categories.Count))
        {
            SelectedCategoryIndex = Math.Clamp(value, 0, Categories.Count - 1);
            return;
        }

        OnPropertyChanged(nameof(ShowAppearance));
        OnPropertyChanged(nameof(ShowBrowsing));
        OnPropertyChanged(nameof(ShowSidebarCategory));
        OnPropertyChanged(nameof(ShowPreview));
        OnPropertyChanged(nameof(ShowTerminal));
        OnPropertyChanged(nameof(ShowCommands));
        OnPropertyChanged(nameof(ShowNetwork));
        OnPropertyChanged(nameof(ShowBehavior));
        OnPropertyChanged(nameof(ShowSystem));
        OnPropertyChanged(nameof(ShowShortcuts));
        OnPropertyChanged(nameof(ShowGit));
        OnPropertyChanged(nameof(ShowContextMenu));
    }

    [ObservableProperty]
    private UiLanguage _language;

    [ObservableProperty]
    private AppTheme _theme;

    [ObservableProperty]
    private AccentKind _accent;

    [ObservableProperty]
    private DarkBackground _darkBackground;

    [ObservableProperty]
    private bool _compactMode;

    [ObservableProperty]
    private bool _collapseHints;

    [ObservableProperty]
    private bool _macAppBundles;

    [ObservableProperty]
    private bool _showHidden;

    [ObservableProperty]
    private bool _foldersFirst;

    [ObservableProperty]
    private ViewKind _view;

    [ObservableProperty]
    private bool _confirmPermanentDelete;

    [ObservableProperty]
    private bool _restoreSession;

    [ObservableProperty]
    private bool _showSidebar;

    [ObservableProperty]
    private bool _showVolumes;

    [ObservableProperty]
    private bool _showHiddenVolumes;

    [ObservableProperty]
    private string _newCustomPath = string.Empty;

    [ObservableProperty]
    private string? _customPathError;

    [ObservableProperty]
    private bool _showThumbnails;

    [ObservableProperty]
    private bool _showTransferPanel;

    [ObservableProperty]
    private bool _showSizeColumn;

    [ObservableProperty]
    private bool _showModifiedColumn;

    [ObservableProperty]
    private bool _showTypeColumn;

    [ObservableProperty]
    private bool _showPermissionColumn;

    [ObservableProperty]
    private bool _showOwnerColumn;

    [ObservableProperty]
    private bool _showTagsColumn;

    [ObservableProperty]
    private GridThumbnailSize _gridThumbnailSize;

    [ObservableProperty]
    private ListDensity _listDensity;

    [ObservableProperty]
    private GroupByMode _groupBy;

    [ObservableProperty]
    private bool _showPreviewPanel;
    [ObservableProperty]
    private bool _autoFormatPreview;

    [ObservableProperty]
    private int _previewPanelPlacementIndex;

    [ObservableProperty]
    private decimal _searchDepth;

    [ObservableProperty]
    private decimal _maxSearchResults;

    [ObservableProperty]
    private bool _searchIndexEnabled;

    [ObservableProperty]
    private SearchIndexMode _searchIndexMode = SearchIndexMode.Whitelist;

    [ObservableProperty]
    private string _searchIndexRootsText = string.Empty;

    [ObservableProperty]
    private string _searchIndexExcludesText = string.Empty;

    [ObservableProperty]
    private string _searchIndexStatus = string.Empty;

    [ObservableProperty]
    private bool _isRebuildingIndex;

    [ObservableProperty]
    private decimal _transferConcurrency = 1;

    [ObservableProperty]
    private decimal _transferSpeedLimit;

    [ObservableProperty]
    private int _copyVerificationIndex;

    [ObservableProperty]
    private bool _copyIgnoreOnOtherFileSystems;

    [ObservableProperty]
    private string _copyIgnorePatternsText = string.Empty;

    [ObservableProperty]
    private bool _showTransferPreview;

    [ObservableProperty]
    private bool _uploadRemoteEdits = true;

    [ObservableProperty]
    private decimal _archiveCompressionLevel = 5;

    [ObservableProperty]
    private int _archiveEncodingIndex;

    public IReadOnlyList<string> ArchiveEncodingModes { get; } =
    [
        "Auto",
        "UTF-8",
        "GBK / GB18030",
        "Shift-JIS",
        "CP437",
    ];

    [ObservableProperty]
    private decimal _archiveSplitMb;

    [ObservableProperty]
    private string _ffmpegPath = string.Empty;

    [ObservableProperty]
    private bool _useSystemWindowFrame;

    [ObservableProperty]
    private bool _showWindowShadow = true;

    [ObservableProperty]
    private bool _showWindowBorder = true;

    [ObservableProperty]
    private WindowButtonMode _windowButtonMode;

    [ObservableProperty]
    private bool _singleInstance;

    [ObservableProperty]
    private bool _allowMultipleWindows;

    [ObservableProperty]
    private int _folderOpenIndex;

    [ObservableProperty]
    private int _undoBehaviorIndex;

    [ObservableProperty]
    private bool _enableGitIntegration;

    [ObservableProperty]
    private bool _showGitStatusBar;

    [ObservableProperty]
    private bool _showGitPreview;

    [ObservableProperty]
    private bool _showGitFileBadges;

    [ObservableProperty]
    private bool _useWindows11ContextMenu;

    [ObservableProperty]
    private bool _contextMenuShowQuickActionLabels;

    [ObservableProperty]
    private int _contextMenuHeightPercent;

    [ObservableProperty]
    private bool _contextMenuShowOpenWith;

    [ObservableProperty]
    private bool _contextMenuShowQuickPreview;

    [ObservableProperty]
    private bool _contextMenuShowReveal;

    [ObservableProperty]
    private bool _contextMenuShowOpenIn;

    [ObservableProperty]
    private bool _contextMenuShowCopyTo;

    [ObservableProperty]
    private bool _contextMenuShowCompress;

    [ObservableProperty]
    private bool _contextMenuShowTerminal;

    [ObservableProperty]
    private bool _showGitCleanCheck;

    [ObservableProperty]
    private bool _showGitRepositoryBadges;

    [ObservableProperty]
    private bool _showGitSubmoduleBadges;

    [ObservableProperty]
    private bool _dimGitIgnored;

    [ObservableProperty]
    private TerminalDetectionMode _terminalMode;

    partial void OnTerminalModeChanged(TerminalDetectionMode value)
    {
        OnPropertyChanged(nameof(ShowTerminalAuto));
        OnPropertyChanged(nameof(ShowTerminalManual));
        if (value == TerminalDetectionMode.Auto)
            TerminalError = null;
    }

    public bool ShowTerminalAuto => TerminalMode == TerminalDetectionMode.Auto;
    public bool ShowTerminalManual => !ShowTerminalAuto;

    [ObservableProperty]
    private string _manualTerminalName = string.Empty;

    [ObservableProperty]
    private string _manualTerminalPath = string.Empty;

    partial void OnManualTerminalPathChanged(string value) => TerminalError = null;

    [ObservableProperty]
    private string _manualTerminalArguments = string.Empty;

    [ObservableProperty]
    private string _manualTerminalCommandArguments = string.Empty;

    [ObservableProperty]
    private string? _terminalError;

    public bool ValidateTerminalSettings()
    {
        if (TerminalMode == TerminalDetectionMode.Manual)
        {
            var path = (ManualTerminalPath ?? string.Empty).Trim();
            if (path.Length == 0)
            {
                TerminalError = L10n.T("手动模式需要指定终端可执行文件。");
                return false;
            }

            if (path == "~")
                path = AppPaths.Home;
            else if (path.StartsWith("~/", StringComparison.Ordinal))
                path = Path.Combine(AppPaths.Home, path[2..]);

            var resolved = TerminalCatalog.FindExecutable(path);
            if (resolved is null && !File.Exists(path))
            {
                TerminalError = L10n.T("找不到指定的终端可执行文件。");
                return false;
            }
        }

        TerminalError = null;
        return true;
    }

    [ObservableProperty]
    private string _undoStatus = string.Empty;

    [ObservableProperty]
    private bool _isRegisteringFileManager;

    [ObservableProperty]
    private string _integrationStatus = string.Empty;

    [ObservableProperty]
    private bool _windowsShellIntegrationEnabled;

    [ObservableProperty]
    private bool _macFinderServiceEnabled;

    [ObservableProperty]
    private string _platformIntegrationStatus = string.Empty;

    [ObservableProperty]
    private string _fullDiskAccessStatus = string.Empty;

    [ObservableProperty]
    private string _finderAutomationStatus = string.Empty;

    [ObservableProperty]
    private bool _isRequestingFinderAutomation;

    [ObservableProperty]
    private string _windowsElevationStatus = string.Empty;

    [ObservableProperty]
    private string _windowsRecycleBinStatus = string.Empty;

    [ObservableProperty]
    private string _windowsControlledFolderStatus = string.Empty;

    [ObservableProperty]
    private bool _enableElevatedOperations;

    [ObservableProperty]
    private bool _isApplyingPlatformIntegration;

    public IReadOnlyList<string> FolderOpenModes { get; }
    public IReadOnlyList<string> UndoBehaviors { get; }
    public IReadOnlyList<string> PreviewPanelPlacements { get; }
    public IReadOnlyList<string> CopyVerificationModes { get; }

    public string SettingsPath => AppPaths.SettingsFile;

    public bool IsMacOS => OperatingSystem.IsMacOS();

    public bool IsWindows => OperatingSystem.IsWindows();

    public bool IsPlatformIntegrationSupported => IsMacOS || IsWindows;
    public bool IsElevatedOperationsSupported => IsMacOS || IsWindows || IsLinux;

    public bool IsLinux => OperatingSystem.IsLinux();

    public bool HasOpenWithDefaults => _openWithDefaults.Count > 0;

    public string OpenWithSummary => _openWithDefaults.Count == 0
        ? L10n.T("没有已记住的打开方式")
        : L10n.Format("已记住 {0} 个扩展名", _openWithDefaults.Count);

    public void SetIntegrationStatus(string message) => IntegrationStatus = message;

    public void SetUndoStatus(string message) => UndoStatus = message;

    public void ReloadConnections()
    {
        var visibility = Connections.ToDictionary(item => item.Id, item => item.IsVisible, StringComparer.Ordinal);
        var hidden = new HashSet<string>(_original.HiddenConnections ?? [], StringComparer.Ordinal);
        Connections.Clear();

        if (_fileSystems is not null)
        {
            foreach (var profile in _fileSystems.Connections.GetAll())
            {
                Connections.Add(new ConnectionSettingViewModel
                {
                    Id = profile.Id,
                    Name = profile.Name,
                    Detail = $"{profile.ProtocolLabel} · {profile.DisplayTarget}",
                    Error = profile.LastError,
                    IsVisible = visibility.TryGetValue(profile.Id, out var visible)
                        ? visible
                        : !hidden.Contains(profile.Id),
                });
            }
        }

        OnPropertyChanged(nameof(HasConnections));
    }

    public void ReloadTerminals(bool resetToDefaults = false)
    {
        var previous = new Dictionary<string, TerminalSettingViewModel>(StringComparer.Ordinal);
        foreach (var terminal in Terminals)
            previous[terminal.Id] = terminal;

        var preferences = new Dictionary<string, TerminalPreference>(StringComparer.Ordinal);
        foreach (var preference in resetToDefaults ? new AppSettings().TerminalPreferences
                     : _original.TerminalPreferences ?? [])
        {
            if (!string.IsNullOrWhiteSpace(preference.Id))
                preferences[preference.Id] = preference;
        }

        Terminals.Clear();
        if (_terminals is not null)
        {
            foreach (var profile in _terminals.Discover())
            {
                preferences.TryGetValue(profile.Id, out var preference);
                previous.TryGetValue(profile.Id, out var existing);
                Terminals.Add(new TerminalSettingViewModel
                {
                    Id = profile.Id,
                    Name = profile.Name,
                    Detail = profile.Executable,
                    IsHerdr = false,
                    IsDefault = resetToDefaults
                        ? preference?.IsDefault ?? false
                        : existing?.IsDefault ?? preference?.IsDefault ?? false,
                    ShowInContextMenu = resetToDefaults
                        ? preference?.ShowInContextMenu ?? true
                        : existing?.ShowInContextMenu ?? preference?.ShowInContextMenu ?? true,
                });
            }

            if (_terminals.FindHerdr() is { } herdr)
            {
                preferences.TryGetValue("herdr", out var preference);
                previous.TryGetValue("herdr", out var existing);
                Terminals.Add(new TerminalSettingViewModel
                {
                    Id = "herdr",
                    Name = herdr.Name,
                    Detail = herdr.Executable,
                    IsHerdr = true,
                    IsDefault = false,
                    ShowInContextMenu = resetToDefaults
                        ? preference?.ShowInContextMenu ?? false
                        : existing?.ShowInContextMenu ?? preference?.ShowInContextMenu ?? false,
                });
            }
        }

        if (Terminals.All(item => !item.IsDefault || !item.CanBeDefault))
        {
            var first = Terminals.FirstOrDefault(item => item.CanBeDefault);
            if (first is not null)
                first.IsDefault = true;
        }

        OnPropertyChanged(nameof(HasTerminals));
        OnPropertyChanged(nameof(TerminalScanSummary));
    }

    public void SetDefaultTerminal(string id)
    {
        foreach (var terminal in Terminals)
            terminal.IsDefault = terminal.CanBeDefault &&
                                 string.Equals(terminal.Id, id, StringComparison.Ordinal);
    }

    public void SetTerminalMode(string value)
    {
        if (Enum.TryParse<TerminalDetectionMode>(value, true, out var mode))
            TerminalMode = mode;
    }

    public void AddCustomCommand()
    {
        CustomCommands.Add(new CustomCommandViewModel
        {
            Id = Guid.NewGuid().ToString("N"),
            WorkingDirectory = "%d",
            ShowInContextMenu = true,
        });
        OnPropertyChanged(nameof(HasCustomCommands));
    }

    public void RemoveCustomCommand(string id)
    {
        var command = CustomCommands.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.Ordinal));
        if (command is null)
            return;

        CustomCommands.Remove(command);
        OnPropertyChanged(nameof(HasCustomCommands));
    }

    public void ClearOpenWithDefaults()
    {
        if (_openWithDefaults.Count == 0)
            return;

        _openWithDefaults.Clear();
        OnPropertyChanged(nameof(HasOpenWithDefaults));
        OnPropertyChanged(nameof(OpenWithSummary));
    }

    public AppSettings ToSettings()
    {
        var settings = _original.Clone();
        settings.Language = Language;
        settings.Theme = Theme;
        settings.Accent = Accent;
        settings.DarkBackground = DarkBackground;
        settings.CompactMode = CompactMode;
        settings.CollapseHints = CollapseHints;
        settings.MacAppBundles = MacAppBundles;
        settings.ShowHidden = ShowHidden;
        settings.FoldersFirst = FoldersFirst;
        settings.View = View;
        settings.ConfirmPermanentDelete = ConfirmPermanentDelete;
        settings.RestoreSession = RestoreSession;
        settings.ShowSidebar = ShowSidebar;
        settings.ShowVolumes = ShowVolumes;
        settings.ShowHiddenVolumes = ShowHiddenVolumes;
        settings.ShowThumbnails = ShowThumbnails;
        settings.ShowTransferPanel = ShowTransferPanel;
        settings.ShowSizeColumn = ShowSizeColumn;
        settings.ShowModifiedColumn = ShowModifiedColumn;
        settings.ShowTypeColumn = ShowTypeColumn;
        settings.ShowPermissionColumn = ShowPermissionColumn;
        settings.ShowOwnerColumn = ShowOwnerColumn;
        settings.ShowTagsColumn = ShowTagsColumn;
        settings.GridThumbnailSize = GridThumbnailSize;
        settings.ListDensity = ListDensity;
        settings.GroupBy = GroupBy;
        settings.ShowPreviewPanel = ShowPreviewPanel;
        settings.PreviewAutoFormat = AutoFormatPreview;
        settings.PreviewPanelPlacement = PreviewPanelPlacementIndex == 1
            ? PreviewPanelPlacement.Bottom
            : PreviewPanelPlacement.Right;
        settings.SearchDepth = Math.Clamp((int)SearchDepth, 1, 64);
        settings.MaxSearchResults = Math.Clamp((int)MaxSearchResults, 100, 20000);
        settings.SearchIndexEnabled = SearchIndexEnabled;
        settings.SearchIndexMode = SearchIndexMode;
        settings.SearchIndexRoots = SplitIndexLines(SearchIndexRootsText);
        settings.SearchIndexExcludes = SplitIndexLines(SearchIndexExcludesText);
        settings.WindowsShellIntegrationEnabled = WindowsShellIntegrationEnabled;
        settings.MacFinderServiceEnabled = MacFinderServiceEnabled;
        settings.EnableElevatedOperations = EnableElevatedOperations;
        settings.TransferConcurrency = Math.Clamp((int)TransferConcurrency, 1, 4);
        settings.TransferSpeedLimitMb = Math.Clamp((int)TransferSpeedLimit, 0, 100_000);
        settings.CopyVerification = (CopyVerificationMode)Math.Clamp(CopyVerificationIndex, 0, 2);
        settings.CopyIgnoreOnOtherFileSystems = CopyIgnoreOnOtherFileSystems;
        settings.CopyIgnorePatterns = SplitIndexLines(CopyIgnorePatternsText);
        settings.ShowTransferPreview = ShowTransferPreview;
        settings.UploadRemoteEdits = UploadRemoteEdits;
        settings.ArchiveCompressionLevel = Math.Clamp((int)ArchiveCompressionLevel, 0, 9);
        settings.ArchiveLegacyEncoding = Enum.IsDefined((ZipLegacyEncoding)ArchiveEncodingIndex)
            ? (ZipLegacyEncoding)ArchiveEncodingIndex
            : ZipLegacyEncoding.Auto;
        settings.ArchiveSplitMb = Math.Clamp((int)ArchiveSplitMb, 0, 100_000);
        settings.FfmpegPath = (FfmpegPath ?? string.Empty).Trim();
        settings.UseSystemWindowFrame = UseSystemWindowFrame;
        settings.ShowWindowShadow = ShowWindowShadow;
        settings.ShowWindowBorder = ShowWindowBorder;
        settings.WindowButtonMode = WindowButtonMode;
        settings.SingleInstance = SingleInstance;
        settings.AllowMultipleWindows = AllowMultipleWindows;
        settings.FolderOpenMode = AllowMultipleWindows && FolderOpenIndex == 1
            ? FolderOpenMode.NewWindow
            : FolderOpenMode.CurrentWindow;
        settings.UndoBehavior = (UndoBehavior)Math.Clamp(UndoBehaviorIndex, 0, 3);
        settings.EnableGitIntegration = EnableGitIntegration;
        settings.ShowGitStatusBar = ShowGitStatusBar;
        settings.ShowGitPreview = ShowGitPreview;
        settings.ShowGitFileBadges = ShowGitFileBadges;
        settings.ShowGitCleanCheck = ShowGitCleanCheck;
        settings.ShowGitRepositoryBadges = ShowGitRepositoryBadges;
        settings.ShowGitSubmoduleBadges = ShowGitSubmoduleBadges;
        settings.DimGitIgnored = DimGitIgnored;
        settings.UseWindows11ContextMenu = UseWindows11ContextMenu;
        settings.ContextMenuShowQuickActionLabels = ContextMenuShowQuickActionLabels;
        settings.ContextMenuHeightPercent = ContextMenuHeightPercent;
        settings.ContextMenuShowOpenWith = ContextMenuShowOpenWith;
        settings.ContextMenuShowQuickPreview = ContextMenuShowQuickPreview;
        settings.ContextMenuShowReveal = ContextMenuShowReveal;
        settings.ContextMenuShowOpenIn = ContextMenuShowOpenIn;
        settings.ContextMenuShowCopyTo = ContextMenuShowCopyTo;
        settings.ContextMenuShowCompress = ContextMenuShowCompress;
        settings.ContextMenuShowTerminal = ContextMenuShowTerminal;
        int AdvancedPlacement(string key) => ContextMenuAdvancedItems
            .FirstOrDefault(item => item.Key == key)?.PlacementIndex ?? 1;
        settings.ContextMenuShowPasteLink = AdvancedPlacement(ContextMenuAdvancedCatalog.PasteLink) != 0;
        settings.ContextMenuShowBatchRename = AdvancedPlacement(ContextMenuAdvancedCatalog.BatchRename) != 0;
        settings.ContextMenuShowTags = AdvancedPlacement(ContextMenuAdvancedCatalog.Tags) != 0;
        settings.ContextMenuShowLinks = AdvancedPlacement(ContextMenuAdvancedCatalog.Links) != 0;
        settings.ContextMenuShowTools = AdvancedPlacement(ContextMenuAdvancedCatalog.Tools) != 0;
        settings.ContextMenuShowCompare = AdvancedPlacement(ContextMenuAdvancedCatalog.Compare) != 0;
        settings.ContextMenuShowImageConvert = AdvancedPlacement(ContextMenuAdvancedCatalog.ImageConvert) != 0;
        settings.ContextMenuShowAdmin = AdvancedPlacement(ContextMenuAdvancedCatalog.Admin) != 0;
        settings.ContextMenuShowProperties = AdvancedPlacement(ContextMenuAdvancedCatalog.Properties) != 0;
        settings.ContextMenuTopLevelAdvancedItems = ContextMenuAdvancedItems
            .Where(item => item.PlacementIndex == 2)
            .Select(item => item.Key)
            .ToList();
        settings.TerminalMode = TerminalMode;
        settings.ManualTerminalName = (ManualTerminalName ?? string.Empty).Trim();
        settings.ManualTerminalPath = (ManualTerminalPath ?? string.Empty).Trim();
        settings.ManualTerminalArguments = (ManualTerminalArguments ?? string.Empty).Trim();
        settings.ManualTerminalCommandArguments = (ManualTerminalCommandArguments ?? string.Empty).Trim();
        settings.TerminalPreferences = Terminals
            .Select(terminal => new TerminalPreference
            {
                Id = terminal.Id,
                IsDefault = terminal.IsDefault,
                ShowInContextMenu = terminal.ShowInContextMenu,
            })
            .ToList();
        settings.CustomCommands = CustomCommands
            .Where(command => !string.IsNullOrWhiteSpace(command.Command))
            .Select(command => new CustomCommand
            {
                Id = command.Id,
                Name = string.IsNullOrWhiteSpace(command.Name)
                    ? FirstWord(command.Command)
                    : command.Name.Trim(),
                Command = command.Command.Trim(),
                WorkingDirectory = string.IsNullOrWhiteSpace(command.WorkingDirectory)
                    ? "%d"
                    : command.WorkingDirectory.Trim(),
                ShowInContextMenu = command.ShowInContextMenu,
                RunInTerminal = command.RunInTerminal,
                RequiresSelection = command.RequiresSelection,
                ConfirmBeforeRun = command.ConfirmBeforeRun,
                PipeSelectionToStdin = command.PipeSelectionToStdin,
                EnvironmentVariables = command.EnvironmentVariables ?? string.Empty,
                PinnedToToolbar = command.PinnedToToolbar,
            })
            .ToList();
        settings.OpenWithDefaults = new Dictionary<string, string>(_openWithDefaults, StringComparer.Ordinal);
        settings.ShortcutOverrides = Shortcuts
            .Where(shortcut => string.IsNullOrWhiteSpace(shortcut.Gesture) ||
                               ShortcutService.TryParse(shortcut.Gesture, out _))
            .Select(shortcut => new
            {
                shortcut.Id,
                Gesture = ShortcutService.Normalize(shortcut.Gesture),
                Default = ShortcutService.Normalize(shortcut.DefaultGesture),
            })
            .Where(item => !string.Equals(item.Gesture, item.Default, StringComparison.Ordinal))
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last().Gesture, StringComparer.Ordinal);
        settings.CustomSidebarPaths = CustomPaths.Select(item => item.Path).ToList();
        settings.SidebarSectionOrder = SidebarSections.Select(section => section.Key).ToList();
        settings.HiddenSidebarSections = SidebarSections
            .Where(section => !section.IsVisible)
            .Select(section => section.Key)
            .ToList();
        settings.TopPinnedSidebarSections = SidebarSections
            .Where(section => section.PinPlacementIndex == 1)
            .Select(section => section.Key)
            .ToList();
        settings.BottomPinnedSidebarSections = SidebarSections
            .Where(section => section.PinPlacementIndex == 2)
            .Select(section => section.Key)
            .ToList();
        settings.HiddenPlaces = Places.Where(place => !place.IsVisible).Select(place => place.Key).ToList();
        if (_volumesLoadedSuccessfully)
            settings.HiddenVolumes = Volumes.Where(volume => !volume.IsVisible).Select(volume => volume.Key).ToList();
        if (_fileSystems is not null)
            settings.HiddenConnections = Connections.Where(item => !item.IsVisible).Select(item => item.Id).ToList();
        return settings;
    }

    public void Reset()
    {
        var defaults = new AppSettings();
        Language = defaults.Language;
        Theme = defaults.Theme;
        Accent = defaults.Accent;
        DarkBackground = defaults.DarkBackground;
        CompactMode = defaults.CompactMode;
        CollapseHints = defaults.CollapseHints;
        MacAppBundles = defaults.MacAppBundles;
        ShowHidden = defaults.ShowHidden;
        FoldersFirst = defaults.FoldersFirst;
        View = defaults.View;
        ConfirmPermanentDelete = defaults.ConfirmPermanentDelete;
        RestoreSession = defaults.RestoreSession;
        ShowSidebar = defaults.ShowSidebar;
        ShowVolumes = defaults.ShowVolumes;
        ShowHiddenVolumes = defaults.ShowHiddenVolumes;
        ShowThumbnails = defaults.ShowThumbnails;
        ShowTransferPanel = defaults.ShowTransferPanel;
        ShowSizeColumn = defaults.ShowSizeColumn;
        ShowModifiedColumn = defaults.ShowModifiedColumn;
        ShowTypeColumn = defaults.ShowTypeColumn;
        ShowPermissionColumn = defaults.ShowPermissionColumn;
        ShowOwnerColumn = defaults.ShowOwnerColumn;
        ShowTagsColumn = defaults.ShowTagsColumn;
        GridThumbnailSize = defaults.GridThumbnailSize;
        ListDensity = defaults.ListDensity;
        GroupBy = defaults.GroupBy;
        ShowPreviewPanel = defaults.ShowPreviewPanel;
        AutoFormatPreview = defaults.PreviewAutoFormat;
        PreviewPanelPlacementIndex = defaults.PreviewPanelPlacement == PreviewPanelPlacement.Bottom ? 1 : 0;
        SearchDepth = defaults.SearchDepth;
        MaxSearchResults = defaults.MaxSearchResults;
        SearchIndexEnabled = defaults.SearchIndexEnabled;
        SearchIndexMode = defaults.SearchIndexMode;
        SearchIndexRootsText = string.Join(Environment.NewLine, defaults.SearchIndexRoots);
        SearchIndexExcludesText = string.Join(Environment.NewLine, defaults.SearchIndexExcludes);
        WindowsShellIntegrationEnabled = defaults.WindowsShellIntegrationEnabled;
        MacFinderServiceEnabled = defaults.MacFinderServiceEnabled;
        EnableElevatedOperations = defaults.EnableElevatedOperations;
        TransferConcurrency = defaults.TransferConcurrency;
        TransferSpeedLimit = defaults.TransferSpeedLimitMb;
        CopyVerificationIndex = (int)defaults.CopyVerification;
        CopyIgnoreOnOtherFileSystems = defaults.CopyIgnoreOnOtherFileSystems;
        CopyIgnorePatternsText = string.Join(Environment.NewLine, defaults.CopyIgnorePatterns);
        ShowTransferPreview = defaults.ShowTransferPreview;
        UploadRemoteEdits = defaults.UploadRemoteEdits;
        ArchiveCompressionLevel = defaults.ArchiveCompressionLevel;
        ArchiveEncodingIndex = (int)defaults.ArchiveLegacyEncoding;
        ArchiveSplitMb = defaults.ArchiveSplitMb;
        FfmpegPath = defaults.FfmpegPath;
        UseSystemWindowFrame = defaults.UseSystemWindowFrame;
        ShowWindowShadow = defaults.ShowWindowShadow;
        ShowWindowBorder = defaults.ShowWindowBorder;
        WindowButtonMode = defaults.WindowButtonMode;
        SingleInstance = defaults.SingleInstance;
        AllowMultipleWindows = defaults.AllowMultipleWindows;
        FolderOpenIndex = defaults.FolderOpenMode == FolderOpenMode.NewWindow ? 1 : 0;
        UndoBehaviorIndex = (int)defaults.UndoBehavior;
        EnableGitIntegration = defaults.EnableGitIntegration;
        ShowGitStatusBar = defaults.ShowGitStatusBar;
        ShowGitPreview = defaults.ShowGitPreview;
        ShowGitFileBadges = defaults.ShowGitFileBadges;
        ShowGitCleanCheck = defaults.ShowGitCleanCheck;
        ShowGitRepositoryBadges = defaults.ShowGitRepositoryBadges;
        ShowGitSubmoduleBadges = defaults.ShowGitSubmoduleBadges;
        DimGitIgnored = defaults.DimGitIgnored;
        UseWindows11ContextMenu = defaults.UseWindows11ContextMenu;
        ContextMenuShowQuickActionLabels = defaults.ContextMenuShowQuickActionLabels;
        ContextMenuHeightPercent = defaults.ContextMenuHeightPercent;
        ContextMenuShowOpenWith = defaults.ContextMenuShowOpenWith;
        ContextMenuShowQuickPreview = defaults.ContextMenuShowQuickPreview;
        ContextMenuShowReveal = defaults.ContextMenuShowReveal;
        ContextMenuShowOpenIn = defaults.ContextMenuShowOpenIn;
        ContextMenuShowCopyTo = defaults.ContextMenuShowCopyTo;
        ContextMenuShowCompress = defaults.ContextMenuShowCompress;
        ContextMenuShowTerminal = defaults.ContextMenuShowTerminal;
        foreach (var item in ContextMenuAdvancedItems)
            item.PlacementIndex = 1;
        TerminalMode = defaults.TerminalMode;
        ManualTerminalName = defaults.ManualTerminalName;
        ManualTerminalPath = defaults.ManualTerminalPath;
        ManualTerminalArguments = defaults.ManualTerminalArguments;
        ManualTerminalCommandArguments = defaults.ManualTerminalCommandArguments;
        ReloadTerminals(resetToDefaults: true);
        CustomCommands.Clear();
        OnPropertyChanged(nameof(HasCustomCommands));
        _openWithDefaults.Clear();
        OnPropertyChanged(nameof(HasOpenWithDefaults));
        OnPropertyChanged(nameof(OpenWithSummary));
        CustomPaths.Clear();
        NewCustomPath = string.Empty;
        CustomPathError = null;
        foreach (var connection in Connections)
            connection.IsVisible = true;
        ResetPlaces();
        ResetVolumes();
        ResetSidebarLayout();
        ResetShortcuts();
    }

    public void ResetShortcuts()
    {
        foreach (var shortcut in Shortcuts)
            shortcut.Gesture = shortcut.DefaultGesture;
    }

    public void ResetPlaces()
    {
        foreach (var place in Places)
            place.IsVisible = true;
    }

    public void ResetVolumes()
    {
        foreach (var volume in Volumes)
            volume.IsVisible = true;
    }

    public void ResetSidebarLayout()
    {
        SidebarSections.Clear();
        foreach (var key in SidebarSectionCatalog.DefaultOrder)
        {
            SidebarSections.Add(new SidebarSectionSettingViewModel
            {
                Key = key,
                Label = SidebarSectionCatalog.Label(key),
                IsVisible = true,
                PinPlacementIndex = SidebarSectionCatalog.BottomPinnedByDefault.Contains(key) ? 2 : 0,
            });
        }
    }

    public void MoveSidebarSection(string? key, int delta)
    {
        if (string.IsNullOrEmpty(key))
            return;
        var index = SidebarSections.ToList().FindIndex(section => section.Key == key);
        if (index < 0)
            return;
        var target = index + delta;
        if (target < 0 || target >= SidebarSections.Count)
            return;
        SidebarSections.Move(index, target);
    }

    public void SetLanguage(string value)
    {
        if (Enum.TryParse<UiLanguage>(value, true, out var language))
            Language = language;
    }

    public void SetTheme(string value)
    {
        if (Enum.TryParse<AppTheme>(value, true, out var theme))
            Theme = theme;
    }

    public void SetView(string value)
    {
        if (Enum.TryParse<ViewKind>(value, true, out var view))
            View = view;
    }

    public void SetGridThumbnailSize(string value)
    {
        if (Enum.TryParse<GridThumbnailSize>(value, true, out var size))
            GridThumbnailSize = size;
    }

    public void SetListDensity(string value)
    {
        if (Enum.TryParse<ListDensity>(value, true, out var density))
            ListDensity = density;
    }

    public void SetGroupBy(string value)
    {
        if (Enum.TryParse<GroupByMode>(value, true, out var mode))
            GroupBy = mode;
    }

    public void SetSearchIndexMode(string value)
    {
        if (Enum.TryParse<SearchIndexMode>(value, true, out var mode))
            SearchIndexMode = mode;
    }

    public async Task AddSearchIndexRootAsync(IDialogService dialogs)
    {
        var path = await dialogs.PickFolderAsync(L10n.T("选择要索引的文件夹")).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
            return;

        var roots = SplitIndexLines(SearchIndexRootsText);
        if (!roots.Contains(path, StringComparer.OrdinalIgnoreCase))
            roots.Add(path);
        SearchIndexRootsText = string.Join(Environment.NewLine, roots);
    }

    public async Task RebuildSearchIndexAsync()
    {
        if (IsRebuildingIndex)
            return;

        var services = App.Services;
        if (services is null)
            return;

        IsRebuildingIndex = true;
        SearchIndexStatus = L10n.T("正在重建索引…");
        try
        {
            var config = new SearchIndexConfig(SearchIndexMode,
                SplitIndexLines(SearchIndexRootsText), SplitIndexLines(SearchIndexExcludesText));
            var progress = new Progress<SearchIndexProgress>(value =>
            {
                SearchIndexStatus = L10n.Format("已索引 {0} 个文件 · {1} 个文件夹",
                    value.Files, value.Directories);
            });
            await services.SearchIndex.BuildAsync(config, progress).ConfigureAwait(true);
            SearchIndexStatus = services.SearchIndex.StatusText;
        }
        catch (Exception ex)
        {
            SearchIndexStatus = ex.Message;
        }
        finally
        {
            IsRebuildingIndex = false;
        }
    }

    public void RefreshSearchIndexStatus()
    {
        var index = App.Services?.SearchIndex;
        if (index is not null)
            SearchIndexStatus = index.StatusText;
        RefreshPlatformIntegrationStatus();
    }

    public void RefreshPlatformIntegrationStatus()
    {
        var integration = App.Services?.PlatformIntegration;
        if (integration is null || !integration.IsSupported)
        {
            PlatformIntegrationStatus = L10n.T("当前平台不支持系统菜单集成。");
            return;
        }

        PlatformIntegrationStatus = integration.IsRegistered()
            ? L10n.T("系统菜单集成已安装。")
            : L10n.T("系统菜单集成未安装。");
    }

    public void RefreshMacPermissions()
    {
        if (!IsMacOS)
        {
            FullDiskAccessStatus = string.Empty;
            FinderAutomationStatus = string.Empty;
            return;
        }

        FullDiskAccessStatus = DescribeMacPermission(MacPermissions.CheckFullDiskAccess(), fullDiskAccess: true);
        FinderAutomationStatus = DescribeMacPermission(MacPermissions.CheckFinderAutomation(), fullDiskAccess: false);
    }

    public void RefreshWindowsPermissions()
    {
        if (!IsWindows)
        {
            WindowsElevationStatus = string.Empty;
            WindowsRecycleBinStatus = string.Empty;
            WindowsControlledFolderStatus = string.Empty;
            return;
        }

        WindowsElevationStatus = WindowsPermissions.IsElevated
            ? L10n.T("当前以管理员身份运行。")
            : L10n.T("当前以标准用户权限运行。Windows 没有统一的文件访问权限申请入口；遇到「拒绝访问」时，可在右键菜单中使用管理员操作。");

        WindowsRecycleBinStatus = WindowsPermissions.CheckRecycleBinPolicy() switch
        {
            WindowsRecycleBinPolicy.Enabled => L10n.T("回收站已启用。"),
            WindowsRecycleBinPolicy.SomeDrivesBypass => L10n.T("部分磁盘已设置为直接永久删除，不会进入回收站。"),
            WindowsRecycleBinPolicy.Disabled => L10n.T("回收站已被策略关闭；删除将直接永久删除。"),
            _ => L10n.T("无法检测回收站策略。"),
        };

        WindowsControlledFolderStatus = WindowsPermissions.CheckControlledFolderAccess() switch
        {
            WindowsControlledFolderAccess.Disabled => L10n.T("未开启。"),
            WindowsControlledFolderAccess.Enabled => L10n.T("已开启。如果写入桌面、文档等目录被拦截，请在 Windows 安全中心中允许 Ordoa。"),
            WindowsControlledFolderAccess.Audit => L10n.T("审核模式。"),
            _ => L10n.T("无法检测。"),
        };
    }

    public async Task RequestFinderAutomationAsync(TrashService? trash)
    {
        if (trash is null || IsRequestingFinderAutomation)
            return;

        IsRequestingFinderAutomation = true;
        try
        {
            await trash.RequestFinderAutomationAsync().ConfigureAwait(true);
            RefreshMacPermissions();
        }
        finally
        {
            IsRequestingFinderAutomation = false;
        }
    }

    private static string DescribeMacPermission(MacPermissionState state, bool fullDiskAccess)
        => state switch
        {
            MacPermissionState.Granted => L10n.T("已授权"),
            MacPermissionState.Denied or MacPermissionState.NotDetermined => fullDiskAccess
                ? L10n.T("未授权，请在系统设置 → 隐私与安全性 → 完全磁盘访问权限中开启 Ordoa。")
                : L10n.T("未授权，请点击「请求授权」，或在系统设置 → 隐私与安全性 → 自动化中开启 Ordoa。"),
            _ => L10n.T("无法检测当前状态。"),
        };

    public async Task ApplyPlatformIntegrationAsync()
    {
        var services = App.Services;
        if (services is null || IsApplyingPlatformIntegration)
            return;

        IsApplyingPlatformIntegration = true;
        PlatformIntegrationStatus = L10n.T("正在更新系统集成…");
        try
        {
            var enabled = services.PlatformIntegration.IsWindows
                ? WindowsShellIntegrationEnabled
                : MacFinderServiceEnabled;
            var result = await services.PlatformIntegration.ApplyAsync(enabled).ConfigureAwait(true);
            PlatformIntegrationStatus = result.Message;
        }
        catch (Exception ex)
        {
            PlatformIntegrationStatus = ex.Message;
        }
        finally
        {
            IsApplyingPlatformIntegration = false;
        }
    }

    private static List<string> SplitIndexLines(string text)
        => (text ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public void SetAccent(string value)
    {
        if (Enum.TryParse<AccentKind>(value, true, out var accent))
            Accent = accent;
    }

    public void SetDarkBackground(string value)
    {
        if (Enum.TryParse<DarkBackground>(value, true, out var background))
            DarkBackground = background;
    }

    public void SetContextMenuHeightPercent(string value)
    {
        if (int.TryParse(value, out var percent) && percent is 40 or 60 or 80)
            ContextMenuHeightPercent = percent;
    }

    public void SetWindowButtonMode(string value)
    {
        if (Enum.TryParse<WindowButtonMode>(value, true, out var mode))
            WindowButtonMode = mode;
    }

    public bool AddCustomPath()
    {
        var input = (NewCustomPath ?? string.Empty).Trim().Trim('"');
        if (input.Length == 0)
        {
            CustomPathError = L10n.T("请输入路径。");
            return false;
        }

        if (input == "~")
            input = AppPaths.Home;
        else if (input.StartsWith("~/", StringComparison.Ordinal))
            input = Path.Combine(AppPaths.Home, input[2..]);

        string full;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
        }
        catch
        {
            CustomPathError = L10n.T("路径格式无效。");
            return false;
        }

        if (!Directory.Exists(full))
        {
            CustomPathError = L10n.T("路径不存在或不是文件夹。");
            return false;
        }

        if (CustomPaths.Any(item => string.Equals(item.Path, full, StringComparison.OrdinalIgnoreCase)))
        {
            CustomPathError = L10n.T("该路径已添加。");
            return false;
        }

        CustomPaths.Add(new CustomPathViewModel { Path = full });
        NewCustomPath = string.Empty;
        CustomPathError = null;
        return true;
    }

    public void RemoveCustomPath(string path)
    {
        var item = CustomPaths.FirstOrDefault(entry => string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
            CustomPaths.Remove(item);
        CustomPathError = null;
    }

    private static string FirstWord(string command)
    {
        var trimmed = command.Trim();
        var index = trimmed.IndexOfAny([' ', '\t', '\r', '\n']);
        return index > 0 ? trimmed[..index] : trimmed;
    }
}
