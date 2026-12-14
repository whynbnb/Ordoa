using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace Ordoa.Core.Services;

/// <summary>
/// Portable exclusion pattern matcher for Ordoa Briefcase files. Matching is
/// case-insensitive on every platform so a briefcase behaves identically on
/// Linux, Windows, macOS and Android.
/// </summary>
public sealed class BriefcaseExclusions
{
    private readonly List<PreparedPattern> _patterns;
    private readonly ConcurrentDictionary<string, Regex> _segmentRegex = new(StringComparer.Ordinal);

    public BriefcaseExclusions(IEnumerable<string>? patterns)
    {
        _patterns = [];
        foreach (var pattern in patterns ?? [])
        {
            if (string.IsNullOrWhiteSpace(pattern))
                continue;
            var prepared = Prepare(pattern);
            if (prepared is not null)
                _patterns.Add(prepared);
        }
    }

    public bool IsExcluded(string relativePath, bool isDirectory)
    {
        if (_patterns.Count == 0 || string.IsNullOrEmpty(relativePath))
            return false;

        var segments = relativePath.Split('/');
        foreach (var pattern in _patterns)
        {
            if (pattern.Anchored)
            {
                if (MatchesAnchoredPrefix(segments, isDirectory, pattern))
                    return true;
            }
            else
            {
                for (var i = 0; i < segments.Length; i++)
                {
                    var prefixIsDirectory = isDirectory || i < segments.Length - 1;
                    if (pattern.DirectoryOnly && !prefixIsDirectory)
                        continue;
                    if (MatchSegment(segments[i], pattern))
                        return true;
                }
            }
        }

        return false;
    }

    public static bool IsReservedRelativePath(string relativePath)
    {
        if (string.Equals(relativePath, BriefcaseSpec.ConfigFileName, StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var segment in relativePath.Split('/'))
        {
            if (segment.StartsWith(BriefcaseSpec.TempFilePrefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private bool MatchesAnchoredPrefix(string[] pathSegments, bool isDirectory, PreparedPattern pattern)
    {
        for (var length = 1; length <= pathSegments.Length; length++)
        {
            var prefixIsDirectory = isDirectory || length < pathSegments.Length;
            if (pattern.DirectoryOnly && !prefixIsDirectory)
                continue;
            if (MatchSegments(pathSegments, length, pattern.Segments))
                return true;
        }

        return false;
    }

    private bool MatchSegments(string[] path, int pathLength, string[] pattern)
    {
        var memo = new Dictionary<(int Path, int Pattern), bool>();
        return Match(0, 0);

        bool Match(int pathIndex, int patternIndex)
        {
            var key = (pathIndex, patternIndex);
            if (memo.TryGetValue(key, out var cached))
                return cached;

            bool result;
            if (patternIndex == pattern.Length)
            {
                result = pathIndex == pathLength;
            }
            else if (pattern[patternIndex] == "**")
            {
                // '**' as a complete segment matches zero or more path segments.
                result = Match(pathIndex, patternIndex + 1) ||
                         (pathIndex < pathLength && Match(pathIndex + 1, patternIndex));
            }
            else if (pathIndex >= pathLength)
            {
                result = false;
            }
            else
            {
                result = MatchSegment(path[pathIndex], pattern[patternIndex]) &&
                         Match(pathIndex + 1, patternIndex + 1);
            }

            memo[key] = result;
            return result;
        }
    }

    private bool MatchSegment(string segment, PreparedPattern pattern)
        => MatchSegment(segment, pattern.Text);

    private bool MatchSegment(string segment, string pattern)
        => _segmentRegex.GetOrAdd(pattern, SegmentRegex).IsMatch(segment);

    private static PreparedPattern? Prepare(string rawPattern)
    {
        var directoryOnly = rawPattern.EndsWith('/');
        var core = directoryOnly ? rawPattern.TrimEnd('/') : rawPattern;
        if (core.Length == 0)
            return null;

        var anchored = core.StartsWith('/') || core.Contains('/');
        if (anchored)
        {
            core = core.TrimStart('/');
            if (core.Length == 0)
                return null;
            var segments = core.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => segment == "**" ? "**" : segment)
                .ToArray();
            if (segments.Length == 0)
                return null;
            return new PreparedPattern(rawPattern, true, directoryOnly, segments);
        }

        return new PreparedPattern(rawPattern, false, directoryOnly, [core]);
    }

    private static Regex SegmentRegex(string pattern)
    {
        var builder = new StringBuilder("^");
        var previousStar = false;
        foreach (var ch in pattern)
        {
            if (ch == '*')
            {
                if (!previousStar)
                    builder.Append(".*");
                previousStar = true;
                continue;
            }

            previousStar = false;
            if (ch == '?')
                builder.Append('.');
            else
                builder.Append(Regex.Escape(ch.ToString()));
        }

        builder.Append('$');
        return new Regex(builder.ToString(),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    private sealed record PreparedPattern(string Raw, bool Anchored, bool DirectoryOnly, string[] Segments)
    {
        public string Text => Segments.Length == 1 ? Segments[0] : Raw;
    }
}
