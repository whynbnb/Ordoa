using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Services;
using Ordoa.Core.Util;

namespace Ordoa.Core.Tests;

public sealed class ArchiveFileSystemTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "ordoa-archive-" + Guid.NewGuid().ToString("N"));

    public ArchiveFileSystemTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
    }

    [Fact]
    public async Task OpensAndReadsSevenZipEntries()
    {
        if (!SevenZipTool.IsAvailable)
            return;

        var source = Path.Combine(_root, "seven");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "hello 7z");
        await File.WriteAllTextAsync(Path.Combine(source, "sub", "b.txt"), "nested 7z");

        var archivePath = Path.Combine(_root, "sample.7z");
        RunSevenZip("a", "-t7z", archivePath, Path.Combine(source, "a.txt"), Path.Combine(source, "sub"));

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var root = await archive.ListAsync("/");
            Assert.Contains(root, entry => entry.Name == "a.txt");
            Assert.Contains(root, entry => entry.Name == "sub" && entry.IsDirectory);

            await using var stream = await archive.OpenReadAsync("/a.txt");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Assert.Equal("hello 7z", await reader.ReadToEndAsync());
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task EditsSevenZipArchiveInPlace()
    {
        if (!SevenZipTool.IsAvailable)
            return;

        var source = Path.Combine(_root, "edit");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "a");
        await File.WriteAllTextAsync(Path.Combine(source, "b.txt"), "b");
        var archivePath = Path.Combine(_root, "edit.7z");
        RunSevenZip("a", "-t7z", archivePath, Path.Combine(source, "a.txt"),
            Path.Combine(source, "b.txt"));

        await ArchiveEditService.DeleteAsync(archivePath, ArchiveFormat.SevenZip, ["a.txt"]);
        await ArchiveEditService.RenameAsync(archivePath, ArchiveFormat.SevenZip, "b.txt", "c.txt");
        var addFile = Path.Combine(source, "d.txt");
        await File.WriteAllTextAsync(addFile, "d");
        await ArchiveEditService.AddAsync(archivePath, ArchiveFormat.SevenZip, "/sub",
        [
            (addFile, "d.txt"),
        ]);

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var root = await archive.ListAsync("/");
            Assert.DoesNotContain(root, entry => entry.Name == "a.txt");
            Assert.Contains(root, entry => entry.Name == "c.txt");
            var sub = await archive.ListAsync("/sub");
            Assert.Contains(sub, entry => entry.Name == "d.txt");
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task RenamesAndDeletesArchiveDirectories()
    {
        if (!SevenZipTool.IsAvailable)
            return;

        var source = Path.Combine(_root, "tree");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        await File.WriteAllTextAsync(Path.Combine(source, "sub", "a.txt"), "a");
        await File.WriteAllTextAsync(Path.Combine(source, "sub", "b.txt"), "b");
        var archivePath = Path.Combine(_root, "tree.7z");
        RunSevenZip("a", "-t7z", archivePath, Path.Combine(source, "sub"));

        await ArchiveEditService.RenameAsync(archivePath, ArchiveFormat.SevenZip, "sub", "renamed");
        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var renamed = await archive.ListAsync("/renamed");
            Assert.Equal(2, renamed.Count);
        }
        finally
        {
            await archive.DisposeAsync();
        }

        await ArchiveEditService.DeleteAsync(archivePath, ArchiveFormat.SevenZip, ["renamed/*"]);
        archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var root = await archive.ListAsync("/");
            Assert.DoesNotContain(root, entry => entry.Name == "renamed");
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task EditsZipArchiveInPlace()
    {
        var source = Path.Combine(_root, "zipedit");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "a");
        await File.WriteAllTextAsync(Path.Combine(source, "b.txt"), "b");
        var archivePath = Path.Combine(_root, "edit.zip");
        await ArchiveService.CreateAsync([source], archivePath);

        await ArchiveEditService.DeleteAsync(archivePath, ArchiveFormat.Zip, ["zipedit/a.txt"]);
        await ArchiveEditService.RenameAsync(archivePath, ArchiveFormat.Zip, "zipedit/b.txt",
            "zipedit/c.txt");
        var addFile = Path.Combine(source, "d.txt");
        await File.WriteAllTextAsync(addFile, "d");
        await ArchiveEditService.AddAsync(archivePath, ArchiveFormat.Zip, "/zipedit",
        [
            (addFile, "d.txt"),
        ]);

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var entries = await archive.ListAsync("/zipedit");
            Assert.DoesNotContain(entries, entry => entry.Name == "a.txt");
            Assert.Contains(entries, entry => entry.Name == "c.txt");
            Assert.Contains(entries, entry => entry.Name == "d.txt");
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task CreatesSevenZipArchive()
    {
        if (!SevenZipTool.IsAvailable)
            return;

        var source = Path.Combine(_root, "data.txt");
        await File.WriteAllTextAsync(source, "made with 7z");
        var archivePath = Path.Combine(_root, "created.7z");

        await ArchiveService.Create7zAsync([source], archivePath, 5);

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            await using var stream = await archive.OpenReadAsync("/data.txt");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Assert.Equal("made with 7z", await reader.ReadToEndAsync());
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task EncryptedSevenZipRequiresPassword()
    {
        if (!SevenZipTool.IsAvailable)
            return;

        var source = Path.Combine(_root, "secret.txt");
        await File.WriteAllTextAsync(source, "top secret");
        var archivePath = Path.Combine(_root, "secret.7z");
        RunSevenZip("a", "-t7z", "-psecret", archivePath, source);

        await Assert.ThrowsAsync<ArchivePasswordRequiredException>(
            () => ArchiveFileSystem.OpenAsync(archivePath));

        var archive = await ArchiveFileSystem.OpenAsync(archivePath, default, "secret");
        try
        {
            await using var stream = await archive.OpenReadAsync("/secret.txt");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Assert.Equal("top secret", await reader.ReadToEndAsync());
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task SearchesInsideZipArchive()
    {
        var source = Path.Combine(_root, "searchable");
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        await File.WriteAllTextAsync(Path.Combine(source, "readme.txt"), "hello search");
        await File.WriteAllTextAsync(Path.Combine(source, "nested", "code.cs"), "class Search {}");

        var archivePath = Path.Combine(_root, "searchable.zip");
        await ArchiveService.CreateAsync([source], archivePath);

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var results = new List<Ordoa.Core.Models.FileEntry>();
            await foreach (var entry in new SearchService().SearchAsync(archive, "/",
                               new SearchOptions("content:search", IncludeHidden: true, MaxDepth: 4)))
                results.Add(entry);

            var names = results.Select(entry => entry.Name).ToList();
            Assert.Contains("readme.txt", names);
            Assert.Contains("code.cs", names);
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task ExtractsOnlySelectedZipEntries()
    {
        var source = Path.Combine(_root, "selection");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        await File.WriteAllTextAsync(Path.Combine(source, "keep.txt"), "keep");
        await File.WriteAllTextAsync(Path.Combine(source, "skip.txt"), "skip");
        await File.WriteAllTextAsync(Path.Combine(source, "sub", "nested.txt"), "nested");

        var archivePath = Path.Combine(_root, "selection.zip");
        await ArchiveService.CreateAsync([source], archivePath);

        var destination = Path.Combine(_root, "extracted");
        await ArchiveService.ExtractSelectionAsync(archivePath, destination, ["selection/keep.txt"]);

        Assert.True(File.Exists(Path.Combine(destination, "selection", "keep.txt")));
        Assert.False(File.Exists(Path.Combine(destination, "selection", "skip.txt")));
        Assert.False(File.Exists(Path.Combine(destination, "selection", "sub", "nested.txt")));
    }

    [Theory]
    [InlineData(".zip")]
    [InlineData(".tar")]
    [InlineData(".tar.gz")]
    public async Task OpensAndReadsEntries(string extension)
    {
        var source = Path.Combine(_root, "source");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "hello archive");
        await File.WriteAllTextAsync(Path.Combine(source, "sub", "b.txt"), "nested file");

        var archivePath = Path.Combine(_root, "sample" + extension);
        await ArchiveService.CreateAsync([source], archivePath);

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var root = await archive.ListAsync("/");
            var sourceDirectory = Assert.Single(root);
            Assert.Equal("source", sourceDirectory.Name);
            Assert.True(sourceDirectory.IsDirectory);

            var entries = await archive.ListAsync("/source");
            Assert.Equal(2, entries.Count);
            Assert.Contains(entries, entry => entry.Name == "a.txt" && entry.Size == 13);

            await using (var stream = await archive.OpenReadAsync("/source/a.txt"))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                Assert.Equal("hello archive", await reader.ReadToEndAsync());
            }

            var nested = await archive.ListAsync("/source/sub");
            var file = Assert.Single(nested);
            Assert.Equal("b.txt", file.Name);
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task DisposingArchiveRemovesExtractionCache()
    {
        var source = Path.Combine(_root, "cache-source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "cached");
        var archivePath = Path.Combine(_root, "cache.zip");
        await ArchiveService.CreateAsync([source], archivePath);

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(archivePath))))
            .ToLowerInvariant()[..16];
        var cacheRoot = Path.Combine(AppPaths.CacheDirectory, "archives");

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        await using (var stream = await archive.OpenReadAsync("/cache-source/a.txt"))
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Assert.Equal("cached", await reader.ReadToEndAsync());
        }
        Assert.Single(Directory.GetDirectories(cacheRoot, hash + "-*"));

        await archive.DisposeAsync();

        Assert.Empty(Directory.GetDirectories(cacheRoot, hash + "-*"));
    }

    [Theory]
    [InlineData(".zip")]
    [InlineData(".tar")]
    public async Task ExtractionReportsByteProgress(string extension)
    {
        var payload = new byte[300 * 1024];
        Array.Fill(payload, (byte)0x5A);
        var source = Path.Combine(_root, "progress" + extension + ".bin");
        await File.WriteAllBytesAsync(source, payload);
        var archivePath = Path.Combine(_root, "progress" + extension);
        await ArchiveService.CreateAsync([source], archivePath);

        var progress = new RecordingProgress<ArchiveProgress>();
        var output = Path.Combine(_root, "progress-out" + extension);
        await ArchiveService.ExtractAsync(archivePath, output, createSubfolder: false, progress: progress);

        Assert.NotEmpty(progress.Values);
        Assert.Contains(progress.Values, value => value.BytesProcessed > 0);
        var final = progress.Values[^1];
        Assert.Equal(payload.Length, final.BytesProcessed);
        Assert.Equal(payload.Length, final.TotalBytes);
        Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(output, "progress" + extension + ".bin")));
    }

    [Fact]
    public async Task EncryptedZipUsesPasswordFlowOrRequiresSevenZip()
    {
        const string base64 =
            "UEsDBAoACQAAAG20jl2r4n8RFgAAAAoAAAAKABwAc2VjcmV0LnR4dFVUCQADrv4fa67+H2t1eAsAAQT1AQAABBQAAACefPm2b5q3JFLV074WslZmfRcIw49pUEsHCKvifxEWAAAACgAAAFBLAQIeAwoACQAAAG20jl2r4n8RFgAAAAoAAAAKABgAAAAAAAEAAACkgQAAAABzZWNyZXQudHh0VVQFAAOu/h9rdXgLAAEE9QEAAAQUAAAAUEsFBgAAAAABAAEAUAAAAGoAAAAAAA==";
        var archivePath = Path.Combine(_root, "encrypted.zip");
        await File.WriteAllBytesAsync(archivePath, Convert.FromBase64String(base64));

        Assert.True(ZipEncodingHelper.IsEncrypted(archivePath));

        if (!SevenZipTool.IsAvailable)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => ArchiveFileSystem.OpenAsync(archivePath));
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                ArchiveService.ExtractSelectionAsync(archivePath, Path.Combine(_root, "encrypted-out"), []));
            return;
        }

        await Assert.ThrowsAsync<ArchivePasswordRequiredException>(() => ArchiveFileSystem.OpenAsync(archivePath));
        var archive = await ArchiveFileSystem.OpenAsync(archivePath, default, "pass123");
        try
        {
            await using var stream = await archive.OpenReadAsync("/secret.txt");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Assert.Equal("top secret", await reader.ReadToEndAsync());
        }
        finally
        {
            await archive.DisposeAsync();
        }

        var destination = Path.Combine(_root, "encrypted-out");
        await Assert.ThrowsAsync<ArchivePasswordRequiredException>(() =>
            ArchiveService.ExtractAsync(archivePath, destination, createSubfolder: false));
        await ArchiveService.ExtractAsync(archivePath, destination, createSubfolder: false, password: "pass123");
        Assert.Equal("top secret", await File.ReadAllTextAsync(Path.Combine(destination, "secret.txt")));
    }

    [Fact]
    public async Task DuplicateZipEntryUsesLastIndexedEntry()
    {
        var archivePath = Path.Combine(_root, "duplicates.zip");
        using (var stream = File.Create(archivePath))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            WriteZipEntry(zip, "dup.txt", "first");
            WriteZipEntry(zip, "dup.txt", "second");
        }

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var entry = await archive.GetEntryAsync("/dup.txt");
            Assert.NotNull(entry);
            Assert.Equal(6, entry.Size);
            await using var read = await archive.OpenReadAsync("/dup.txt");
            using var reader = new StreamReader(read, Encoding.UTF8);
            Assert.Equal("second", await reader.ReadToEndAsync());
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    [Fact]
    public async Task DuplicateTarEntryUsesLastIndexedEntry()
    {
        var archivePath = Path.Combine(_root, "duplicates.tar");
        using (var stream = File.Create(archivePath))
        using (var writer = new TarWriter(stream, TarEntryFormat.Pax, leaveOpen: false))
        {
            WriteTarEntry(writer, "dup.txt", "first");
            WriteTarEntry(writer, "dup.txt", "second");
        }

        var archive = await ArchiveFileSystem.OpenAsync(archivePath);
        try
        {
            var entry = await archive.GetEntryAsync("/dup.txt");
            Assert.NotNull(entry);
            Assert.Equal(6, entry.Size);
            await using var read = await archive.OpenReadAsync("/dup.txt");
            using var reader = new StreamReader(read, Encoding.UTF8);
            Assert.Equal("second", await reader.ReadToEndAsync());
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    private static void WriteZipEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }

    private static void WriteTarEntry(TarWriter writer, string name, string content)
    {
        var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
        {
            DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
        };
        writer.WriteEntry(entry);
    }

    private sealed class RecordingProgress<T> : IProgress<T>
    {
        public List<T> Values { get; } = [];

        public void Report(T value) => Values.Add(value);
    }

    private static void RunSevenZip(params string[] arguments)
    {
        var start = new ProcessStartInfo(SevenZipTool.Executable!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(20000);
        Assert.True(process.ExitCode == 0, error);
    }
}
