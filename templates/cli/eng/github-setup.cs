#!/usr/bin/env dotnet
#:property RestorePackagesWithLockFile=false
#:property InvariantGlobalization=true

// configures the github repo through the gh cli. safe to run again.
//   dotnet run eng/github-setup.cs -- --dry-run
//   dotnet run eng/github-setup.cs

using System.Diagnostics;
using System.Text.Json;

return SetupApp.Run(args);

static class SetupApp
{
    const int EXIT_OK = 0;
    const int EXIT_FAILED = 1;
    const int EXIT_USAGE = 2;

    const string DEFAULT_REPO = "codywilliamson/starter";
    const string DEFAULT_BRANCH = "main";
    const string LABELS_RELATIVE_PATH = "../.github/labels.yml";

    const string USAGE = """
        usage: dotnet run eng/github-setup.cs -- [--dry-run] [--repo owner/name] [--branch main] [--labels path]

        Configures the GitHub repo through the gh cli: labels, private vulnerability
        reporting, secret scanning and push protection, dependabot alerts and security
        updates, Actions permission to create and approve pull requests (release-please
        needs it), and a ruleset on the default branch that requires a pull request and
        the ci check. Repo admins can bypass it (bypass_mode always), which is how the
        owner merges a release PR that was opened with the default GITHUB_TOKEN, which
        does not trigger ci. Needs gh logged in with admin rights. Safe to run again.

          --dry-run   print the gh commands that would run, change nothing
          --repo      owner/name, default codywilliamson/starter
          --branch    branch the ruleset protects, default main
          --labels    labels file, default ../.github/labels.yml next to this script

        examples:
          dotnet run eng/github-setup.cs -- --dry-run
          dotnet run eng/github-setup.cs

        exit codes: 0 all steps ok, 1 a step failed, 2 usage error
        """;

    public static int Run(string[] args)
    {
        var options = SetupOptions.Parse(args, out var error);
        if (options is null)
        {
            if (error is not null)
            {
                Console.Error.WriteLine($"github-setup: {error}");
                Console.Error.WriteLine("try: dotnet run eng/github-setup.cs -- --help");
                return EXIT_USAGE;
            }
            Console.WriteLine(USAGE);
            return EXIT_OK;
        }

        var gh = new Gh(options.DryRun);
        var report = new StepReport(options.DryRun);

        Console.WriteLine($"repo {options.Repo}{(options.DryRun ? " (dry run)" : "")}");

        if (!options.DryRun && !gh.IsInstalled())
        {
            report.Failed("gh", "not found on PATH, install it from https://cli.github.com and run gh auth login");
            return report.Finish();
        }

        var steps = new RepoSteps(gh, report, options);
        Guard(report, "labels", steps.SyncLabels);
        Guard(report, "private vulnerability reporting", steps.PrivateVulnerabilityReporting);
        Guard(report, "secret scanning", steps.SecretScanning);
        Guard(report, "dependabot alerts", steps.DependabotAlerts);
        Guard(report, "dependabot security updates", steps.DependabotSecurityUpdates);
        Guard(report, "actions can approve pull requests", steps.ActionsPullRequestPermission);
        Guard(report, $"ruleset on {options.Branch}", steps.BranchRuleset);

        return report.Finish();
    }

    // a gh response that is not the json we expect fails that step instead of crashing the run
    static void Guard(StepReport report, string step, Action run)
    {
        try
        {
            run();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            report.Failed(step, $"unexpected gh output: {ex.Message}");
        }
    }

    internal sealed record SetupOptions(bool DryRun, string Repo, string Branch, string LabelsPath)
    {
        public static SetupOptions? Parse(string[] args, out string? error)
        {
            error = null;
            var dryRun = false;
            var repo = DEFAULT_REPO;
            var branch = DEFAULT_BRANCH;
            var scriptDir = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
            var labels = Path.GetFullPath(Path.Combine(scriptDir, LABELS_RELATIVE_PATH));

            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-h" or "--help":
                        return null;
                    case "--dry-run":
                        dryRun = true;
                        break;
                    case "--repo" or "--branch" or "--labels":
                        if (i + 1 >= args.Length)
                        {
                            error = $"{args[i]} needs a value";
                            return null;
                        }
                        var value = args[++i];
                        if (args[i - 1] == "--repo")
                        {
                            repo = value;
                        }
                        else if (args[i - 1] == "--branch")
                        {
                            branch = value;
                        }
                        else
                        {
                            labels = Path.GetFullPath(value);
                        }
                        break;
                    default:
                        error = $"unknown option '{args[i]}'";
                        return null;
                }
            }

