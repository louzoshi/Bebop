using TrustFinance.App.Services;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class ExternalLoginServiceTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly ExternalLoginService _service;

    public ExternalLoginServiceTests() => _service = new ExternalLoginService(_db, new FixedClock(new DateOnly(2026, 12, 3)));

    public void Dispose() => _db.Dispose();

    private static ExternalIdentity Google(string key = "g-123", bool verified = true, string? email = "ada@gmail.com") =>
        new("Google", key, email, verified, "Ada");

    [Fact]
    public async Task An_Unlinked_Identity_Should_Not_Sign_In_Nor_Create_A_User()
    {
        var (outcome, user) = await _service.SignInAsync(Google());

        outcome.Should().Be(ExternalOutcome.NotLinked);
        user.Should().BeNull();
        await using var db = _db.CreateDbContext();
        db.Users.Count().Should().Be(2, "no account is ever created from an external login");
    }

    [Fact]
    public async Task A_Linked_Identity_Should_Sign_In_As_Its_Owner()
    {
        (await _service.LinkAsync(_db.Ada, Google())).Should().Be(ExternalOutcome.Ok);

        var (outcome, user) = await _service.SignInAsync(Google());

        outcome.Should().Be(ExternalOutcome.Ok);
        user!.Id.Should().Be(_db.Ada);
    }

    [Fact]
    public async Task An_Unverified_Email_Should_Neither_Link_Nor_Sign_In()
    {
        (await _service.LinkAsync(_db.Ada, Google(verified: false))).Should().Be(ExternalOutcome.NotVerified);
        (await _service.LinkAsync(_db.Ada, Google(email: null))).Should().Be(ExternalOutcome.NotVerified);

        await _service.LinkAsync(_db.Ada, Google());
        (await _service.SignInAsync(Google(verified: false))).Outcome.Should().Be(ExternalOutcome.NotVerified,
            "an address that lost its verification stops working");
    }

    [Fact]
    public async Task The_Same_Identity_Cannot_Be_Linked_Twice()
    {
        await _service.LinkAsync(_db.Ada, Google());

        (await _service.LinkAsync(_db.Ada, Google())).Should().Be(ExternalOutcome.AlreadyLinkedHere);
        (await _service.LinkAsync(_db.Bob, Google())).Should().Be(ExternalOutcome.LinkedElsewhere);
        (await _service.SignInAsync(Google())).User!.Id.Should().Be(_db.Ada);
    }

    [Fact]
    public async Task One_Account_Per_Provider()
    {
        await _service.LinkAsync(_db.Ada, Google("g-1"));

        (await _service.LinkAsync(_db.Ada, Google("g-2"))).Should().Be(ExternalOutcome.ProviderTaken);
        (await _service.LinkAsync(_db.Ada, new ExternalIdentity("GitHub", "gh-1", "ada@users.github.com", true, "ada")))
            .Should().Be(ExternalOutcome.Ok, "Google and GitHub side by side is fine");
    }

    [Fact]
    public async Task Unlinking_Should_Stop_The_Sign_In_And_Only_For_Its_Owner()
    {
        await _service.LinkAsync(_db.Ada, Google());

        (await _service.UnlinkAsync(_db.Bob, "Google")).Failed.Should().BeTrue();
        (await _service.SignInAsync(Google())).Outcome.Should().Be(ExternalOutcome.Ok);

        (await _service.UnlinkAsync(_db.Ada, "Google")).Success.Should().BeTrue();
        (await _service.SignInAsync(Google())).Outcome.Should().Be(ExternalOutcome.NotLinked);
        (await _service.GetForUserAsync(_db.Ada)).Should().BeEmpty();
    }

    [Fact]
    public async Task Links_Are_Listed_Only_For_Their_Owner()
    {
        await _service.LinkAsync(_db.Ada, Google());

        (await _service.GetForUserAsync(_db.Ada)).Should().ContainSingle().Which.Email.Should().Be("ada@gmail.com");
        (await _service.GetForUserAsync(_db.Bob)).Should().BeEmpty();
    }

    [Fact]
    public void Claims_Should_Read_Verified_In_Every_Spelling_Google_Uses()
    {
        foreach (var value in new[] { "true", "True", "1" })
        {
            var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [
                new(System.Security.Claims.ClaimTypes.NameIdentifier, "g-1"),
                new(System.Security.Claims.ClaimTypes.Email, "ada@gmail.com"),
                new(ExternalIdentity.EmailVerifiedClaim, value)
            ], "test"));
            ExternalIdentity.From("Google", principal)!.EmailVerified.Should().BeTrue();
        }

        var unverified = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new(System.Security.Claims.ClaimTypes.NameIdentifier, "g-1")], "test"));
        ExternalIdentity.From("Google", unverified)!.EmailVerified.Should().BeFalse();
    }

    [Theory]
    [InlineData("/metas", "/metas")]
    [InlineData("//evil.com", "/")]
    [InlineData("/\\evil.com", "/")]
    [InlineData("https://evil.com", "/")]
    [InlineData(null, "/")]
    public void Return_Urls_Stay_Inside_The_App(string? input, string expected)
    {
        ExternalAuth.SafeReturnUrl(input).Should().Be(expected);
    }
}
