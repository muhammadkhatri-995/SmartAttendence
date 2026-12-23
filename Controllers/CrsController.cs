using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SmartAttendance.Models;
using SmartAttendance.Web.Authorization;
using SmartAttendance.Web.Data;
using SmartAttendance.Web.Infrastructure;
using SmartAttendance.Web.Models;
using SmartAttendance.Web.ViewModels;

namespace SmartAttendance.Web.Controllers;

/// <summary>Admin-only: create and manage class representative accounts. A class can have at most 2.</summary>
[Authorize(Policy = PolicyNames.AdminOnly)]
public class CrsController : BaseController
{
    private const int MaxCrsPerClass = 2;

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ILogger<CrsController> _logger;

    public CrsController(AppDbContext db, UserManager<ApplicationUser> users, ILogger<CrsController> logger)
    {
        _db = db;
        _users = users;
        _logger = logger;
    }

    // ---------- List ----------
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var items = await _db.Users.AsNoTracking()
            .Where(u => u.ClassRoomId != null)
            .OrderBy(u => u.ClassRoom!.ClassName).ThenBy(u => u.ClassRoom!.Section).ThenBy(u => u.FullName)
            .Select(u => new CrListItem
            {
                UserId = u.Id,
                FullName = u.FullName,
                Email = u.Email ?? string.Empty,
                ClassRoomId = u.ClassRoomId!.Value,
                ClassLabel = u.ClassRoom!.ClassName + " - " + u.ClassRoom.Section + " (" + u.ClassRoom.AcademicYear + ")",
                Seat = u.CrSlot,
                IsActive = u.IsActive,
                CreatedAt = u.CreatedAt
            })
            .ToListAsync(ct);

        var classes = await _db.ClassRooms.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderByDescending(c => c.AcademicYear).ThenBy(c => c.ClassName).ThenBy(c => c.Section)
            .Select(c => new ClassSeatItem
            {
                ClassRoomId = c.ClassRoomId,
                Label = c.ClassName + " - " + c.Section + " (" + c.AcademicYear + ")",
                SeatsUsed = _db.Users.Count(u => u.ClassRoomId == c.ClassRoomId && u.CrSlot != null)
            })
            .ToListAsync(ct);

