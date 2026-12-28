namespace Intranet.Application.Abstractions;

public sealed record AiMessage(string Role, string Content);
public sealed record AiCompletionRequest(string Provider, string Model, IReadOnlyList<AiMessage> Messages, Guid? SiteId = null);

public interface IAiModelGateway
{
    Task<string> CompleteAsync(AiCompletionRequest request, CancellationToken cancellationToken);
}
