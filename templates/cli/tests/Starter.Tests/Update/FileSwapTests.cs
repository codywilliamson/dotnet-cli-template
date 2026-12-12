using Starter.Features.Update;
using Starter.Shared;

namespace Starter.Tests.Update;

public class FileSwapTests
{
    // a running exe's .old copy can't be deleted on windows; unix would let it go, so every os fails the delete here
    static void LockedOldCopy(string path)
    {
        if (path.EndsWith("starter.exe.old", StringComparison.Ordinal))
        {
            throw new IOException("in use");
        }

        File.Delete(path);
    }

    static string Read(string dir, string name) => File.ReadAllText(Path.Combine(dir, name));

    [Test]
    public async Task Apply_renames_existing_files_to_old_and_moves_the_new_ones_in()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        install.Write("starter.exe", "old exe");
        stage.Write("starter.exe", "new exe");
        stage.Write("extra.dll", "new extra");

        FileSwap.Apply(
        [
            new SwapItem(Path.Combine(stage.Path, "starter.exe"), Path.Combine(install.Path, "starter.exe")),
            new SwapItem(Path.Combine(stage.Path, "extra.dll"), Path.Combine(install.Path, "extra.dll")),
        ]);

        await Assert.That(Read(install.Path, "starter.exe")).IsEqualTo("new exe");
        await Assert.That(Read(install.Path, "starter.exe.old")).IsEqualTo("old exe");
        await Assert.That(Read(install.Path, "extra.dll")).IsEqualTo("new extra");
        await Assert.That(File.Exists(Path.Combine(install.Path, "extra.dll.old"))).IsFalse();
    }

    [Test]
    public async Task Apply_replaces_a_leftover_old_file_from_the_last_update()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        install.Write("starter.exe", "current");
        install.Write("starter.exe.old", "ancient");
        stage.Write("starter.exe", "new exe");

        FileSwap.Apply([new SwapItem(Path.Combine(stage.Path, "starter.exe"), Path.Combine(install.Path, "starter.exe"))]);

        await Assert.That(Read(install.Path, "starter.exe.old")).IsEqualTo("current");
    }

    [Test]
    public async Task Apply_rolls_every_rename_back_when_a_later_step_fails()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        install.Write("starter.exe", "old exe");
        install.Write("extra.dll", "old extra");
        stage.Write("starter.exe", "new exe");
        // the second source is missing, so its move fails after the first file already swapped

        var error = await Assert.That(() => FileSwap.Apply(
        [
            new SwapItem(Path.Combine(stage.Path, "starter.exe"), Path.Combine(install.Path, "starter.exe")),
            new SwapItem(Path.Combine(stage.Path, "extra.dll"), Path.Combine(install.Path, "extra.dll")),
        ])).Throws<PrefixException>();

        await Assert.That(error!.Message).Contains("rolled back");
        await Assert.That(Read(install.Path, "starter.exe")).IsEqualTo("old exe");
        await Assert.That(Read(install.Path, "extra.dll")).IsEqualTo("old extra");
        await Assert.That(Directory.GetFiles(install.Path, "*.old")).IsEmpty();
    }

    [Test]
    public async Task Apply_adds_a_file_that_did_not_exist_before_and_rollback_removes_it()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        stage.Write("extra.dll", "brand new");
        stage.Write("starter.exe", "new exe");
        File.Delete(Path.Combine(stage.Path, "starter.exe"));

        await Assert.That(() => FileSwap.Apply(
        [
            new SwapItem(Path.Combine(stage.Path, "extra.dll"), Path.Combine(install.Path, "extra.dll")),
            new SwapItem(Path.Combine(stage.Path, "starter.exe"), Path.Combine(install.Path, "starter.exe")),
        ])).Throws<PrefixException>();

        await Assert.That(Directory.GetFiles(install.Path)).IsEmpty();
    }

    [Test]
    public async Task DeleteLeftovers_removes_exact_known_names_and_nothing_else()
    {
        using var install = TempDir.Create();
        foreach (var name in new[] { "starter.old", "starter.exe.old", "starter.pdb.old", "starter.exe.old.1", "starter.pdb.old.12" })
        {
            install.Write(name, "x");
        }

        foreach (var name in new[] { "notes.old", "starter-notes.old", "starter.exe", "starter.exe.old.x", "startering.old", "extra.dll.old", "extra.dll.old.3" })
        {
            install.Write(name, "keep");
        }

        FileSwap.DeleteLeftovers(install.Path);

        var left = Directory.GetFiles(install.Path).Select(f => Path.GetFileName(f)!).Order().ToArray();
        await Assert.That(left).IsEquivalentTo(new[] { "extra.dll.old", "extra.dll.old.3", "starter-notes.old", "starter.exe", "starter.exe.old.x", "startering.old", "notes.old" });
    }

    [Test]
    public async Task Apply_clears_old_and_numbered_old_copies_of_any_file_it_installs()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        install.Write("extra.dll.old", "x");
        install.Write("extra.dll.old.2", "x");
        install.Write("other.dll.old", "keep");
        stage.Write("extra.dll", "new");

        FileSwap.Apply([new SwapItem(Path.Combine(stage.Path, "extra.dll"), Path.Combine(install.Path, "extra.dll"))]);

        await Assert.That(Directory.GetFiles(install.Path).Select(f => Path.GetFileName(f)!).Order().ToArray()).IsEquivalentTo(new[] { "extra.dll", "other.dll.old" });
    }

    [Test]
    public async Task DeleteLeftovers_sweeps_stale_stage_folders_only()
    {
        using var install = TempDir.Create();
        install.Write(".starter-update-abc/files/starter.exe", "x");
        install.Write(".starter-updates/keep.txt", "keep");
        install.Write("other/keep.txt", "keep");

        FileSwap.DeleteLeftovers(install.Path);

        var left = Directory.GetDirectories(install.Path).Select(d => Path.GetFileName(d)!).Order().ToArray();
        await Assert.That(left).IsEquivalentTo(new[] { ".starter-updates", "other" });
    }

    [Test]
    public async Task Apply_moves_the_current_file_aside_under_a_numbered_name_when_the_old_copy_is_locked()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        install.Write("starter.exe", "current");
        install.Write("starter.exe.old", "still running");
        stage.Write("starter.exe", "new exe");

        FileSwap.Apply([new SwapItem(Path.Combine(stage.Path, "starter.exe"), Path.Combine(install.Path, "starter.exe"))], LockedOldCopy);

        await Assert.That(Read(install.Path, "starter.exe")).IsEqualTo("new exe");
        var aside = Directory.GetFiles(install.Path, "starter.exe.old*").Select(f => File.Exists(f) ? File.ReadAllText(f) : "").Order().ToArray();
        await Assert.That(aside).Contains("current");
    }

    [Test]
    public async Task Rollback_puts_back_a_file_moved_aside_under_a_numbered_name()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        install.Write("starter.exe", "current");
        install.Write("starter.exe.old", "still running");
        stage.Write("starter.exe", "new exe");

        await Assert.That(() => FileSwap.Apply(
        [
            new SwapItem(Path.Combine(stage.Path, "starter.exe"), Path.Combine(install.Path, "starter.exe")),
            new SwapItem(Path.Combine(stage.Path, "missing.dll"), Path.Combine(install.Path, "missing.dll")),
        ], LockedOldCopy)).Throws<PrefixException>();

        await Assert.That(Read(install.Path, "starter.exe")).IsEqualTo("current");
        await Assert.That(Directory.GetFiles(install.Path).Select(f => Path.GetFileName(f)!).Order().ToArray()).IsEquivalentTo(new[] { "starter.exe", "starter.exe.old" });
    }

    [Test]
    public async Task Rollback_removes_the_folders_apply_created()
    {
        using var install = TempDir.Create();
        using var stage = TempDir.Create();
        stage.Write("sub/deeper/lib.dll", "new");

        await Assert.That(() => FileSwap.Apply(
        [
            new SwapItem(Path.Combine(stage.Path, "sub", "deeper", "lib.dll"), Path.Combine(install.Path, "sub", "deeper", "lib.dll")),
            new SwapItem(Path.Combine(stage.Path, "missing.dll"), Path.Combine(install.Path, "missing.dll")),
        ])).Throws<PrefixException>();

        await Assert.That(Directory.GetFileSystemEntries(install.Path)).IsEmpty();
    }
}
