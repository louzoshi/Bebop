using Microsoft.AspNetCore.Components.Authorization;
using ApexCharts;
using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TrustFinance.App.Components;
using TrustFinance.App.Services;
using TrustFinance.App.Services.Market;
using TrustFinance.Data;

// Every screen is Brazilian Portuguese: R$, dd/MM/yyyy, comma decimals. Fixed here
// rather than negotiated from the browser so the app looks the same everywhere.
var culture = CultureInfo.GetCultureInfo("pt-BR");
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

// "TrustFinance admin …": the local account command (bebop-admin). Runs and exits
// before any web host exists — no port, no logging, just the database.
if (args is ["admin", .. var adminArgs])
{
    Environment.ExitCode = await TrustFinance.App.AdminCli.RunAsync(adminArgs);
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Every SQL statement at Information level floods the journal of an installed app and
// writes descriptions into it. Outside development, EF only speaks up when something is wrong.
if (!builder.Environment.IsDevelopment())
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

// The database is a single SQLite file in the user's profile. A connection string in
// configuration overrides it, which is how tests and unusual installs point elsewhere.
// Without one, the folder is resolved once here (Bebop, or the pre-rename one) and kept
// for the log and the on-screen notice below.
var configuredDatabase = builder.Configuration.GetConnectionString("Default");
var dataFolder = configuredDatabase is null ? DatabaseLocation.ResolveDefault() : null;
if (dataFolder is not null)
    Directory.CreateDirectory(dataFolder.Directory);
var databasePath = configuredDatabase
    ?? DatabaseLocation.ConnectionString(Path.Combine(dataFolder!.Directory, DatabaseLocation.FileName));
builder.Services.AddSingleton(new DataFolderNotice(dataFolder?.Notice));

// A factory rather than a scoped DbContext: in Blazor Server a scope lives as long as
// the circuit, so one shared context would accumulate tracked entities and could be
// hit by two event handlers at once. Each service call opens its own short-lived one.
builder.Services.AddDbContextFactory<TrustFinanceDbContext>(options =>
    options.UseSqlite(databasePath));

// Antiforgery tokens and the authentication cookie are both encrypted with the data
// protection key ring. Left to itself it lands in a folder that a container throws away on
// every deploy, which signs everyone out and breaks every form that was open at the time —
// so it is kept beside the database, where whatever preserves the data preserves the keys.
// The application name pins the purpose string: two installs sharing a folder stay apart.
// On Linux the ring is stored unencrypted — there is no DPAPI to wrap it with — so the
// startup warning about it is expected, and the folder's permissions are what protect it.
var keyRing = Path.Combine(
    Path.GetDirectoryName(new SqliteConnectionStringBuilder(databasePath).DataSource) is { Length: > 0 } directory
        ? directory
        : dataFolder?.Directory ?? DatabaseLocation.DefaultDirectory(),
    "keys");
Directory.CreateDirectory(keyRing);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keyRing))
    .SetApplicationName("TrustFinance");

builder.Services.AddScoped<UserAccountService>();
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped<TransactionService>();
builder.Services.AddScoped<RecurrenceService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<CategoryRuleService>();
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<ThemeState>();
builder.Services.AddScoped<UiState>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SignInThrottle>();

// Investing, planning and the notification tray.
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<InvestmentService>();
builder.Services.AddScoped<PayoutService>();
builder.Services.AddScoped<CorporateActionService>();
builder.Services.AddSingleton<BcbSeries>();
builder.Services.AddScoped<FixedIncomeService>();
builder.Services.AddScoped<WatchlistService>();
builder.Services.AddScoped<AlertService>();
builder.Services.AddScoped<BudgetService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<FreelanceService>();
builder.Services.AddScoped<SavingsGoalService>();
builder.Services.AddScoped<StudyService>();
builder.Services.AddScoped<MarketData>();
builder.Services.AddMemoryCache();

// Quotes are cached per user, so this client is only reached on a real miss. The short
// timeout is deliberate: a slow provider must not hold a page open, it must degrade.
builder.Services.AddHttpClient(nameof(BrapiMarketData), client =>
{
    client.BaseAddress = new Uri(BrapiMarketData.BaseAddress);
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("TrustFinance/1.0");
});

// The central bank's open-data API needs no token; a short timeout keeps a slow day
// from holding the portfolio page, which falls back to a flat estimate.
builder.Services.AddHttpClient(BcbSeries.ClientName, client =>
{
    client.BaseAddress = new Uri(BcbSeries.BaseAddress);
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("TrustFinance/1.0");
});

// Authentication is still being decided, so it can be stood down with a flag. The cookie
// scheme below is registered either way and is the default whenever the flag is off.
var bypass = new AuthBypass { Enabled = builder.Configuration.GetValue<bool>("Auth:Bypass") };
builder.Services.AddSingleton(bypass);

var authentication = builder.Services
    .AddAuthentication(bypass.Enabled ? AuthBypass.SchemeName : CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "tf.auth";
        options.LoginPath = "/login";
        // A fixed week: signing in once lasts seven days and is never silently extended, so
        // a cookie left on some machine dies on schedule. Validated locally on every
        // request — the week needs no internet. See ExternalAuth.SignInAsync.
        options.ExpireTimeSpan = ExternalAuth.SessionLength;
        options.SlidingExpiration = false;

        // Every request: is this session's stamp still the user's? A new password, a
        // provider disconnected or "sair de todos os dispositivos" changes it, and every
        // cookie issued before stops working here — on any machine.
        options.Events.OnValidatePrincipal = async context =>
        {
            var accounts = context.HttpContext.RequestServices.GetRequiredService<UserAccountService>();
            if (context.Principal is null || !await accounts.IsSessionCurrentAsync(context.Principal))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };

        // Script must not be able to read the session, a cross-site form post must not be
        // able to ride it, and outside development it must never travel in clear text.
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
    });

