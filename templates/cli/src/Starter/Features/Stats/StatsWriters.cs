using System.Text.Json;
using Starter.Shared.Json;
using Starter.Shared.Output;
using XenoAtom.Terminal;

namespace Starter.Features.Stats;

static class StatsWriters
{
    public static IResultWriter<StatsResult> For(OutputMode mode, string fullDir) => mode switch
    {
        OutputMode.Json => new StatsJsonWriter(),
        OutputMode.Pretty => new StatsPrettyWriter(fullDir),
        _ => new StatsPlainWriter(),
    };
}

sealed class StatsJsonWriter : IResultWriter<StatsResult>
{
    public void Write(StatsResult result, TimeSpan elapsed) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(result, PrefixJson.Readable.StatsResult));
}

// plain and agent share this, the agent footer is added by the app boundary on stderr
sealed class StatsPlainWriter : IResultWriter<StatsResult>
{
    public void Write(StatsResult result, TimeSpan elapsed)
    {
        Console.Out.WriteLine($"dir {ControlChars.Clean(result.Dir)}");
        Console.Out.WriteLine($"files {result.Files}");
        Console.Out.WriteLine($"bytes {result.Bytes}");
        foreach (var file in result.Largest)
        {
            Console.Out.WriteLine($"file {file.Bytes} {ControlChars.Clean(file.Path)}");
        }
    }
}

// writes through Terminal so NO_COLOR and capability detection apply. paths are cut to the terminal width
sealed class StatsPrettyWriter(string fullDir) : IResultWriter<StatsResult>
{
    const int SIZE_WIDTH = 9;
    const int GAP = 2;
    const string DIR_LABEL = "dir  ";

    public void Write(StatsResult result, TimeSpan elapsed)
    {
        var width = Terminal.Size.Columns;
        Terminal.WriteMarkup($"[dim]{DIR_LABEL}[/]");
        Terminal.BeginLink(new Uri(fullDir).AbsoluteUri);
        Terminal.Write(TextFit.KeepEnd(ControlChars.Clean(result.Dir), width - DIR_LABEL.Length - 1));
        Terminal.EndLink();
        Terminal.WriteLine();

        if (result.Largest.Count > 0)
        {
            Terminal.WriteLine();
        }

        foreach (var file in result.Largest)
        {
            var path = MarkupText.Escape(TextFit.KeepEnd(file.Path, width - SIZE_WIDTH - GAP - 1));
            Terminal.WriteMarkupLine($"[dim]{Durations.Size(file.Bytes),SIZE_WIDTH}[/]{new string(' ', GAP)}{path}");
        }

        Terminal.WriteLine();
        var files = Durations.Plural(result.Files, "file");
        Terminal.WriteMarkupLine($"[green]✓[/] [bold]{files}[/], {Durations.Size(result.Bytes)} [dim]in {Durations.Format(elapsed)}[/]");
    }
}
