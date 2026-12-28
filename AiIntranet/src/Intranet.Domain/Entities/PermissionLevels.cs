using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public static class PermissionLevels
{
    public const PermissionMask Read = PermissionMask.ViewPublished;
    public const PermissionMask Member = Read | PermissionMask.ViewDraftPreview | PermissionMask.Create | PermissionMask.Edit | PermissionMask.Delete;
    public const PermissionMask Editor = Member | PermissionMask.ApprovePublish | PermissionMask.ManageList;
    public const PermissionMask Owner = Editor | PermissionMask.ManagePermissions | PermissionMask.ManageSite;
    public static readonly IReadOnlyDictionary<string, PermissionMask> Profiles = new Dictionary<string, PermissionMask>
    {
        ["Read"] = Read, ["Member"] = Member, ["Editor"] = Editor, ["Owner"] = Owner,
        ["Service Super Access"] = Editor | PermissionMask.ManagePermissions
    };
}
