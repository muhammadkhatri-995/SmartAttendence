using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartAttendance.Web.Authorization;
using SmartAttendance.Web.Infrastructure;
using SmartAttendance.Web.Services.Interfaces;
using SmartAttendance.Web.ViewModels;

namespace SmartAttendance.Web.Controllers;

[Authorize(Policy = PolicyNames.AdminOnly)]
public class ClassesController : BaseController
{
    private const int PageSize = 10;
    private readonly IClassRoomService _classes;

    public ClassesController(IClassRoomService classes) => _classes = classes;

    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? status, int page = 1, CancellationToken ct = default)
    {
        var normalized = QueryHelpers.NormalizeStatus(status);
        var vm = new ClassIndexViewModel
        {
            Search = search?.Trim(),
            Status = normalized,
            Result = await _classes.ListAsync(search, normalized, page, PageSize, ct)
        };
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var vm = await _classes.GetDetailsAsync(id, ct);
        return vm is null ? NotFound() : View(vm);
    }

    [HttpGet]
    public IActionResult Create()
    {
        var year = DateTime.Now.Year;
        return View(new ClassFormViewModel
        {
            Section = "A",
            Semester = 1,
            AcademicYear = $"{year}-{year + 1}"
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ClassFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(model);

        var result = await _classes.CreateAsync(model, ct);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Error!);
            return View(model);
        }

        SetSuccess($"Class '{model.ClassName.Trim()}' was created.");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var vm = await _classes.GetFormAsync(id, ct);
        return vm is null ? NotFound() : View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ClassFormViewModel model, CancellationToken ct)
    {
        if (id != model.Id) return BadRequest();
        if (!ModelState.IsValid) return View(model);

        var result = await _classes.UpdateAsync(model, ct);
        if (result.IsNotFound) return NotFound();
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Error!);
            return View(model);
        }

        SetSuccess("Class was updated.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Activate(int id, CancellationToken ct) => ToggleAsync(id, true, ct);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Deactivate(int id, CancellationToken ct) => ToggleAsync(id, false, ct);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var result = await _classes.DeleteAsync(id, ct);
        if (result.IsNotFound) return NotFound();

        if (result.Succeeded) SetSuccess("Class was deleted.");
        else SetError(result.Error!);

        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ToggleAsync(int id, bool active, CancellationToken ct)
    {
        var result = await _classes.SetActiveAsync(id, active, ct);
        if (result.IsNotFound) return NotFound();

        SetSuccess(active ? "Class was activated." : "Class was deactivated.");
        return RedirectToAction(nameof(Index));
    }
}