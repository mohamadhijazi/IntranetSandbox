namespace Intranet.Domain.Entities;

public sealed class RoleEntity
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string NormalizedName { get; init; }
}
