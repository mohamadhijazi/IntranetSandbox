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

public sealed class ListColumnTests
{
    [Fact]
    public async Task Settings_migrate_columns_and_preserve_existing_items()
    {
        await using var database = new SqliteConnection($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
        await database.OpenAsync();
        await using var server = new WebApplicationFactory<ContentSecurityPolicyMiddleware>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("Database:CoreConnectionString", database.ConnectionString);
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
        (await client.PostAsJsonAsync(site + "/lists", new { name = "Projects" })).EnsureSuccessStatusCode();
        const string url = site + "/lists/projects";
        var original = await client.GetFromJsonAsync<JsonElement>(url);
        var listId = original.GetProperty("id").GetGuid();
        var titleId = original.GetProperty("fields")[0].GetProperty("id").GetGuid();
        var title = new { id = titleId, internalName = "Title", type = "SingleLineText", label = "Project name", maxLength = 120 };
        var settings = new { name = "Projects", schemaVersion = 0, fields = new object[] {
            title, new { internalName = "City", type = "SingleLineText", isIndexed = true }
        }};
        (await client.PutAsJsonAsync(url, settings)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(url, settings)).StatusCode);
        var schema = await client.GetFromJsonAsync<JsonElement>(url);
        var fields = schema.GetProperty("fields");
        Assert.Equal(titleId, fields[0].GetProperty("id").GetGuid());
        Assert.Equal("Project name", fields[0].GetProperty("label").GetString());
        var cityId = fields[1].GetProperty("id").GetGuid();
        async Task<long> Count(string sql)
        {
            using var cmd = database.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(await cmd.ExecuteScalarAsync());
        }
        var column = $"SELECT count(*) FROM pragma_table_info('list_{listId:N}') WHERE name='f_{cityId:N}'";
        var metadata = $"SELECT count(*) FROM ListFieldDefinitions WHERE ListId='{listId:D}'";
        Assert.Equal(1, await Count(column));
        Assert.Equal(2, await Count(metadata));
        var versions = services.GetRequiredService<IListItemVersioningService>();
        var draft = await versions.CreateDraftAsync(listId, owner, """{"Title":"Example","City":"Riyadh"}""", "{}", null, default);
        await versions.PublishAsync(listId, draft.Header.Id, owner, "column-test", default);
        var remove = new { name = "Projects", schemaVersion = 1, fields = new[] { title } };
        (await client.PutAsJsonAsync(url, remove)).EnsureSuccessStatusCode();
        Assert.Equal(0, await Count(column));
        Assert.Equal(1, await Count(metadata));
        var item = await client.GetFromJsonAsync<JsonElement>($"{url}/items/{draft.Header.Id}");
        Assert.Equal("Example", item.GetProperty("fields").GetProperty("Title").GetString());
        Assert.False(item.GetProperty("fields").TryGetProperty("City", out _));
        Assert.Equal(1, await Count($"SELECT count(*) FROM list_{listId:N} WHERE f_{titleId:N}='Example'"));
    }
}
