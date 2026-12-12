using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Hosts;

/// <summary>
/// Pure text transformations for the Windows hosts file. Keeping this free of
/// file I/O makes the reversible apply/restore behaviour unit-testable.
/// </summary>
public static class HostsFileComposer
{
    public const string BeginMarker = "# ===== GitHubAccelerator BEGIN (managed) =====";
    public const string EndMarker = "# ===== GitHubAccelerator END =====";
    public const string DisabledPrefix = "#!GHACCEL_DISABLED! ";

    private static readonly Regex ManagedBlockRegex = new(
        "^" + Regex.Escape(BeginMarker) + @"[ \t]*\r?\n.*?^" + Regex.Escape(EndMarker) + @"[ \t]*(?:\r?\n)?",
        RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex DisabledLineRegex = new(
        "^(?<lead>[ \t]*)" + Regex.Escape(DisabledPrefix),
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex AnyLineRegex = new(
        @"^(?<lead>[ \t]*)(?<content>.*)$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    public static string Apply(string originalText, IReadOnlyList<HostsEntry> entries, DateTimeOffset updatedAt)
    {
        var baseText = RemoveManagedBlock(originalText, out _);
        var managedHosts = entries.Select(e => e.Host).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var disabled = AnyLineRegex.Replace(baseText, match =>
        {
            var lead = match.Groups["lead"].Value;
            var content = match.Groups["content"].Value;

            if (content.StartsWith(DisabledPrefix, StringComparison.Ordinal) || IsCommentOrBlank(content))
            {
                return match.Value;
            }

            return GetHostNames(content).Any(managedHosts.Contains)
                ? lead + DisabledPrefix + content
                : match.Value;
        });

        var newLine = originalText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var block = new StringBuilder();
        block.Append(BeginMarker).Append(newLine);
        block.Append("# Updated: ").Append(updatedAt.ToString("yyyy-MM-dd HH:mm:ss")).Append(newLine);
        foreach (var entry in entries)
        {
            block.Append(entry.Address).Append(' ').Append(entry.Host).Append(newLine);
        }

        block.Append(EndMarker).Append(newLine);
        return block + disabled;
    }

    public static string RemoveManagedBlock(string text, out bool changed)
    {
        var withoutBlock = ManagedBlockRegex.Replace(text, string.Empty);
        var restored = DisabledLineRegex.Replace(withoutBlock, "${lead}");
        changed = !string.Equals(text, restored, StringComparison.Ordinal);
        return restored;
    }

    public static bool ContainsManagedBlock(string text) =>
        text.Contains(BeginMarker, StringComparison.Ordinal)
        && text.Contains(EndMarker, StringComparison.Ordinal);

    public static IReadOnlyList<HostsEntry> ReadManagedEntries(string text)
    {
        var match = ManagedBlockRegex.Match(text);
        if (!match.Success)
        {
            return Array.Empty<HostsEntry>();
        }

        var entries = new List<HostsEntry>();
        using var reader = new StringReader(match.Value);
        while (reader.ReadLine() is { } line)
        {
            var content = line.Trim();
            if (content.Length == 0 || content.StartsWith('#'))
            {
                continue;
            }

            var parts = content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out var address))
            {
                continue;
            }

            for (var i = 1; i < parts.Length; i++)
            {
                if (parts[i].StartsWith('#'))
                {
                    break;
                }

                entries.Add(new HostsEntry(parts[i], address));
            }
        }

        return entries;
    }

    private static bool IsCommentOrBlank(string content) =>
        string.IsNullOrWhiteSpace(content) || content.TrimStart().StartsWith('#');

    private static IEnumerable<string> GetHostNames(string content)
    {
        var parts = content.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < parts.Length; i++)
        {
            if (parts[i].StartsWith('#'))
            {
                yield break;
            }

            yield return parts[i];
        }
    }
}
