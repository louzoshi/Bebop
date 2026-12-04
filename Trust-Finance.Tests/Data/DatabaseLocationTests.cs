using TrustFinance.Data;

namespace TrustFinance.Tests.Data;

public class DatabaseLocationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tf-location-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void CreateDb(string folder)
    {
        Directory.CreateDirectory(Path.Combine(_root, folder));
        File.WriteAllText(Path.Combine(_root, folder, DatabaseLocation.FileName), "");
    }

    [Fact]
    public void Fresh_install_uses_the_bebop_folder()
    {
        DatabaseLocation.ResolveDirectory(_root).Should().Be(Path.Combine(_root, "Bebop"));
    }

    [Fact]
    public void Unmigrated_install_keeps_reading_the_legacy_folder()
    {
        CreateDb("TrustFinance");

        DatabaseLocation.ResolveDirectory(_root).Should().Be(Path.Combine(_root, "TrustFinance"));
    }

    [Fact]
    public void Migrated_install_prefers_the_bebop_folder_even_if_the_legacy_one_remains()
    {
        CreateDb("TrustFinance");
        CreateDb("Bebop");

        DatabaseLocation.ResolveDirectory(_root).Should().Be(Path.Combine(_root, "Bebop"));
    }

    [Fact]
    public void Empty_legacy_folder_does_not_win()
    {
        Directory.CreateDirectory(Path.Combine(_root, "TrustFinance"));

        DatabaseLocation.ResolveDirectory(_root).Should().Be(Path.Combine(_root, "Bebop"));
    }
}

public class DataFolderNoticeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tf-notice-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void CreateDb(string folder)
    {
        Directory.CreateDirectory(Path.Combine(_root, folder));
        File.WriteAllText(Path.Combine(_root, folder, DatabaseLocation.FileName), "");
    }

    [Fact]
    public void Using_the_legacy_folder_is_flagged_and_explained()
    {
        CreateDb("TrustFinance");

        var folder = DatabaseLocation.Resolve(_root);

        folder.UsesLegacy.Should().BeTrue();
        folder.IgnoredLegacy.Should().BeNull();
        folder.Notice.Should().Contain("pasta antiga").And.Contain("install-linux.sh");
    }

    [Fact]
    public void Both_folders_with_a_database_report_the_ignored_legacy_one()
    {
        CreateDb("TrustFinance");
        CreateDb("Bebop");

        var folder = DatabaseLocation.Resolve(_root);

        folder.UsesLegacy.Should().BeFalse();
        folder.IgnoredLegacy.Should().Be(Path.Combine(_root, "TrustFinance"));
        folder.Notice.Should().Contain(Path.Combine(_root, "TrustFinance")).And.Contain(Path.Combine(_root, "Bebop"));
    }

    [Fact]
    public void A_normal_install_has_nothing_to_say()
    {
        CreateDb("Bebop");

        DatabaseLocation.Resolve(_root).Notice.Should().BeNull();
    }
}
