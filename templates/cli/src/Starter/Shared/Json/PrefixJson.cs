using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Starter.Features.Stats;

namespace Starter.Shared.Json;

// every json shape the cli prints goes through this source-generated context
[JsonSerializable(typeof(StatsResult))]
[JsonSerializable(typeof(ErrorLine))]
[JsonSerializable(typeof(StepLine))]
[JsonSerializable(typeof(DoneLine))]
//#if (release)
[JsonSerializable(typeof(ReleaseInfo))]
[JsonSerializable(typeof(UpdateLine))]
//#endif
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
public partial class PrefixJson : JsonSerializerContext
{
    // the default encoder writes ' as ', which makes error lines hard to read. this is a terminal, not html
    public static PrefixJson Readable { get; } = new(new JsonSerializerOptions
    {
        // same rules as the attribute above, a context built from options ignores it
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
