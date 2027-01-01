using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using TrustFinance.App;
using TrustFinance.App.Services;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class AdminCliTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly StringWriter _out = new();

    public void Dispose() => _db.Dispose();

    private Task<int> Run(string[] args, params string?[] secrets)
    {
        var queue = new Queue<string?>(secrets);
        return AdminCli.RunAsync(args, _db, _out, _ => queue.Count > 0 ? queue.Dequeue() : null);
    }

    [Fact]
    public async Task Usuarios_Should_List_Every_Email()
    {
        (await Run(["usuarios"])).Should().Be(0);
        _out.ToString().Should().Contain("ada@example.com").And.Contain("bob@example.com");
    }

    [Fact]
    public async Task Criar_Should_Make_A_User_Who_Can_Sign_In()
    {
        (await Run(["criar", "Dono@Example.com", "Dono", "do", "App"], "senha-forte-1", "senha-forte-1")).Should().Be(0);

        var outcome = await new UserAccountService(_db, TimeProvider.System).SignInAsync("dono@example.com", "senha-forte-1");
        outcome.Status.Should().Be(SignInStatus.Success);
        outcome.User!.Name.Should().Be("Dono do App");
    }

    [Theory]
    [InlineData("senha-forte-1", "outra-senha-1")]
    [InlineData("curta", "curta")]
    [InlineData("", "")]
    public async Task Criar_Should_Create_Nothing_On_A_Bad_Password(string first, string second)
    {
        (await Run(["criar", "novo@example.com", "Novo"], first, second)).Should().Be(1);

        await using var db = _db.CreateDbContext();
        (await db.Users.AnyAsync(u => u.Email == "novo@example.com")).Should().BeFalse();
    }

    [Fact]
    public async Task Senha_Should_Reset_Unlock_And_End_Sessions()
    {
        var accounts = new UserAccountService(_db, TimeProvider.System);
        for (var i = 0; i < 6; i++) await accounts.SignInAsync("ada@example.com", "errada");
        string before;
        await using (var db = _db.CreateDbContext())
            before = (await db.Users.SingleAsync(u => u.Id == _db.Ada)).SecurityStamp;

        (await Run(["senha", "ada@example.com"], "nova-senha-123", "nova-senha-123")).Should().Be(0);

        (await accounts.SignInAsync("ada@example.com", "nova-senha-123")).Status.Should().Be(SignInStatus.Success);
        await using var after = _db.CreateDbContext();
        (await after.Users.SingleAsync(u => u.Id == _db.Ada)).SecurityStamp.Should().NotBe(before);
    }

    [Fact]
    public async Task Senha_For_An_Unknown_Email_Should_Fail()
    {
        (await Run(["senha", "ninguem@example.com"], "nova-senha-123", "nova-senha-123")).Should().Be(1);
        _out.ToString().Should().Contain("Nenhum usuário");
    }

    [Theory]
    [InlineData(new[] { "apagar-tudo" }, 2)]
    [InlineData(new[] { "criar", "so-email@example.com" }, 2)]
    [InlineData(new string[0], 0)]
    public async Task Unknown_Commands_Should_Print_Usage(string[] args, int code)
    {
        (await Run(args)).Should().Be(code);
        _out.ToString().Should().Contain("Uso: bebop-admin");
    }
}

public class SecurityStampTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly UserAccountService _accounts;

    public SecurityStampTests() => _accounts = new UserAccountService(_db, TimeProvider.System);

    public void Dispose() => _db.Dispose();

    private async Task<ClaimsPrincipal> SessionFor(int userId)
    {
        var user = (await _accounts.GetByIdAsync(userId))!;
        return UserAccountService.CreatePrincipal(user, CookieAuthenticationDefaults.AuthenticationScheme);
    }

    [Fact]
    public async Task A_Fresh_Session_Is_Current_And_One_Without_A_Stamp_Is_Not()
    {
        (await _accounts.IsSessionCurrentAsync(await SessionFor(_db.Ada))).Should().BeTrue();

        var legacy = UserAccountService.CreatePrincipal(_db.Ada, "Ada", "ada@example.com", "cookie");
        (await _accounts.IsSessionCurrentAsync(legacy)).Should().BeFalse("cookies from before stamps existed end once");
    }

    [Fact]
    public async Task Changing_The_Password_Should_End_Sessions()
    {
        await using (var db = _db.CreateDbContext())
        {
            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<TrustFinance.Domain.Entities.User>();
            var ada = await db.Users.SingleAsync(u => u.Id == _db.Ada);
            ada.SetPasswordHash(hasher.HashPassword(ada, "senha-antiga-1"));
            await db.SaveChangesAsync();
        }
        var session = await SessionFor(_db.Ada);

        (await _accounts.ChangePasswordAsync(_db.Ada, "senha-antiga-1", "senha-nova-12")).Success.Should().BeTrue();

        (await _accounts.IsSessionCurrentAsync(session)).Should().BeFalse();
    }

    [Fact]
    public async Task Ending_All_Sessions_Should_Touch_Only_That_User()
    {
        var ada = await SessionFor(_db.Ada);
        var bob = await SessionFor(_db.Bob);

        await _accounts.EndAllSessionsAsync(_db.Ada);

        (await _accounts.IsSessionCurrentAsync(ada)).Should().BeFalse();
        (await _accounts.IsSessionCurrentAsync(bob)).Should().BeTrue();
    }

    [Fact]
    public async Task Disconnecting_A_Provider_Should_End_Sessions()
    {
        var logins = new ExternalLoginService(_db, TimeProvider.System, ExternalSignUpPolicy.None);
        await logins.LinkAsync(_db.Ada, new ExternalIdentity("Google", "g-1", "ada@gmail.com", true, "Ada"));
        var session = await SessionFor(_db.Ada);

        (await logins.UnlinkAsync(_db.Ada, "Google")).Success.Should().BeTrue();

        (await _accounts.IsSessionCurrentAsync(session)).Should().BeFalse();
    }

    [Fact]
    public async Task A_Session_For_A_Forged_User_Id_Is_Not_Current()
    {
        var ada = await SessionFor(_db.Ada);
        var forged = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, _db.Bob.ToString()),
            ada.FindFirst(UserAccountService.StampClaim)!
        ], "cookie"));

        (await _accounts.IsSessionCurrentAsync(forged)).Should().BeFalse();
    }
}
