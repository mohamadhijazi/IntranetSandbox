namespace Intranet.Domain.Entities;

public sealed class ListSchemaMetadata
{
    public required Guid ListId { get; init; }
    public required string TableName { get; init; }
    public required IReadOnlySet<string> Columns { get; init; }
}
