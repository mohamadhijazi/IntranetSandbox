using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;

namespace Intranet.Web.Hubs;

public sealed class IntranetHub(IPermissionEvaluator permissions) : Hub
{
    public Task JoinSiteGroup(string siteId) => JoinAsync(siteId, PermissionMask.ViewPublished);
    public Task JoinList(string listId) => JoinAsync(listId, PermissionMask.ViewPublished);
    public Task JoinWhiteboard(string boardId) => JoinAsync(boardId, PermissionMask.ViewPublished);

    public Task LeaveResource(string resourceId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(resourceId));

    private async Task JoinAsync(string resourceId, PermissionMask requiredPermission)
    {
        if (!Guid.TryParse(resourceId, out var resourceGuid) ||
            !Guid.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !await permissions.AuthorizeAsync(userId, resourceGuid, requiredPermission, Context.ConnectionAborted))
            throw new HubException("Access denied.");
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(resourceGuid.ToString("D")), Context.ConnectionAborted);
    }

    public static string GroupName(string resourceId) => $"resource:{resourceId.ToLowerInvariant()}";
}
