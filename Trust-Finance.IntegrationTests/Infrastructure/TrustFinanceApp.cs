using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TrustFinance.App.Services;

namespace TrustFinance.IntegrationTests.Infrastructure;

/// <summary>
/// Boots the real application — the same Program.cs that runs in production — against a
/// throwaway SQLite file. Nothing is mocked: requests go through the real middleware
/// pipeline, the real DI graph, the real EF provider and the real migrations.
/// </summary>
public class TrustFinanceApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"tf-it-{Guid.NewGuid():N}.db");

    /// <summary>Whether the app under test skips the sign-in screens. Set before the first request.</summary>
    public bool BypassAuth { get; init; } = true;

    /// <summary>Extra host settings, such as provider keys. Read as early as Auth:Bypass.</summary>
    public Dictionary<string, string> Settings { get; init; } = [];

    /// <summary>Sign-up is closed by default, as in production; tests that register open it.</summary>
    public bool AllowRegistration { get; init; }

    /// <summary>When set, the GitHub handler talks to this instead of the network.</summary>
    public FakeGitHub? GitHub { get; init; }

    /// <summary>Replaces the startup data-folder notice, to check how the layout shows it.</summary>
    public string? DataFolderNotice { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // UseSetting rather than ConfigureAppConfiguration: Program.cs reads Auth:Bypass
        // while the builder is being constructed, which is before the configuration
        // callbacks run. Only host settings are visible that early.
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_databasePath}");
        builder.UseSetting("Auth:Bypass", BypassAuth ? "true" : "false");
        builder.UseSetting("Auth:AllowRegistration", AllowRegistration ? "true" : "false");
        foreach (var (key, value) in Settings)
            builder.UseSetting(key, value);

        if (GitHub is { } github)
            builder.ConfigureTestServices(services => services.Configure<AspNet.Security.OAuth.GitHub.GitHubAuthenticationOptions>(
                AspNet.Security.OAuth.GitHub.GitHubAuthenticationDefaults.AuthenticationScheme,
                options => options.BackchannelHttpHandler = github));

        if (DataFolderNotice is not null)
            builder.ConfigureTestServices(services => services.AddSingleton(new DataFolderNotice(DataFolderNotice)));
    }

    /// <summary>Creates an account straight through the service, as <c>bebop-admin criar</c> would.</summary>
    public async Task SeedUserAsync(string email, string password = "senhasegura1", string name = "Cowboy")
    {
        await using var scope = Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<UserAccountService>().RegisterAsync(name, email, password);
        if (result.Failed) throw new InvalidOperationException(string.Join(" ", result.Messages));
    }

    /// <summary>Adds a user that cannot sign in, like the local demo account.</summary>
    public async Task SeedPasswordlessUserAsync(string email)
    {
        await using var scope = Services.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<TrustFinance.Data.TrustFinanceDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        db.Users.Add(new TrustFinance.Domain.Entities.User("Local", email, string.Empty));
        await db.SaveChangesAsync();
    }

    /// <summary>A client that does not chase redirects, so a 302 can be asserted on.</summary>
    public HttpClient CreatePlainClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        TryDelete(_databasePath);

        // SQLite runs in WAL mode, which leaves two companions behind.
        TryDelete(_databasePath + "-wal");
        TryDelete(_databasePath + "-shm");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // A temp file the OS will clean up. Not worth failing a test run over.
        }
    }
}
