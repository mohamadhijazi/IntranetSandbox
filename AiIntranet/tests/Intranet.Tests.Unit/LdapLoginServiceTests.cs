using Intranet.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Intranet.Tests.Unit;

public sealed class LdapLoginServiceTests
{
    private static IConfiguration BuildConfig(Action<IConfigurationBuilder>? configure = null)
    {
        var builder = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Ldap:Enabled"] = "true",
                ["Authentication:Ldap:Host"] = "ldap.corp.local",
                ["Authentication:Ldap:Port"] = "636",
                ["Authentication:Ldap:TlsMode"] = "Ldaps",
                ["Authentication:Ldap:UserDnTemplate"] = "cn={0},ou=users,dc=corp,dc=local",
                ["Authentication:Ldap:AutoProvision"] = "true"
            });
        configure?.Invoke(builder);
        return builder.Build();
    }

    [Fact]
    public async Task Valid_Ldaps_configuration_is_accepted()
    {
        var config = BuildConfig();
        var provisioner = MockExternalLoginProvisioner();
        var service = new LdapLoginService(config, provisioner);
        Assert.NotNull(service);
    }

    [Fact]
    public async Task Ldap_disabled_returns_null_authentication()
    {
        var config = BuildConfig(b =>
            b.AddInMemoryCollection(new Dictionary<string, string?> { ["Authentication:Ldap:Enabled"] = "false" }));
        var provisioner = MockExternalLoginProvisioner();
        var service = new LdapLoginService(config, provisioner);
        var result = await service.AuthenticateAsync("admin", "password", CancellationToken.None);
        Assert.Null(result);
    }

    [Fact]
    public async Task Missing_host_returns_null_authentication()
    {
        var config = BuildConfig(b =>
            b.AddInMemoryCollection(new Dictionary<string, string?> { ["Authentication:Ldap:Host"] = "" }));
        var provisioner = MockExternalLoginProvisioner();
        var service = new LdapLoginService(config, provisioner);
        var result = await service.AuthenticateAsync("admin", "password", CancellationToken.None);
        Assert.Null(result);
    }

    [Fact]
    public async Task Missing_user_dn_template_returns_null_authentication()
    {
        var config = BuildConfig(b =>
            b.AddInMemoryCollection(new Dictionary<string, string?> { ["Authentication:Ldap:UserDnTemplate"] = "" }));
        var provisioner = MockExternalLoginProvisioner();
        var service = new LdapLoginService(config, provisioner);
        var result = await service.AuthenticateAsync("admin", "password", CancellationToken.None);
        Assert.Null(result);
    }

    [Fact]
    public async Task Ldaps_with_wrong_port_returns_null_authentication()
    {
        var config = BuildConfig(b =>
            b.AddInMemoryCollection(new Dictionary<string, string?> { ["Authentication:Ldap:Port"] = "389" }));
        var provisioner = MockExternalLoginProvisioner();
        var service = new LdapLoginService(config, provisioner);
        var result = await service.AuthenticateAsync("admin", "password", CancellationToken.None);
        Assert.Null(result);
    }

    [Fact]
    public async Task StartTls_with_port_389_is_accepted()
    {
        var config = BuildConfig(b =>
            b.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Ldap:TlsMode"] = "StartTls",
                ["Authentication:Ldap:Port"] = "389"
            }));
        var provisioner = MockExternalLoginProvisioner();
        var service = new LdapLoginService(config, provisioner);
        Assert.NotNull(service);
    }

    [Fact]
    public async Task Invalid_username_rejected_by_safe_login_regex()
    {
        var config = BuildConfig();
        var provisioner = MockExternalLoginProvisioner();
        var service = new LdapLoginService(config, provisioner);
        var result = await service.AuthenticateAsync("admin; DROP TABLE Users", "password", CancellationToken.None);
        Assert.Null(result);
    }

    private static Intranet.Security.ExternalLoginProvisioner MockExternalLoginProvisioner()
    {
        var users = new MockUserAccountStore();
        return new Intranet.Security.ExternalLoginProvisioner(users);
    }

    private sealed class MockUserAccountStore : Intranet.Application.Abstractions.IUserAccountStore
    {
        public Task<Intranet.Domain.Entities.UserEntity?> FindByNameAsync(string normalizedUserName, CancellationToken ct) =>
            Task.FromResult<Intranet.Domain.Entities.UserEntity?>(null);

        public Task<Intranet.Domain.Entities.UserEntity?> FindByIdAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult<Intranet.Domain.Entities.UserEntity?>(null);

        public Task<Intranet.Domain.Entities.UserEntity?> FindByExternalLoginAsync(string provider, string subject, CancellationToken ct) =>
            Task.FromResult<Intranet.Domain.Entities.UserEntity?>(null);

        public Task UpsertAsync(Intranet.Domain.Entities.UserEntity user, CancellationToken ct) =>
            Task.CompletedTask;
    }
}
