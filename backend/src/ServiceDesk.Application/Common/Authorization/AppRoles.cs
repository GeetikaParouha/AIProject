namespace ServiceDesk.Application.Common.Authorization;

public static class AppRoles
{
    public const string Employee = "Employee";
    public const string SupportAgent = "SupportAgent";
    public const string TeamLead = "TeamLead";
    public const string Administrator = "Administrator";

    public static readonly string[] All =
    [
        Employee,
        SupportAgent,
        TeamLead,
        Administrator,
    ];
}
