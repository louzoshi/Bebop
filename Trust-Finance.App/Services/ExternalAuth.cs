using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using AspNet.Security.OAuth.GitHub;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OAuth;

namespace TrustFinance.App.Services;

/// <summary>One external sign-in the install has keys for.</summary>
public sealed record ExternalProvider(string Scheme, string Label, string Slug);

/// <summary>
/// The providers that are switched on — only those with both a client id and a secret in
/// configuration. A provider without keys is not registered at all, so its button never
/// shows and its endpoints answer 404.
/// </summary>
public sealed class ExternalProviders(IReadOnlyList<ExternalProvider> enabled)
{
    public IReadOnlyList<ExternalProvider> Enabled { get; } = enabled;

    public ExternalProvider? BySlug(string? slug) =>
        Enabled.FirstOrDefault(p => string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase));

    public ExternalProvider? ByScheme(string? scheme) =>
        Enabled.FirstOrDefault(p => p.Scheme == scheme);
}

/// <summary>
/// Google and GitHub sign-in, wired so that nothing about it can create an account — except
/// the first GitHub sign-in of a username on <c>Auth:GitHub:AllowedLogins</c>.
/// </summary>
public static class ExternalAuth
{
    /// <summary>Holds the provider's answer for the few seconds between its callback and ours.</summary>
    public const string Scheme = "tf.external";

    /// <summary>The fixed session: sign in once, use it for a week, offline included.</summary>
    public static readonly TimeSpan SessionLength = TimeSpan.FromDays(7);

    private const string ModeKey = "tf.mode";
    private const string UserKey = "tf.uid";
    private const string ProviderKey = "tf.provider";
    private const string ReturnKey = "tf.return";

    public static ExternalProviders Register(AuthenticationBuilder auth, IConfiguration config)
    {
        auth.AddCookie(Scheme, options =>
        {
            options.Cookie.Name = "tf.external";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            options.SlidingExpiration = false;
        });

        var enabled = new List<ExternalProvider>();

        if (Keys(config, "Google") is var (googleId, googleSecret))
        {
            auth.AddGoogle(GoogleDefaults.AuthenticationScheme, options =>
            {
                options.SignInScheme = Scheme;
                options.ClientId = googleId;
                options.ClientSecret = googleSecret;
                options.Scope.Add("email");
                // Google answers "verified_email" (v2 userinfo) or "email_verified" (v3/OIDC).
                options.ClaimActions.MapJsonKey(ExternalIdentity.EmailVerifiedClaim, "verified_email");
                options.ClaimActions.MapJsonKey(ExternalIdentity.EmailVerifiedClaim, "email_verified");
                options.Events.OnRemoteFailure = RemoteFailure;
            });
            enabled.Add(new ExternalProvider(GoogleDefaults.AuthenticationScheme, "Google", "google"));
        }

        if (Keys(config, "GitHub") is var (githubId, githubSecret))
        {
            auth.AddGitHub(GitHubAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.SignInScheme = Scheme;
                options.ClientId = githubId;
                options.ClientSecret = githubSecret;
                options.Scope.Add("user:email");
                // The handler already maps "id" to NameIdentifier (the stable key links are
                // stored under) and "login" to Name. The username gets a claim of its own so
                // the sign-up allow list never reads a display name by mistake.
                options.ClaimActions.MapJsonKey(ExternalIdentity.LoginClaim, "login");
                options.Events.OnCreatingTicket = GitHubVerifiedEmailAsync;
                options.Events.OnRemoteFailure = RemoteFailure;
            });
            enabled.Add(new ExternalProvider(GitHubAuthenticationDefaults.AuthenticationScheme, "GitHub", "github"));
        }

