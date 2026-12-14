using System.Text;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Services;
using Ordoa.Core.Util;

namespace Ordoa.Core.Tests;

public sealed class BriefcaseExclusionTests
{
    [Theory]
    [InlineData("note.tmp", false, true)]
    [InlineData("dir/NOTE.TMP", false, true)]
    [InlineData("note.tmp/child.txt", false, true)]
    [InlineData("node_modules", false, false)]
    [InlineData("node_modules", true, true)]
    [InlineData("x/node_modules/y.js", false, true)]
    [InlineData("root.txt", false, true)]
    [InlineData("sub/root.txt", false, false)]
    [InlineData("docs/a.md", false, true)]
    [InlineData("docs/sub/a.md", false, false)]
    [InlineData("docs/a.txt", false, false)]
    [InlineData("a/b", false, true)]
    [InlineData("a/x/b", false, true)]
    [InlineData("a/x/y/b", false, true)]
    [InlineData("foo.log", false, true)]
    [InlineData("logs/SUB/foo.LOG", false, true)]
    [InlineData("keep.txt", false, false)]
    public void Patterns_MatchPortableRules(string path, bool isDirectory, bool expected)
    {
        var exclusions = new BriefcaseExclusions(
        [
            "*.tmp",
            "node_modules/",
            "/root.txt",
            "docs/*.md",
            "a/**/b",
            "**/*.log",
        ]);

        Assert.Equal(expected, exclusions.IsExcluded(path, isDirectory));
    }

    [Fact]
    public void ReservedPaths_AreDetected()
    {
        Assert.True(BriefcaseExclusions.IsReservedRelativePath(".ordoa-briefcase.json"));
        Assert.True(BriefcaseExclusions.IsReservedRelativePath("sub/.ordoa-briefcase.tmp-123/part"));
        Assert.False(BriefcaseExclusions.IsReservedRelativePath("sub/.ordoa-briefcase.json"));
        Assert.False(BriefcaseExclusions.IsReservedRelativePath("normal.txt"));
    }
}

