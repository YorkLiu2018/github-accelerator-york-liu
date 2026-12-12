using System.Net;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Tests;

public class HostsFileComposerTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 12, 12, 16, 30, 0, TimeSpan.FromHours(8));

    private static readonly HostsEntry[] Entries =
    {
        new("github.com", IPAddress.Parse("140.82.112.3")),
        new("api.github.com", IPAddress.Parse("20.205.243.168")),
    };

    [Fact]
    public void ApplyToEmptyTextCreatesManagedBlock()
    {
        var result = HostsFileComposer.Apply(string.Empty, Entries, FixedTime);

        Assert.Contains(HostsFileComposer.BeginMarker, result);
        Assert.Contains(HostsFileComposer.EndMarker, result);
        Assert.Contains("# Updated: 2026-12-12 16:30:00", result);
        Assert.Contains("140.82.112.3 github.com", result);
        Assert.Contains("20.205.243.168 api.github.com", result);
    }

    [Fact]
    public void ApplyPreservesUnrelatedLines()
    {
        const string original = "# my hosts\r\n127.0.0.1 localhost\r\n10.0.0.5 intranet\r\n";

        var result = HostsFileComposer.Apply(original, Entries, FixedTime);

        Assert.Contains("# my hosts\r\n", result);
        Assert.Contains("127.0.0.1 localhost\r\n", result);
        Assert.Contains("10.0.0.5 intranet\r\n", result);
    }

    [Fact]
    public void ApplyDisablesConflictingEntriesButNotCommentsOrInlineComments()
    {
        const string original =
            "140.82.1.1 github.com\r\n" +
            "# 140.82.1.2 github.com\r\n" +
            "1.2.3.4 other.example # github.com\r\n";

        var result = HostsFileComposer.Apply(original, Entries, FixedTime);

        Assert.Contains(HostsFileComposer.DisabledPrefix + "140.82.1.1 github.com\r\n", result);
        Assert.Contains("# 140.82.1.2 github.com\r\n", result);
        Assert.Contains("1.2.3.4 other.example # github.com\r\n", result);
    }

    [Fact]
    public void ApplyPreservesLeadingWhitespaceWhenDisabling()
    {
        const string original = "   140.82.1.1 github.com\r\n";

        var result = HostsFileComposer.Apply(original, Entries, FixedTime);

        Assert.Contains("   " + HostsFileComposer.DisabledPrefix + "140.82.1.1 github.com\r\n", result);
    }

    [Fact]
    public void ApplyIsIdempotent()
    {
        const string original = "# base\r\n140.82.1.1 github.com\r\n";

        var first = HostsFileComposer.Apply(original, Entries, FixedTime);
        var second = HostsFileComposer.Apply(first, Entries, FixedTime);

        Assert.Equal(first, second);
        Assert.Equal(1, CountOccurrences(first, HostsFileComposer.DisabledPrefix));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\r\nb\r\n")]
    [InlineData("a\nb\n")]
    [InlineData("a\r\nb")]
    [InlineData("no trailing newline")]
    [InlineData("﻿bom\r\nline\r\n")]
    public void RemoveManagedBlockRestoresOriginalExactly(string original)
    {
        var applied = HostsFileComposer.Apply(original, Entries, FixedTime);

        var restored = HostsFileComposer.RemoveManagedBlock(applied, out var changed);

        Assert.True(changed);
        Assert.Equal(original, restored);
    }

    [Fact]
    public void RemoveManagedBlockKeepsOtherContentUnchanged()
    {
        const string original = "# comment\r\n10.0.0.5 intranet\r\n";
        var applied = HostsFileComposer.Apply(original, Entries, FixedTime);

        var restored = HostsFileComposer.RemoveManagedBlock(applied, out _);

        Assert.Equal(original, restored);
        Assert.False(HostsFileComposer.ContainsManagedBlock(restored));
    }

    [Fact]
    public void ReadManagedEntriesReturnsOnlyBlockEntries()
    {
        const string original = "9.9.9.9 github.com\r\n";
        var applied = HostsFileComposer.Apply(original, Entries, FixedTime);

        var entries = HostsFileComposer.ReadManagedEntries(applied);

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Host == "github.com" && e.Address.ToString() == "140.82.112.3");
        Assert.Contains(entries, e => e.Host == "api.github.com" && e.Address.ToString() == "20.205.243.168");
    }

    [Fact]
    public void ContainsManagedBlockIsFalseForPlainText()
    {
        Assert.False(HostsFileComposer.ContainsManagedBlock("127.0.0.1 localhost\r\n"));
        Assert.True(HostsFileComposer.ContainsManagedBlock(
            HostsFileComposer.Apply(string.Empty, Entries, FixedTime)));
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
