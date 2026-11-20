using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class PrintModel(DeskQueries queries) : DeskPage
{
    public OrderView Work { get; private set; } = null!;
    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        try { Work = await queries.Order(id, ct); return Page(); }
        catch (Domain.DeskException) { return NotFound(); }
    }
}