public sealed class BriefcaseCoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"ordoa-briefcase-{Guid.NewGuid():N}");
    private readonly BriefcaseService _service = new();

    public BriefcaseCoreTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task Config_RoundTripsAndPreservesUnknownFields()
    {
        var folder = Path.Combine(_root, "briefcase");
        Directory.CreateDirectory(folder);
        var id = Guid.NewGuid().ToString("D");
        var raw = $$"""
        {
          "format": "ordoa-briefcase",
          "version": 1,
          "id": "{{id}}",
          "name": "USB",
          "createdAt": "2026-12-14T00:00:00Z",
          "exclude": ["*.tmp", "cache/"],
          "futureField": { "keep": true }
        }
        """;
        await File.WriteAllTextAsync(Path.Combine(folder, BriefcaseSpec.ConfigFileName), raw);

        var config = await _service.ReadConfigAsync(LocalFileSystem.Instance, folder);
        Assert.Equal(id, config.Id);
        Assert.Equal("USB", config.Name);
        Assert.Equal(["*.tmp", "cache/"], config.Exclude);
        Assert.True(config.Extra?.ContainsKey("futureField"));

        config.Exclude!.Add("*.log");
        await _service.WriteConfigAsync(LocalFileSystem.Instance, folder, config);
        var written = await File.ReadAllTextAsync(Path.Combine(folder, BriefcaseSpec.ConfigFileName));
        Assert.Contains("futureField", written);
        Assert.Contains("*.log", written);

        var reloaded = await _service.ReadConfigAsync(LocalFileSystem.Instance, folder);
        Assert.Equal(["*.tmp", "cache/", "*.log"], reloaded.Exclude);
    }

    [Fact]
    public async Task Config_RejectsInvalidOrNewerFormat()
    {
        var folder = Path.Combine(_root, "bad");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, BriefcaseSpec.ConfigFileName);

        await File.WriteAllTextAsync(path, """{"format":"other","version":1,"id":"5f0c7e1a-0000-4000-8000-000000000001"}""");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _service.ReadConfigAsync(LocalFileSystem.Instance, folder));

        await File.WriteAllTextAsync(path, """{"format":"ordoa-briefcase","version":99,"id":"5f0c7e1a-0000-4000-8000-000000000001"}""");
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
            _service.ReadConfigAsync(LocalFileSystem.Instance, folder));
        Assert.Contains("99", ex.Message);
    }

    [Fact]
    public async Task Create_WritesHiddenConfigAndRefusesDuplicate()
    {
        var folder = Path.Combine(_root, "usb");
        Directory.CreateDirectory(folder);
        var config = await _service.CreateAsync(LocalFileSystem.Instance, folder, "My USB",
            ["*.tmp", "node_modules/"]);
        Assert.Equal(BriefcaseSpec.Format, config.Format);
        Assert.Equal(BriefcaseSpec.Version, config.Version);
        Assert.True(Guid.TryParse(config.Id, out _));
        var configPath = Path.Combine(folder, BriefcaseSpec.ConfigFileName);
        Assert.True(File.Exists(configPath));
        Assert.Contains("node_modules/", await File.ReadAllTextAsync(configPath));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateAsync(LocalFileSystem.Instance, folder));
    }

    [Fact]
    public async Task Store_PersistsDeviceAndBindings()
    {
        var storePath = Path.Combine(_root, "config", "briefcases.json");
        var store = new BriefcaseStore(storePath);
        var deviceId = store.DeviceId;
        Assert.True(Guid.TryParse(deviceId, out _));
        Assert.Equal(8, store.DeviceShortId.Length);

        var binding = new BriefcaseBinding
        {
            BriefcaseId = Guid.NewGuid().ToString("D"),
            Name = "USB",
            Briefcase = new BriefcaseEndpoint { Kind = "local", Path = "/usb" },
            Workspace = new BriefcaseEndpoint { Kind = "local", Path = "/home/user/docs" },
            Files = new Dictionary<string, string>(StringComparer.Ordinal) { ["a.txt"] = new string('a', 64) },
        };
        store.Upsert(binding);

        var reloaded = new BriefcaseStore(storePath);
        Assert.Equal(deviceId, reloaded.DeviceId);
        var loaded = Assert.Single(reloaded.GetBindings());
        Assert.Equal(binding.BriefcaseId, loaded.BriefcaseId);
        Assert.Equal(new string('a', 64), loaded.Files["a.txt"]);

        Assert.True(reloaded.Remove(binding.BriefcaseId));
        Assert.Empty(new BriefcaseStore(storePath).GetBindings());
    }

    [Fact]
    public void ValidateLayout_RejectsSameOrNestedRoots()
    {
        var workspace = Path.Combine(_root, "work");
        var nested = Path.Combine(workspace, "briefcase");
        Directory.CreateDirectory(nested);
        Assert.Throws<InvalidOperationException>(() =>
            BriefcaseService.ValidateLayout(LocalFileSystem.Instance, workspace,
                LocalFileSystem.Instance, workspace));
        Assert.Throws<InvalidOperationException>(() =>
            BriefcaseService.ValidateLayout(LocalFileSystem.Instance, workspace,
                LocalFileSystem.Instance, nested));
        Assert.Throws<InvalidOperationException>(() =>
            BriefcaseService.ValidateLayout(LocalFileSystem.Instance, nested,
                LocalFileSystem.Instance, workspace));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* ignore */ }
    }
}

