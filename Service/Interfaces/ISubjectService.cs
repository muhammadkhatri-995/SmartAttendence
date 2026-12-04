using SmartAttendance.Web.Infrastructure;
using SmartAttendance.Web.ViewModels;

namespace SmartAttendance.Web.Services.Interfaces;

/// <summary>Every method works on one class only (the class representative's own class).</summary>
public interface ISubjectService
{
    Task<PagedResult<SubjectListItem>> ListAsync(int classId, string? search, string status, int page, int pageSize, CancellationToken ct = default);
    Task<SubjectDetailsViewModel?> GetDetailsAsync(int classId, int id, CancellationToken ct = default);
    Task<SubjectFormViewModel?> GetFormAsync(int classId, int id, CancellationToken ct = default);
    Task<ServiceResult> CreateAsync(int classId, SubjectFormViewModel model, CancellationToken ct = default);
    Task<ServiceResult> UpdateAsync(int classId, SubjectFormViewModel model, CancellationToken ct = default);
    Task<ServiceResult> SetActiveAsync(int classId, int id, bool isActive, CancellationToken ct = default);
    Task<ServiceResult> DeleteAsync(int classId, int id, CancellationToken ct = default);
}