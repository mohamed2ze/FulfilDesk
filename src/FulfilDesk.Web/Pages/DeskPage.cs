using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FulfilDesk.Web.Pages;

public abstract class DeskPage : PageModel
{
    protected bool SafeError(Exception ex)
    {
        if (ex is not (DeskException or SourceFailure)) return false;
        ModelState.AddModelError("", ex.Message);
        return true;
    }
}
