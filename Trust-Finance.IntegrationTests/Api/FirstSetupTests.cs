using System.Net;
using TrustFinance.IntegrationTests.Infrastructure;

namespace TrustFinance.IntegrationTests.Api;

/// <summary>
/// A fresh install is never a dead end: while nobody can sign in, the login offers to create
/// the first account; once it exists, sign-up closes by itself.
/// </summary>
public class FirstSetupTests
{
    private static FormUrlEncodedContent RegisterForm(string token, string email) => new(
    [
        new("_handler", "register"),
        new("__RequestVerificationToken", token),
        new("Form.Name", "Spike Spiegel"),
        new("Form.Email", email),
        new("Form.Password", "senhasegura1")
    ]);

    [Fact]
    public async Task First_setup_opens_sign_up_even_with_the_passwordless_demo_account()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false };
        await app.SeedPasswordlessUserAsync("local@trustfinance.app");
        var client = app.CreatePlainClient();

        var login = Html.Text(await client.GetStringAsync("/login"));
        login.Should().Contain("Criar sua conta de cowboy");
        login.Should().NotContain("Esqueceu a senha?");

        var form = await client.GetAsync("/registrar");
        form.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = Html.AntiforgeryToken(await form.Content.ReadAsStringAsync())!;

        var created = await client.PostAsync("/registrar", RegisterForm(token, "spike@example.com"));
        created.StatusCode.Should().Be(HttpStatusCode.Redirect);
        created.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith("tf.auth="));
    }

    [Fact]
    public async Task After_the_first_account_sign_up_closes_by_itself()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false };
        var client = app.CreatePlainClient();

        // A second tab that loaded the form during first setup…
        var token = Html.AntiforgeryToken(await client.GetStringAsync("/registrar"))!;
        (await client.PostAsync("/registrar", RegisterForm(token, "spike@example.com"))).StatusCode.Should().Be(HttpStatusCode.Redirect);

        // …now finds it closed: no page, no post, no link — and the password hint instead.
        using var stranger = app.CreatePlainClient();
        (await stranger.GetAsync("/registrar")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.PostAsync("/registrar", RegisterForm(token, "vicious@example.com"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var login = Html.Text(await stranger.GetStringAsync("/login"));
        login.Should().NotContain("Criar sua conta de cowboy");
        login.Should().Contain("Esqueceu a senha? No terminal: bebop-admin senha seu@email");
    }

    [Fact]
    public async Task A_wrong_password_still_gets_the_generic_message()
    {
        await using var app = new TrustFinanceApp { BypassAuth = false };
        await app.SeedUserAsync("spike@example.com");
        var client = app.CreatePlainClient();

        async Task<string> TryAsync(string email)
        {
            var token = Html.AntiforgeryToken(await client.GetStringAsync("/login"))!;
            var response = await client.PostAsync("/login", new FormUrlEncodedContent(
            [
                new("_handler", "login"),
                new("__RequestVerificationToken", token),
                new("Form.Email", email),
                new("Form.Password", "errada-errada")
            ]));
            return Html.Text(await response.Content.ReadAsStringAsync());
        }

        (await TryAsync("spike@example.com")).Should().Contain("E-mail ou senha inválidos");
        (await TryAsync("ninguem@example.com")).Should().Contain("E-mail ou senha inválidos");
    }
}
