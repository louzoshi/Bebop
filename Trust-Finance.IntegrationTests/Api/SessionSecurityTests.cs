using System.Net;
using TrustFinance.IntegrationTests.Infrastructure;

namespace TrustFinance.IntegrationTests.Api;

/// <summary>Sign-up closed by default, and sessions that end when the account says so.</summary>
public class SessionSecurityTests
{
    [Fact]
    public async Task Registration_Should_Be_Closed_Once_A_Real_Account_Exists()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false };
        var client = app.CreatePlainClient();
        await app.SeedUserAsync("spike@example.com");

        (await client.GetAsync("/registrar")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/Registrar/")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsync("/registrar", new FormUrlEncodedContent(
        [
            new("_handler", "register"),
            new("Form.Name", "Mallory"),
            new("Form.Email", "mallory@example.com"),
            new("Form.Password", "senhasegura1")
        ]))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var login = Html.Text(await client.GetStringAsync("/login"));
        login.Should().NotContain("Criar sua conta de cowboy");
    }

    [Fact]
    public async Task Registration_Should_Open_Only_When_Configured()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false, AllowRegistration = true };
        var client = app.CreatePlainClient();

        (await client.GetAsync("/registrar")).StatusCode.Should().Be(HttpStatusCode.OK);
        await app.SeedUserAsync("spike@example.com");

        (await client.GetAsync("/registrar")).StatusCode.Should().Be(HttpStatusCode.OK);
        Html.Text(await client.GetStringAsync("/login")).Should().Contain("Criar sua conta de cowboy");
    }

    private static async Task<(HttpClient Client, string Cookie)> RegisterAsync(TrustFinanceApp app)
    {
        var client = app.CreatePlainClient();
        var token = Html.AntiforgeryToken(await client.GetStringAsync("/registrar"))!;
        var response = await client.PostAsync("/registrar", new FormUrlEncodedContent(
        [
            new("_handler", "register"),
            new("__RequestVerificationToken", token),
            new("Form.Name", "Ada Lovelace"),
            new("Form.Email", "ada@example.com"),
            new("Form.Password", "senhasegura1")
        ]));
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("tf.auth=")).Split(';')[0];
        return (client, cookie);
    }

    private static async Task<HttpStatusCode> GetWithCookieAsync(TrustFinanceApp app, string cookie, string path = "/")
    {
        using var fresh = app.CreatePlainClient(); // no cookie jar of its own: only the cookie given
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", cookie);
        return (await fresh.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task Signing_Out_Everywhere_Should_End_Every_Old_Cookie()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false, AllowRegistration = true };
        var (client, cookie) = await RegisterAsync(app);
        (await GetWithCookieAsync(app, cookie)).Should().Be(HttpStatusCode.OK);

        var token = Html.AntiforgeryToken(await client.GetStringAsync("/perfil"))!;
        var response = await client.PostAsync("/conta/sair-de-todos", new FormUrlEncodedContent(
            [new("__RequestVerificationToken", token)]));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Be("/login?externo=sessoes-encerradas");
        (await GetWithCookieAsync(app, cookie)).Should().Be(HttpStatusCode.Redirect,
            "a copy of the old cookie on another machine must stop working");
    }

    [Fact]
    public async Task Signing_Out_Everywhere_Without_A_Token_Should_Be_A_400()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false, AllowRegistration = true };
        var (client, cookie) = await RegisterAsync(app);

        var response = await client.PostAsync("/conta/sair-de-todos", new FormUrlEncodedContent([]));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetWithCookieAsync(app, cookie)).Should().Be(HttpStatusCode.OK, "nothing was ended");
    }
}