public sealed class BriefcaseSyncTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"ordoa-briefcase-sync-{Guid.NewGuid():N}");
    private readonly string _briefcase;
    private readonly string _workspace;
    private readonly BriefcaseService _service = new();

    public BriefcaseSyncTests()
    {
        Directory.CreateDirectory(_root);
        _briefcase = Path.Combine(_root, "usb");
        _workspace = Path.Combine(_root, "workspace");
        Directory.CreateDirectory(_briefcase);
        Directory.CreateDirectory(_workspace);
    }

    private Task<BriefcaseConfig> CreateConfigAsync(params string[] excludes)
        => _service.CreateAsync(LocalFileSystem.Instance, _briefcase, "Test", excludes);

    private Task<BriefcasePlan> PlanAsync(IReadOnlyDictionary<string, string> baseline,
        BriefcaseConflictPolicy policy = BriefcaseConflictPolicy.KeepBoth,
        string deviceShortId = "device01")
        => _service.PlanAsync(LocalFileSystem.Instance, _workspace,
            LocalFileSystem.Instance, _briefcase, baseline, policy, deviceShortId);

    private Task<BriefcaseApplyResult> ApplyAsync(BriefcasePlan plan,
        IReadOnlyDictionary<string, string> baseline)
        => _service.ApplyAsync(LocalFileSystem.Instance, _workspace,
            LocalFileSystem.Instance, _briefcase, plan, baseline);

    private async Task<Dictionary<string, string>> SyncAsync(
        Dictionary<string, string> baseline,
        BriefcaseConflictPolicy policy = BriefcaseConflictPolicy.KeepBoth)
    {
        var plan = await PlanAsync(baseline, policy);
        var result = await ApplyAsync(plan, baseline);
        Assert.Equal(0, result.Failed);
        return result.Files;
    }

    [Fact]
    public async Task InitialSync_UploadsRegularAndHiddenFiles_ButNotConfigOrExcluded()
    {
        await CreateConfigAsync("*.tmp", "cache/");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "keep.txt"), "keep");
        await File.WriteAllTextAsync(Path.Combine(_workspace, ".env"), "secret");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "skip.tmp"), "tmp");
        Directory.CreateDirectory(Path.Combine(_workspace, "cache", "nested"));
        await File.WriteAllTextAsync(Path.Combine(_workspace, "cache", "nested", "a.bin"), "cached");
        Directory.CreateDirectory(Path.Combine(_workspace, "docs"));
        await File.WriteAllTextAsync(Path.Combine(_workspace, "docs", "readme.md"), "hello");

        var plan = await PlanAsync(new Dictionary<string, string>());
        Assert.Equal(3, plan.UploadCount);
        Assert.Equal(0, plan.DownloadCount);
        var result = await ApplyAsync(plan, new Dictionary<string, string>());
        Assert.Equal(0, result.Failed);

        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(_briefcase, "keep.txt")));
        Assert.Equal("secret", await File.ReadAllTextAsync(Path.Combine(_briefcase, ".env")));
        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(_briefcase, "docs", "readme.md")));
        Assert.False(File.Exists(Path.Combine(_briefcase, "skip.tmp")));
        Assert.False(Directory.Exists(Path.Combine(_briefcase, "cache")));
        Assert.True(File.Exists(Path.Combine(_briefcase, BriefcaseSpec.ConfigFileName)));
        Assert.Equal(3, result.Files.Count);
        Assert.DoesNotContain(result.Files.Keys, key => key.StartsWith(".ordoa-briefcase", StringComparison.Ordinal));

        var second = await PlanAsync(result.Files);
        Assert.Empty(second.Changes);
    }

    [Fact]
    public async Task InitialSync_DownloadsExistingBriefcaseFiles()
    {
        await CreateConfigAsync();
        Directory.CreateDirectory(Path.Combine(_briefcase, "from-usb"));
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "from-usb", "file.txt"), "briefcase data");

        var baseline = await SyncAsync([]);

        Assert.Equal("briefcase data", await File.ReadAllTextAsync(Path.Combine(_workspace, "from-usb", "file.txt")));
        Assert.Single(baseline);
        Assert.Contains("from-usb/file.txt", baseline.Keys);
    }

    [Fact]
    public async Task ModificationsAndDeletions_SyncBothWays()
    {
        await CreateConfigAsync();
        var doc = Path.Combine(_workspace, "docs", "a.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(doc)!);
        await File.WriteAllTextAsync(doc, "v1");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "other.txt"), "other");
        var baseline = await SyncAsync([]);

        // Local edit uploads.
        await File.WriteAllTextAsync(doc, "v2 local");
        baseline = await SyncAsync(baseline);
        Assert.Equal("v2 local", await File.ReadAllTextAsync(Path.Combine(_briefcase, "docs", "a.txt")));

        // Briefcase edit downloads.
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "docs", "a.txt"), "v3 briefcase");
        baseline = await SyncAsync(baseline);
        Assert.Equal("v3 briefcase", await File.ReadAllTextAsync(doc));

        // Local delete removes from briefcase.
        File.Delete(doc);
        var deletePlan = await PlanAsync(baseline);
        Assert.Equal(1, deletePlan.DeleteCount);
        baseline = await SyncAsync(baseline);
        Assert.False(File.Exists(Path.Combine(_briefcase, "docs", "a.txt")));
        Assert.DoesNotContain(baseline.Keys, key => key == "docs/a.txt");

        // Briefcase delete removes from workspace.
        File.Delete(Path.Combine(_briefcase, "other.txt"));
        baseline = await SyncAsync(baseline);
        Assert.False(File.Exists(Path.Combine(_workspace, "other.txt")));
        Assert.Empty(baseline);
    }

    [Fact]
    public async Task Conflict_KeepBoth_PreservesLocalAsConflictCopyAndKeepsBriefcaseAtOriginal()
    {
        await CreateConfigAsync();
        var localFile = Path.Combine(_workspace, "report.txt");
        await File.WriteAllTextAsync(localFile, "base");
        var baseline = await SyncAsync([]);

        await File.WriteAllTextAsync(localFile, "local edit");
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "report.txt"), "briefcase edit");

        var plan = await PlanAsync(baseline, BriefcaseConflictPolicy.KeepBoth, "a1b2c3d4");
        var change = Assert.Single(plan.Changes);
        Assert.Equal(BriefcaseChangeKind.ConflictKeepBoth, change.Kind);
        Assert.NotNull(change.ConflictPath);
        Assert.StartsWith("report (ordoa-conflict-a1b2c3d4-", change.ConflictPath);
        Assert.EndsWith(".txt", change.ConflictPath);

        var result = await ApplyAsync(plan, baseline);
        Assert.Equal(0, result.Failed);
        Assert.Equal("briefcase edit", await File.ReadAllTextAsync(localFile));
        Assert.Equal("local edit", await File.ReadAllTextAsync(Path.Combine(_workspace, change.ConflictPath!)));
        Assert.Equal("briefcase edit", await File.ReadAllTextAsync(Path.Combine(_briefcase, "report.txt")));
        Assert.Equal("local edit", await File.ReadAllTextAsync(Path.Combine(_briefcase, change.ConflictPath!)));
        Assert.Equal(change.BriefcaseHash, result.Files["report.txt"]);
        Assert.Equal(change.LocalHash, result.Files[change.ConflictPath!]);
        Assert.Empty((await PlanAsync(result.Files)).Changes);
    }

    [Theory]
    [InlineData(BriefcaseConflictPolicy.PreferLocal, "local edit", "local edit")]
    [InlineData(BriefcaseConflictPolicy.PreferBriefcase, "briefcase edit", "briefcase edit")]
    public async Task Conflict_Policies_ChooseWinningSide(BriefcaseConflictPolicy policy,
        string expectedLocal, string expectedBriefcase)
    {
        await CreateConfigAsync();
        var localFile = Path.Combine(_workspace, "report.txt");
        await File.WriteAllTextAsync(localFile, "base");
        var baseline = await SyncAsync([]);
        await File.WriteAllTextAsync(localFile, "local edit");
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "report.txt"), "briefcase edit");

        var plan = await PlanAsync(baseline, policy);
        Assert.Single(plan.Changes);
        Assert.Equal(1, plan.ConflictCount);
        var result = await ApplyAsync(plan, baseline);
        Assert.Equal(0, result.Failed);
        Assert.Equal(expectedLocal, await File.ReadAllTextAsync(localFile));
        Assert.Equal(expectedBriefcase, await File.ReadAllTextAsync(Path.Combine(_briefcase, "report.txt")));
        Assert.Empty((await PlanAsync(result.Files)).Changes);
    }

    [Fact]
    public async Task DeleteVsModify_ModificationWins()
    {
        await CreateConfigAsync();
        var localFile = Path.Combine(_workspace, "keep-local.txt");
        await File.WriteAllTextAsync(localFile, "base");
        var removedRemote = Path.Combine(_briefcase, "keep-remote.txt");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "keep-remote.txt"), "base2");
        var baseline = await SyncAsync([]);

        // Local deletes, briefcase modifies → restore local.
        File.Delete(localFile);
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "keep-local.txt"), "remote modified");
        // Briefcase deletes, local modifies → upload local.
        File.Delete(removedRemote);
        await File.WriteAllTextAsync(Path.Combine(_workspace, "keep-remote.txt"), "local modified");

        var plan = await PlanAsync(baseline);
        Assert.Equal(0, plan.ConflictCount);
        var result = await ApplyAsync(plan, baseline);
        Assert.Equal(0, result.Failed);
        Assert.Equal("remote modified", await File.ReadAllTextAsync(localFile));
        Assert.Equal("local modified", await File.ReadAllTextAsync(removedRemote));
        Assert.Empty((await PlanAsync(result.Files)).Changes);
    }

    [Fact]
    public async Task Exclusions_AreStoredInHiddenConfig_AndNeverTouchExcludedFiles()
    {
        var config = await CreateConfigAsync("*.tmp", "cache/");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "keep.txt"), "keep");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "local.tmp"), "local tmp");
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "remote.tmp"), "remote tmp");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "both.tmp"), "local side");
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "both.tmp"), "briefcase side");

        var baseline = await SyncAsync([]);
        Assert.True(File.Exists(Path.Combine(_workspace, "local.tmp")));
        Assert.True(File.Exists(Path.Combine(_briefcase, "remote.tmp")));
        Assert.Equal("local side", await File.ReadAllTextAsync(Path.Combine(_workspace, "both.tmp")));
        Assert.Equal("briefcase side", await File.ReadAllTextAsync(Path.Combine(_briefcase, "both.tmp")));
        Assert.False(File.Exists(Path.Combine(_briefcase, "local.tmp")));
        Assert.False(File.Exists(Path.Combine(_workspace, "remote.tmp")));

        // Editing rules in the hidden file takes effect on the next scan.
        var latest = await _service.ReadConfigAsync(LocalFileSystem.Instance, _briefcase);
        latest.Exclude = [".DS_Store", "*.log"];
        await _service.WriteConfigAsync(LocalFileSystem.Instance, _briefcase, latest);
        await File.WriteAllTextAsync(Path.Combine(_workspace, "local.tmp"), "now synced");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "ignored.log"), "log");

        var plan = await PlanAsync(baseline);
        Assert.All(plan.Changes, change => Assert.False(change.RelativePath.EndsWith(".log", StringComparison.Ordinal)));
        var result = await ApplyAsync(plan, baseline);
        Assert.Equal(0, result.Failed);
        Assert.Equal("now synced", await File.ReadAllTextAsync(Path.Combine(_briefcase, "local.tmp")));
        Assert.False(File.Exists(Path.Combine(_briefcase, "ignored.log")));

        var persisted = await _service.ReadConfigAsync(LocalFileSystem.Instance, _briefcase);
        Assert.Equal([".DS_Store", "*.log"], persisted.Exclude);
        Assert.Equal(config.Id, persisted.Id);
    }

    [Fact]
    public async Task MultipleDevices_ShareBriefcaseAndKeepBothOnConflict()
    {
        await CreateConfigAsync();
        var workspaceB = Path.Combine(_root, "workspace-b");
        Directory.CreateDirectory(workspaceB);
        var docA = Path.Combine(_workspace, "shared.txt");
        await File.WriteAllTextAsync(docA, "v1");

        var baselineA = await SyncAsync([]);

        var planB = await _service.PlanAsync(LocalFileSystem.Instance, workspaceB,
            LocalFileSystem.Instance, _briefcase, new Dictionary<string, string>(),
            BriefcaseConflictPolicy.KeepBoth, "bbbbbbbb");
        var resultB = await _service.ApplyAsync(LocalFileSystem.Instance, workspaceB,
            LocalFileSystem.Instance, _briefcase, planB, new Dictionary<string, string>());
        Assert.Equal(0, resultB.Failed);
        Assert.Equal("v1", await File.ReadAllTextAsync(Path.Combine(workspaceB, "shared.txt")));
        var baselineB = resultB.Files;

        // Device B edits and uploads.
        await File.WriteAllTextAsync(Path.Combine(workspaceB, "shared.txt"), "v2 from B");
        var planB2 = await _service.PlanAsync(LocalFileSystem.Instance, workspaceB,
            LocalFileSystem.Instance, _briefcase, baselineB,
            BriefcaseConflictPolicy.KeepBoth, "bbbbbbbb");
        var resultB2 = await _service.ApplyAsync(LocalFileSystem.Instance, workspaceB,
            LocalFileSystem.Instance, _briefcase, planB2, baselineB);
        baselineB = resultB2.Files;

        // Device A also edits before syncing.
        await File.WriteAllTextAsync(docA, "v2 from A");
        var planA = await PlanAsync(baselineA, BriefcaseConflictPolicy.KeepBoth, "aaaaaaaa");
        var conflict = Assert.Single(planA.Changes);
        Assert.Equal(BriefcaseChangeKind.ConflictKeepBoth, conflict.Kind);
        var resultA = await ApplyAsync(planA, baselineA);
        baselineA = resultA.Files;

        Assert.Equal("v2 from B", await File.ReadAllTextAsync(docA));
        Assert.Equal("v2 from A", await File.ReadAllTextAsync(Path.Combine(_workspace, conflict.ConflictPath!)));
        Assert.Equal("v2 from B", await File.ReadAllTextAsync(Path.Combine(workspaceB, "shared.txt")));

        // Device B receives the conflict copy as an ordinary new file.
        var planB3 = await _service.PlanAsync(LocalFileSystem.Instance, workspaceB,
            LocalFileSystem.Instance, _briefcase, baselineB,
            BriefcaseConflictPolicy.KeepBoth, "bbbbbbbb");
        var resultB3 = await _service.ApplyAsync(LocalFileSystem.Instance, workspaceB,
            LocalFileSystem.Instance, _briefcase, planB3, baselineB);
        Assert.Equal(0, resultB3.Failed);
        Assert.Equal("v2 from A", await File.ReadAllTextAsync(Path.Combine(workspaceB, conflict.ConflictPath!)));
    }

    [Fact]
    public async Task ChangedSourceAfterPlan_FailsSafelyAndKeepsBaseline()
    {
        await CreateConfigAsync();
        await File.WriteAllTextAsync(Path.Combine(_workspace, "new.txt"), "before");
        var plan = await PlanAsync(new Dictionary<string, string>());
        var change = Assert.Single(plan.Changes);
        Assert.Equal(BriefcaseChangeKind.UploadLocal, change.Kind);

        await File.WriteAllTextAsync(Path.Combine(_workspace, "new.txt"), "after");
        var result = await ApplyAsync(plan, new Dictionary<string, string>());
        Assert.Equal(1, result.Failed);
        Assert.Empty(result.Files);
        Assert.False(File.Exists(Path.Combine(_briefcase, "new.txt")));
        Assert.Single(result.Errors);
    }

    [Fact]
    public async Task DeleteSafety_RefusesToDeleteFileChangedAfterPlan()
    {
        await CreateConfigAsync();
        var localFile = Path.Combine(_workspace, "doc.txt");
        await File.WriteAllTextAsync(localFile, "base");
        var baseline = await SyncAsync([]);
        File.Delete(Path.Combine(_briefcase, "doc.txt"));
        var plan = await PlanAsync(baseline);
        Assert.Equal(BriefcaseChangeKind.DeleteLocal, Assert.Single(plan.Changes).Kind);

        await File.WriteAllTextAsync(localFile, "edited after scan");
        var result = await ApplyAsync(plan, baseline);
        Assert.Equal(1, result.Failed);
        Assert.True(File.Exists(localFile));
        Assert.Equal("edited after scan", await File.ReadAllTextAsync(localFile));
        Assert.Contains("doc.txt", result.Files.Keys);
    }

    [Fact]
    public async Task SymbolicLinksAndSpecialEntries_AreIgnored()
    {
        if (OperatingSystem.IsWindows())
            return;
        await CreateConfigAsync();
        var target = Path.Combine(_root, "outside.txt");
        await File.WriteAllTextAsync(target, "outside");
        try
        {
            File.CreateSymbolicLink(Path.Combine(_workspace, "link.txt"), target);
            Directory.CreateSymbolicLink(Path.Combine(_workspace, "link-dir"), _root);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(_workspace, "real.txt"), "real");
        var plan = await PlanAsync(new Dictionary<string, string>());
        Assert.Equal(["real.txt"], plan.Changes.Select(change => change.RelativePath).ToArray());
        var result = await ApplyAsync(plan, new Dictionary<string, string>());
        Assert.Equal(0, result.Failed);
        Assert.False(File.Exists(Path.Combine(_briefcase, "link.txt")));
        Assert.False(Directory.Exists(Path.Combine(_briefcase, "link-dir")));
    }

    [Fact]
    public async Task UnreadableDirectory_AbortsPlanningInsteadOfDeleting()
    {
        if (OperatingSystem.IsWindows())
            return;
        await CreateConfigAsync();
        var secret = Path.Combine(_workspace, "secret");
        Directory.CreateDirectory(secret);
        var file = Path.Combine(secret, "keep.txt");
        await File.WriteAllTextAsync(file, "precious");
        var baseline = await SyncAsync([]);
        Assert.Contains("secret/keep.txt", baseline.Keys);

        File.SetUnixFileMode(secret, UnixFileMode.None);
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => PlanAsync(baseline));
            Assert.True(File.Exists(Path.Combine(_briefcase, "secret", "keep.txt")));
        }
        finally
        {
            File.SetUnixFileMode(secret,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task FileDirectoryPathCollision_IsRejectedBeforeApplying()
    {
        await CreateConfigAsync();
        await File.WriteAllTextAsync(Path.Combine(_workspace, "clash"), "file");
        Directory.CreateDirectory(Path.Combine(_briefcase, "clash"));
        await File.WriteAllTextAsync(Path.Combine(_briefcase, "clash", "child.txt"), "child");
        await Assert.ThrowsAsync<InvalidOperationException>(() => PlanAsync(new Dictionary<string, string>()));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* ignore */ }
    }
}