            var parts = repo.Split('/');
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
            {
                error = $"--repo must look like owner/name, got '{repo}'";
                return null;
            }
            if (branch.Length == 0)
            {
                error = "--branch must not be empty";
                return null;
            }
            return new SetupOptions(dryRun, repo, branch, labels);
        }
    }
}

sealed class StepReport(bool dryRun)
{
    int _ok;
    int _changed;
    int _failed;
    int _planned;

    public void Ok(string step, string? detail = null) { _ok++; Line("ok", step, detail); }
    public void Changed(string step, string? detail = null) { _changed++; Line("changed", step, detail); }
    public void Failed(string step, string detail) { _failed++; Line("failed", step, detail); }
    public void Planned(string step) { _planned++; Line("planned", step, null); }

    public int Finish()
    {
        if (dryRun)
        {
            Console.WriteLine($"dry run: {_planned} steps planned, nothing was changed");
        }
        else
        {
            Console.WriteLine($"done: {_ok} ok, {_changed} changed, {_failed} failed");
        }
        return _failed == 0 ? 0 : 1;
    }

    static void Line(string status, string step, string? detail) =>
        Console.WriteLine(detail is null ? $"{status,-8} {step}" : $"{status,-8} {step}: {detail}");
}

sealed record GhResult(int ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;
    public string Reason => (Error.Length > 0 ? Error : Output).Trim().ReplaceLineEndings(" ");
}

sealed class Gh(bool dryRun)
{
    public bool DryRun => dryRun;

