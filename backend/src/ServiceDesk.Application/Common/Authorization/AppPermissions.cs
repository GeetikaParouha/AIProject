namespace ServiceDesk.Application.Common.Authorization;

/// <summary>
/// Explicit elevated permissions. Role membership alone (including Administrator) never grants these.
/// </summary>
public static class AppPermissions
{
    public const string SupportReadAll = "Support.ReadAll";
    public const string SupportManageAll = "Support.ManageAll";
    public const string ReportReadAll = "Report.ReadAll";
    public const string AuditRead = "Audit.Read";

    public static readonly IReadOnlyList<PermissionDefinition> Catalog =
    [
        new(SupportReadAll, "Read all tickets and queues regardless of team or assignment."),
        new(SupportManageAll, "Perform support actions on any ticket, with audit."),
        new(ReportReadAll, "View organization-wide reports and dashboards."),
        new(AuditRead, "Search restricted audit metadata."),
    ];
}

public sealed record PermissionDefinition(string Code, string Description);
