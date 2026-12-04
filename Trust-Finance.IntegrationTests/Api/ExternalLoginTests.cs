using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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
