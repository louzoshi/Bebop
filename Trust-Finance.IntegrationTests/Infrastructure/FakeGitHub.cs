using System.Net;
using System.Text;
using System.Text.Json;

namespace TrustFinance.IntegrationTests.Infrastructure;

/// <summary>
/// Stands in for github.com and api.github.com on the OAuth handler's backchannel, so the
/// whole round trip — challenge, callback, token exchange, profile, emails — runs through
/// the real handler. Only the network is faked; what it answers is set per test.
/// </summary>
public sealed class FakeGitHub : HttpMessageHandler
{
    public long Id { get; set; } = 4242;
    public string Login { get; set; } = "spike";
    public string Email { get; set; } = "spike@bebop.dev";
    public bool EmailVerified { get; set; } = true;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        object body = request.RequestUri!.AbsolutePath switch
        {
            "/login/oauth/access_token" => new { access_token = "fake-token", token_type = "bearer", scope = "user:email" },
            "/user" => new { id = Id, login = Login, name = "Spike Spiegel", email = (string?)null },
            "/user/emails" => new[] { new { email = Email, primary = true, verified = EmailVerified } },
            _ => null!
        };

        if (body is null)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        });
    }
}
