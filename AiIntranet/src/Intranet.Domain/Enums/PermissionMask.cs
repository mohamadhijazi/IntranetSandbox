namespace Intranet.Domain.Enums;

[Flags]
public enum PermissionMask
{
    None = 0,
    ViewPublished = 1 << 0,
    ViewDraftPreview = 1 << 1,
    Create = 1 << 2,
    Edit = 1 << 3,
    Delete = 1 << 4,
    ApprovePublish = 1 << 5,
    ManageList = 1 << 6,
    ManagePermissions = 1 << 7,
    ManageSite = 1 << 8
}
