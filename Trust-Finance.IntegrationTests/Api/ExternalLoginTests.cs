using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrustFinance.App.Services;
using TrustFinance.IntegrationTests.Infrastructure;

namespace TrustFinance.IntegrationTests.Api;

/// <summary>
/// Google and GitHub sign-in at the HTTP edge: buttons only for configured providers, a
/// real redirect to the provider, and the fixed seven-day session.
/// </summary>
public class ExternalLoginTests
{
    private static TrustFinanceApp WithProviders() => new()
    {
        BypassAuth = false,
        Settings = new()
        {
            ["Auth:Google:ClientId"] = "test-google-id.apps.googleusercontent.com",
            ["Auth:Google:ClientSecret"] = "test-google-secret",
            ["Auth:GitHub:ClientId"] = "test-github-id",
            ["Auth:GitHub:ClientSecret"] = "test-github-secret"
        }
    };

    private static TrustFinanceApp WithGitHub(FakeGitHub github, string? allowedLogins) => new()
    {
        BypassAuth = false,
        GitHub = github,
        Settings = allowedLogins is null
            ? new() { ["Auth:GitHub:ClientId"] = "test-github-id", ["Auth:GitHub:ClientSecret"] = "test-github-secret" }
            : new()
            {
                ["Auth:GitHub:ClientId"] = "test-github-id",
                ["Auth:GitHub:ClientSecret"] = "test-github-secret",
                ["Auth:GitHub:AllowedLogins"] = allowedLogins
            }
    };

    /// <summary>
    /// "Continuar com GitHub" end to end: the button's post, GitHub sending the browser back
    /// to /signin-github with a code, and the app's own /entrar/concluir. Returns where that
    /// last step redirected and the session cookie it set, if any.
    /// </summary>
    private static async Task<(string Location, string? Session)> ContinueWithGitHubAsync(TrustFinanceApp app, HttpClient? browser = null)
    {
        var client = browser ?? Browser(app);
        var token = Html.AntiforgeryToken(await client.GetStringAsync("/login"))!;

        var challenge = await client.PostAsync("/entrar/github", new FormUrlEncodedContent(
            [new("__RequestVerificationToken", token)]));
        challenge.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var state = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();

        var callback = await client.GetAsync($"/signin-github?code=fake-code&state={Uri.EscapeDataString(state)}");
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        callback.Headers.Location!.OriginalString.Should().EndWith("/entrar/concluir");

        var done = await client.GetAsync("/entrar/concluir");
        done.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var session = (done.Headers.TryGetValues("Set-Cookie", out var set) ? set : [])
            .FirstOrDefault(c => c.StartsWith("tf.auth=") && !c.Contains("expires=Thu, 01 Jan 1970"));
        return (done.Headers.Location!.OriginalString, session);
    }

    // https so the handler's Secure correlation cookie travels back, as it does in a browser on
    // localhost. Keeps cookies, so after the round trip it is signed in.
    private static HttpClient Browser(TrustFinanceApp app) =>
        app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    [Fact]
    public async Task A_Passwordless_Account_Should_Not_Be_Offered_To_Lock_Itself_Out()
    {
        await using var app = WithGitHub(new FakeGitHub(), "spike");
        var browser = Browser(app);
        await ContinueWithGitHubAsync(app, browser);

        var html = await browser.GetStringAsync("/perfil");
        var text = Html.Text(html);

        text.Should().Contain("Única forma de entrar").And.NotContain("Desconectar");
        html.Should().NotContain("conta/desconectar/github");
        text.Should().Contain("bebop-admin senha spike@bebop.dev");
        text.Should().NotContain("Alterar senha").And.NotContain("A senha continua valendo");

        // A hand-made post is refused too, and the link stays.
        var token = Html.AntiforgeryToken(html)!;
        var response = await browser.PostAsync("/conta/desconectar/github", new FormUrlEncodedContent(
            [new("__RequestVerificationToken", token)]));
        response.Headers.Location!.OriginalString.Should().Be("/perfil?externo=ultimo-acesso&provedor=github");

        var user = (await UsersAsync(app)).Single();
        (await LinksAsync(app, user.Id)).Should().ContainSingle();
        var refused = Html.Text(await browser.GetStringAsync(response.Headers.Location.OriginalString));
        refused.Should().Contain("Esta conta entra só pelo GitHub. Para desconectar, defina antes uma senha no terminal: bebop-admin senha spike@bebop.dev");
        refused.Should().NotContain("continua funcionando");
    }

