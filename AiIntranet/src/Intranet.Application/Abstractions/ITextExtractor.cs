namespace Intranet.Application.Abstractions;

public interface ITextExtractor
{
    Task<string> ExtractTextAsync(string fileName, Stream source, CancellationToken cancellationToken);
}
