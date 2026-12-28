using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Security;
using Intranet.Web.Cms;
using Intranet.Web.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Intranet.Tests.Unit;

public sealed class LibraryHtmlTests
{
    [Fact]
    public async Task Preview_and_published_html_keep_their_sandbox_and_the_portal_keeps_its_strict_policy()
    {
        await using var database = new SqliteConnection($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
        await database.OpenAsync();
        await using var server = new WebApplicationFactory<ContentSecurityPolicyMiddleware>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("Database:CoreConnectionString", database.ConnectionString);
            builder.UseSetting("MalwareScan:Enabled", "false");
            builder.UseSetting("Worker:Mode", "Dedicated");
        });
        using var client = server.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var setup = await client.GetFromJsonAsync<JsonElement>("/api/v1/setup/status");
        using var admin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/setup/admin")
        {
            Content = JsonContent.Create(new { userName = "tester", password = Guid.NewGuid().ToString("N") })
        };
        admin.Headers.Add("X-Setup-Token", setup.GetProperty("setupToken").GetString());
        (await client.SendAsync(admin)).EnsureSuccessStatusCode();
        using var scope = server.Services.CreateScope();
        var services = scope.ServiceProvider;
        var owner = (await services.GetRequiredService<IUserAccountStore>().FindByNameAsync("TESTER", default))!.Id;
        var db = (await services.GetRequiredService<IContentDatabaseRegistry>().GetAllAsync(default)).Single(x => x.IsDefault);
        var siteId = Guid.NewGuid();
        await services.GetRequiredService<ISiteCollectionStore>().CreateAsync(new SiteCollection
        {
            Id = siteId, Slug = "example", Title = "Example", ContentDatabaseId = db.Id
        }, owner, default);
        var (_, token) = await services.GetRequiredService<PersonalAccessTokenService>().CreateAsync(
            owner.ToString("D"), null, ["Api:Write"], siteId, DateTimeOffset.UtcNow.AddMinutes(5), default);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        const string site = "/api/v1/sites/example";
        (await client.PostAsJsonAsync(site + "/libraries", new { name = "Documents", slug = "docs" })).EnsureSuccessStatusCode();
        const string html = "<style>p{color:red}</style><p>Ready</p><script>document.title='Ready'</script>";
        var file = Uri.EscapeDataString("Countries & Cities.html");
        const string items = site + "/libraries/docs/items";
        var library = (await services.GetRequiredService<ILibraryStore>().GetBySiteAsync(siteId, default)).Single();
        async Task<Guid> Upload(string name, string content, string type)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
            var uploaded = await services.GetRequiredService<ILibraryUploadService>().UploadAsync(library.Id, null, owner,
                name, type, stream.Length, stream, default);
            return uploaded.Item.Id;
        }
        var id = await Upload(Uri.UnescapeDataString(file), html, "text/html");
        foreach (var (name, type) in new[] { ("demo.js", "text/javascript"), ("demo.css", "text/css") })
        {
            var assetId = await Upload(name, "/* asset */", "application/octet-stream");
            var url = "/sites/example/libraries/docs/" + name;
            foreach (var suffix in new[] { "", "?v=1", "?preview=true" })
            {
                using var asset = await client.GetAsync(url + suffix);
                Assert.Equal(type, asset.EnsureSuccessStatusCode().Content.Headers.ContentType?.MediaType);
                Assert.Equal("inline", asset.Content.Headers.ContentDisposition?.DispositionType);
                Assert.Equal("/* asset */", await asset.Content.ReadAsStringAsync());
            }
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url + "?preview=false")).StatusCode);
            (await client.PostAsync($"{items}/{assetId}/publish", null)).EnsureSuccessStatusCode();
            using var updated = new MemoryStream("/* draft */"u8.ToArray());
            await services.GetRequiredService<ILibraryUploadService>().UploadAsync(library.Id, assetId, owner,
                name, type, updated.Length, updated, default);
            Assert.Equal("/* asset */", await client.GetStringAsync(url));
            Assert.Equal("/* draft */", await client.GetStringAsync(url + "?preview=true"));
        }
        var path = "/sites/example/libraries/docs/" + file;
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        var preview = await client.GetAsync(path + "?preview=true");
        Assert.Equal(html, await preview.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        var sandbox = Policy(preview);
        Assert.Contains("sandbox allow-scripts", sandbox);
        Assert.Contains("allow-same-origin", sandbox);
        Assert.Contains("default-src 'none'", sandbox);
        Assert.Contains("script-src 'self' 'unsafe-inline' https:", sandbox);
        Assert.Contains("style-src 'self' 'unsafe-inline' https:", sandbox);
        Assert.Contains("connect-src 'self'", sandbox);
        using var cached = new HttpRequestMessage(HttpMethod.Get, path + "?preview=true");
        cached.Headers.IfNoneMatch.Add(preview.Headers.ETag!);
        var unchanged = await client.SendAsync(cached);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(sandbox, Policy(unchanged));

        (await client.PostAsync($"{items}/{id}/publish", null)).EnsureSuccessStatusCode();
        Assert.Equal(sandbox, Policy((await client.GetAsync(path)).EnsureSuccessStatusCode()));

        var app = (await client.PostAsJsonAsync(site + "/apps", new { name = "Demo", html })).EnsureSuccessStatusCode();
        var appId = (await app.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(AppFrame.Policy, Policy((await client.GetAsync($"{site}/apps/{appId}/frame")).EnsureSuccessStatusCode()));
        var portal = Policy((await client.GetAsync("/about")).EnsureSuccessStatusCode());
        Assert.Contains("script-src 'self'", portal);
        Assert.Contains("style-src 'self'", portal);
        Assert.DoesNotContain("'unsafe-inline'", portal);
    }

    private static string Policy(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
}
