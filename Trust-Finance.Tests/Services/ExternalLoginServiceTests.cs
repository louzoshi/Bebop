using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TrustFinance.App.Services;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class ExternalLoginServiceTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly ExternalLoginService _service;

    public ExternalLoginServiceTests() => _service = Service(ExternalSignUpPolicy.None);

    private ExternalLoginService Service(ExternalSignUpPolicy policy) =>
        new(_db, new FixedClock(new DateOnly(2026, 12, 3)), policy);

    private static ExternalSignUpPolicy Allowing(params string[] logins) => new(logins);

    private static ExternalIdentity GitHub(string login = "spike", string key = "4242", bool verified = true,
        string? email = "spike@bebop.dev") =>
        new("GitHub", key, email, verified, login, login);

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

    [Fact]
    public async Task An_Allowed_GitHub_Login_Should_Open_A_Passwordless_Account_Of_Its_Own()
    {
        var service = Service(Allowing("Spike"));

        var (outcome, user) = await service.SignInAsync(GitHub(login: "spike"));

        outcome.Should().Be(ExternalOutcome.Ok);
        user!.Id.Should().NotBe(_db.Ada).And.NotBe(_db.Bob);
        user.Name.Should().Be("spike");
        user.Email.Should().Be("spike@bebop.dev");
        user.IsPasswordless.Should().BeTrue("it signs in through GitHub, not with a password");

        var link = (await service.GetForUserAsync(user.Id)).Should().ContainSingle().Subject;
        link.Provider.Should().Be("GitHub");
        link.ProviderKey.Should().Be("4242", "linked by GitHub's numeric id, which survives a rename");
    }

    [Fact]
    public async Task The_Second_Sign_In_Should_Reuse_The_Account_Even_After_A_Rename()
    {
        var service = Service(Allowing("spike"));
        var (_, first) = await service.SignInAsync(GitHub());

        var (outcome, second) = await service.SignInAsync(GitHub(login: "spike-renamed"));

        outcome.Should().Be(ExternalOutcome.Ok, "an existing link wins over the allow list");
        second!.Id.Should().Be(first!.Id);
        await using var db = _db.CreateDbContext();
        db.Users.Count().Should().Be(3);
        db.ExternalLogins.Count().Should().Be(1);
    }

    [Fact]
    public async Task A_GitHub_Login_Off_The_List_Should_Be_Refused()
    {
        var (outcome, user) = await Service(Allowing("spike")).SignInAsync(GitHub(login: "vicious"));

        outcome.Should().Be(ExternalOutcome.NotLinked);
        user.Should().BeNull();
        await using var db = _db.CreateDbContext();
        db.Users.Count().Should().Be(2);
    }

    [Fact]
    public async Task An_Empty_List_Should_Keep_Refusing_Unlinked_Identities()
    {
        foreach (var policy in new[] { ExternalSignUpPolicy.None, Allowing(" ", ""), ExternalSignUpPolicy.FromConfiguration(Config(null)), ExternalSignUpPolicy.FromConfiguration(Config(" , ")) })
        {
            policy.IsEmpty.Should().BeTrue();
            (await Service(policy).SignInAsync(GitHub())).Outcome.Should().Be(ExternalOutcome.NotLinked);
        }
    }

    [Fact]
    public async Task An_Unverified_GitHub_Email_Should_Not_Open_An_Account()
    {
        var service = Service(Allowing("spike"));

        (await service.SignInAsync(GitHub(verified: false))).Outcome.Should().Be(ExternalOutcome.NotVerified);
        (await service.SignInAsync(GitHub(email: null))).Outcome.Should().Be(ExternalOutcome.NotVerified);

        await using var db = _db.CreateDbContext();
        db.Users.Count().Should().Be(2);
    }

    [Fact]
    public async Task An_Email_Already_In_Use_Should_Be_Refused_Not_Merged()
    {
        var (outcome, user) = await Service(Allowing("spike")).SignInAsync(GitHub(email: "ADA@example.com"));

        outcome.Should().Be(ExternalOutcome.EmailInUse);
        user.Should().BeNull();
        (await _service.GetForUserAsync(_db.Ada)).Should().BeEmpty("nobody walks into Ada's account through an email match");
        await using var db = _db.CreateDbContext();
        db.Users.Count().Should().Be(2);
    }

    [Fact]
    public async Task Google_Should_Never_Open_An_Account()
    {
        var identity = new ExternalIdentity("Google", "g-9", "spike@gmail.com", true, "spike", "spike");

        (await Service(Allowing("spike")).SignInAsync(identity)).Outcome.Should().Be(ExternalOutcome.NotLinked);
    }

    [Fact]
    public void The_Allow_List_Should_Read_Commas_Spaces_And_Any_Case()
    {
        var policy = ExternalSignUpPolicy.FromConfiguration(Config(" Spike, faye ,,JET "));

        policy.AllowsSignUp(GitHub(login: "SPIKE")).Should().BeTrue();
        policy.AllowsSignUp(GitHub(login: "Faye")).Should().BeTrue();
        policy.AllowsSignUp(GitHub(login: "jet")).Should().BeTrue();
        policy.AllowsSignUp(GitHub(login: "ed")).Should().BeFalse();
        policy.AllowsSignUp(GitHub(login: "spik")).Should().BeFalse("no prefix matching");
        policy.AllowsSignUp(new ExternalIdentity("GitHub", "1", "a@b.co", true, "spike", Login: null)).Should().BeFalse();
    }

    [Fact]
    public void The_Username_Should_Come_From_The_GitHub_Login_Claim()
    {
        var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
        [
            new(System.Security.Claims.ClaimTypes.NameIdentifier, "4242"),
            new(System.Security.Claims.ClaimTypes.Name, "Spike Spiegel"),
            new(ExternalIdentity.LoginClaim, "spike")
        ], "test"));

        var identity = ExternalIdentity.From("GitHub", principal)!;

        identity.Key.Should().Be("4242");
        identity.Login.Should().Be("spike");
    }

    [Fact]
    public async Task A_Short_Username_Should_Still_Open_An_Account()
    {
        var (outcome, user) = await Service(Allowing("ed")).SignInAsync(GitHub(login: "ed"));

        outcome.Should().Be(ExternalOutcome.Ok);
        user!.Name.Should().Be("ed (GitHub)");
    }

    [Fact]
    public void The_Allow_List_Should_Accept_A_Leading_At()
    {
        var policy = ExternalSignUpPolicy.FromConfiguration(Config("@Spike, @ faye"));

        policy.IsEmpty.Should().BeFalse();
        policy.AllowsSignUp(GitHub(login: "spike")).Should().BeTrue();
        policy.AllowsSignUp(GitHub(login: "faye")).Should().BeTrue();
        ExternalSignUpPolicy.FromConfiguration(Config("@")).IsEmpty.Should().BeTrue("a lone @ names nobody");
    }

    [Fact]
    public async Task A_Passwordless_Account_Cannot_Disconnect_Its_Only_Way_In()
    {
        var service = Service(Allowing("spike"));
        var (_, user) = await service.SignInAsync(GitHub());

        var result = await service.UnlinkAsync(user!.Id, "GitHub");

        result.Failed.Should().BeTrue();
        result.Messages.Should().ContainSingle().Which.Should().Be(
            "Esta conta entra só pelo GitHub. Para desconectar, defina antes uma senha no terminal: bebop-admin senha spike@bebop.dev");
        (await service.SignInAsync(GitHub())).User!.Id.Should().Be(user.Id, "still linked");
    }

    [Fact]
    public async Task A_Passwordless_Account_With_Another_Provider_May_Disconnect_One()
    {
        var service = Service(Allowing("spike"));
        var (_, user) = await service.SignInAsync(GitHub());
        (await service.LinkAsync(user!.Id, Google(email: "spike@gmail.com"))).Should().Be(ExternalOutcome.Ok);

        (await service.UnlinkAsync(user.Id, "GitHub")).Success.Should().BeTrue();
        (await service.UnlinkAsync(user.Id, "Google")).Failed.Should().BeTrue("Google is now the last way in");
    }

    [Fact]
    public async Task An_Account_With_A_Password_May_Disconnect_Its_Only_Provider()
    {
        await _service.LinkAsync(_db.Ada, Google());

        (await _service.UnlinkAsync(_db.Ada, "Google")).Success.Should().BeTrue();
    }

    [Fact]
    public async Task Sign_up_waits_for_a_concurrent_sign_up_and_then_reuses_its_account()
    {
        // A file, not the fixture's shared in-memory connection: two tabs are two connections,
        // and only then does the second BEGIN IMMEDIATE really wait for the first.
        using var file = new FileDatabase();

        // Another tab finishing the same GitHub sign-in: it holds the write lock.
        await using var other = file.CreateDbContext();
        await using var lockHeld = await other.Database.BeginTransactionAsync();

        // This one finds no link yet and has to wait for the lock before creating anything.
        var signIn = Task.Run(() => new ExternalLoginService(file, new FixedClock(new DateOnly(2026, 12, 3)), Allowing("spike"))
            .SignInAsync(GitHub()));
        (await Task.WhenAny(signIn, Task.Delay(1500))).Should().NotBeSameAs(signIn, "the sign-up must wait for the write lock");

        // Meanwhile the other tab creates the account and links it, then lets go.
        var winner = TrustFinance.Domain.Entities.User.FromExternalSignUp("spike", "spike@bebop.dev");
        other.Users.Add(winner);
        await other.SaveChangesAsync();
        other.ExternalLogins.Add(new TrustFinance.Domain.Entities.ExternalLogin(
            "GitHub", "4242", "spike@bebop.dev", true, winner.Id, DateTimeOffset.UtcNow));
        await other.SaveChangesAsync();
        await lockHeld.CommitAsync();

        var (outcome, user) = await signIn;

        outcome.Should().Be(ExternalOutcome.Ok);
        user!.Id.Should().Be(winner.Id, "the account the other tab created, not a second one");
        await using var db = file.CreateDbContext();
        db.Users.Count().Should().Be(1);
        db.ExternalLogins.Count().Should().Be(1);
    }

    /// <summary>A migrated SQLite file in the temp folder; every context opens its own connection.</summary>
    private sealed class FileDatabase : Microsoft.EntityFrameworkCore.IDbContextFactory<TrustFinance.Data.TrustFinanceDbContext>, IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"tf-race-{Guid.NewGuid():N}.db");
        private readonly Microsoft.EntityFrameworkCore.DbContextOptions<TrustFinance.Data.TrustFinanceDbContext> _options;

        public FileDatabase()
        {
            _options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<TrustFinance.Data.TrustFinanceDbContext>()
                .UseSqlite($"Data Source={_path};Pooling=False")
                .Options;
            using var db = CreateDbContext();
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.Migrate(db.Database);
        }

        public TrustFinance.Data.TrustFinanceDbContext CreateDbContext() => new(_options);

        public void Dispose()
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                if (File.Exists(_path + suffix)) File.Delete(_path + suffix);
        }
    }

    private static Microsoft.Extensions.Configuration.IConfiguration Config(string? allowed) =>
        new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ExternalSignUpPolicy.ConfigKey] = allowed })
            .Build();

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
