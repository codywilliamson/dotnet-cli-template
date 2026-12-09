using Starter.Shared.Output;

namespace Starter.Tests;

public class DurationsTests
{
    [Test]
    [Arguments(250, "250ms")]
    [Arguments(1500, "1.5s")]
    [Arguments(64_000, "1m04s")]
    public async Task Format_picks_the_unit(int milliseconds, string expected)
    {
        await Assert.That(Durations.Format(TimeSpan.FromMilliseconds(milliseconds))).IsEqualTo(expected);
    }

    [Test]
    [Arguments(512L, "512 B")]
    [Arguments(1536L, "1.5 KB")]
    [Arguments(5L * 1024 * 1024, "5.0 MB")]
    [Arguments(3L * 1024 * 1024 * 1024, "3.0 GB")]
    public async Task Size_picks_the_unit(long bytes, string expected)
    {
        await Assert.That(Durations.Size(bytes)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(30, "just now")]
    [Arguments(5 * 60, "5m ago")]
    [Arguments(3 * 3600, "3h ago")]
    [Arguments(5 * 86400, "5d ago")]
    public async Task Age_reads_naturally(int seconds, string expected)
    {
        await Assert.That(Durations.Age(TimeSpan.FromSeconds(seconds))).IsEqualTo(expected);
    }

    [Test]
    [Arguments(1, "1 file")]
    [Arguments(0, "0 files")]
    [Arguments(1234, "1,234 files")]
    public async Task Plural_counts_with_separators(int count, string expected)
    {
        await Assert.That(Durations.Plural(count, "file")).IsEqualTo(expected);
    }

    [Test]
    public async Task Fit_keeps_the_end_of_a_path_and_the_start_of_a_name()
    {
        await Assert.That(TextFit.KeepEnd("short.txt", 20)).IsEqualTo("short.txt");
        await Assert.That(TextFit.KeepEnd("a/very/long/path/file.bin", 12)).IsEqualTo("…th/file.bin");
        await Assert.That(TextFit.KeepStart("abcdefghijkl", 10)).IsEqualTo("abcdefghi…");
    }
}
