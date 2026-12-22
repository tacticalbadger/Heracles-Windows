using System.Security.Principal;
using System.Text;
using Heracles.LibraryFolder;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// A test that puts a file in the Recycle Bin of whoever runs it. It is
/// skipped unless <c>HERACLES_TEST_RECYCLE</c> is 1, because the bin is
/// the person's own and no other test touches it. The one file it puts
/// there is made up, and it takes it out again.
/// </summary>
public sealed class RecycleFactAttribute : FactAttribute
{
    public const string Variable = "HERACLES_TEST_RECYCLE";

    public RecycleFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
        {
            Skip = $"Set {Variable}=1 to move a made-up file to the Recycle Bin and take it out again.";
        }
    }
}

/// <summary>
/// The Recycle Bin, as a round uses it for a copy a service made of the
/// library file once the copy has been taken in.
/// </summary>
public sealed class RecycleBinTests
{
    [RecycleFact]
    public void AFileGoesToTheRecycleBinWithNothingAskedAndCanBeHadBack()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"heracles-recycle-{Guid.NewGuid()}");
        Directory.CreateDirectory(folder);
        var name = $"library-test-{Guid.NewGuid():N}.heracles";
        var file = Path.Combine(folder, name);
        File.WriteAllText(file, "a copy a service made, made up for a test");
        try
        {
            FolderFiles.Recycle(file);

            Assert.False(File.Exists(file), "the file is gone from its folder");
            // In the bin, Windows keeps the file under a name of its own,
            // with a small file beside it that says where it came from.
            var bin = Path.Combine(Path.GetPathRoot(file)!, "$Recycle.Bin", WindowsIdentity.GetCurrent().User!.Value);
            var record = Directory.GetFiles(bin, "$I*.heracles")
                .FirstOrDefault(found => Encoding.Unicode.GetString(File.ReadAllBytes(found)).Contains(name, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(record);
            var kept = Path.Combine(bin, "$R" + Path.GetFileName(record)[2..]);
            Assert.Equal("a copy a service made, made up for a test", File.ReadAllText(kept));

            // Taken out again: the bin is as it was before the test.
            File.Delete(kept);
            File.Delete(record);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AFileThatIsNotThereOrOnNoDiskIsNotMovedAndSaysSo()
    {
        // Nothing is shown, and nothing is deleted for good: it throws.
        Assert.Throws<IOException>(() => FolderFiles.Recycle(@"Q:\heracles-no-such-disk\library 2.heracles"));
    }
}
