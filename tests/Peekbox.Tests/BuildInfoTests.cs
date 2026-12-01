using Microsoft.Extensions.Configuration;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

public class BuildInfoTests
{
    private static string Describe(params (string Key, string Value)[] values) =>
        BuildInfo.Describe(new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build());

    [Fact]
    public void The_log_line_has_the_first_12_characters_of_the_commit_and_the_build_time()
    {
        Assert.Equal("Peekbox build 0123456789ab, built 2026-12-01T09:30:00Z.",
            Describe(("Build:Sha", "0123456789abcdef0123456789abcdef01234567"), ("Build:Time", "2026-12-01T09:30:00Z")));
    }

    [Fact]
    public void A_build_with_no_arguments_says_unknown()
    {
        Assert.Equal("Peekbox build unknown, built unknown.", Describe());
        Assert.Equal("Peekbox build unknown, built unknown.", Describe(("Build:Sha", "  "), ("Build:Time", "")));
    }

    [Fact]
    public void A_value_with_a_line_break_or_a_great_length_cannot_fill_or_split_the_log()
    {
        var line = Describe(("Build:Sha", "abc\ndef\r\nINJECTED"), ("Build:Time", new string('x', 500)));

        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
        Assert.True(line.Length < 120, line);
    }
}
