using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Providers;
using Intranet.Security;
using Intranet.Web.Security;

namespace Intranet.Web.Setup;

public sealed class InfrastructureSetup(IDatabaseConfigurationService database, DatabaseConnectionFactory connections,
    IDatabaseMigrationRunner migrations, FirstRunStore store, SetupAuthentication authentication,
    SignInProviders signInProviders, ILogger<InfrastructureSetup> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private volatile string _step = "unavailable";
    public bool Complete => _step == "complete";
    public bool Unavailable => _step == "unavailable";

    public bool AcceptsToken(string? token) => token == _token;

    public async Task InitializeAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!Unavailable) return;
            if (database.Current is null)
            {
                _step = "configure-database";
                return;
            }
            await using var connection = await connections.CreateCoreConnectionAsync(ct);
            await migrations.ApplyAsync(connection, connections.CoreProvider, ct);
            Activate(await FirstRunStore.ReadAsync(connection, ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("The configured database could not be initialized ({ErrorType}). Setup remains locked.", ex.GetType().Name);
        }
        finally { _gate.Release(); }
    }

    private void Activate(FirstRunState state)
    {
        authentication.Apply(state.DefaultProvider);
        authentication.ApplyManaged(state.Managed ?? []);
        _step = state.Complete ? "complete" : "configure-authentication";
    }

    public async Task<IResult> StatusAsync() => Unavailable
        ? Results.Json(new { code = "DATABASE_UNAVAILABLE", message = "The saved database is unavailable. Check its connection and migration permissions, then retry." }, statusCode: 503)
        : Results.Ok(new
        {
            step = _step, configured = database.Current is not null,
            provider = database.Current?.Provider.ToString(), setupToken = Complete ? null : _token,
            configuredProviders = _step == "configure-authentication" ? await signInProviders.ListAsync() : []
        });

    public async Task<IResult> ConfigureDatabaseAsync(ConfigureDatabaseRequest request, bool replace, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (database.IsDeploymentManaged)
                return Conflict("The database is managed by deployment configuration.");
            if (replace ? !Complete : _step != "configure-database" || database.Current is not null)
                return Conflict("The database is already configured. Reload setup to continue.");

            var candidate = DatabaseSetup.Prepare(request.Provider, request.ConnectionString, database.DataDirectory);
            await using var connection = await connections.OpenConnectionAsync(candidate.Provider, candidate.ConnectionString, ct);
            await migrations.ApplyAsync(connection, candidate.Provider, ct);
            var state = await FirstRunStore.ReadAsync(connection, ct);
            if (replace && !state.Complete)
                return Conflict("The replacement database must already have an administrator.");
            await database.SaveAsync(DatabaseSetup.ForRuntime(candidate), replace, ct);
            connections.ResetConnections();
            Activate(state);
            return await StatusAsync();
        }
        catch (ValidationException ex) { return Invalid(ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Could not configure the selected database ({ErrorType}).", ex.GetType().Name);
            return Invalid(ex switch
            {
                ArgumentException or FormatException => "The connection string is invalid for this database provider.",
                IOException or UnauthorizedAccessException => "Check the application’s permission to write to its data folder.",
                _ => "Could not open or initialize the database. Check the connection, database name, and schema permissions."
            });
        }
        finally { _gate.Release(); }
    }

    public async Task<IResult> CreateAdminAsync(CreateFirstAdminRequest request, PasswordSignInService passwords,
        ISecretProvider secrets, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        string? pendingSecret = null;
        try
        {
            if (_step != "configure-authentication")
                return Conflict("Administrator setup is unavailable. Reload setup to see the current step.");

            var settings = request.Authentication ?? new AuthenticationRequest();
            var provider = settings.CreateProvider(await signInProviders.ListAsync());
            var admin = request.CreateUser(passwords);
            if (provider.SecretRef is not null)
            {
                pendingSecret = provider.SecretRef;
                try { await secrets.SetSecretAsync(provider.SecretRef, settings.ClientSecret!, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Could not store the sign-in client secret ({ErrorType}).", ex.GetType().Name);
                    return Invalid("The client secret could not be stored. Configure SECRETS_MASTER_KEY on the server and retry.");
                }
            }

            if (!await store.CreateAsync(admin, provider, ct))
            {
                await using var connection = await connections.CreateCoreConnectionAsync(ct);
                Activate(await FirstRunStore.ReadAsync(connection, ct));
                return Conflict("Setup was completed in another session. Sign in to continue.");
            }

            pendingSecret = null;
            Activate(new FirstRunState(true, provider, provider.Managed ? [provider] : []));
            return Results.Ok(new { created = true, step = _step, userName = admin.UserName });
        }
        catch (ValidationException ex) { return Invalid(ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Could not complete administrator setup ({ErrorType}).", ex.GetType().Name);
            return Invalid("Administrator setup could not be completed. Check database permissions and reload setup.");
        }
        finally
        {
            if (pendingSecret is not null) await ReconcileSecretAsync(secrets, pendingSecret);
            _gate.Release();
        }
    }

    private async Task ReconcileSecretAsync(ISecretProvider secrets, string reference)
    {
        // A disconnected client may have missed a successful commit. Only remove
        // this attempt's unique secret if the persisted provider does not use it.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await using var connection = await connections.CreateCoreConnectionAsync(timeout.Token);
            var state = await FirstRunStore.ReadAsync(connection, timeout.Token);
            if (state.Complete) Activate(state);
            if (state.DefaultProvider?.SecretRef != reference)
                await secrets.DeleteSecretAsync(reference, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Unable to reconcile the setup client secret ({ErrorType}).", ex.GetType().Name);
        }
    }

    private static IResult Conflict(string message) => Results.Conflict(new { code = "SETUP_LOCKED", message });
    private static IResult Invalid(string message) => Results.BadRequest(new { code = "SETUP_FAILED", message });
}
