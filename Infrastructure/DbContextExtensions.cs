using Microsoft.EntityFrameworkCore;
using SmartAttendance.Web.Data;
using SmartAttendance.Web.Models;

namespace SmartAttendance.Web.Infrastructure;

public static class DbContextExtensions
{
    /// <summary>The newest active class (legacy single-class helper).</summary>
    public static Task<ClassRoom?> CurrentClassAsync(this AppDbContext db, CancellationToken ct) =>
        db.ClassRooms.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderByDescending(c => c.AcademicYear)
            .ThenBy(c => c.ClassName)
            .ThenBy(c => c.Section)
            .FirstOrDefaultAsync(ct);

    /// <summary>A specific class, only if it is still active.</summary>
    public static Task<ClassRoom?> FindActiveClassAsync(this AppDbContext db, int classRoomId, CancellationToken ct) =>
        db.ClassRooms.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ClassRoomId == classRoomId && c.IsActive, ct);
}