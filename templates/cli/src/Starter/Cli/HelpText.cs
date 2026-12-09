namespace Starter.Cli;

// copy-pasteable examples for agents, kept apart from the wiring
static class HelpText
{
    const string EXIT_CODES = "Exit codes: 0 ok, 1 failed, 2 usage, 3 cancelled, 4 declined";

    public static readonly string[] RootExamples =
    [
        "Examples:",
        "  starter stats .",
        "  starter stats src --json",
        "  starter stats . --limit 0 --agent",
        "  starter skill > ~/.claude/skills/starter/SKILL.md",
        "",
        EXIT_CODES,
        "More: starter help <command>",
    ];

    static readonly Dictionary<string, string[]> CommandExamples = new()
    {
        ["stats"] =
        [
            "starter stats .                 largest 20 files, human output",
            "starter stats src --json        one json object, relative paths, sorted",
            "starter stats . --limit 0       list every file",
        ],
        ["doctor"] = ["starter doctor                  check dotnet and git, exit 1 on a problem",
            "starter doctor --json           one json line per check, then a done line"],
        ["skill"] = ["starter skill > ~/.claude/skills/starter/SKILL.md"],
        ["help"] = ["starter help stats"],
    };

    // appended under a command's flags, so `starter stats --help` ends with things to paste
    public static IEnumerable<string> CommandHelp(string command)
    {
        if (!CommandExamples.TryGetValue(command, out var lines))
        {
            yield break;
        }

        yield return "";
        yield return "Examples:";
        foreach (var line in lines)
        {
            yield return $"  {line}";
        }

        yield return "";
        yield return EXIT_CODES;
    }
}
