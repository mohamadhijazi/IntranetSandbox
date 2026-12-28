namespace Intranet.Application.Abstractions;

public interface ILocalizationService
{
    Task<IReadOnlyDictionary<string, string>> GetLabelsAsync(string locale, Guid? siteId, string defaultLocale, CancellationToken cancellationToken);
    Task<string?> ResolveAsync(string key, string locale, string siteDefaultLocale, Guid? siteId, CancellationToken cancellationToken);
    Task SaveAsync(Intranet.Domain.Entities.TranslationEntry entry, CancellationToken cancellationToken);
}