    public bool IsInstalled()
    {
        try
        {
            return Run(["--version"]).Success;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    // reads always run for real. callers skip them in dry run.
    public GhResult Run(IReadOnlyList<string> args, string? stdin = null)
    {
        var info = new ProcessStartInfo("gh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin is not null,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }
        info.Environment["GH_PROMPT_DISABLED"] = "1";

        using var process = Process.Start(info) ?? throw new InvalidOperationException("could not start gh");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (stdin is not null)
        {
            process.StandardInput.Write(stdin);
            process.StandardInput.Close();
        }
        process.WaitForExit();
        return new GhResult(process.ExitCode, output.Result, error.Result);
    }

    // writes: in dry run print the command and pretend it worked
    public GhResult Mutate(IReadOnlyList<string> args, string? stdin = null)
    {
        if (!dryRun)
        {
            return Run(args, stdin);
        }
        Console.WriteLine("  would run: gh " + string.Join(' ', args.Select(Quote)) + (stdin is null ? "" : " < body"));
        if (stdin is not null)
        {
            Console.WriteLine("  body: " + stdin);
        }
        return new GhResult(0, "", "");
    }

    static string Quote(string arg) =>
        arg.Length == 0 || arg.Any(c => char.IsWhiteSpace(c) || c == '"') ? "\"" + arg.Replace("\"", "\\\"") + "\"" : arg;
}

sealed record Label(string Name, string Color, string Description);

sealed class RepoSteps(Gh gh, StepReport report, SetupApp.SetupOptions options)
{
    readonly string repo = options.Repo;
    readonly string branch = options.Branch;
    readonly string labelsPath = options.LabelsPath;

    const string REQUIRED_CHECK = "ci";
    const string RULESET_NAME = "protect main";
    const int ADMIN_ROLE_ID = 5;

    public void SyncLabels()
    {
        List<Label> wanted;
        try
        {
            wanted = LabelsFile.Parse(File.ReadAllLines(labelsPath));
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
        {
            report.Failed("labels", ex.Message);
            return;
        }

        Dictionary<string, Label> existing = new(StringComparer.OrdinalIgnoreCase);
        if (!gh.DryRun)
        {
            var list = gh.Run(["label", "list", "--repo", repo, "--limit", "500", "--json", "name,color,description"]);
            if (!list.Success)
            {
                report.Failed("labels", list.Reason);
                return;
            }
            using var doc = JsonDocument.Parse(list.Output);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var name = item.GetProperty("name").GetString() ?? "";
                existing[name] = new Label(name, item.GetProperty("color").GetString() ?? "", item.GetProperty("description").GetString() ?? "");
            }
        }

        foreach (var label in wanted)
        {
            var step = $"label {label.Name}";
            if (existing.TryGetValue(label.Name, out var current))
            {
                if (current.Color.Equals(label.Color, StringComparison.OrdinalIgnoreCase) && current.Description == label.Description)
                {
                    report.Ok(step);
                    continue;
                }
                Finish(step, gh.Mutate(["label", "edit", label.Name, "--repo", repo, "--color", label.Color, "--description", label.Description]));
            }
            else
            {
                Finish(step, gh.Mutate(["label", "create", label.Name, "--repo", repo, "--color", label.Color, "--description", label.Description]));
            }
        }
    }

    public void PrivateVulnerabilityReporting()
    {
        const string STEP = "private vulnerability reporting";
        var path = $"repos/{repo}/private-vulnerability-reporting";
        if (!gh.DryRun)
        {
            var state = gh.Run(["api", path]);
            if (state.Success && ReadBool(state.Output, "enabled"))
            {
                report.Ok(STEP);
                return;
            }
        }
        Finish(STEP, gh.Mutate(["api", "--method", "PUT", path]));
    }

    public void SecretScanning()
    {
        var wantScanning = true;
        var wantPush = true;
        if (!gh.DryRun)
        {
            var state = gh.Run(["api", $"repos/{repo}"]);
            if (!state.Success)
            {
                report.Failed("secret scanning", state.Reason);
                report.Failed("push protection", state.Reason);
                return;
            }
            wantScanning = !SecurityFeatureEnabled(state.Output, "secret_scanning");
            wantPush = !SecurityFeatureEnabled(state.Output, "secret_scanning_push_protection");
            if (!wantScanning)
            {
                report.Ok("secret scanning");
            }
            if (!wantPush)
            {
                report.Ok("push protection");
            }
        }
        if (!wantScanning && !wantPush)
        {
            return;
        }

        var body = "{\"security_and_analysis\":{"
            + string.Join(',', new[]
            {
                wantScanning ? "\"secret_scanning\":{\"status\":\"enabled\"}" : null,
                wantPush ? "\"secret_scanning_push_protection\":{\"status\":\"enabled\"}" : null,
            }.OfType<string>())
            + "}}";
        var result = gh.Mutate(["api", "--method", "PATCH", $"repos/{repo}", "--input", "-"], body);
        if (wantScanning)
        {
            Finish("secret scanning", result);
        }
        if (wantPush)
        {
            Finish("push protection", result);
        }
    }

    public void DependabotAlerts()
    {
        const string STEP = "dependabot alerts";
        var path = $"repos/{repo}/vulnerability-alerts";
        // 204 when on, 404 when off
        if (!gh.DryRun && gh.Run(["api", path]).Success)
        {
            report.Ok(STEP);
            return;
        }
        Finish(STEP, gh.Mutate(["api", "--method", "PUT", path]));
    }

    public void DependabotSecurityUpdates()
    {
        const string STEP = "dependabot security updates";
        var path = $"repos/{repo}/automated-security-fixes";
        if (!gh.DryRun)
        {
            var state = gh.Run(["api", path]);
            if (state.Success && ReadBool(state.Output, "enabled"))
            {
                report.Ok(STEP);
                return;
            }
        }
        Finish(STEP, gh.Mutate(["api", "--method", "PUT", path]));
    }

    // release-please opens its PR with GITHUB_TOKEN, which fails with "GitHub Actions is not permitted
    // to create or approve pull requests" until this is on. the endpoint takes both fields, so keep the current default.
    public void ActionsPullRequestPermission()
    {
        const string STEP = "actions can approve pull requests";
        const string FALLBACK_DEFAULT = "read";
        var path = $"repos/{repo}/actions/permissions/workflow";
        var defaultPermissions = FALLBACK_DEFAULT;
        if (!gh.DryRun)
        {
            var state = gh.Run(["api", path]);
            if (!state.Success)
            {
                report.Failed(STEP, state.Reason);
                return;
            }
            using var doc = JsonDocument.Parse(state.Output);
            if (ReadBool(state.Output, "can_approve_pull_request_reviews"))
            {
                report.Ok(STEP);
                return;
            }
            if (doc.RootElement.TryGetProperty("default_workflow_permissions", out var current) && current.GetString() is { Length: > 0 } value)
            {
                defaultPermissions = value;
            }
        }
        var body = $"{{\"default_workflow_permissions\":\"{defaultPermissions}\",\"can_approve_pull_request_reviews\":true}}";
        Finish(STEP, gh.Mutate(["api", "--method", "PUT", path, "--input", "-"], body));
    }

    public void BranchRuleset()
    {
        var step = $"ruleset on {branch}";
        var body = RulesetBody();
        long? existingId = null;

        if (!gh.DryRun)
        {
            var list = gh.Run(["api", $"repos/{repo}/rulesets"]);
            if (!list.Success)
            {
                report.Failed(step, list.Reason);
                return;
            }
            using var doc = JsonDocument.Parse(list.Output);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.GetProperty("name").GetString() == RULESET_NAME)
                {
                    existingId = item.GetProperty("id").GetInt64();
                }
            }
            if (existingId is long id)
            {
                var detail = gh.Run(["api", $"repos/{repo}/rulesets/{id}"]);
                if (!detail.Success)
                {
                    report.Failed(step, detail.Reason);
                    return;
                }
                if (RulesetMatches(detail.Output))
                {
                    report.Ok(step);
                    return;
                }
            }
        }

        var result = existingId is long update
            ? gh.Mutate(["api", "--method", "PUT", $"repos/{repo}/rulesets/{update}", "--input", "-"], body)
            : gh.Mutate(["api", "--method", "POST", $"repos/{repo}/rulesets", "--input", "-"], body);
        Finish(step, result);
    }

    void Finish(string step, GhResult result)
    {
        if (!result.Success)
        {
            report.Failed(step, result.Reason);
        }
        else if (gh.DryRun)
        {
            report.Planned(step);
        }
        else
        {
            report.Changed(step);
        }
    }

    string RulesetBody()
    {
        var branchRef = JsonEncodedText.Encode($"refs/heads/{branch}");
        return $$$"""
            {"name":"{{{RULESET_NAME}}}","target":"branch","enforcement":"active",
            "conditions":{"ref_name":{"include":["{{{branchRef}}}"],"exclude":[]}},
            "bypass_actors":[{"actor_id":{{{ADMIN_ROLE_ID}}},"actor_type":"RepositoryRole","bypass_mode":"always"}],
            "rules":[
            {"type":"deletion"},
            {"type":"non_fast_forward"},
            {"type":"pull_request","parameters":{"required_approving_review_count":0,"dismiss_stale_reviews_on_push":false,"require_code_owner_review":false,"require_last_push_approval":false,"required_review_thread_resolution":false}},
            {"type":"required_status_checks","parameters":{"strict_required_status_checks_policy":false,"required_status_checks":[{"context":"{{{REQUIRED_CHECK}}}"}]}}
            ]}
            """.ReplaceLineEndings("");
    }

    // enforcement, the branch ref, the rule types and the required check are what matter
    bool RulesetMatches(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("enforcement").GetString() != "active")
        {
            return false;
        }

        var include = root.GetProperty("conditions").GetProperty("ref_name").GetProperty("include")
            .EnumerateArray().Select(node => node.GetString()).ToList();
        if (include.Count != 1 || include[0] != $"refs/heads/{branch}")
        {
            return false;
        }

        HashSet<string> types = [];
        var contexts = new HashSet<string>();
        foreach (var rule in root.GetProperty("rules").EnumerateArray())
        {
            types.Add(rule.GetProperty("type").GetString() ?? "");
            if (rule.GetProperty("type").GetString() == "required_status_checks")
            {
                foreach (var check in rule.GetProperty("parameters").GetProperty("required_status_checks").EnumerateArray())
                {
                    contexts.Add(check.GetProperty("context").GetString() ?? "");
                }
            }
        }
        return types.SetEquals(["deletion", "non_fast_forward", "pull_request", "required_status_checks"])
            && contexts.SetEquals([REQUIRED_CHECK]);
    }

