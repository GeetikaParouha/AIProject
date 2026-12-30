using ServiceDesk.Application.Common.Authorization;
using ServiceDesk.Application.Common.Models;

namespace ServiceDesk.UnitTests;

public sealed class AuthorizationPolicyTests
{
    [Theory]
    [InlineData(AppRoles.Employee, false)]
    [InlineData(AppRoles.SupportAgent, true)]
    [InlineData(AppRoles.TeamLead, true)]
    [InlineData(AppRoles.Administrator, true)]
    [InlineData("UnknownRole", false)]
    [InlineData("", false)]
    public void Elevated_permissions_are_limited_to_explicit_staff_and_admin_roles(
        string roleName,
        bool expected)
    {
        Assert.Equal(expected, RolePermissionPolicy.CanGrantElevatedPermissions(roleName));
    }

    [Fact]
    public void Fixed_role_set_matches_the_documented_roles()
    {
        Assert.Equal(
            ["Administrator", "Employee", "SupportAgent", "TeamLead"],
            AppRoles.All.OrderBy(role => role, StringComparer.Ordinal));
    }

    [Fact]
    public void Permission_catalog_contains_unique_non_empty_elevated_permissions()
    {
        Assert.Equal(
            ["Audit.Read", "Report.ReadAll", "Support.ManageAll", "Support.ReadAll"],
            AppPermissions.Catalog.Select(permission => permission.Code).OrderBy(code => code, StringComparer.Ordinal));
        Assert.Equal(
            AppPermissions.Catalog.Count,
            AppPermissions.Catalog.Select(permission => permission.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.All(AppPermissions.Catalog, permission => Assert.False(string.IsNullOrWhiteSpace(permission.Description)));
    }

    [Fact]
    public void Validation_error_carries_field_errors_for_problem_details()
    {
        var error = ServiceError.Validation(
            "One or more fields are invalid.",
            new Dictionary<string, string[]> { ["newPassword"] = ["Too short."] });

        Assert.Equal(400, error.Status);
        Assert.Equal("VALIDATION_FAILED", error.Code);
        Assert.True(error.Errors!.ContainsKey("newPassword"));
    }
}
