using Starter.Cli;

namespace Starter.Tests;

static class TestEnv
{
    public static CliEnvironment Create(bool stdoutRedirected = false, params (string Name, string Value)[] variables) =>
        Create("/work", stdoutRedirected, variables);

    public static CliEnvironment Create(string currentDirectory, bool stdoutRedirected = false, params (string Name, string Value)[] variables)
    {
        var map = variables.ToDictionary(v => v.Name, v => v.Value);
        return new CliEnvironment(
            currentDirectory,
            stdoutRedirected,
            StdinRedirected: false,
            name => map.GetValueOrDefault(name),
            TimeProvider.System,
//#if (release)
            "0.0.0",
            ProcessPath: null,
            RuntimeId: "win-x64");
//#else
            "0.0.0");
//#endif
    }
}
