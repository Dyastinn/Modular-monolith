using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Knowledge.Domain;
using Yasda.Shared.BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace Yasda.Modules.Knowledge.Infrastructure;

internal sealed class KnowledgeDatabase(IUserDirectory users, TimeProvider time) : IModuleDatabase
{
    public string Module => "Knowledge";
    public string Schema => KnowledgeDbContext.Schema;

    public async Task MigrateAsync(string ownerConnectionString, CancellationToken ct)
    {
        await using var db = Open(ownerConnectionString);
        await db.Database.MigrateAsync(ct);
    }

    // Three articles to click through, built through the domain like real ones: so each one is written by a different person
    // than the one who publishes it. Identity seeds first (registration order), so its sample people exist; their ids come
    // through its contract.
    public async Task SeedDevelopmentDataAsync(string ownerConnectionString, CancellationToken ct)
    {
        await using var db = Open(ownerConnectionString);
        if (await db.Articles.AnyAsync(ct)) return;

        var agent = await PersonAsync("agent@yasda.local", ct);
        var lead = await PersonAsync("lead@yasda.local", ct);
        var editor = await PersonAsync("editor@yasda.local", ct);
        if (agent is null || lead is null || editor is null) return;
        var now = time.GetUtcNow().UtcDateTime;
        var nobodyElse = new ArticleAccess(IsEditor: false, LeadsAuthorsTeam: false);

        var password = Article.Create("Reset your password",
            "Forgot your password? Reset it yourself in about two minutes.",
            "<p>Open the sign-in page and choose \"Forgot your password?\".</p><p>Type the email address you sign in with. We send you a link that works for one hour.</p><p>Open the link, choose a new password, and sign in with it.</p>",
            ArticleVisibility.Public, agent.Value, now.AddDays(-9), ["password", "access"]);
        password.Submit(agent.Value, nobodyElse, now.AddDays(-9));
        password.Publish(editor.Value, actorIsAdmin: false, now.AddDays(-8));

        var outage = Article.Create("Escalating a network outage",
            "When the whole floor loses the network, who to call and what to say.",
            "<p>Check that the switch on the floor has power before you escalate.</p><p>Then open a Critical ticket in the Network category and put the floor and the time in the first line.</p><p>Tell the Network team lead directly. Do not wait for the SLA warning.</p>",
            ArticleVisibility.Internal, lead.Value, now.AddDays(-6), ["network"]);
        outage.Submit(lead.Value, nobodyElse, now.AddDays(-6));
        outage.Publish(editor.Value, actorIsAdmin: false, now.AddDays(-5));

        var vpn = Article.Create("Set up the VPN on a home laptop",
            "Connect your own laptop to the company network from home.",
            "<p>Download the VPN client from the software page.</p><p>Sign in with your work email and the code from your authenticator app.</p>",
            ArticleVisibility.Public, agent.Value, now.AddDays(-1), ["vpn"]);

        db.Articles.AddRange(password, outage, vpn);
        await db.SaveChangesAsync(ct);

        // Some reading, so the popular list has something to show.
        var today = time.Today();
        db.Add(new ArticleViewDay { ArticleId = password.Id, Day = today.AddDays(-2), Views = 9 });
        db.Add(new ArticleViewDay { ArticleId = password.Id, Day = today, Views = 3 });
        db.Add(new ArticleViewDay { ArticleId = outage.Id, Day = today.AddDays(-1), Views = 4 });
        await db.SaveChangesAsync(ct);
    }

    private async Task<Person?> PersonAsync(string email, CancellationToken ct)
    {
        var id = await users.IdOfAsync(email, ct);
        if (id is null) return null;
        var name = await users.NameOfAsync(id.Value, ct);
        if (name is null) return null;
        return new Person(new UserId(id.Value), name);
    }

    private static KnowledgeDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<KnowledgeDbContext>();
        KnowledgeDbContext.Configure(options, connectionString);
        return new KnowledgeDbContext(options.Options);
    }
}
