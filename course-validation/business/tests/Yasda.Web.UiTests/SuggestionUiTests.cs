using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Yasda.Web.UiTests;

public sealed class SuggestionUiTests : UiTest
{
    [UiFact]
    public async Task A_requester_writing_a_subject_is_offered_the_articles_that_may_answer_it()
    {
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();

        await page.GetByLabel("Subject", new() { Exact = true }).FillAsync("I forgot my password");
        await page.GetByLabel("Details", new() { Exact = true }).FocusAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "These articles may answer your question" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Reset your password" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Escalating a network outage" })).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task A_subject_nothing_matches_offers_nothing()
    {
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();

        await page.GetByLabel("Subject", new() { Exact = true }).FillAsync("zzqx unmatched words");
        await page.GetByLabel("Details", new() { Exact = true }).FocusAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "These articles may answer your question" })).ToHaveCountAsync(0);
    }

    [UiFact]
    public async Task An_agent_working_a_ticket_sees_articles_that_may_help_including_internal_ones()
    {
        var requester = await SignIn("requester@yasda.local");
        await MainNav(requester).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();
        await requester.GetByLabel("Subject", new() { Exact = true }).FillAsync("Network outage on the second floor");
        await requester.GetByLabel("Details", new() { Exact = true }).FillAsync("Nobody here can reach anything.");
        await requester.GetByRole(AriaRole.Button, new() { Name = "Send ticket" }).ClickAsync();
        await ConfirmAndClose(requester);
        await Expect(requester.GetByRole(AriaRole.Heading, new() { Name = "Network outage on the second floor" })).ToBeVisibleAsync();
        var address = new Uri(requester.Url).PathAndQuery;

        var agent = await SignIn("agent@yasda.local");
        await agent.GotoAsync(address);

        await Expect(agent.GetByRole(AriaRole.Heading, new() { Name = "Articles that may help" })).ToBeVisibleAsync();
        await Expect(agent.GetByRole(AriaRole.Link, new() { Name = "Escalating a network outage" })).ToBeVisibleAsync();
        await Expect(requester.GetByRole(AriaRole.Heading, new() { Name = "Articles that may help" })).ToHaveCountAsync(0);
    }
}
