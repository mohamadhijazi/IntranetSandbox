using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Data.Configuration;
using Intranet.Infrastructure.Mail;
using Intranet.Infrastructure.Secrets;
using Intranet.Providers;
using Intranet.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Intranet.Worker;

public static class WorkerServiceCollectionExtensions
{
    // Register the same stores, permission checks, field validators and gateways in both hosts.
    public static void AddJobDependencies(this IHostApplicationBuilder builder)
    {
        SqlMapper.RemoveTypeMap(typeof(Guid));
        SqlMapper.RemoveTypeMap(typeof(Guid?));
        SqlMapper.AddTypeHandler(new GuidStringTypeHandler());
        SqlMapper.AddTypeHandler(new DateTimeOffsetHandler());
        builder.Services.AddHttpClient("AiProvider").ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        builder.Services.AddHttpClient("SafeOutbound")
            .ConfigurePrimaryHttpMessageHandler(provider => provider.GetRequiredService<Intranet.Infrastructure.Connectors.SsrfGuard>().CreateSocketsHandler())
            .AddHttpMessageHandler<Intranet.Infrastructure.Connectors.SsrfGuardDelegatingHandler>();
        builder.Services.AddScoped<Intranet.Application.Abstractions.IAiModelGateway, Intranet.Infrastructure.Ai.AiModelGateway>();
        builder.Services.AddSingleton<Intranet.Infrastructure.Connectors.SsrfGuard>();
        builder.Services.AddTransient<Intranet.Infrastructure.Connectors.SsrfGuardDelegatingHandler>();
        builder.Services.AddHttpClient<Intranet.Application.Abstractions.IOutboundConnectorClient, Intranet.Infrastructure.Connectors.OutboundConnectorClient>()
            .ConfigurePrimaryHttpMessageHandler(provider => provider.GetRequiredService<Intranet.Infrastructure.Connectors.SsrfGuard>().CreateSocketsHandler())
            .AddHttpMessageHandler<Intranet.Infrastructure.Connectors.SsrfGuardDelegatingHandler>();
        builder.Services.AddScoped<IOutboxStore, DapperOutboxStore>();
        builder.Services.AddScoped<IAuditService, DapperAuditService>();
        builder.Services.AddScoped<IJobLockStore, JobLockStore>();
        builder.Services.AddScoped<ICustomAppStore, CustomAppStore>();
        builder.Services.AddScoped<ISearchIndexAdapter, DatabaseSearchIndexAdapter>();
        builder.Services.AddScoped<ITextExtractor, Intranet.Infrastructure.Libraries.BoundedTextExtractor>();
        builder.Services.AddScoped<IContentWebhookStore, ContentWebhookStore>();
        builder.Services.AddScoped<IOutboxQueueStore, OutboxQueueStore>();
        builder.Services.AddScoped<IContentWebhookDispatcher, Intranet.Infrastructure.Connectors.ContentWebhookDispatcher>();
        builder.Services.AddScoped<IConnectorService, Intranet.Infrastructure.Connectors.ConnectorService>();
        builder.Services.AddScoped<IAiUsageService, AiUsageStore>();
        builder.Services.AddScoped<IMailQueueStore, MailQueueStore>();
        builder.Services.AddScoped<IMailDispatchService, SmtpMailDispatcher>();
        builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.SectionName));
        builder.Services.AddScoped<IContentDatabaseRegistry, ContentDatabaseRegistry>();
        builder.Services.AddScoped<IContentDatabaseConnectionStringResolver, ContentConnectionResolver>();
        builder.Services.AddScoped<IManagedAccountStore, DatabaseManagedAccountStore>();
        builder.Services.AddScoped<CoreDbContext>();

        var vaultOptions = builder.Configuration.GetSection(VaultOptions.SectionName).Get<VaultOptions>() ?? new VaultOptions();
        if (vaultOptions.Enabled)
        {
            builder.Services.AddScoped<ICredentialRotationService, CredentialRotationService>();
        }
        builder.Services.AddScoped<IUserAccountStore, UserAccountStore>();
        builder.Services.AddScoped<IPersonalAccessTokenStore, PersonalAccessTokenStore>();
        builder.Services.AddScoped<ISecurityGroupStore, SecurityGroupStore>();
        builder.Services.AddScoped<IPermissionEvaluator, PermissionEvaluator>();
        builder.Services.AddScoped<ICrossSiteGrantStore, CrossSiteGrantStore>();
        builder.Services.AddScoped<ICrossSiteGovernanceService, CrossSiteGovernanceService>();
        builder.Services.AddScoped<ISiteCollectionStore, SiteCollectionStore>();
        builder.Services.AddScoped<ISubsiteStore, SubsiteStore>();
        builder.Services.AddScoped<ISkillDocumentStore, SkillDocumentStore>();
        builder.Services.AddScoped<ISkillGovernanceService, SkillGovernanceService>();
        builder.Services.AddSingleton<IDatabaseConfigurationService, LocalFileDatabaseConfigurationService>();
        builder.Services.AddScoped<IListDefinitionStore, ListDefinitionStore>();
        builder.Services.AddScoped<IListSchemaMetadataProvider, ListSchemaMetadataCache>();
        builder.Services.AddScoped<ListSchemaMetadataCache>();
        builder.Services.AddScoped<IDynamicListMigrationService, DynamicListMigrationService>();
        builder.Services.AddScoped<IListItemStore, DapperListItemStore>();
        builder.Services.AddScoped<IListItemVersioningService, Intranet.Application.ListItemVersioningService>();
        builder.Services.AddScoped<ILibraryStore, LibraryStore>();
        builder.Services.AddScoped<IServerSideLookupResolver, ServerSideLookupResolver>();
        builder.Services.AddScoped<IFieldUniquenessValidator, FieldUniquenessValidator>();
        builder.Services.AddScoped<IComputedFieldEvaluator, Intranet.Application.ComputedFieldEvaluator>();
        builder.Services.AddScoped<IFieldReferenceValidator, FieldReferenceValidator>();
        foreach (var fieldType in Enum.GetValues<Intranet.Domain.Enums.FieldType>())
            builder.Services.AddScoped<IFieldTypeHandler>(provider => new Intranet.Application.FieldTypeHandler(
                fieldType, provider.GetRequiredService<IFieldReferenceValidator>()));
        builder.Services.AddScoped<IFieldTypeValidationService, Intranet.Application.FieldTypeValidationService>();
        builder.Services.AddDatabaseProviders(builder.Configuration);
        builder.Services.Configure<VaultOptions>(builder.Configuration.GetSection(VaultOptions.SectionName));
        builder.Services.AddHttpClient<HashiCorpVaultSecretProvider>();
        builder.Services.AddScoped<DatabaseEnvelopeSecretProvider>();
        builder.Services.AddScoped<ISecretAuditSink, SecretAuditSink>();
        builder.Services.AddScoped<ISecretProvider, SecretProviderRouter>();
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SECRETS_MASTER_KEY")))
        {
            builder.Services.AddSingleton<IXmlEncryptor, DatabaseEnvelopeXmlEncryptor>();
            builder.Services.AddOptions<KeyManagementOptions>()
                .Configure<IXmlEncryptor>((options, encryptor) => options.XmlEncryptor = encryptor);
        }
        builder.Services.AddSingleton<IXmlRepository, DatabaseXmlRepository>();
        builder.Services.AddOptions<KeyManagementOptions>()
            .Configure<IXmlRepository>((options, repository) => options.XmlRepository = repository);
        builder.Services.AddScoped<PortalStore>();
        builder.Services.AddDataProtection().SetApplicationName("AiIntranet");

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<ScheduledJobStore>();
        builder.Services.AddScoped<JobActions>();
        builder.Services.AddSingleton<JobScheduler>();
    }

    public static void AddIntranetWorkerServices(this IServiceCollection services)
    {
        services.AddHostedService<SystemJobsHostedService>();
        services.AddHostedService<JobSchedulerHostedService>();
    }
}