// Google and GitHub, each only when its keys are configured (~/.config/bebop/oauth.env
// on an installed app). Without keys the provider is not registered and its button never shows.
builder.Services.AddSingleton(ExternalAuth.Register(authentication, builder.Configuration));
builder.Services.AddScoped<ExternalLoginService>();
// GitHub usernames whose first sign-in opens their own account; empty means nobody.
builder.Services.AddSingleton(ExternalSignUpPolicy.FromConfiguration(builder.Configuration));
var registration = new RegistrationPolicy(builder.Configuration.GetValue("Auth:AllowRegistration", false));
builder.Services.AddSingleton(registration);

if (bypass.Enabled)
    authentication.AddScheme<AuthenticationSchemeOptions, BypassAuthenticationHandler>(AuthBypass.SchemeName, null);

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, SessionRevalidator>();

// What a platform health check reads to decide the process is serving, and what a deploy
// waits for before it sends traffic to a new machine.
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

builder.Services.AddApexCharts();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (dataFolder?.UsesLegacy == true)
    app.Logger.LogWarning("Using the legacy data folder {Folder}: run scripts/install-linux.sh to move it to Bebop", dataFolder.Directory);
if (dataFolder?.IgnoredLegacy is { } ignoredLegacy)
    app.Logger.LogWarning("Both {Current} and the legacy {Legacy} hold a database; using {Current}", dataFolder.Directory, ignoredLegacy, dataFolder.Directory);

// The schema is applied on every start: a fresh install gets its tables, an upgrade
// gets its new columns, and nobody has to know what a migration is.
using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<TrustFinanceDbContext>>();
    await using var db = await factory.CreateDbContextAsync();
    // Before a migration rewrites tables, a snapshot beside the database: the one copy of
    // someone's finances is never changed without a way back.
    if (await MigrationBackup.BeforeMigratingAsync(db, TimeProvider.System.GetLocalNow()) is { } backup)
        app.Logger.LogWarning("Pending migrations: database backed up to {Backup}", backup);

    await db.Database.MigrateAsync();
    app.Logger.LogInformation("Database: {DataSource}", db.Database.GetDbConnection().DataSource);

    if (bypass.Enabled)
    {
        await bypass.EnsureUserAsync(db);
        app.Logger.LogWarning(
            "Auth:Bypass is ON — every request runs as {Email} and the sign-in screens are skipped.",
            AuthBypass.LocalEmail);

        // The public demo: an empty ledger is filled with a plausible year so the app
        // opens on something to look at. Only ever into an empty one, so a real install
        // that happens to run with the flag on is never written over.
        if (builder.Configuration.GetValue<bool>("Demo:Enabled"))
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            await DemoData.SeedAsync(db, bypass.UserId, today, app.Logger);
        }
    }
}

// Behind Fly, a reverse proxy or an ingress, every request arrives from the proxy: without
// this the scheme reads as http on a site served over https and every client address reads
// as the proxy's, which would make the sign-in throttle count the whole internet as one
// host. Off by default, because trusting these headers from a client that reaches the app
// directly would let anyone claim any address.
if (builder.Configuration.GetValue<bool>("Hosting:BehindProxy"))
{
    app.UseForwardedHeaders(new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    });
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/erro", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/nao-encontrado", createScopeForStatusCodePages: true);

// With sign-up closed the page does not exist: a 404 for the GET and for the form post,
// before routing ever reaches the component. Decided per request: it is open during first
// setup and closes by itself once the first real account exists.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.TrimEnd('/') ?? string.Empty;
    if (path.Equals(RegistrationPolicy.Path, StringComparison.OrdinalIgnoreCase)
        && !await registration.IsOpenAsync(context.RequestServices.GetRequiredService<UserAccountService>()))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;

        // A GET gets the friendly "not found" page. A form post re-executed into that
        // page would trip its antiforgery check and turn into a 400; a bare 404 is the truth.
        if (!HttpMethods.IsGet(context.Request.Method)
            && context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>() is { } pages)
            pages.Enabled = false;
        return;
    }
    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Anonymous and outside the component pipeline: a health check that needs a session tells
// the platform nothing about whether the app is serving.
app.MapHealthChecks("/health").AllowAnonymous();

app.MapStaticAssets();
ExternalAuth.MapEndpoints(app);
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .RequireAuthorization();

// Signing out is a cookie operation, and cookies can only be written on a real HTTP
// response, not from inside an interactive circuit — hence an endpoint, not a component.
app.MapPost("/sair", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.LocalRedirect("/login?externo=ate-logo");
});

app.Lifetime.ApplicationStarted.Register(() =>
{
    var url = app.Urls.FirstOrDefault(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
              ?? app.Urls.FirstOrDefault();
    if (url is null) return;

    // Kestrel reports the wildcard it bound to, which is not something a browser can open.
    url = url.Replace("0.0.0.0", "localhost").Replace("[::]", "localhost").Replace("127.0.0.1", "localhost");
    app.Logger.LogInformation("Bebop is running at {Url}", url);

    // Someone who double-clicked the executable is waiting for a window to appear — but
    // a container has no desktop to open one on, and the attempt only costs a warning.
    // Set Browser:Launch to false wherever nobody is sitting in front of the process.
    var launchBrowser = app.Configuration.GetValue("Browser:Launch", !app.Environment.IsDevelopment());
    if (launchBrowser)
        BrowserLauncher.TryOpen(url, app.Logger);
});

app.Run();

// Top-level statements compile to an internal Program, which WebApplicationFactory
// cannot reach. Making it public is the documented way to let the integration tests
// boot this exact file rather than a copy of its wiring.
public partial class Program;