        return new ExternalProviders(enabled);
    }

    private static (string Id, string Secret)? Keys(IConfiguration config, string name)
    {
        var id = config[$"Auth:{name}:ClientId"];
        var secret = config[$"Auth:{name}:ClientSecret"];
        return string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) ? null : (id.Trim(), secret.Trim());
    }

    /// <summary>
    /// GitHub's profile carries the public email, which may be unverified or absent. The
    /// emails endpoint says which are verified: the primary verified one is the identity's
    /// email, and without one the sign-in is refused later on.
    /// </summary>
    private static async Task GitHubVerifiedEmailAsync(OAuthCreatingTicketContext context)
    {
        var identity = context.Identity!;
        foreach (var claim in identity.FindAll(ClaimTypes.Email).ToList())
            identity.RemoveClaim(claim);

        using var request = new HttpRequestMessage(HttpMethod.Get, GitHubAuthenticationDefaults.UserEmailsEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("TrustFinance/1.0");

        using var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted);
        if (!response.IsSuccessStatusCode)
            return;

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(context.HttpContext.RequestAborted));
        var verified = json.RootElement.EnumerateArray()
            .Where(e => e.TryGetProperty("verified", out var v) && v.ValueKind == JsonValueKind.True)
            .OrderByDescending(e => e.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True)
            .Select(e => e.GetProperty("email").GetString())
            .FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));

        if (verified is null)
            return;

        identity.AddClaim(new Claim(ClaimTypes.Email, verified));
        identity.AddClaim(new Claim(ExternalIdentity.EmailVerifiedClaim, "true"));
    }

    /// <summary>The person said no at Google, or the round trip broke: back to where they came from.</summary>
    private static Task RemoteFailure(RemoteFailureContext context)
    {
        var linking = context.Properties?.Items.TryGetValue(ModeKey, out var mode) == true && mode == "link";
        context.Response.Redirect(linking ? "/perfil?externo=cancelado" : "/login?externo=cancelado");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    public static void MapEndpoints(WebApplication app)
    {
        // Starting a sign-in. A form post with an antiforgery token rather than a link, so
        // another site cannot start one in the background.
        app.MapPost("/entrar/{provider}", async (string provider, string? returnUrl, HttpContext http,
            IAntiforgery antiforgery, ExternalProviders providers) =>
        {
            if (!await IsValidPostAsync(antiforgery, http))
                return Results.BadRequest();
            if (providers.BySlug(provider) is not { } p)
                return Results.NotFound();

            var properties = new AuthenticationProperties { RedirectUri = "/entrar/concluir" };
            properties.Items[ModeKey] = "login";
            properties.Items[ProviderKey] = p.Scheme;
            properties.Items[ReturnKey] = SafeReturnUrl(returnUrl);
            return Results.Challenge(properties, [p.Scheme]);
        }).AllowAnonymous().DisableAntiforgery();

        // Linking, from Meu perfil: only someone already signed in, and only to themselves.
        app.MapPost("/conta/conectar/{provider}", async (string provider, HttpContext http,
            IAntiforgery antiforgery, ExternalProviders providers) =>
        {
            if (!await IsValidPostAsync(antiforgery, http))
                return Results.BadRequest();
            if (providers.BySlug(provider) is not { } p)
                return Results.NotFound();

            var properties = new AuthenticationProperties { RedirectUri = "/entrar/concluir" };
            properties.Items[ModeKey] = "link";
            properties.Items[UserKey] = http.User.GetUserId().ToString(System.Globalization.CultureInfo.InvariantCulture);
            properties.Items[ProviderKey] = p.Scheme;
            return Results.Challenge(properties, [p.Scheme]);
        }).RequireAuthorization().DisableAntiforgery();

        app.MapPost("/conta/desconectar/{provider}", async (string provider, HttpContext http,
            IAntiforgery antiforgery, ExternalProviders providers, ExternalLoginService logins,
            UserAccountService accounts, TimeProvider clock) =>
        {
            if (!await IsValidPostAsync(antiforgery, http))
                return Results.BadRequest();
            if (providers.BySlug(provider) is not { } p)
                return Results.NotFound();

            // A passwordless account's only link is refused: the page hides the button, this
            // covers a hand-made post.
            if ((await logins.UnlinkAsync(http.User.GetUserId(), p.Scheme)).Failed)
                return Results.LocalRedirect($"/perfil?externo=ultimo-acesso&provedor={p.Slug}");

            // Unlinking rotated the stamp, which ends this session too. Hand this browser a
            // fresh cookie that keeps the expiry it already had — no free extra week.
            await ReissueAsync(http, accounts, clock);

            // "The password still works" only for an account that has one.
            var passwordless = (await accounts.GetByIdAsync(http.User.GetUserId()))?.IsPasswordless == true;
            return Results.LocalRedirect(passwordless ? "/perfil?externo=desconectado-sem-senha" : "/perfil?externo=desconectado");
        }).RequireAuthorization().DisableAntiforgery();

        // "Sair de todos os dispositivos": new stamp, this browser signed out as well.
        app.MapPost("/conta/sair-de-todos", async (HttpContext http, IAntiforgery antiforgery, UserAccountService accounts) =>
        {
            if (!await IsValidPostAsync(antiforgery, http))
                return Results.BadRequest();

            await accounts.EndAllSessionsAsync(http.User.GetUserId());
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.LocalRedirect("/login?externo=sessoes-encerradas");
        }).RequireAuthorization().DisableAntiforgery();

        // Where the provider's answer lands, after its own handler has checked state and
        // correlation. The decision — sign in, link, or refuse — is made here and only here.
        app.MapGet("/entrar/concluir", async (HttpContext http, ExternalProviders providers,
            ExternalLoginService logins, TimeProvider clock) =>
        {
            var result = await http.AuthenticateAsync(Scheme);
            await http.SignOutAsync(Scheme);

            if (!result.Succeeded || result.Properties is null)
                return Results.LocalRedirect("/login?externo=falhou");

            var items = result.Properties.Items;
            var provider = providers.ByScheme(Item(items, ProviderKey));
            var identity = provider is null ? null : ExternalIdentity.From(provider.Scheme, result.Principal!);
            if (provider is null || identity is null)
                return Results.LocalRedirect("/login?externo=falhou");

            if (Item(items, ModeKey) == "link")
            {
                // The session that started the link must be the one finishing it.
                var current = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                var expected = Item(items, UserKey);
                if (!current.Succeeded || current.Principal!.GetUserId().ToString(System.Globalization.CultureInfo.InvariantCulture) != expected)
                    return Results.LocalRedirect("/login");

                var outcome = await logins.LinkAsync(current.Principal!.GetUserId(), identity);
                return Results.LocalRedirect($"/perfil?externo={Code(outcome)}&provedor={provider.Slug}");
            }

            var (signIn, user) = await logins.SignInAsync(identity);
            if (signIn != ExternalOutcome.Ok || user is null)
                return Results.LocalRedirect($"/login?externo={Code(signIn)}&provedor={provider.Slug}");

            await SignInAsync(http, user, clock);
            return Results.LocalRedirect(Item(items, ReturnKey) ?? "/");
        }).AllowAnonymous();
    }

    /// <summary>
    /// The one way a session starts, for passwords and providers alike: persistent (it
    /// survives closing the window and rebooting) and fixed at seven days from now — the
    /// cookie is checked locally on every request, so the week needs no internet at all.
    /// </summary>
    public static Task SignInAsync(HttpContext http, Domain.Entities.User user, TimeProvider clock) =>
        http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            UserAccountService.CreatePrincipal(user, CookieAuthenticationDefaults.AuthenticationScheme),
            new AuthenticationProperties
            {
                IsPersistent = true,
                IssuedUtc = clock.GetUtcNow(),
                ExpiresUtc = clock.GetUtcNow() + SessionLength,
                AllowRefresh = false
            });

    /// <summary>A missing or forged antiforgery token is the client's fault: 400, not a 500.</summary>
    private static async Task<bool> IsValidPostAsync(IAntiforgery antiforgery, HttpContext http)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(http);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    /// <summary>A new cookie for the signed-in user, with their current stamp and the same expiry as before.</summary>
    private static async Task ReissueAsync(HttpContext http, UserAccountService accounts, TimeProvider clock)
    {
        var current = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var user = await accounts.GetByIdAsync(http.User.GetUserId());
        if (user is null)
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        var expires = current.Properties?.ExpiresUtc ?? clock.GetUtcNow() + SessionLength;
        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            UserAccountService.CreatePrincipal(user, CookieAuthenticationDefaults.AuthenticationScheme),
            new AuthenticationProperties
            {
                IsPersistent = true,
                IssuedUtc = current.Properties?.IssuedUtc ?? clock.GetUtcNow(),
                ExpiresUtc = expires,
                AllowRefresh = false
            });
    }

    public static string Code(ExternalOutcome outcome) => outcome switch
    {
        ExternalOutcome.Ok => "conectado",
        ExternalOutcome.NotVerified => "nao-verificado",
        ExternalOutcome.NotLinked => "nao-conectado",
        ExternalOutcome.AlreadyLinkedHere => "ja-conectado",
        ExternalOutcome.LinkedElsewhere => "outro-usuario",
        ExternalOutcome.ProviderTaken => "ja-tem",
        ExternalOutcome.EmailInUse => "email-em-uso",
        _ => "falhou"
    };

    /// <summary>The words for a code that came back in the query string — never the query text itself.</summary>
    public static string? MessageFor(string? code, string? providerSlug, ExternalProviders providers)
    {
        var label = providers.BySlug(providerSlug)?.Label ?? "provedor";
        return code switch
        {
            "conectado" => ExternalLoginService.Message(ExternalOutcome.Ok, label),
            "nao-verificado" => ExternalLoginService.Message(ExternalOutcome.NotVerified, label),
            "nao-conectado" => ExternalLoginService.Message(ExternalOutcome.NotLinked, label),
            "ja-conectado" => ExternalLoginService.Message(ExternalOutcome.AlreadyLinkedHere, label),
            "outro-usuario" => ExternalLoginService.Message(ExternalOutcome.LinkedElsewhere, label),
            "ja-tem" => ExternalLoginService.Message(ExternalOutcome.ProviderTaken, label),
            "email-em-uso" => ExternalLoginService.Message(ExternalOutcome.EmailInUse, label),
            "desconectado" => "Conta desconectada. O login com e-mail e senha continua funcionando.",
            "desconectado-sem-senha" => "Conta desconectada.",
            "ultimo-acesso" => ExternalLoginService.LastWayInMessage(label, "<seu e-mail>"),
            "cancelado" => "Login cancelado.",
            "ate-logo" => "See you, space cowboy…",
            "sessoes-encerradas" => "Todas as sessões foram encerradas, inclusive esta. Entre de novo.",
            "falhou" => "Não foi possível concluir o login externo. Tente de novo ou use e-mail e senha.",
            _ => null
        };
    }

    private static string? Item(IDictionary<string, string?> items, string key) =>
        items.TryGetValue(key, out var value) ? value : null;

    // Only paths inside this app.
    public static string SafeReturnUrl(string? returnUrl)
        => returnUrl is { Length: > 0 }
           && returnUrl[0] == '/'
           // "//host" and "/\host" are both read by browsers as another site.
           && !(returnUrl.Length > 1 && (returnUrl[1] == '/' || returnUrl[1] == '\\'))
           && !returnUrl.Any(char.IsControl)
            ? returnUrl
            : "/";
}
