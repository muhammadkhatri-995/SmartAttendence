using System.Security.Claims;
using SmartAttendance.Web.Models;

namespace SmartAttendance.Web.Infrastructure;

public static class UserPrincipalExtensions
{
    public const string FullNameClaim = "FullName";
    public const string ClassRoomClaim = "ClassRoomId";

    public static string GetUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("The signed-in user has no user id claim.");

    public static string GetFullName(this ClaimsPrincipal user) =>
        user.FindFirstValue(FullNameClaim) ?? user.Identity?.Name ?? "User";

    /// <summary>The class this class representative belongs to, or null for everyone else.</summary>
    public static int? GetClassRoomId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClassRoomClaim), out var id) ? (int?)id : null;

    public static string GetRoleLabel(this ClaimsPrincipal user) =>
        user.IsInRole(Roles.Admin) ? "Administrator"
        : user.IsInRole(Roles.ClassRep) ? "Class Representative"
        : user.IsInRole(Roles.Teacher) ? "Teacher"
        : user.IsInRole(Roles.AttendanceOperator) ? "Attendance Operator"
        : "User";
}