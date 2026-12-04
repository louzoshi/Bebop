using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace TrustFinance.Data;

/// <summary>
/// A copy of the database taken right before a migration changes it. Migrations on SQLite
/// rebuild whole tables; if one ever goes wrong on someone's only copy of their finances,
/// this file is the way back.
/// </summary>
public static class MigrationBackup
{
    /// <summary>
    /// Writes <c>&lt;db&gt;.antes-de-&lt;migration&gt;-&lt;timestamp&gt;.db</c> beside the database with
    /// <c>VACUUM INTO</c> — a consistent snapshot even with the WAL in use — when there are
    /// migrations to apply to a database that already has data. Returns the path, or null
    /// when there was nothing to protect: no file, an in-memory database, a brand-new
    /// database, or one already up to date.
    /// </summary>
    public static async Task<string?> BeforeMigratingAsync(TrustFinanceDbContext db, DateTimeOffset now, CancellationToken ct = default)
    {
        var builder = new SqliteConnectionStringBuilder(db.Database.GetConnectionString());
        var source = builder.DataSource;
        if (string.IsNullOrWhiteSpace(source) || source == ":memory:" || builder.Mode == SqliteOpenMode.Memory)
            return null;

        var path = Path.GetFullPath(source);
        if (!File.Exists(path))
            return null;

        if (!(await db.Database.GetAppliedMigrationsAsync(ct)).Any())
            return null;

        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count == 0)
            return null;

        var target = $"{path}.antes-de-{pending[^1]}-{now:yyyyMMdd-HHmmss}.db";
        await db.Database.ExecuteSqlAsync($"VACUUM INTO {target}", ct);

        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        return target;
    }
}
