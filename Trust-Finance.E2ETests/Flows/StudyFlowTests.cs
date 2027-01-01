using Microsoft.Playwright;
using TrustFinance.E2ETests.Infrastructure;

namespace TrustFinance.E2ETests.Flows;

/// <summary>A course from the first lesson to finished, and back on the dashboard meanwhile.</summary>
[Collection(QuickAddCollection.Name)]
public class StudyFlowTests(BrowserFixture fixture)
{
    [Fact]
    public async Task A_Course_Should_Go_From_Created_To_Finished()
    {
        var page = await fixture.NewPageAsync(1280);
        await page.GotoAsync(fixture.App.BaseUrl + "/estudos");
        await page.WaitForFunctionAsync("() => document.documentElement.dataset.interactive === 'true'");

        await page.GetByRole(AriaRole.Button, new() { Name = "Novo estudo" }).ClickAsync();
        await page.GetByLabel("Nome").FillAsync("SQL do zero");
        await page.GetByLabel("Medir em").SelectOptionAsync("Lessons");
        await page.GetByLabel("Total de aulas").FillAsync("40");
        await page.GetByLabel("Prazo").FillAsync(DateTime.Now.AddDays(13).ToString("yyyy-MM-dd"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Criar" }).ClickAsync();

        var course = page.Locator("article.study", new() { HasText = "SQL do zero" });
        await Assertions.Expect(course).ToContainTextAsync("Faltam 40 aulas · 20 aulas por semana", new() { Timeout = 10_000 });

        await course.GetByRole(AriaRole.Button, new() { Name = "Registrar avanço" }).ClickAsync();
        await course.GetByLabel("Aulas até agora").FillAsync("10");
        await course.GetByRole(AriaRole.Button, new() { Name = "Salvar progresso" }).ClickAsync();
        await Assertions.Expect(course).ToContainTextAsync("10 de 40 aulas", new() { Timeout = 10_000 });

        // The dashboard shows it too, once there is a first entry to leave the empty state.
        var home = await fixture.NewPageAsync(1280);
        await home.GotoAsync(fixture.App.BaseUrl + "/");
        await home.WaitForFunctionAsync("() => document.documentElement.dataset.interactive === 'true'");
        await home.GetByLabel("Valor", new() { Exact = true }).FillAsync("5,00");
        await home.GetByLabel("Descrição").FillAsync("Caderno");
        await home.GetByRole(AriaRole.Button, new() { Name = "Adicionar gasto" }).ClickAsync();
        await Assertions.Expect(home.Locator(".progress-row", new() { HasText = "SQL do zero" }))
            .ToContainTextAsync("25%", new() { Timeout = 10_000 });

        await course.GetByRole(AriaRole.Button, new() { Name = "Registrar avanço" }).ClickAsync();
        await course.GetByRole(AriaRole.Button, new() { Name = "Concluí" }).ClickAsync();
        await Assertions.Expect(course).ToContainTextAsync($"Concluído em {DateTime.Now:dd/MM/yyyy}", new() { Timeout = 10_000 });
    }
}
