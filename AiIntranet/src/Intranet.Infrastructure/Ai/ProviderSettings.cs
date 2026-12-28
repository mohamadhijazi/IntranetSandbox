namespace Intranet.Infrastructure.Ai;

public sealed record ProviderSettings(bool Enabled, string BaseUrl, string[] AllowedModels, string? SecretRef);
