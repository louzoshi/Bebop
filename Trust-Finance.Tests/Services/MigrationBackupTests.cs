using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TrustFinance.Data;

namespace TrustFinance.Tests.Services;

public class MigrationBackupTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tf-backup-").FullName;
    private string DbPath => Path.Combine(_dir, "trustfinance.db");
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 18, 30, 0, TimeSpan.Zero);

    private TrustFinanceDbContext Open() => new(new DbContextOptionsBuilder<TrustFinanceDbContext>()
        .UseSqlite($"Data Source={DbPath};Pooling=False").Options);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task Should_Snapshot_A_Database_With_Pending_Migrations()
    {
        await using (var db = Open())
        {
            var migrations = db.Database.GetMigrations().ToList();
            await db.GetService<IMigrator>().MigrateAsync(migrations[^2]);
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Users (Email, Name, PasswordHash, FailedSignInCount) VALUES ('a@a.com', 'A', 'h', 0)");
        }

        string? backup;
        await using (var db = Open())
            backup = await MigrationBackup.BeforeMigratingAsync(db, Now);

        backup.Should().NotBeNull();
        File.Exists(backup).Should().BeTrue();
        Path.GetDirectoryName(backup).Should().Be(_dir, "the copy sits beside the database");
        if (!OperatingSystem.IsWindows())
            File.GetUnixFileMode(backup!).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);

        await using var copy = new SqliteConnection($"Data Source={backup};Pooling=False");
        await copy.OpenAsync();
        await using var count = copy.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM Users";
        ((long)(await count.ExecuteScalarAsync())!).Should().Be(1);
    }

    [Fact]
    public async Task Should_Do_Nothing_When_Up_To_Date()
    {
        await using (var db = Open())
            await db.Database.MigrateAsync();

        await using var again = Open();
        (await MigrationBackup.BeforeMigratingAsync(again, Now)).Should().BeNull();
    }

    [Fact]
    public async Task Should_Do_Nothing_For_A_Brand_New_Database()
    {
        await using var db = Open();
        (await MigrationBackup.BeforeMigratingAsync(db, Now)).Should().BeNull();
        Directory.GetFiles(_dir).Should().BeEmpty();
    }
}
