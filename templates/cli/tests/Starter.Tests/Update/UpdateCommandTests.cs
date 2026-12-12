using System.Formats.Tar;
using System.IO.Compression;

namespace Starter.Tests.Update;

public class UpdateCommandTests
{
    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task An_install_dir_that_cannot_be_written_is_a_clean_error_not_a_stack_trace()
    {
        using var dir = TempDir.Create();
        // a file where the install directory should be: nothing under it can be created
        var blocker = dir.Write("blocker", "i am a file");
        using var release = FakeRelease.Start("v99.0.0");

        var run = await UpdateInProcess.RunAsync(blocker, release);

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("starter:");
        await Assert.That(run.Stderr).Contains("try:");
        await Assert.That(run.Stderr).DoesNotContain("   at ");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Leftover_old_files_are_swept_even_when_already_up_to_date(bool check)
    {
        using var dir = TempDir.Create();
        dir.Write("starter.exe", "current");
        dir.Write("starter.exe.old", "old");
        dir.Write("starter.pdb.old", "old");
        dir.Write("starter.exe.old.2", "old");
        dir.Write("notes.txt.old", "someone else's");
        using var release = FakeRelease.Start("v1.0.0");

        var run = await UpdateInProcess.RunAsync(dir.Path, release, null, check ? ["--check"] : []);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(dir.Path, "starter.exe"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(dir.Path, "starter.exe.old"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dir.Path, "starter.pdb.old"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dir.Path, "starter.exe.old.2"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dir.Path, "notes.txt.old"))).IsTrue();
    }

    // a linux-x64 tarball with a regular file followed by the given entry
    static byte[] Tarball(params (TarEntryType Type, string Name, string? LinkName)[] entries)
    {
        using var memory = new MemoryStream();
        using (var gzip = new GZipStream(memory, CompressionLevel.Fastest, leaveOpen: true))
        using (var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: false))
        {
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "pkg/starter.exe") { DataStream = new MemoryStream("new"u8.ToArray()) });
            foreach (var (type, name, link) in entries)
            {
                writer.WriteEntry(link is null
                    ? new PaxTarEntry(type, name) { DataStream = new MemoryStream("evil"u8.ToArray()) }
                    : new PaxTarEntry(type, name) { LinkName = link });
            }
        }

        return memory.ToArray();
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    [Arguments(TarEntryType.SymbolicLink, "pkg/link", "/etc/passwd")]
    [Arguments(TarEntryType.HardLink, "pkg/link", "pkg/starter.exe")]
    public async Task A_tar_with_a_link_entry_is_refused_and_nothing_is_installed(TarEntryType type, string name, string link)
    {
        using var install = TempDir.Create();
        install.Write("starter.exe", "old");
        using var release = FakeRelease.Start("v99.0.0", rid: "linux-x64", archive: Tarball((type, name, link)));

        var run = await UpdateInProcess.RunAsync(install.Path, release, rid: "linux-x64");

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("link");
        await Assert.That(File.ReadAllText(Path.Combine(install.Path, "starter.exe"))).IsEqualTo("old");
        await Assert.That(Directory.GetFileSystemEntries(install.Path).Length).IsEqualTo(1);
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    [Arguments("../escape.txt")]
    [Arguments("pkg/../../escape.txt")]
    [Arguments("/abs/escape.txt")]
    public async Task A_tar_entry_that_resolves_outside_the_stage_is_refused(string name)
    {
        using var install = TempDir.Create();
        install.Write("starter.exe", "old");
        using var release = FakeRelease.Start("v99.0.0", rid: "linux-x64", archive: Tarball((TarEntryType.RegularFile, name, null)));

        var run = await UpdateInProcess.RunAsync(install.Path, release, rid: "linux-x64");

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("outside");
        await Assert.That(File.ReadAllText(Path.Combine(install.Path, "starter.exe"))).IsEqualTo("old");
        await Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(install.Path)!, "escape.txt"))).IsFalse();
    }
}
