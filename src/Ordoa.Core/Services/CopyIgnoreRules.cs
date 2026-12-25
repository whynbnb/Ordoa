using Ordoa.Core.Abstractions;
using Ordoa.Core.Models;

namespace Ordoa.Core.Services;

/// <summary>Filename and relative-path ignore rules for cross-filesystem copies.</summary>
public sealed class CopyIgnoreRules
{
    public static IReadOnlyList<string> DefaultPatterns { get; } = [".DS_Store", "._*"];

    private readonly BriefcaseExclusions _exclusions;

    public CopyIgnoreRules(IEnumerable<string>? patterns)
    {
        _exclusions = new BriefcaseExclusions(patterns);
    }

    public bool IsIgnored(string relativePath, bool isDirectory)
        => _exclusions.IsExcluded(relativePath, isDirectory);

    /// <summary>True when source and destination are on different filesystems or providers.</summary>
    public static bool IsAcrossFileSystems(IFileSystem sourceFileSystem, string sourcePath,
        IFileSystem destinationFileSystem, string destinationPath)
    {
        if (!sourceFileSystem.IsLocal || !destinationFileSystem.IsLocal)
        {
            if (ReferenceEquals(sourceFileSystem, destinationFileSystem))
                return false;
            if (!sourceFileSystem.IsLocal && !destinationFileSystem.IsLocal &&
                string.Equals(sourceFileSystem.Id, destinationFileSystem.Id, StringComparison.Ordinal) &&
                string.Equals(sourceFileSystem.Scheme, destinationFileSystem.Scheme, StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }

        var sourceMount = VolumeService.GetMountPointForPath(
            sourceFileSystem.NormalizePath(sourcePath));
        var destinationMount = VolumeService.GetMountPointForPath(
            destinationFileSystem.NormalizePath(destinationPath));
        var comparison = sourceFileSystem.IsCaseSensitive && destinationFileSystem.IsCaseSensitive
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        return !string.Equals(sourceMount, destinationMount, comparison);
    }
}
