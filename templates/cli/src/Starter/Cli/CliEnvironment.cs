using System.Reflection;
//#if (release)
using System.Runtime.InteropServices;
//#endif

namespace Starter.Cli;

// the only file that touches Console and Environment, built once in Program
public sealed record CliEnvironment(
    string CurrentDirectory,
    bool StdoutRedirected,
    bool StdinRedirected,
    Func<string, string?> GetVariable,
    TimeProvider Clock,
//#if (release)
    string Version,
    string? ProcessPath,
    string RuntimeId)
//#else
    string Version)
//#endif
{
    public static CliEnvironment FromProcess() => new(
        Environment.CurrentDirectory,
        Console.IsOutputRedirected,
        Console.IsInputRedirected,
        Environment.GetEnvironmentVariable,
        TimeProvider.System,
//#if (release)
        typeof(CliEnvironment).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
        Environment.ProcessPath,
        RuntimeInformation.RuntimeIdentifier);
//#else
        typeof(CliEnvironment).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
//#endif
}
