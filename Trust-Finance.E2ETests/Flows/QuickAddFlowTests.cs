using Microsoft.Playwright;
using TrustFinance.E2ETests.Infrastructure;

namespace TrustFinance.E2ETests.Flows;

/// <summary>
/// The form the app is opened for: an amount typed the Brazilian way, one click, and the
/// dashboard shows it — without a category or an account ever being set up by hand.
/// </summary>
[Collection(QuickAddCollection.Name)]
public class QuickAddFlowTests(BrowserFixture fixture)
{
    private async Task<IPage> OpenAsync(string path)
    {
        var page = await fixture.NewPageAsync(1280);
        await page.GotoAsync(fixture.App.BaseUrl + path);
        await page.WaitForFunctionAsync("() => document.documentElement.dataset.interactive === 'true'");
        return page;
    }

    [Fact]
    public async Task An_Income_Typed_With_Comma_Should_Land_On_The_Dashboard()
    {
        var page = await OpenAsync("/");

        await page.GetByRole(AriaRole.Button, new() { Name = "Recebimento", Exact = true }).ClickAsync();
        await page.GetByLabel("Valor", new() { Exact = true }).FillAsync("1.234,56");
        await page.GetByLabel("Descrição").FillAsync("Freela landing page");
        await page.GetByRole(AriaRole.Button, new() { Name = "Adicionar recebimento" }).ClickAsync();

        await Assertions.Expect(page.GetByText("Recebimento de R$ 1.234,56 salvo."))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });
        await Assertions.Expect(page.Locator("td", new() { HasText = "Freela landing page" }).First)
            .ToBeVisibleAsync(new() { Timeout = 10_000 });
        await Assertions.Expect(page.GetByLabel("Valor", new() { Exact = true })).ToHaveValueAsync("");
    }

    [Fact]
    public async Task A_Double_Click_Should_Save_Once()
    {
        var page = await OpenAsync("/");

        await page.GetByLabel("Valor", new() { Exact = true }).FillAsync("7,77");
        await page.GetByLabel("Descrição").FillAsync("Café duplo clique");
        await page.GetByRole(AriaRole.Button, new() { Name = "Adicionar gasto" }).DblClickAsync();

        await Assertions.Expect(page.GetByText("Gasto de R$ 7,77 salvo."))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });

        var ledger = await OpenAsync("/lancamentos");
        await Assertions.Expect(ledger.Locator("tbody tr", new() { HasText = "Café duplo clique" }))
            .ToHaveCountAsync(1, new() { Timeout = 10_000 });
    }

    [Fact]
    public async Task An_Amount_That_Is_Not_A_Number_Should_Be_Explained()
    {
        var page = await OpenAsync("/");

        await page.GetByLabel("Valor", new() { Exact = true }).FillAsync("doze");
        await page.GetByRole(AriaRole.Button, new() { Name = "Adicionar gasto" }).ClickAsync();

        await Assertions.Expect(page.GetByText("Informe um valor, por exemplo 12,50"))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });
    }
}
