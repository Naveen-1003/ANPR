using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using NoPlate.Api.Auth;
using NoPlate.Api.Data;
using NoPlate.Api.Services;

namespace NoPlate.Api.Controllers;

/// <summary>Whole-database backup (csv, photos included) and restore (Admin only).</summary>
[ApiController, Route("api/v1/backup")]
public class BackupController(IBackupService backup, BackupTicketStore tickets, IActivityLogger audit, AppDbContext db) : ControllerBase
{
    /// <summary>Step 1 of taking a backup: get a one-time, 2-minute download link.</summary>
    [HttpPost("ticket"), Authorize(Roles = "Admin")]
    public IActionResult Ticket() => Ok(new { url = $"/api/v1/backup/download?ticket={tickets.Issue(User.Username())}" });

    /// <summary>Step 2: download the backup csv (streamed). Uses the one-time ticket instead of the Authorization header.</summary>
    [HttpGet("download"), AllowAnonymous]
    public async Task Download([FromQuery] string? ticket, CancellationToken ct)
    {
        var user = tickets.Redeem(ticket);
        if (user is null) { Response.StatusCode = StatusCodes.Status401Unauthorized; return; }

        var stamp = DateTime.UtcNow.AddMinutes(330).ToString("yyyy-MM-dd_HH-mm");
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=\"noplate-backup-{stamp}.csv\"";
        Response.Headers.CacheControl = "no-store";
        await backup.ExportAsync(Response.Body, ct);

        audit.Add("Backup", "Downloaded a full backup", "Database", user);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>Restore: send the backup csv as the request body (Content-Type text/csv). Records already present (same ID) are skipped; all or nothing.</summary>
    [HttpPost("import"), Authorize(Roles = "Admin"), DisableRequestSizeLimit, SkipFormBinding]
    public async Task<BackupImportResult> Import(CancellationToken ct) => await backup.ImportAsync(Request.Body, ct);
}

/// <summary>The backup body is read as a raw stream; stop MVC from trying to parse it as a form (a curl/urllib default content type) first.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SkipFormBindingAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var factories = context.ValueProviderFactories;
        for (var i = factories.Count - 1; i >= 0; i--)
            if (factories[i] is FormValueProviderFactory or JQueryFormValueProviderFactory or FormFileValueProviderFactory) factories.RemoveAt(i);
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
