using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public static class SkillEndpoints
{
    public sealed record DraftRequest(SkillKind Kind, string FileName, string Markdown, Guid? Id, int? Version);

    public static void MapAdminSkills(this WebApplication app)
    {
        var admin = app.MapGroup("/api/v1/admin/skills").RequireAuthorization(policy => policy.RequireRole("GlobalAdmin"));
        admin.MapGet("", async (ISkillDocumentStore store, ISiteCollectionStore sites, ISubsiteStore subsites, CancellationToken ct) =>
        {
            var locations = new Dictionary<Guid, string>();
            foreach (var site in await sites.GetAllAsync(ct))
            {
                locations[site.Id] = "/sites/" + site.Slug;
                var children = await subsites.GetBySiteAsync(site.Id, ct);
                foreach (var child in children)
                {
                    var suffix = "";
                    var current = child;
                    for (var depth = 0; current != null && depth < 32; depth++)
                    {
                        suffix = "/subsites/" + current.Slug + suffix;
                        current = children.FirstOrDefault(c => c.Id == current.ParentSubsiteId);
                    }
                    locations[child.Id] = locations[site.Id] + suffix;
                }
            }
            return Results.Ok((await store.GetAllAsync(ct)).Select(s => new
            {
                skill = s, location = s.Scope == SkillScope.Global ? "Global" :
                    locations.GetValueOrDefault(s.SubsiteId ?? s.SiteId ?? Guid.Empty, "Unknown site")
            }));
        });
        admin.MapPost("", (DraftRequest request, ISkillDocumentStore store, ISkillGovernanceService skills,
            CancellationToken ct) => SaveAsync(null, request, store, skills, ct));
        admin.MapPost("/{skillId:guid}/approve", async (Guid skillId, int? version, ClaimsPrincipal user,
            ISkillGovernanceService skills, CancellationToken ct) =>
        {
            var approved = await skills.ApproveAsync(skillId, user.FindFirstValue(ClaimTypes.NameIdentifier)!,
                user.IsInRole("GlobalAdmin"), ct, version);
            return Results.Ok(new { approved.Id, approved.Status, approved.Version });
        });
    }

    public static void MapSkills(this RouteGroupBuilder group)
    {
        group.MapGet("/skills", async (SiteScope scope, ISkillGovernanceService skills, CancellationToken ct) =>
        {
            var active = await skills.EffectiveAsync(scope.Site.Id, scope.Ancestors.Select(s => s.Id), null, ct);
            return Results.Ok(active.Select(s => new
            {
                s.Id, s.Scope, s.SiteId, s.SubsiteId, s.Kind, s.FileName, s.PublishedMarkdown
            }));
        });
        group.MapGet("/skills/manage", async (SiteScope scope, IPermissionEvaluator permissions,
            ISkillDocumentStore store, CancellationToken ct) =>
        {
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            return Results.Ok((await store.GetAllAsync(ct)).Where(s => Matches(s, scope))
                .Select(s => new { skill = s, location = scope.Path }));
        });
        group.MapPost("/skills", async (SiteScope scope, DraftRequest request, IPermissionEvaluator permissions,
            ISkillDocumentStore store, ISkillGovernanceService skills, CancellationToken ct) =>
        {
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            return await SaveAsync(scope, request, store, skills, ct);
        });
    }

    private static SkillScope Level(SiteScope? scope) => scope is null ? SkillScope.Global :
        scope.SubsiteId is null ? SkillScope.SiteCollection : SkillScope.Subsite;

    private static bool Matches(SkillDocument skill, SiteScope? scope) => skill.Scope == Level(scope) &&
        skill.SiteId == scope?.Site.Id && skill.SubsiteId == scope?.SubsiteId && skill.AppId == null;

    private static async Task<IResult> SaveAsync(SiteScope? scope, DraftRequest request, ISkillDocumentStore store,
        ISkillGovernanceService skills, CancellationToken ct)
    {
        var name = request.FileName?.Trim() ?? "";
        if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) name += ".md";
        if (!Enum.IsDefined(request.Kind) || !Regex.IsMatch(name, @"\A[\p{L}\p{N}][\p{L}\p{N} ._-]{0,95}\.[mM][dD]\z") ||
            name.Equals("info.md", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(request.Markdown) ||
            request.Markdown.Length > 16000)
            throw new ValidationException("Enter a valid Markdown file name and up to 16,000 characters. The site maintains info.md.");
        var local = (await store.GetAllAsync(ct)).Where(s => Matches(s, scope)).ToList();
        SkillDocument skill;
        if (request.Id is Guid id)
        {
            skill = local.FirstOrDefault(s => s.Id == id) ?? throw new KeyNotFoundException("Skill not found.");
            if (skill.Version != request.Version || skill.FileName != name || skill.Kind != request.Kind)
                return Results.Conflict(new { detail = "Reload the skill before editing it." });
            skill.DraftMarkdown = request.Markdown.Trim();
        }
        else
        {
            if (local.Any(s => s.FileName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return Results.Conflict(new { detail = "Edit the existing skill with this name." });
            skill = new SkillDocument
            {
                Id = Guid.NewGuid(), SiteId = scope?.Site.Id, SubsiteId = scope?.SubsiteId, Scope = Level(scope),
                FileName = name, Kind = request.Kind, DraftMarkdown = request.Markdown.Trim(), Version = 0
            };
        }
        var saved = await skills.SaveDraftAsync(skill, ct);
        return Results.Accepted(value: new { saved.Id, saved.Version, saved.Status });
    }
}
