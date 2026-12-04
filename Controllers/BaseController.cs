using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SmartAttendance.Web.Infrastructure;

namespace SmartAttendance.Web.Controllers;

public abstract class BaseController : Controller
{
    /// <summary>Controllers that work on one class's data return true. They then use ClassId for every query.</summary>
    protected virtual bool RequiresClass => false;

    /// <summary>The class of the signed-in class representative. It comes from the signed auth cookie, never from the browser.</summary>
    protected int ClassId =>
        User.GetClassRoomId() ?? throw new InvalidOperationException("The signed-in user is not linked to a class.");

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (RequiresClass && User.GetClassRoomId() is null)
            context.Result = Forbid();

        base.OnActionExecuting(context);
    }

    protected IActionResult ClassUnavailable()
    {
        SetError("Your class is inactive or no longer exists. Please contact the administrator.");
        return Forbid();
    }

    protected void SetSuccess(string message) => TempData["Success"] = message;
    protected void SetError(string message) => TempData["Error"] = message;
    protected void SetWarning(string message) => TempData["Warning"] = message;
}