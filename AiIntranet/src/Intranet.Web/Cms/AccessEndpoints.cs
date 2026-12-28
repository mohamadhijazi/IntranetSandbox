using System.ComponentModel.DataAnnotations;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed record GroupRequest(string Name, GroupType Type);
public sealed record GrantRequest(Guid PrincipalId, PermissionPrincipalType PrincipalType, PermissionMask Mask);
public sealed record PermissionsRequest(bool Inherit, GrantRequest[] Entries);

public static class AccessEndpoints
{
    public static void MapAccess(this RouteGroupBuilder site)
    {
        site.MapGet("/people", async (PortalStore store, CancellationToken ct) => Results.Ok((await store.UsersAsync(ct))
            .Where(user => user.IsActive).Select(user => new { user.Id, user.UserName }).OrderBy(u => u.UserName)));

        site.MapGet("/groups", async (SiteScope scope, ISecurityGroupStore groups, PortalStore store, IPermissionEvaluator permissions, CancellationToken ct) =>
        {
            var manage = await permissions.AuthorizeAsync(scope.Actor, scope.Site.Id, PermissionMask.ManagePermissions, ct);
            var memberships = manage ? await store.MembershipsAsync(ct) : [];
            var visible = (await groups.GetGroupsAsync(ct)).Where(g => g.SiteId == scope.Site.Id);
            return Results.Ok(visible.Select(g => new { g.Id, g.Name, g.Type, g.IsSystemGroup, members = memberships.Where(m => m.GroupId == g.Id).Select(m => m.UserId) }));
        });
        site.MapPost("/groups", async (SiteScope scope, GroupRequest request, ISecurityGroupStore groups, IPermissionEvaluator permissions, CancellationToken ct) =>
        {
            await RequireGroupAdmin(scope, permissions, ct);
            var name = SiteEndpoints.Title(request.Name);
            if (!Enum.IsDefined(request.Type)) throw new ValidationException("Unknown group type.");
            if ((await groups.GetGroupsAsync(ct)).Any(g => g.SiteId == scope.Site.Id && g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("This site already has a group with that name.");
            var group = new SecurityGroup { Id = Guid.NewGuid(), Name = name, SiteId = scope.Site.Id, Type = request.Type, CreatedUtc = DateTimeOffset.UtcNow };
            await groups.CreateGroupAsync(group, ct);
            return Results.Created(scope.Api + "/groups/" + group.Id, group);
        });
        site.MapPut("/groups/{groupId:guid}/members/{userId:guid}", ChangeMemberAsync);
        site.MapDelete("/groups/{groupId:guid}/members/{userId:guid}", ChangeMemberAsync);

        foreach (var prefix in new[] { "", "/lists/{listId}", "/libraries/{libraryId}", "/pages/{pageSlug}",
            "/lists/{listId}/items/{itemId:guid}", "/libraries/{libraryId}/items/{itemId:guid}" })
        {
            site.MapGet(prefix + "/permissions", ReadAccessAsync);
            site.MapPut(prefix + "/permissions", SaveAccessAsync);
        }
    }

    private static async Task RequireGroupAdmin(SiteScope scope, IPermissionEvaluator permissions, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(scope.Actor, scope.Site.Id, PermissionMask.ManagePermissions, ct))
            throw new UnauthorizedAccessException("Managing site groups requires site-level permission.");
    }

    private static async Task<IResult> ChangeMemberAsync(SiteScope scope, Guid groupId, Guid userId, HttpContext context,
        ISecurityGroupStore groups, IUserAccountStore users, PortalStore store, IPermissionEvaluator permissions, CancellationToken ct)
    {
        await RequireGroupAdmin(scope, permissions, ct);
        var group = await groups.GetGroupByIdAsync(groupId, ct);
        if (group?.SiteId != scope.Site.Id || await users.FindByIdAsync(userId, ct) is not { IsActive: true }) return Results.NotFound();
        if (group.IsSystemGroup && group.Name is "Owner" or "Service Super Access" &&
            !await permissions.AuthorizeAsync(scope.Actor, scope.Site.Id, PermissionMask.ManageSite, ct)) return Results.Forbid();
        await store.SetMemberAsync(groupId, userId, HttpMethods.IsPut(context.Request.Method), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ReadAccessAsync(SiteScope scope, ISecurityGroupStore groups, IPermissionEvaluator permissions, CancellationToken ct)
    {
        await permissions.RequireAsync(scope, PermissionMask.ManagePermissions, ct);
        var resource = await groups.GetSecurableObjectAsync(scope.ResourceId, ct) ?? throw new KeyNotFoundException();
        var source = resource;
        var visited = new HashSet<Guid>();
        while (!source.HasUniquePermissions && source.ParentId is Guid parent && visited.Add(source.Id))
            source = await groups.GetSecurableObjectAsync(parent, ct) ?? throw new KeyNotFoundException();
        var grants = await groups.GetPermissionsAsync(source.Id, ct);
        return Results.Ok(new
        {
            resource.Id, resource.ParentId, inherited = !resource.HasUniquePermissions, sourceId = source.Id,
            manageGroups = await permissions.AuthorizeAsync(scope.Actor, scope.Site.Id, PermissionMask.ManagePermissions, ct),
            levels = PermissionLevels.Profiles.Select(level => new { name = level.Key, mask = (int)level.Value }),
            actions = Enum.GetValues<PermissionMask>().Where(p => p != PermissionMask.None).Select(p => new { name = p.ToString(), mask = (int)p }),
            entries = grants.Select(g => new { g.PrincipalType, g.PrincipalId, mask = (int)g.Mask })
        });
    }

    private static async Task<IResult> SaveAccessAsync(SiteScope scope, PermissionsRequest request, ISecurityGroupStore groups,
        IUserAccountStore users, IPermissionEvaluator permissions, PortalStore store, CancellationToken ct)
    {
        await permissions.RequireAsync(scope, PermissionMask.ManagePermissions, ct);
        var resource = await groups.GetSecurableObjectAsync(scope.ResourceId, ct) ?? throw new KeyNotFoundException();
        var available = await permissions.GetMaskAsync(scope.Actor, scope.ResourceId, ct);
        var entries = new List<PermissionEntry>();
        if (!request.Inherit)
        {
            foreach (var grant in request.Entries ?? [])
            {
                if (grant.Mask == PermissionMask.None || (grant.Mask & ~available) != 0 ||
                    entries.Any(e => e.PrincipalType == grant.PrincipalType && e.PrincipalId == grant.PrincipalId.ToString("D")))
                    throw new ValidationException("Remove duplicate grants and assign only permissions you hold.");
                var valid = grant.PrincipalType switch
                {
                    PermissionPrincipalType.Group => (await groups.GetGroupByIdAsync(grant.PrincipalId, ct))?.SiteId == scope.Site.Id,
                    PermissionPrincipalType.User => await users.FindByIdAsync(grant.PrincipalId, ct) is { IsActive: true },
                    _ => false
                };
                if (!valid) throw new ValidationException("Choose an active user or group belonging to this site.");
                entries.Add(new PermissionEntry { Id = Guid.NewGuid(), SecurableObjectId = resource.Id,
                    PrincipalId = grant.PrincipalId.ToString("D"), PrincipalType = grant.PrincipalType, Mask = grant.Mask });
            }
            if (!entries.Any(e => e.Mask.HasFlag(PermissionMask.ManagePermissions | PermissionMask.ViewPublished)))
                throw new ValidationException("Keep at least one principal with access to manage permissions.");
        }
        await store.ReplacePermissionsAsync(resource, request.Inherit, entries, ct);
        return Results.NoContent();
    }
}