    [Fact]
    public async Task With_An_Allow_List_The_Google_Hint_Should_Stay()
    {
        await using var app = new TrustFinanceApp
        {
            BypassAuth = false,
            Settings = new()
            {
                ["Auth:Google:ClientId"] = "test-google-id.apps.googleusercontent.com",
                ["Auth:Google:ClientSecret"] = "test-google-secret",
                ["Auth:GitHub:ClientId"] = "test-github-id",
                ["Auth:GitHub:ClientSecret"] = "test-github-secret",
                ["Auth:GitHub:AllowedLogins"] = "@spike"
            }
        };

        var text = Html.Text(await app.CreatePlainClient().GetStringAsync("/login"));

        text.Should().Contain("Google: só contas já conectadas em Meu perfil.")
            .And.Contain("GitHub: entra direto quem foi liberado nesta instalação.");
    }

    [Fact]
    public async Task Without_An_Allow_List_The_Hint_Should_Be_The_Old_One()
    {
        await using var app = WithProviders();

        Html.Text(await app.CreatePlainClient().GetStringAsync("/login"))
            .Should().Contain("Funciona só com contas já conectadas em Meu perfil.");
    }

    private static async Task<List<TrustFinance.Domain.Entities.User>> UsersAsync(TrustFinanceApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UserAccountService>().GetAllAsync();
    }

