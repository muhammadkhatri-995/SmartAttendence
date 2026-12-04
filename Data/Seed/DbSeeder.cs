using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartAttendance.Models;
using SmartAttendance.Web.Infrastructure;
using SmartAttendance.Web.Models;

namespace SmartAttendance.Web.Data.Seed;

public class DbSeeder
{
    private readonly AppDbContext _db;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SeedOptions _options;
    private readonly ILogger<DbSeeder> _logger;

    public DbSeeder(
        AppDbContext db,
        RoleManager<IdentityRole> roleManager,
        UserManager<ApplicationUser> userManager,
        IOptions<SeedOptions> options,
        ILogger<DbSeeder> logger)
    {
        _db = db;
        _roleManager = roleManager;
        _userManager = userManager;
        _options = options.Value;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var pending = (await _db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            _logger.LogWarning(
                "Skipping seed: {Count} pending migration(s). Run 'dotnet ef database update' first.", pending.Count);
            return;
        }

        await SeedRolesAsync();
        await SeedSettingsAsync(ct);
        await SeedAdminAsync();
        await AssignLegacyRowsAsync(ct);
    }

    private async Task SeedRolesAsync()
    {
        foreach (var role in Roles.All)
        {
            if (await _roleManager.RoleExistsAsync(role)) continue;

            var result = await _roleManager.CreateAsync(new IdentityRole(role));
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Could not create role '{role}': {string.Join("; ", result.Errors.Select(e => e.Description))}");

            _logger.LogInformation("Created role {Role}", role);
        }
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        var existing = await _db.AppSettings.Select(s => s.Key).ToListAsync(ct);

        var missing = AppSettingKeys.Defaults
            .Where(d => !existing.Contains(d.Key))
            .Select(d => new AppSetting { Key = d.Key, Value = d.Value })
            .ToList();

        if (missing.Count == 0) return;

        _db.AppSettings.AddRange(missing);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Seeded {Count} default application setting(s)", missing.Count);
    }

    /// <summary>Only the administrator is seeded. CR accounts are created by the admin in the app.</summary>
    private async Task SeedAdminAsync()
    {
        if (string.IsNullOrWhiteSpace(_options.AdminEmail) || string.IsNullOrWhiteSpace(_options.AdminPassword))
        {
            _logger.LogInformation("Admin seed skipped: email or password not configured.");
            return;
        }

        var email = _options.AdminEmail.Trim();
        var user = await _userManager.FindByEmailAsync(email);

        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = _options.AdminFullName,
                IsActive = true
            };

            var create = await _userManager.CreateAsync(user, _options.AdminPassword);
            if (!create.Succeeded)
            {
                // Log Identity's descriptions only: never log the password itself.
                _logger.LogError("Admin seed failed for {Email}: {Errors}", email,
                    string.Join("; ", create.Errors.Select(e => e.Description)));
                return;
            }

            _logger.LogInformation("Created admin {Email}", email);
        }
        else if (!user.IsActive)
        {
            user.IsActive = true;
            await _userManager.UpdateAsync(user);
            _logger.LogInformation("Re-activated admin {Email}", email);
        }

        if (!await _userManager.IsInRoleAsync(user, Roles.Admin))
        {
            var add = await _userManager.AddToRoleAsync(user, Roles.Admin);
            if (!add.Succeeded)
                _logger.LogError("Could not add {Email} to role: {Errors}", email,
                    string.Join("; ", add.Errors.Select(e => e.Description)));
        }
    }

    /// <summary>
    /// Before multi-class support the app had one class. Teachers and subjects created back then have no
    /// class yet; give them to the oldest class once. New rows always get a class, so this is a no-op later.
    /// </summary>
    private async Task AssignLegacyRowsAsync(CancellationToken ct)
    {
        var firstClassId = await _db.ClassRooms
            .OrderBy(c => c.ClassRoomId)
            .Select(c => (int?)c.ClassRoomId)
            .FirstOrDefaultAsync(ct);

        if (firstClassId is null) return;

        var teachers = await _db.Teachers
            .Where(t => t.ClassRoomId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ClassRoomId, firstClassId), ct);

        var subjects = await _db.Subjects
            .Where(s => s.ClassRoomId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ClassRoomId, firstClassId), ct);

        if (teachers + subjects > 0)
            _logger.LogInformation(
                "Assigned {Teachers} teacher(s) and {Subjects} subject(s) to class {ClassRoomId}",
                teachers, subjects, firstClassId);
    }
}