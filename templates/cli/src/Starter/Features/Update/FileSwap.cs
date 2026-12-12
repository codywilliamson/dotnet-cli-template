using System.Text.RegularExpressions;
using Starter.Shared;

namespace Starter.Features.Update;

public sealed record SwapItem(string Source, string Destination);

// replaces files that may be running. windows lets a running exe or a loaded dll be renamed but not overwritten,
// so each existing file moves aside to <name>.old first and the new one takes its place. a failure undoes every step
static partial class FileSwap
{
    const string OLD = ".old";
    const string STAGE_PREFIX = ".starter-update-";
    // exactly what the release archive ships, so cleanup never touches someone else's *.old in a shared bin dir
    static readonly string[] ShippedFiles =
        ["starter", "starter.exe", "starter.pdb"];

    // `<file>.old` and the `<file>.old.<n>` copies a locked .old pushed aside, for the shipped names (Apply sweeps the same for every file the archive holds), and stale stage folders
    public static void DeleteLeftovers(string directory)
    {
        var known = new HashSet<string>(ShippedFiles, StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            if (IsLeftover(Path.GetFileName(path), known))
            {
                TryDelete(path);
            }
        }

        foreach (var folder in Directory.EnumerateDirectories(directory, STAGE_PREFIX + "*"))
        {
            TryDeleteFolder(folder);
        }
    }

    // deleteFile is a seam: tests fail it on demand, because only windows refuses to delete a running exe
    public static void Apply(IReadOnlyList<SwapItem> items, Action<string>? deleteFile = null)
    {
        deleteFile ??= File.Delete;
        var done = new List<(string Destination, string? Aside)>();
        var createdFolders = new List<string>();
        try
        {
            foreach (var item in items)
            {
                CreateFolders(Path.GetDirectoryName(item.Destination)!, createdFolders);
                DeleteOldCopies(item.Destination, deleteFile);
                string? aside = null;
                if (File.Exists(item.Destination))
                {
                    aside = FreeAsideName(item.Destination);
                    File.Move(item.Destination, aside);
                }

                // recorded before the move, so a failed move still puts the old file back
                done.Add((item.Destination, aside));
                File.Move(item.Source, item.Destination);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var failed = RollBack(done, createdFolders);
            throw new PrefixException(
                $"could not replace files ({e.Message}), rolled back" + (failed > 0 ? $" except {failed}" : ""),
                "try: close other starter processes and run starter update again");
        }
    }

    static bool IsLeftover(string fileName, HashSet<string> known)
    {
        var match = LeftoverName().Match(fileName);
        return match.Success && known.Contains(match.Groups[1].Value);
    }

    // <name>.old, or when an earlier running copy still holds that one, <name>.old.1, .old.2 ...
    static string FreeAsideName(string destination)
    {
        var old = destination + OLD;
        if (!File.Exists(old))
        {
            return old;
        }

        for (var n = 1; ; n++)
        {
            var numbered = $"{old}.{n}";
            if (!File.Exists(numbered))
            {
                return numbered;
            }
        }
    }

    static void DeleteOldCopies(string destination, Action<string> deleteFile)
    {
        var directory = Path.GetDirectoryName(destination)!;
        var name = Path.GetFileName(destination);
        foreach (var path in Directory.EnumerateFiles(directory, name + OLD + "*"))
        {
            var rest = Path.GetFileName(path)[(name.Length + OLD.Length)..];
            if (rest.Length == 0 || NumberSuffix().IsMatch(rest))
            {
                TryDelete(path, deleteFile);
            }
        }
    }

    // makes the folder and any missing parents, remembering the ones it made so a rollback can take them away
    static void CreateFolders(string folder, List<string> created)
    {
        var missing = new Stack<string>();
        for (var dir = folder; !Directory.Exists(dir); dir = Path.GetDirectoryName(dir)!)
        {
            missing.Push(dir);
        }

        while (missing.Count > 0)
        {
            var dir = missing.Pop();
            Directory.CreateDirectory(dir);
            created.Add(dir);
        }
    }

    // returns how many files could not be put back
    static int RollBack(List<(string Destination, string? Aside)> done, List<string> createdFolders)
    {
        var failed = 0;
        for (var i = done.Count - 1; i >= 0; i--)
        {
            var (destination, aside) = done[i];
            try
            {
                if (aside is not null && File.Exists(aside))
                {
                    // the new file may or may not have landed yet
                    File.Move(aside, destination, overwrite: true);
                }
                else if (aside is null && File.Exists(destination))
                {
                    File.Delete(destination);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        for (var i = createdFolders.Count - 1; i >= 0; i--)
        {
            try
            {
                Directory.Delete(createdFolders[i]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // not empty or in use, leave it
            }
        }

        return failed;
    }

    static void TryDelete(string path, Action<string>? deleteFile = null)
    {
        try
        {
            (deleteFile ?? File.Delete)(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a running old exe can hold its .old copy, the next update tries again
        }
    }

    static void TryDeleteFolder(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a stage folder from an update that is still running, or locked. leave it
        }
    }

    // starter.exe.old, starter.exe.old.3, and starter.old (the extensionless exe)
    [GeneratedRegex(@"^(.+?)\.old(?:\.[0-9]+)?$")]
    private static partial Regex LeftoverName();

    [GeneratedRegex(@"^\.[0-9]+$")]
    private static partial Regex NumberSuffix();
}
