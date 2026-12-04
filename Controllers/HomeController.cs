using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartAttendance.Web.Models;

namespace SmartAttendance.Web.Controllers;

[AllowAnonymous]
public class HomeController : Controller
{
    public IActionResult Index()
    {
        if (User.Identity?.IsAuthenticated != true)
            return RedirectToAction("Login", "Account");

        if (User.IsInRole(Roles.Admin))
            return RedirectToAction("Index", "Classes");

        if (User.IsInRole(Roles.ClassRep))
            return RedirectToAction("Index", "Attendance");

        return RedirectToAction("AccessDenied", "Account");
    }
}