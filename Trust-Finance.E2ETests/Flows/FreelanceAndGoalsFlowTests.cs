using Microsoft.Playwright;
using TrustFinance.E2ETests.Infrastructure;

namespace TrustFinance.E2ETests.Flows;

/// <summary>A freelance job from proposal to money in the ledger, and a goal that says what it takes.</summary>
[Collection(QuickAddCollection.Name)]
public class FreelanceAndGoalsFlowTests(BrowserFixture fixture)
{
    private async Task<IPage> OpenAsync(string path)
    {
        var page = await fixture.NewPageAsync(1280);
        await page.GotoAsync(fixture.App.BaseUrl + path);
        await page.WaitForFunctionAsync("() => document.documentElement.dataset.interactive === 'true'");
        return page;
    }

    [Fact]
    public async Task A_Job_Should_Go_From_Proposal_To_An_Income()
    {
        var page = await OpenAsync("/freelas");

        await page.GetByLabel("Cliente").FillAsync("Estúdio Aurora");
        await page.GetByLabel("Projeto").FillAsync("Landing E2E");
        await page.GetByLabel("Valor", new() { Exact = true }).FillAsync("3.200,00");
        await page.GetByRole(AriaRole.Button, new() { Name = "Adicionar", Exact = true }).ClickAsync();

        var row = page.Locator("tbody tr", new() { HasText = "Landing E2E" });
        await Assertions.Expect(row.GetByText("Orçamento")).ToBeVisibleAsync(new() { Timeout = 10_000 });

        await row.GetByRole(AriaRole.Button, new() { Name = "Começar" }).ClickAsync();
        await Assertions.Expect(row.GetByText("Fazendo")).ToBeVisibleAsync(new() { Timeout = 10_000 });
        await row.GetByRole(AriaRole.Button, new() { Name = "Entregar" }).ClickAsync();
        await Assertions.Expect(row.GetByText("Entregue")).ToBeVisibleAsync(new() { Timeout = 10_000 });
        await row.GetByRole(AriaRole.Button, new() { Name = "Recebi" }).ClickAsync();
        var paidOn = DateOnly.FromDateTime(DateTime.Now).AddDays(-2);
        await row.GetByLabel("Data do pagamento").FillAsync(paidOn.ToString("yyyy-MM-dd"));
        await row.GetByRole(AriaRole.Button, new() { Name = "Confirmar" }).ClickAsync();

        await Assertions.Expect(page.GetByText($"Recebimento de R$ 3.200,00 lançado em Freelas em {paidOn:dd/MM/yyyy}."))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });
        await Assertions.Expect(row.GetByText("Pago", new() { Exact = true })).ToBeVisibleAsync();

        var ledger = await OpenAsync("/lancamentos");
        // The ledger opens on this month; two days ago is last month on the 1st and 2nd.
        await ledger.GetByRole(AriaRole.Button, new() { Name = "Tudo", Exact = true }).ClickAsync();
        var income = ledger.Locator("tbody tr", new() { HasText = "Freela: Landing E2E (Estúdio Aurora)" });
        await Assertions.Expect(income).ToHaveCountAsync(1, new() { Timeout = 10_000 });

        // From the ledger the way out is undoing the payment, not orphaning the job.
        ledger.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        await income.GetByRole(AriaRole.Button, new() { Name = "Desfazer pagamento" }).ClickAsync();
        await Assertions.Expect(income).ToHaveCountAsync(0, new() { Timeout = 10_000 });

        var jobs = await OpenAsync("/freelas");
        await Assertions.Expect(jobs.Locator("tbody tr", new() { HasText = "Landing E2E" }).GetByText("Entregue"))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });
    }

    [Fact]
    public async Task A_Goal_Should_Say_How_Much_Per_Month()
    {
        var page = await OpenAsync("/metas");

        await page.GetByRole(AriaRole.Button, new() { Name = "Novo objetivo" }).ClickAsync();
        await page.GetByLabel("Objetivo", new() { Exact = true }).FillAsync("Monitor novo");
        await page.GetByLabel("Quanto").FillAsync("2.400");
        var due = DateOnly.FromDateTime(DateTime.Now).AddMonths(2);
        var lastDay = new DateOnly(due.Year, due.Month, DateTime.DaysInMonth(due.Year, due.Month));
        await page.GetByLabel("Até quando (opcional)").FillAsync(lastDay.ToString("yyyy-MM-dd"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Criar" }).ClickAsync();

        var goal = page.Locator("article.goal", new() { HasText = "Monitor novo" });
        // This month and the next two: three months to save R$ 2.400.
        await Assertions.Expect(goal.GetByText("R$ 800,00/mês por 3 meses", new() { Exact = false }))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });

        await goal.GetByRole(AriaRole.Button, new() { Name = "Guardar dinheiro" }).ClickAsync();
        await goal.GetByLabel("Valor a guardar").FillAsync("400");
        await goal.GetByRole(AriaRole.Button, new() { Name = "Guardar", Exact = true }).ClickAsync();
        await Assertions.Expect(goal.GetByText("R$ 400,00 de R$ 2.400,00")).ToBeVisibleAsync(new() { Timeout = 10_000 });
    }
}
