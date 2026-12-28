using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Security;
using Intranet.Web.Jobs;
using Intranet.Worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Intranet.Tests.Unit;

public sealed class ScheduledJobTests : IAsyncLifetime
{
    private const string Site = "/api/v1/sites/jobs-test";
    private const string Jobs = Site + "/jobs";
    private const string Admin = "/api/v1/admin/jobs";
    private readonly SqliteConnection database = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
    private readonly Guid site = Guid.NewGuid();
    private readonly Guid memberId = Guid.NewGuid();
    private readonly TestClock clock = new();
    private readonly TestAi ai = new();
    private Guid group;
    private WebApplicationFactory<JobAccess> server = null!;
    private HttpClient admin = null!, member = null!;
    private JobScheduler Scheduler => server.Services.GetRequiredService<JobScheduler>();

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now = new(2030, 1, 1, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TestAi : IAiModelGateway
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<string> CompleteAsync(AiCompletionRequest request, CancellationToken ct)
        {
            Started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
            return "Answer";
        }
    }

    public async Task InitializeAsync()
    {
        await database.OpenAsync();
        server = new WebApplicationFactory<JobAccess>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("Database:CoreConnectionString", database.ConnectionString);
            builder.UseSetting("Worker:Mode", "Dedicated");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton<IAiModelGateway>(ai);
            });
        });
        var options = new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false };
        admin = server.CreateClient(options);
        member = server.CreateClient(options);
        var setup = await admin.GetFromJsonAsync<JsonElement>("/api/v1/setup/status");
        var credentials = new { userName = "scheduler", password = Guid.NewGuid().ToString("N") };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/setup/admin") { Content = JsonContent.Create(credentials) };
        request.Headers.Add("X-Setup-Token", setup.GetProperty("setupToken").GetString());
        (await admin.SendAsync(request)).EnsureSuccessStatusCode();
        admin.DefaultRequestHeaders.Add("X-CSRF-Token", (await admin.GetFromJsonAsync<JsonElement>("/auth/csrf")).GetProperty("requestToken").GetString());
        (await admin.PostAsJsonAsync("/auth/login", credentials)).EnsureSuccessStatusCode();
        admin.DefaultRequestHeaders.Remove("X-CSRF-Token");
        admin.DefaultRequestHeaders.Add("X-CSRF-Token", (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf")).GetProperty("requestToken").GetString());
        using var scope = server.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var users = sp.GetRequiredService<IUserAccountStore>();
        var owner = (await users.FindByNameAsync("SCHEDULER", default))!.Id;
        await users.UpsertAsync(new UserEntity { Id = memberId, UserName = "member", NormalizedUserName = "MEMBER",
            Email = "member@example.test", CreatedUtc = DateTimeOffset.UtcNow }, default);
        var content = (await sp.GetRequiredService<IContentDatabaseRegistry>().GetAllAsync(default)).Single(x => x.IsDefault);
        await sp.GetRequiredService<ISiteCollectionStore>().CreateAsync(new SiteCollection
        {
            Id = site, Title = "Jobs test", Slug = "jobs-test", ContentDatabaseId = content.Id
        }, owner, default);
        group = (await sp.GetRequiredService<ISecurityGroupStore>().GetGroupsAsync(default)).Single(g => g.SiteId == site && g.Name == "Member").Id;
        await sp.GetRequiredService<PortalStore>().SetMemberAsync(group, memberId, true, default);
        var (_, token) = await sp.GetRequiredService<PersonalAccessTokenService>().CreateAsync(
            memberId.ToString("D"), null, ["Api:Write"], site, DateTimeOffset.UtcNow.AddHours(1), default);
        member.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task DisposeAsync()
    {
        member.Dispose();
        admin.Dispose();
        await server.DisposeAsync();
        await database.DisposeAsync();
    }

    private static async Task<JsonElement> Post(HttpClient client, string url, object? body = null)
    {
        using var response = await client.PostAsJsonAsync(url, body ?? new { });
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url} {response.StatusCode} {json}");
        return JsonSerializer.Deserialize<JsonElement>(json);
    }

    private static object Reminder => new { name = "Reminder", action = "SendEmailNotification", subject = "Review", body = "Check status", cron = "*/5 * * * *" };

    [Fact]
    public async Task Member_cron_claim_is_durable_and_admin_can_disable_and_retry_after_revocation()
    {
        var job = await Post(member, Jobs, Reminder);
        var id = job.GetProperty("id").GetGuid();
        Assert.Equal(memberId, job.GetProperty("createdByUserId").GetGuid());
        Assert.Equal(clock.Now.AddMinutes(5), job.GetProperty("nextRunUtc").GetDateTimeOffset());
        Assert.Empty(await admin.GetFromJsonAsync<JsonElement[]>(Jobs) ?? []);
        Assert.Single((await admin.GetFromJsonAsync<JsonElement[]>(Admin))!);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"{Jobs}/{id}/disable", null)).StatusCode);
        await Post(admin, $"{Admin}/{id}/disable");
        clock.Now = clock.Now.AddMinutes(6);
        await Scheduler.TickAsync(default);
        var health = await admin.GetFromJsonAsync<JsonElement>(Admin + "/status");
        Assert.True(health.GetProperty("recent").GetBoolean());
        Assert.Equal("Dedicated", health.GetProperty("lastWorkerMode").GetString());
        Assert.Empty((await member.GetFromJsonAsync<JobRun[]>($"{Jobs}/{id}/history"))!);
        await Post(admin, $"{Admin}/{id}/enable");
        clock.Now = clock.Now.AddMinutes(20);
        await Task.WhenAll(Scheduler.TickAsync(default), Scheduler.TickAsync(default));
        using var scope = server.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var queue = sp.GetRequiredService<IMailQueueStore>();
        Assert.Single(await queue.GetRecentAsync(20, default));
        var store = sp.GetRequiredService<ScheduledJobStore>();
        var persisted = (await store.GetAsync(id, default))!;
        Assert.Equal("Succeeded", Assert.Single(persisted.History).Status);
        Assert.False(await store.ChangeAsync(persisted with { Revision = 0 }, false, default));
        await sp.GetRequiredService<PortalStore>().SetMemberAsync(group, memberId, false, default);
        clock.Now = clock.Now.AddMinutes(5);
        await Scheduler.TickAsync(default);
        Assert.Single(await queue.GetRecentAsync(20, default));
        Assert.Single((await admin.GetFromJsonAsync<JobRun[]>($"{Admin}/{id}/dead-letters"))!);
        await sp.GetRequiredService<PortalStore>().SetMemberAsync(group, memberId, true, default);
        await Post(admin, $"{Admin}/{id}/retry");
        await Scheduler.TickAsync(default);
        Assert.Equal(2, (await queue.GetRecentAsync(20, default)).Count);
        Assert.Equal("Retry", (await store.GetAsync(id, default))!.History[0].Trigger);
    }

    [Fact]
    public async Task App_is_scoped_to_the_published_app_and_viewer_and_can_create_list_drafts()
    {
        var list = await Post(admin, Site + "/lists", new { name = "Reminders" });
        var listId = list.GetProperty("id").GetGuid();
        var app = await Post(admin, Site + "/apps", new { name = "Planner", html = "<h1>Planner</h1>" });
        var appId = app.GetProperty("id").GetGuid();
        var url = $"{Site}/apps/{appId}";
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(url + "/jobs")).StatusCode);
        await Post(admin, url + "/publish");
        Assert.Contains("jobs.create", await member.GetStringAsync(url + "/frame"));
        var job = await Post(member, url + "/jobs", new { name = "Daily", action = "CreateListItem", listId,
            fields = new Dictionary<string, string> { ["Title"] = "Reminder" }, intervalMinutes = 5 });
        var id = job.GetProperty("id").GetGuid();
        Assert.Equal(appId, job.GetProperty("appId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{url}/jobs/{id}")).StatusCode);
        var personal = (await Post(member, Jobs, Reminder)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"{url}/jobs/{personal}")).StatusCode);
        await Post(member, $"{url}/jobs/{id}/run");
        await Scheduler.TickAsync(default);
        var run = Assert.Single((await member.GetFromJsonAsync<JobRun[]>($"{url}/jobs/{id}/history"))!);
        Assert.True(run.Status == "Succeeded", run.Message);
        var itemId = Guid.Parse(run.Message!.Split(' ')[2].TrimEnd('.'));
        await Post(member, Jobs, new { name = "Update", action = "UpdateListItem", listId, itemId,
            fields = new Dictionary<string, string> { ["Title"] = "Updated" }, runAtUtc = clock.Now.AddMinutes(1) });
        clock.Now = clock.Now.AddMinutes(1);
        await Scheduler.TickAsync(default);
        using var scope = server.Services.CreateScope();
        var snapshot = await scope.ServiceProvider.GetRequiredService<IListItemVersioningService>().GetVisibleAsync(listId, itemId, memberId, true, default);
        Assert.Contains("Updated", snapshot.Version.FieldValuesJson);
        Assert.Equal(memberId, snapshot.Version.AuthorId);
        Assert.Equal(HttpStatusCode.NoContent, (await member.DeleteAsync($"{url}/jobs/{id}")).StatusCode);
    }

    [Fact]
    public async Task Prompt_needs_admin_approval_and_running_work_can_be_cancelled()
    {
        var job = await Post(member, Jobs, new { name = "Prompt", action = "RunApprovedAiPrompt",
            cron = "0 9 * * MON-FRI", provider = "openai", model = "test", prompt = "Summarize" });
        var id = job.GetProperty("id").GetGuid();
        Assert.Equal("PendingApproval", job.GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await member.PostAsync($"{Jobs}/{id}/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"{Jobs}/{id}/approve", null)).StatusCode);
        await Post(admin, $"{Admin}/{id}/approve");
        await Post(member, $"{Jobs}/{id}/run");
        // A separate scheduler instance has no shared cancellation registry with the API.
        var tick = ActivatorUtilities.CreateInstance<JobScheduler>(server.Services).TickAsync(default);
        await ai.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Post(admin, $"{Admin}/{id}/cancel");
        await tick.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Cancelled", Assert.Single((await member.GetFromJsonAsync<JobRun[]>($"{Jobs}/{id}/history"))!).Status);
    }

    [Fact]
    public async Task Subsite_jobs_cannot_cross_list_or_job_boundaries()
    {
        await Post(admin, Site + "/subsites", new { title = "Team", slug = "team", inheritPermissions = true });
        var child = Site + "/subsites/team";
        var listId = (await Post(admin, Site + "/lists", new { name = "Parent list" })).GetProperty("id").GetGuid();
        var job = await Post(member, child + "/jobs", Reminder);
        var id = job.GetProperty("id").GetGuid();
        Assert.Empty((await member.GetFromJsonAsync<JsonElement[]>(Jobs))!);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"{Jobs}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.PostAsJsonAsync(child + "/jobs", new
        {
            name = "Cross scope", action = "CreateListItem", listId, intervalMinutes = 1,
            fields = new Dictionary<string, string> { ["Title"] = "Denied" }
        })).StatusCode);
        await Post(member, $"{child}/jobs/{id}/run");
        await Post(member, $"{child}/jobs/{id}/cancel");
        await Scheduler.TickAsync(default);
        Assert.Empty((await member.GetFromJsonAsync<JobRun[]>($"{child}/jobs/{id}/history"))!);
    }

    [Fact]
    public async Task Interrupted_one_time_run_is_recorded_without_replaying_a_possible_side_effect()
    {
        var id = (await Post(member, Jobs, new { name = "Once", action = "SendEmailNotification",
            subject = "Once", body = "Check status", runAtUtc = clock.Now.AddMinutes(1) })).GetProperty("id").GetGuid();
        using var scope = server.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<ScheduledJobStore>();
        var job = (await store.GetAsync(id, default))!;
        var run = new JobRun(Guid.NewGuid(), "Scheduled", clock.Now.AddMinutes(1));
        Assert.True(await store.ChangeAsync(job with { Running = run, NextRunUtc = null }, false, default));
        clock.Now = clock.Now.AddMinutes(12);
        await Scheduler.TickAsync(default);
        await Scheduler.TickAsync(default);
        var finished = (await store.GetAsync(id, default))!;
        Assert.Equal("Completed", finished.State);
        Assert.Equal("Failed", Assert.Single(finished.History).Status);
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IMailQueueStore>().GetRecentAsync(20, default));
    }

    [Fact]
    public async Task Bad_schedules_and_unapproved_actions_are_rejected()
    {
        foreach (var cron in new[] { "0 * * * * *", "60 * * * *", "0 9 31 2 *", "@daily" })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await member.PostAsJsonAsync(Jobs, new
                { name = "Bad", action = "SendEmailNotification", cron, subject = "Review", body = "Hello" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await member.PostAsJsonAsync(Jobs, new
            { name = "Bad", action = "Shell", cron = "* * * * *" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync(Jobs, new
            { name = "Bad", action = "SendEmailNotification", cron = "* * * * *", subject = "Review",
                body = "Hello", recipients = new[] { "other@example.test" } })).StatusCode);
    }
}
