using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Security;

public static class DefaultSiteGroups
{
    public static IReadOnlyList<SecurityGroup> Create(Guid siteId) =>
    [
        new() { Id = Guid.NewGuid(), Name = "Read", Type = GroupType.NamedRole, SiteId = siteId, IsSystemGroup = true },
        new() { Id = Guid.NewGuid(), Name = "Member", Type = GroupType.NamedRole, SiteId = siteId, IsSystemGroup = true },
        new() { Id = Guid.NewGuid(), Name = "Owner", Type = GroupType.NamedRole, SiteId = siteId, IsSystemGroup = true },
        new() { Id = Guid.NewGuid(), Name = "Service Super Access", Type = GroupType.NamedRole, SiteId = siteId, IsSystemGroup = true }
    ];
}