    static bool ReadBool(string json, string property)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
    }

    static bool SecurityFeatureEnabled(string repoJson, string feature)
    {
        using var doc = JsonDocument.Parse(repoJson);
        return doc.RootElement.TryGetProperty("security_and_analysis", out var analysis)
            && analysis.ValueKind == JsonValueKind.Object
            && analysis.TryGetProperty(feature, out var node)
            && node.TryGetProperty("status", out var status)
            && status.GetString() == "enabled";
    }
}

// tiny reader for the flat list in .github/labels.yml: "- name:" then "color:" and "description:"
static class LabelsFile
{
    public static List<Label> Parse(IEnumerable<string> lines)
    {
        List<Label> labels = [];
        string? name = null;
        string color = "";
        string description = "";

        void Flush()
        {
            if (name is null)
            {
                return;
            }
            if (color.Length != 6 || !color.All(Uri.IsHexDigit))
            {
                throw new FormatException($"label '{name}' needs a 6 digit hex color, got '{color}'");
            }
            labels.Add(new Label(name, color, description));
            name = null;
            color = "";
            description = "";
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }
            if (line.StartsWith("- name:", StringComparison.Ordinal))
            {
                Flush();
                name = Unquote(line["- name:".Length..]);
            }
            else if (name is not null && line.StartsWith("color:", StringComparison.Ordinal))
            {
                color = Unquote(line["color:".Length..]).TrimStart('#');
            }
            else if (name is not null && line.StartsWith("description:", StringComparison.Ordinal))
            {
                description = Unquote(line["description:".Length..]);
            }
            else
            {
                throw new FormatException($"labels file: cannot read line '{line}'");
            }
        }
        Flush();

        if (labels.Count == 0)
        {
            throw new FormatException("labels file has no labels");
        }
        return labels;
    }

    static string Unquote(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\''))
        {
            value = value[1..^1];
        }
        return value;
    }
}
