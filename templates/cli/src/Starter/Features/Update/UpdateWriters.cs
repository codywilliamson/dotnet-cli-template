using System.Text.Json;
using Starter.Shared.Json;
using Starter.Shared.Output;
using XenoAtom.Terminal;

namespace Starter.Features.Update;

static class UpdateWriters
{
    public static IResultWriter<UpdateLine> For(OutputMode mode) => mode switch
    {
        OutputMode.Json => new UpdateJsonWriter(),
        OutputMode.Pretty => new UpdatePrettyWriter(),
        _ => new UpdatePlainWriter(),
    };
}

sealed class UpdateJsonWriter : IResultWriter<UpdateLine>
{
    public void Write(UpdateLine result, TimeSpan elapsed) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(result, PrefixJson.Readable.UpdateLine));
}

// `update <status> <current> <latest>`
sealed class UpdatePlainWriter : IResultWriter<UpdateLine>
{
    public void Write(UpdateLine result, TimeSpan elapsed) =>
        Console.Out.WriteLine($"update {result.Status} {result.Current} {result.Latest}");
}

sealed class UpdatePrettyWriter : IResultWriter<UpdateLine>
{
    public void Write(UpdateLine result, TimeSpan elapsed)
    {
        var text = result.Status switch
        {
            UpdateStatus.UPDATED => $"[green]✓[/] updated starter {result.Current} -> {result.Latest}",
            UpdateStatus.AVAILABLE => $"[yellow]●[/] starter {result.Latest} is available, you have {result.Current}",
            _ => $"[green]✓[/] starter {result.Current} is up to date",
        };
        Terminal.WriteMarkupLine(text);
    }
}
