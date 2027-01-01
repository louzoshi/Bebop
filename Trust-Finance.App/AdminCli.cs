using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TrustFinance.App.Services;
using TrustFinance.Data;

namespace TrustFinance.App;

/// <summary>
/// <c>TrustFinance admin …</c> (installed as <c>bebop-admin</c>): manage accounts
/// from the terminal of the machine that holds the database. Whoever can run this can
/// already read the database file, so it asks for no password of its own — that file is
/// the trust boundary. Passwords are read from the terminal without echo and never appear
/// in arguments, where shell history and <c>ps</c> would keep them.
/// </summary>
public static class AdminCli
{
    public const string Usage = """
        Uso: bebop-admin <comando>

          usuarios                 lista os usuários (id, nome, e-mail, logins conectados)
          criar <email> <nome>     cria um usuário; a senha é pedida no terminal
          senha <email>            define uma senha nova (desbloqueia e encerra as sessões)

        O banco usado é o do app (~/.local/share/Bebop) ou ConnectionStrings__Default.
        """;

    /// <summary>Entry from Program.cs, against the same database the app would open.</summary>
    public static async Task<int> RunAsync(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (connection is null)
        {
            var folder = DatabaseLocation.ResolveDefault();
            if (folder.Notice is { } notice)
                Console.Error.WriteLine($"Aviso: {notice}");
            Directory.CreateDirectory(folder.Directory);
            connection = DatabaseLocation.ConnectionString(Path.Combine(folder.Directory, DatabaseLocation.FileName));
        }
        var factory = new Factory(new DbContextOptionsBuilder<TrustFinanceDbContext>().UseSqlite(connection).Options);

        // Same rule as the app: migrations first, with a snapshot beside the database.
        await using (var db = factory.CreateDbContext())
        {
            if (await MigrationBackup.BeforeMigratingAsync(db, DateTimeOffset.Now) is { } backup)
                Console.Error.WriteLine($"Backup antes de atualizar o banco: {backup}");
            await db.Database.MigrateAsync();
        }

        return await RunAsync(args, factory, Console.Out, ReadSecretFromConsole);
    }

    public static async Task<int> RunAsync(
        string[] args, IDbContextFactory<TrustFinanceDbContext> factory, TextWriter output, Func<string, string?> readSecret)
    {
        var accounts = new UserAccountService(factory, TimeProvider.System);

        switch (args)
        {
            case ["usuarios"]:
            {
                var users = await accounts.GetAllAsync();
                await using var db = await factory.CreateDbContextAsync();
                var links = await db.ExternalLogins.AsNoTracking().ToListAsync();
                if (users.Count == 0)
                {
                    output.WriteLine("Nenhum usuário. Crie um com: bebop-admin criar <email> <nome>");
                    return 0;
                }

                foreach (var u in users)
                {
                    var external = string.Join(", ", links.Where(l => l.UserId == u.Id).Select(l => $"{l.Provider} ({l.Email})"));
                    var flags = new List<string>();
                    if (u.IsPasswordless)
                        flags.Add(external.Length > 0 ? "sem senha (entra pelo provedor)" : "sem senha (conta local da demo)");
                    if (u.LockedOutUntil is { } until && until > DateTimeOffset.UtcNow) flags.Add($"bloqueado até {until.ToLocalTime():dd/MM HH:mm}");
                    if (external.Length > 0) flags.Add($"conectado: {external}");
                    output.WriteLine($"{u.Id,3}  {u.Email,-35} {u.Name}{(flags.Count > 0 ? "  · " + string.Join(" · ", flags) : "")}");
                }
                return 0;
            }

            case ["criar", var email, .. var nameParts] when nameParts.Length > 0:
            {
                var password = AskNewPassword(readSecret, output);
                if (password is null) return 1;

                var result = await accounts.RegisterAsync(string.Join(' ', nameParts), email, password);
                if (result.Failed)
                {
                    output.WriteLine("Não criado: " + string.Join(" ", result.Messages));
                    return 1;
                }
                output.WriteLine($"Usuário criado: {result.Value!.Email}. Já pode entrar no app.");
                return 0;
            }

            case ["senha", var email]:
            {
                var password = AskNewPassword(readSecret, output);
                if (password is null) return 1;

                var result = await accounts.ResetPasswordAsync(email, password);
                if (result.Failed)
                {
                    output.WriteLine("Senha não alterada: " + string.Join(" ", result.Messages));
                    return 1;
                }
                output.WriteLine($"Senha de {email.Trim().ToLowerInvariant()} alterada. Sessões abertas foram encerradas e o bloqueio, se havia, foi retirado.");
                return 0;
            }

            default:
                output.WriteLine(Usage);
                return args.Length == 0 || args is ["ajuda"] or ["--help"] or ["-h"] ? 0 : 2;
        }
    }

    private static string? AskNewPassword(Func<string, string?> readSecret, TextWriter output)
    {
        var first = readSecret($"Senha nova (mínimo {UserAccountService.MinPasswordLength} caracteres): ");
        if (string.IsNullOrEmpty(first))
        {
            output.WriteLine("Cancelado.");
            return null;
        }

        var second = readSecret("Repita a senha: ");
        if (first != second)
        {
            output.WriteLine("As senhas não conferem. Nada foi alterado.");
            return null;
        }
        return first;
    }

    /// <summary>Reads a line without echoing it; from a pipe, reads it plainly.</summary>
    private static string? ReadSecretFromConsole(string prompt)
    {
        Console.Error.Write(prompt);
        if (Console.IsInputRedirected)
            return Console.ReadLine();

        var buffer = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
                break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0) buffer.Length--;
                continue;
            }
            if (key.Key == ConsoleKey.Escape)
            {
                Console.Error.WriteLine();
                return null;
            }
            if (!char.IsControl(key.KeyChar))
                buffer.Append(key.KeyChar);
        }
        Console.Error.WriteLine();
        return buffer.ToString();
    }

    private sealed class Factory(DbContextOptions<TrustFinanceDbContext> options) : IDbContextFactory<TrustFinanceDbContext>
    {
        public TrustFinanceDbContext CreateDbContext() => new(options);
    }
}
