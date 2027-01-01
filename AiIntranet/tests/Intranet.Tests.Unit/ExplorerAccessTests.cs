using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Security;
using Intranet.Web.Explorer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Intranet.Tests.Unit;

public sealed class ExplorerAccessTests : IAsyncLifetime
{
    private readonly SqliteConnection database = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
    private readonly Guid siteId = Guid.NewGuid();
    private WebApplicationFactory<ExplorerMiddleware> server = null!;
    private HttpClient client = null!;
    private Guid owner;
    private static readonly XNamespace Dav = "DAV:";

    public async Task InitializeAsync()
    {
        await database.OpenAsync();
        server = new WebApplicationFactory<ExplorerMiddleware>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("Database:CoreConnectionString", database.ConnectionString);
            builder.UseSetting("MalwareScan:Enabled", "false");
            builder.UseSetting("Worker:Mode", "Dedicated");
        });
        client = server.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var setup = await client.GetFromJsonAsync<JsonElement>("/api/v1/setup/status");
        using var admin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/setup/admin")
        {
            Content = JsonContent.Create(new { userName = "tester", password = Guid.NewGuid().ToString("N") })
        };
        admin.Headers.Add("X-Setup-Token", setup.GetProperty("setupToken").GetString());
        (await client.SendAsync(admin)).EnsureSuccessStatusCode();
        using var scope = server.Services.CreateScope();
        var services = scope.ServiceProvider;
        owner = (await services.GetRequiredService<IUserAccountStore>().FindByNameAsync("TESTER", default))!.Id;
        await services.GetRequiredService<ISiteCollectionStore>().CreateAsync(new SiteCollection
        {
            Id = siteId, Slug = "example", Title = "Example", ContentDatabaseId = Guid.Empty
        }, owner, default);
        await services.GetRequiredService<ILibraryStore>().CreateAsync(new LibraryDefinition
        {
            Id = Guid.NewGuid(), SiteId = siteId, Name = "Documents", Slug = "docs", ContentDatabaseId = Guid.Empty
        }, default);
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await server.DisposeAsync();
        await database.DisposeAsync();
    }

    private async Task<(PersonalAccessToken Metadata, string Token)> IssueAsync(string permission, Guid? site = null)
    {
        using var scope = server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PersonalAccessTokenService>().CreateAsync(
            owner.ToString("D"), null, [permission], site ?? siteId, DateTimeOffset.UtcNow.AddMinutes(5), default);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string? token = null, string method = "PROPFIND",
        bool bearer = false, bool windows = true, HttpContent? content = null, string? destination = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (windows) request.Headers.UserAgent.ParseAdd("Microsoft-WebDAV-MiniRedir/10.0");
        if (method == "PROPFIND") request.Headers.Add("Depth", "1");
        if (destination is not null) request.Headers.Add("Destination", destination);
        if (content is not null) request.Content = content;
        if (token is not null)
            request.Headers.Authorization = bearer
                ? new AuthenticationHeaderValue("Bearer", token)
                : new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(@"DOMAIN\tester:" + token)));
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Windows_can_discover_and_walk_the_mount_using_its_original_paths()
    {
        var (_, token) = await IssueAsync("WebDAV:Read");
        foreach (var mount in new[] { "/", "/explorer", "/webdav", "/DavWWWRoot", "/davwwwroot/webdav", "/DavWWWRoot/explorer" })
        {
            using var options = await SendAsync(mount, method: "OPTIONS");
            Assert.Equal(HttpStatusCode.OK, options.StatusCode);
            Assert.Equal("DAV", options.Headers.GetValues("MS-Author-Via").Single());
            using var challenge = await SendAsync(mount);
            Assert.Equal(HttpStatusCode.Unauthorized, challenge.StatusCode);
            Assert.Equal("Basic", challenge.Headers.WwwAuthenticate.Single().Scheme);
            Assert.Null(challenge.Headers.Location);
            using var listing = await SendAsync(mount, token);
            Assert.Equal(HttpStatusCode.MultiStatus, listing.StatusCode);
            var xml = XDocument.Parse(await listing.Content.ReadAsStringAsync());
            var root = mount.TrimEnd('/') + "/";
            Assert.Equal(root, xml.Descendants(Dav + "href").First().Value);
            Assert.Contains(xml.Descendants(Dav + "href"), e => e.Value == root + (root == "/" ? "explorer/" : "sites/"));
            foreach (var resource in xml.Descendants(Dav + "response"))
                Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$", resource.Descendants(Dav + "creationdate").Single().Value);
        }
    }

    [Fact]
    public async Task Windows_can_copy_and_move_files_through_the_DavWWWRoot_alias()
    {
        var (_, token) = await IssueAsync("WebDAV:ReadWrite");
        const string source = "/DavWWWRoot/explorer/sites/example/libraries/docs/source.txt";
        const string copy = "/DavWWWRoot/explorer/sites/example/libraries/docs/copied.txt";
        const string moved = "/DavWWWRoot/explorer/sites/example/libraries/docs/moved.txt";

        using (var put = new StringContent("DavWWWRoot copy test", Encoding.UTF8, "text/plain"))
        using (var uploaded = await SendAsync(source, token, "PUT", content: put))
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);

        using (var copied = await SendAsync(source, token, "COPY",
            destination: "https://localhost" + copy))
            Assert.Equal(HttpStatusCode.Created, copied.StatusCode);

        using (var movedResponse = await SendAsync(copy, token, "MOVE",
            destination: "https://localhost" + moved))
            Assert.Equal(HttpStatusCode.Created, movedResponse.StatusCode);

        using (var result = await SendAsync(moved, token, "HEAD"))
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
    }

    [Fact]
    public async Task External_put_and_internal_copy_both_create_accessible_files()
    {
        var (_, token) = await IssueAsync("WebDAV:ReadWrite");
        const string external = "/DavWWWRoot/explorer/sites/example/libraries/docs/external.txt";
        const string internalPath = "/DavWWWRoot/explorer/sites/example/libraries/docs/internal.txt";
        const string copied = "/DavWWWRoot/explorer/sites/example/libraries/docs/copied.txt";

        using (var uploaded = await SendAsync(external, token, "PUT",
            content: new StringContent("external paste", Encoding.UTF8, "text/plain")))
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);

        using (var copiedResponse = await SendAsync(external, token, "COPY",
            destination: "https://localhost" + copied))
            Assert.Equal(HttpStatusCode.Created, copiedResponse.StatusCode);

        using (var putCopy = await SendAsync(internalPath, token, "PUT",
            content: new StringContent("internal-style put", Encoding.UTF8, "text/plain")))
            Assert.Equal(HttpStatusCode.Created, putCopy.StatusCode);

        foreach (var path in new[] { external, copied, internalPath })
        {
            using var result = await SendAsync(path, token, "HEAD");
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        }
    }

    [Fact]
    public async Task Windows_can_paste_a_file_with_a_chunked_body()
    {
        var (_, token) = await IssueAsync("WebDAV:ReadWrite");
        const string path = "/DavWWWRoot/explorer/sites/example/libraries/docs/pasted.txt";
        using var uploaded = await SendAsync(path, token, "PUT",
            content: new UnknownLengthContent("chunked paste test"));
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        Assert.True(int.Parse(uploaded.Headers.GetValues("X-DAV-Bytes-Received").Single(), System.Globalization.CultureInfo.InvariantCulture) > 0);
        using var result = await SendAsync(path, token, "HEAD");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
    }

    [Fact]
    public async Task Windows_can_paste_a_pdf_with_a_leading_preamble()
    {
        var (_, token) = await IssueAsync("WebDAV:ReadWrite");
        const string path = "/DavWWWRoot/explorer/sites/example/libraries/docs/preamble.pdf";
        using var uploaded = await SendAsync(path, token, "PUT",
            content: new StringContent("  \n%PDF-1.7\n%preamble", Encoding.UTF8, "application/pdf"));
        Assert.True(uploaded.StatusCode == HttpStatusCode.Created,
            $"{uploaded.StatusCode}: {await uploaded.Content.ReadAsStringAsync()}");
        using var result = await SendAsync(path, token, "HEAD");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
    }

    [Fact]
    public async Task Windows_can_create_an_empty_file()
    {
        var (_, token) = await IssueAsync("WebDAV:ReadWrite");
        const string path = "/DavWWWRoot/explorer/sites/example/libraries/docs/empty.txt";
        using var uploaded = await SendAsync(path, token, "PUT",
            content: new ByteArrayContent([]));
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        using var result = await SendAsync(path, token, "HEAD");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
    }

    [Fact]
    public async Task Windows_can_replace_an_empty_placeholder_with_file_content()
    {
        var (_, token) = await IssueAsync("WebDAV:ReadWrite");
        const string path = "/DavWWWRoot/explorer/sites/example/libraries/docs/placeholder.txt";
        using (var placeholder = await SendAsync(path, token, "PUT",
            content: new ByteArrayContent([])))
            Assert.Equal(HttpStatusCode.Created, placeholder.StatusCode);

        using (var replaced = await SendAsync(path, token, "PUT",
            content: new StringContent("external folder paste", Encoding.UTF8, "text/plain")))
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);

        using var result = await SendAsync(path, token, "GET");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal("external folder paste", await result.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Windows_can_lock_a_new_file_and_prop_patch_it()
    {
        var (_, token) = await IssueAsync("WebDAV:ReadWrite");
        const string path = "/DavWWWRoot/explorer/sites/example/libraries/docs/locked.txt";

        using (var locked = await SendAsync(path, token, "LOCK"))
        {
            Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
            Assert.Contains("opaquelocktoken:", locked.Headers.GetValues("Lock-Token").Single());
        }
        using (var patched = await SendAsync(path, token, "PROPPATCH"))
            Assert.Equal(HttpStatusCode.MultiStatus, patched.StatusCode);
        using (var uploaded = await SendAsync(path, token, "PUT",
            content: new StringContent("locked then uploaded", Encoding.UTF8, "text/plain")))
            Assert.Equal(HttpStatusCode.NoContent, uploaded.StatusCode);
    }

    [Fact]
    public async Task Explorer_and_standard_clients_share_library_data_and_enforce_site_and_method_permissions()
    {
        const string library = "/sites/example/libraries/docs";
        var (_, write) = await IssueAsync("WebDAV:ReadWrite");
        var (_, read) = await IssueAsync("WebDAV:Read");
        var (_, other) = await IssueAsync("WebDAV:ReadWrite", Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("/explorer" + library, other)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("/explorer" + library + "/Reports", read, "MKCOL")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SendAsync("/explorer" + library + "/Reports", write, "MKCOL")).StatusCode);
        foreach (var mount in new[] { "/explorer", "/webdav", "/DavWWWRoot", "/DavWWWRoot/webdav" })
        {
            using var listing = await SendAsync(mount + library, read, windows: false);
            Assert.Equal(HttpStatusCode.MultiStatus, listing.StatusCode);
            var xml = XDocument.Parse(await listing.Content.ReadAsStringAsync());
            Assert.Contains(xml.Descendants(Dav + "href"), e => e.Value == mount + library + "/Reports/");
        }
        Assert.Equal(HttpStatusCode.MultiStatus, (await SendAsync("/webdav" + library, read, bearer: true, windows: false)).StatusCode);
    }

    [Fact]
    public async Task Explorer_credentials_are_limited_to_https_file_requests_and_revocation_takes_effect()
    {
        var (record, token) = await IssueAsync("WebDAV:Read");
        var (_, api) = await IssueAsync("Api:Read");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("http://localhost/explorer", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("/explorer", "")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("/explorer", token + "x")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("/explorer", api)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("/api/v1/auth/me", token, "GET")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await SendAsync("/", token, "GET")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await SendAsync("/DavWWWRootOther", token, "GET")).StatusCode);
        using var scope = server.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<PortalStore>().RevokeTokenAsync(record.Id, owner, default);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("/explorer", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("/webdav", token, bearer: true, windows: false)).StatusCode);
    }

    private sealed class UnknownLengthContent(string text) : HttpContent
    {
        private readonly byte[] bytes = Encoding.UTF8.GetBytes(text);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
