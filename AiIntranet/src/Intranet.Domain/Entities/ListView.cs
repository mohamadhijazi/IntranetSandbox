using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class ListView
{
    public required Guid Id { get; init; }
    public required Guid ListId { get; init; }
    public string FilterJson { get; init; } = "{}";
    public string SortJson { get; init; } = "[]";
    public IReadOnlyList<string> VisibleFields { get; init; } = [];
    public ListViewType ViewType { get; init; } = ListViewType.Table;
    public int PageSize { get; init; } = 50;
}
