using TrustFinance.IntegrationTests.Infrastructure;

namespace TrustFinance.IntegrationTests.Api;

public class DataFolderBannerTests
{
    [Fact]
    public async Task A_data_folder_notice_is_shown_on_every_page()
    {
        await using var app = new TrustFinanceApp { DataFolderNotice = "Há um banco antigo em /x/TrustFinance que o Bebop não está usando." };
        await app.InitializeAsync();

        var html = await app.CreateClient().GetStringAsync("/");

        html.Should().Contain("data-folder-banner").And.Contain("/x/TrustFinance");
    }

    [Fact]
    public async Task No_banner_when_the_data_folder_is_fine()
    {
        await using var app = new TrustFinanceApp();
        await app.InitializeAsync();

        var html = await app.CreateClient().GetStringAsync("/");

        html.Should().NotContain("data-folder-banner");
    }
}
