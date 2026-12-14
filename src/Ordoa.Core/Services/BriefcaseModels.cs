using System.Text.Json;
using System.Text.Json.Serialization;
using Ordoa.Core.Localization;

namespace Ordoa.Core.Services;

/// <summary>Stable identifiers and limits shared by every Ordoa Briefcase implementation.</summary>
public static class BriefcaseSpec
{
    public const string Format = "ordoa-briefcase";
    public const int Version = 1;
    public const string ConfigFileName = ".ordoa-briefcase.json";
    public const string TempFilePrefix = ".ordoa-briefcase.tmp-";
    public const int MaxFiles = 200_000;
    public const int MaxConfigBytes = 1024 * 1024;
    public const string EndpointLocal = "local";
    public const string EndpointConnection = "connection";
}

public enum BriefcaseConflictPolicy
{
    KeepBoth,
    PreferLocal,
    PreferBriefcase,
}

public enum BriefcaseChangeKind
{
    UploadLocal,
    DownloadBriefcase,
    DeleteLocal,
    DeleteBriefcase,
    ConflictKeepBoth,
    ConflictUseLocal,
    ConflictUseBriefcase,
}

public enum BriefcaseProgressStage
{
    ScanningWorkspace,
    ScanningBriefcase,
    Applying,
}

/// <summary>The portable configuration stored in <c>.ordoa-briefcase.json</c> at a briefcase root.</summary>
public sealed class BriefcaseConfig
{
    public string? Format { get; set; }
    public int Version { get; set; }
    public string? Id { get; set; }
    public string? Name { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public List<string>? Exclude { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public BriefcaseConfig Clone() => new()
    {
        Format = Format,
        Version = Version,
        Id = Id,
        Name = Name,
        CreatedAt = CreatedAt,
        Exclude = Exclude is null ? [] : [.. Exclude],
        Extra = Extra is null
            ? null
            : Extra.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
    };

    public static void Validate(BriefcaseConfig config)
    {
        if (!string.Equals(config.Format, BriefcaseSpec.Format, StringComparison.Ordinal))
            throw new InvalidDataException(L10n.T("这不是有效的 Ordoa 公文包配置文件"));

        if (config.Version <= 0)
            throw new InvalidDataException(L10n.T("公文包配置版本无效"));
        if (config.Version > BriefcaseSpec.Version)
        {
            throw new InvalidDataException(L10n.Format(
                "公文包配置版本为 {0}，高于当前支持的版本 {1}；请升级 Ordoa 后再打开",
                config.Version, BriefcaseSpec.Version));
        }
        if (config.Version != BriefcaseSpec.Version)
            throw new InvalidDataException(L10n.Format("不支持的公文包配置版本: {0}", config.Version));

        if (string.IsNullOrWhiteSpace(config.Id) || !Guid.TryParse(config.Id, out var id))
            throw new InvalidDataException(L10n.T("公文包配置缺少有效的 id"));
        config.Id = id.ToString("D");
        config.Exclude = config.Exclude is null ? [] : [.. config.Exclude.Where(pattern => pattern is not null)];
    }
}

/// <summary>One side of a briefcase binding. Paths are normalized provider-native paths.</summary>
public sealed class BriefcaseEndpoint
{
    public string Kind { get; set; } = BriefcaseSpec.EndpointLocal;
    public string? ConnectionId { get; set; }
    public string Path { get; set; } = string.Empty;

    public BriefcaseEndpoint Clone() => new()
    {
        Kind = Kind,
        ConnectionId = ConnectionId,
        Path = Path,
    };
}

/// <summary>Local, non-portable binding state for one briefcase on this device.</summary>
public sealed class BriefcaseBinding
{
    public string BriefcaseId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public BriefcaseEndpoint Briefcase { get; set; } = new();
    public BriefcaseEndpoint Workspace { get; set; } = new();
    public DateTimeOffset? LastSyncAt { get; set; }
    public BriefcaseConflictPolicy ConflictPolicy { get; set; } = BriefcaseConflictPolicy.KeepBoth;

    /// <summary>Last synced relative path to lowercase SHA-256 content hash.</summary>
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.Ordinal);

    public BriefcaseBinding Clone() => new()
    {
        BriefcaseId = BriefcaseId,
        Name = Name,
        Briefcase = Briefcase?.Clone() ?? new BriefcaseEndpoint(),
        Workspace = Workspace?.Clone() ?? new BriefcaseEndpoint(),
        LastSyncAt = LastSyncAt,
        ConflictPolicy = ConflictPolicy,
        Files = new Dictionary<string, string>(Files ?? [], StringComparer.Ordinal),
    };
}

/// <summary>Device identity and all briefcase bindings stored in the local config directory.</summary>
public sealed class BriefcaseLocalState
{
    public int Version { get; set; } = 1;
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public List<BriefcaseBinding> Bindings { get; set; } = [];
}

public sealed record BriefcaseProgress(
    BriefcaseProgressStage Stage,
    int Files,
    long Bytes,
    string CurrentPath);

public sealed record BriefcaseChange(
    string RelativePath,
    BriefcaseChangeKind Kind,
    string? LocalHash,
    string? BriefcaseHash,
    string? ConflictPath = null)
{
    public bool IsConflict => Kind is BriefcaseChangeKind.ConflictKeepBoth
        or BriefcaseChangeKind.ConflictUseLocal or BriefcaseChangeKind.ConflictUseBriefcase;
}

public sealed class BriefcasePlan
{
    public BriefcaseConfig Config { get; init; } = new();
    public IReadOnlyList<BriefcaseChange> Changes { get; init; } = [];
    public IReadOnlyDictionary<string, string> ReconciledFiles { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
    public IReadOnlyList<string> ReconciledDeletions { get; init; } = [];

    public int UploadCount => Changes.Count(change => change.Kind == BriefcaseChangeKind.UploadLocal);
    public int DownloadCount => Changes.Count(change => change.Kind == BriefcaseChangeKind.DownloadBriefcase);
    public int DeleteCount => Changes.Count(change => change.Kind is BriefcaseChangeKind.DeleteLocal
        or BriefcaseChangeKind.DeleteBriefcase);
    public int ConflictCount => Changes.Count(change => change.IsConflict);
    public bool HasChanges => Changes.Count > 0;
}

public sealed record BriefcaseError(string RelativePath, string Message);

public sealed class BriefcaseApplyResult
{
    public Dictionary<string, string> Files { get; init; } = new(StringComparer.Ordinal);
    public int Succeeded { get; init; }
    public int Failed { get; init; }
    public IReadOnlyList<BriefcaseError> Errors { get; init; } = [];
    public bool HasFailures => Failed > 0;
}

internal sealed record BriefcaseFileInfo(string RelativePath, string Hash, long Size, DateTimeOffset? Modified);