        return View(new CrIndexViewModel { Items = items, Classes = classes });
    }

    // ---------- Create ----------
    [HttpGet]
    public async Task<IActionResult> Create(int? classId, CancellationToken ct)
    {
        var vm = new CrCreateViewModel { ClassRoomId = classId ?? 0 };
        await FillClassesAsync(vm, ct);

        if (vm.Classes.Count == 0)
        {
            SetWarning("No class has a free seat. Add a class first, or deactivate a CR to free a seat.");
            return RedirectToAction(nameof(Index));
        }

        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CrCreateViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return await ShowCreateAsync(model, ct);

        var cls = await _db.ClassRooms.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ClassRoomId == model.ClassRoomId && c.IsActive, ct);
        if (cls is null)
        {
            ModelState.AddModelError(nameof(model.ClassRoomId), "Choose an active class.");
            return await ShowCreateAsync(model, ct);
        }

        var seat = await FreeSeatAsync(cls.ClassRoomId, ct);
        if (seat is null)
        {
            ModelState.AddModelError(string.Empty, $"This class already has {MaxCrsPerClass} class representatives.");
            return await ShowCreateAsync(model, ct);
        }

        var email = model.Email.Trim();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = model.FullName.Trim(),
            IsActive = true,
            ClassRoomId = cls.ClassRoomId,
            CrSlot = seat
        };

        IdentityResult create;
        try
        {
            create = await _users.CreateAsync(user, model.Password);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Two admins took the same seat at the same moment: the database constraint caught it.
            ModelState.AddModelError(string.Empty, "That seat was just taken. Please try again.");
            return await ShowCreateAsync(model, ct);
        }

        if (!create.Succeeded)
        {
            foreach (var e in create.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return await ShowCreateAsync(model, ct);
        }

        var role = await _users.AddToRoleAsync(user, Roles.ClassRep);
        if (!role.Succeeded)
        {
            await _users.DeleteAsync(user);
            ModelState.AddModelError(string.Empty,
                "Could not assign the CR role. Restart the app so the roles are seeded, then try again.");
            return await ShowCreateAsync(model, ct);
        }

        _logger.LogInformation("Admin created CR {UserId} for class {ClassRoomId}", user.Id, cls.ClassRoomId);
        SetSuccess($"CR account for {user.FullName} was created. Share the temporary password privately; they can change it after signing in.");
        return RedirectToAction(nameof(Index));
    }

    // ---------- Activate / deactivate ----------
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(string id, CancellationToken ct)
    {
        var user = await FindCrAsync(id);
        if (user is null) return NotFound();

        user.IsActive = false;
        user.CrSlot = null;                       // frees the seat
        await _users.UpdateAsync(user);
        await _users.UpdateSecurityStampAsync(user); // signs the CR out within about a minute

        _logger.LogInformation("Admin deactivated CR {UserId}", user.Id);
        SetSuccess($"{user.FullName} was deactivated and their seat is free.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(string id, CancellationToken ct)
    {
        var user = await FindCrAsync(id);
        if (user is null) return NotFound();

        var seat = await FreeSeatAsync(user.ClassRoomId!.Value, ct);
        if (seat is null)
        {
            SetError($"This class already has {MaxCrsPerClass} active class representatives. Deactivate one first.");
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = true;
        user.CrSlot = seat;

        try
        {
            await _users.UpdateAsync(user);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            SetError("That seat was just taken. Please try again.");
            return RedirectToAction(nameof(Index));
        }

        _logger.LogInformation("Admin activated CR {UserId}", user.Id);
        SetSuccess($"{user.FullName} was activated.");
        return RedirectToAction(nameof(Index));
    }

    // ---------- Edit ----------
    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var user = await FindCrAsync(id);
        if (user is null) return NotFound();

        return View(new CrEditViewModel
        {
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(string id, CrEditViewModel model)
    {
        if (id != model.UserId) return BadRequest();
        if (!ModelState.IsValid) return View(model);

        var user = await FindCrAsync(id);
        if (user is null) return NotFound();

        var email = model.Email.Trim();
        user.FullName = model.FullName.Trim();
        user.Email = email;
        user.UserName = email;

        try
        {
            var result = await _users.UpdateAsync(user);
            if (!result.Succeeded)
            {
                foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
                return View(model);
            }
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            ModelState.AddModelError(nameof(model.Email), "An account with this email already exists.");
            return View(model);
        }

        _logger.LogInformation("Admin updated CR {UserId}", user.Id);
        SetSuccess($"CR {user.FullName} updated.");
        return RedirectToAction(nameof(Index));
    }

    // ---------- Delete ----------
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id)
    {
        var user = await FindCrAsync(id);
        if (user is null) return NotFound();

        var name = user.FullName;
        var result = await _users.DeleteAsync(user);
        if (!result.Succeeded)
        {
            SetError("Could not delete this CR account. Deactivate instead.");
            return RedirectToAction(nameof(Index));
        }

        _logger.LogInformation("Admin deleted CR {UserId}", user.Id);
        SetSuccess($"CR {name} deleted.");
        return RedirectToAction(nameof(Index));
    }

    // ---------- Reset password ----------
    [HttpGet]
    public async Task<IActionResult> ResetPassword(string id)
    {
        var user = await FindCrAsync(id);
        if (user is null) return NotFound();

        return View(new CrResetPasswordViewModel { UserId = user.Id, DisplayName = user.FullName });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(CrResetPasswordViewModel model)
    {
        var user = await FindCrAsync(model.UserId);
        if (user is null) return NotFound();

        model.DisplayName = user.FullName;
        if (!ModelState.IsValid) return View(model);

        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var result = await _users.ResetPasswordAsync(user, token, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return View(model);
        }

        _logger.LogInformation("Admin reset the password of CR {UserId}", user.Id);
        SetSuccess($"Password for {user.FullName} was reset.");
        return RedirectToAction(nameof(Index));
    }

    // ---------- Helpers ----------
    /// <summary>Only class representatives can be managed here, never admins.</summary>
    private async Task<ApplicationUser?> FindCrAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var user = await _users.FindByIdAsync(id);
        return user is { ClassRoomId: not null } ? user : null;
    }

    private async Task<int?> FreeSeatAsync(int classRoomId, CancellationToken ct)
    {
        var used = await _db.Users.AsNoTracking()
            .Where(u => u.ClassRoomId == classRoomId && u.CrSlot != null)
            .Select(u => u.CrSlot!.Value)
            .ToListAsync(ct);

        for (var seat = 1; seat <= MaxCrsPerClass; seat++)
            if (!used.Contains(seat)) return seat;

        return null;
    }

    private async Task<IActionResult> ShowCreateAsync(CrCreateViewModel model, CancellationToken ct)
    {
        await FillClassesAsync(model, ct);
        return View(model);
    }

    private async Task FillClassesAsync(CrCreateViewModel vm, CancellationToken ct)
    {
        var rows = await _db.ClassRooms.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderByDescending(c => c.AcademicYear).ThenBy(c => c.ClassName).ThenBy(c => c.Section)
            .Select(c => new
            {
                c.ClassRoomId,
                Label = c.ClassName + " - " + c.Section + " (" + c.AcademicYear + ")",
                Used = _db.Users.Count(u => u.ClassRoomId == c.ClassRoomId && u.CrSlot != null)
            })
            .ToListAsync(ct);

        vm.Classes = rows
            .Where(r => r.Used < MaxCrsPerClass)
            .Select(r => new SelectListItem($"{r.Label} - {r.Used}/{MaxCrsPerClass} CRs", r.ClassRoomId.ToString()))
            .ToList();
    }
}