namespace Intranet.Domain.Entities;

public sealed class UserGroupMembership
{
    public required Guid Id { get; init; }
    public required Guid UserId { get; init; }
    public required Guid GroupId { get; init; }
}