    private static async Task<List<TrustFinance.Domain.Entities.ExternalLogin>> LinksAsync(TrustFinanceApp app, int userId)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ExternalLoginService>().GetForUserAsync(userId);
    }

    [Fact]
    public async Task An_Allowed_GitHub_Login_Should_Create_The_User_And_Sign_In()
    {
        await using var app = WithGitHub(new FakeGitHub { Login = "Spike" }, "spike, faye");

        var (location, session) = await ContinueWithGitHubAsync(app);

        location.Should().Be("/");
        session.Should().NotBeNull("signed in straight away");
        var expires = DateTimeOffset.Parse(session!.Split(';').Select(p => p.Trim())
            .Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..]);
        expires.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(7), TimeSpan.FromMinutes(2), "the same week as any sign-in");

        var user = (await UsersAsync(app)).Should().ContainSingle().Subject;
        user.Name.Should().Be("Spike");
        user.Email.Should().Be("spike@bebop.dev");
        user.IsPasswordless.Should().BeTrue();
        (await LinksAsync(app, user.Id)).Should().ContainSingle().Which.ProviderKey.Should().Be("4242");

        // The cookie really opens the app.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Cookie", session.Split(';')[0]);
        (await app.CreatePlainClient().SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_Second_GitHub_Sign_In_Should_Reuse_The_Same_User()
    {
        var github = new FakeGitHub();
        await using var app = WithGitHub(github, "spike");

        await ContinueWithGitHubAsync(app);
        github.Login = "spike-renamed"; // off the list now, but the link is by numeric id
        var (location, session) = await ContinueWithGitHubAsync(app);

        location.Should().Be("/");
        session.Should().NotBeNull();
        var user = (await UsersAsync(app)).Should().ContainSingle("no duplicate on the second sign-in").Subject;
        (await LinksAsync(app, user.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_GitHub_Login_Off_The_List_Should_Be_Refused()
    {
        await using var app = WithGitHub(new FakeGitHub { Login = "vicious" }, "spike");

        var (location, session) = await ContinueWithGitHubAsync(app);

        location.Should().Be("/login?externo=nao-conectado&provedor=github");
        session.Should().BeNull();
        (await UsersAsync(app)).Should().BeEmpty();
    }

    [Fact]
    public async Task An_Unverified_GitHub_Email_Should_Be_Refused()
    {
        await using var app = WithGitHub(new FakeGitHub { EmailVerified = false }, "spike");

        var (location, session) = await ContinueWithGitHubAsync(app);

        location.Should().Be("/login?externo=nao-verificado&provedor=github");
        session.Should().BeNull();
        (await UsersAsync(app)).Should().BeEmpty();
    }

    [Fact]
    public async Task An_Email_That_Already_Has_A_User_Should_Be_Refused_Not_Merged()
    {
        await using var app = WithGitHub(new FakeGitHub { Email = "Cowboy@Bebop.dev" }, "spike");
        await app.SeedUserAsync("cowboy@bebop.dev");

        var (location, session) = await ContinueWithGitHubAsync(app);

        location.Should().Be("/login?externo=email-em-uso&provedor=github");
        session.Should().BeNull();
        var existing = (await UsersAsync(app)).Should().ContainSingle().Subject;
        (await LinksAsync(app, existing.Id)).Should().BeEmpty();

        var html = Html.Text(await app.CreatePlainClient().GetStringAsync(location));
        html.Should().Contain("Já existe um usuário com o e-mail desta conta do GitHub");
    }

    [Fact]
    public async Task Without_An_Allow_List_An_Unlinked_GitHub_Login_Should_Be_Refused_As_Before()
    {
        await using var app = WithGitHub(new FakeGitHub(), allowedLogins: null);

        var (location, session) = await ContinueWithGitHubAsync(app);

        location.Should().Be("/login?externo=nao-conectado&provedor=github");
        session.Should().BeNull();
        (await UsersAsync(app)).Should().BeEmpty();
        Html.Text(await app.CreatePlainClient().GetStringAsync(location))
            .Should().Contain("Esta conta do GitHub não está conectada a nenhum usuário");
    }

    [Fact]
    public async Task The_Provider_Buttons_Should_Sit_Inside_The_Login_Card()
    {
        await using var app = WithProviders();

        var html = await app.CreatePlainClient().GetStringAsync("/login");

        // One card holds the password form and, after "Embarcar", the provider buttons.
        System.Text.RegularExpressions.Regex.Matches(html, "class=\"auth-card[\" ]").Should().ContainSingle(
            "the provider buttons are not a second card beside the first");
        var card = html.IndexOf("class=\"auth-card\"", StringComparison.Ordinal);
        var embark = html.IndexOf(">Embarcar</button>", StringComparison.Ordinal);
        var github = html.IndexOf("Continuar com GitHub", StringComparison.Ordinal);
        card.Should().BeLessThan(embark);
        embark.Should().BeLessThan(github);
    }

    [Fact]
    public async Task Without_Keys_No_Provider_Button_Should_Show()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false };

        var html = Html.Text(await app.CreatePlainClient().GetStringAsync("/login"));

        html.Should().NotContain("Continuar com Google").And.NotContain("Continuar com GitHub");
    }

    [Fact]
    public async Task With_Only_One_Key_That_Provider_Should_Stay_Off()
    {
        await using var app = new TrustFinanceApp
        {
            BypassAuth = false,
            Settings = new() { ["Auth:Google:ClientId"] = "only-the-id" }
        };

        Html.Text(await app.CreatePlainClient().GetStringAsync("/login")).Should().NotContain("Continuar com Google");
    }

    [Fact]
    public async Task With_Keys_Both_Buttons_Should_Show()
    {
        await using var app = WithProviders();

        var html = Html.Text(await app.CreatePlainClient().GetStringAsync("/login"));

        html.Should().Contain("Continuar com Google").And.Contain("Continuar com GitHub");
    }

    [Theory]
    [InlineData("google", "accounts.google.com", "/signin-google")]
    [InlineData("github", "github.com", "/signin-github")]
    public async Task Continuing_Should_Redirect_To_The_Provider(string slug, string host, string callback)
    {
        await using var app = WithProviders();
        var client = app.CreatePlainClient();
        var token = Html.AntiforgeryToken(await client.GetStringAsync("/login"))!;

        var response = await client.PostAsync($"/entrar/{slug}", new FormUrlEncodedContent(
            [new("__RequestVerificationToken", token)]));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = response.Headers.Location!;
        location.Host.Should().Be(host);
        Uri.UnescapeDataString(location.Query).Should().Contain(callback);
    }

    [Fact]
    public async Task Continuing_Without_An_Antiforgery_Token_Should_Be_Refused()
    {
        await using var app = WithProviders();

        var response = await app.CreatePlainClient().PostAsync("/entrar/google", new FormUrlEncodedContent([]));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Linking_Should_Require_A_Session()
    {
        await using var app = WithProviders();

        var response = await app.CreatePlainClient().PostAsync("/conta/conectar/google", new FormUrlEncodedContent([]));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Contain("/login");
    }

    [Fact]
    public async Task Arriving_At_The_Callback_Without_A_Provider_Answer_Should_Go_Back_To_Login()
    {
        await using var app = WithProviders();

        var response = await app.CreatePlainClient().GetAsync("/entrar/concluir");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Be("/login?externo=falhou");
    }

    [Fact]
    public async Task An_Unlinked_Identity_Should_Be_Explained_On_The_Login_Screen()
    {
        await using var app = WithProviders();

        var html = Html.Text(await app.CreatePlainClient().GetStringAsync("/login?externo=nao-conectado&provedor=google"));

        html.Should().Contain("Esta conta do Google não está conectada a nenhum usuário");
    }

    [Fact]
    public async Task Unknown_Codes_In_The_Query_Should_Show_Nothing()
    {
        await using var app = WithProviders();

        var html = Html.Text(await app.CreatePlainClient().GetStringAsync("/login?externo=<b>clique-aqui</b>"));

        html.Should().NotContain("clique-aqui");
    }

    [Fact]
    public async Task The_Session_Should_Last_Seven_Fixed_Days()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false, AllowRegistration = true };
        var client = app.CreatePlainClient();
        var token = Html.AntiforgeryToken(await client.GetStringAsync("/registrar"))!;

        var before = DateTimeOffset.UtcNow;
        var response = await client.PostAsync("/registrar", new FormUrlEncodedContent(
        [
            new("_handler", "register"),
            new("__RequestVerificationToken", token),
            new("Form.Name", "Ada Lovelace"),
            new("Form.Email", "ada@example.com"),
            new("Form.Password", "senhasegura1")
        ]));

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("tf.auth="));
        var expires = DateTimeOffset.Parse(cookie.Split(';').Select(p => p.Trim())
            .Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..]);

        expires.Should().BeCloseTo(before.AddDays(7), TimeSpan.FromMinutes(2), "persistent, a week from sign-in");

        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        options.SlidingExpiration.Should().BeFalse("using the app must never push the week out");
        options.ExpireTimeSpan.Should().Be(TimeSpan.FromDays(7));
    }

    [Fact]
    public async Task Using_The_App_Should_Not_Reissue_The_Cookie()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false, AllowRegistration = true };
        var client = app.CreatePlainClient();
        var token = Html.AntiforgeryToken(await client.GetStringAsync("/registrar"))!;
        var signIn = await client.PostAsync("/registrar", new FormUrlEncodedContent(
        [
            new("_handler", "register"),
            new("__RequestVerificationToken", token),
            new("Form.Name", "Ada Lovelace"),
            new("Form.Email", "ada@example.com"),
            new("Form.Password", "senhasegura1")
        ]));
        var cookie = signIn.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("tf.auth=")).Split(';')[0];

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Cookie", cookie);
        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (response.Headers.TryGetValues("Set-Cookie", out var set) ? set : [])
            .Should().NotContain(c => c.StartsWith("tf.auth="));
    }
}
