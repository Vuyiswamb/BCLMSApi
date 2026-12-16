using BCLMSApi.Models;
using BCLMSApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace BCLMSApi.Controllers;

[ApiController]
[Route("api/external/home-affairs")]
public class ExternalHomeAffairsController(
    IFormalBusinessService applications,
    HomeAffairsLookupStore lookups,
    ExternalHomeAffairsAuthenticator authenticator,
    IConfiguration configuration,
    ILogger<ExternalHomeAffairsController> logger,
    IHostEnvironment environment) : ControllerBase
{
    [HttpGet("applications/{applicationId:int}/lookup")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> Saved(int applicationId) => LookupCore(applicationId, false, true);

    [HttpPost("applications/{applicationId:int}/lookup")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> Lookup(int applicationId, [FromQuery] bool refresh = false)
        => LookupCore(applicationId, refresh, false);

    private async Task<IActionResult> LookupCore(int applicationId, bool refresh, bool savedOnly)
    {
        if (!environment.IsDevelopment() && !Request.IsHttps)
            return StatusCode(StatusCodes.Status400BadRequest, new { message = "HTTPS is required." });

        if (!authenticator.TryAuthenticate(Request))
        {
            Response.Headers.WWWAuthenticate = "HMAC";
            return Unauthorized(new { message = "A valid signed external request is required." });
        }

        if (applicationId <= 0)
            return BadRequest(new { message = "Select a valid application." });

        try
        {
            var externalUser = new UserTokenPayload
            {
                UserId = configuration.GetValue<int>("ExternalHomeAffairs:AuditUserId"),
                Username = $"external:{configuration["ExternalHomeAffairs:ClientId"]}",
                DisplayName = "External Home Affairs integration",
                Groups = ["External Home Affairs"],
                HasAllRegions = true
            };

            if (externalUser.UserId <= 0)
                throw new InvalidOperationException("ExternalHomeAffairs:AuditUserId is not configured.");

            var application = await applications.GetInternalApplicationDetailAsync(applicationId, externalUser);
            if (application is null)
                return NotFound(new { message = "Application not found or unavailable." });

            var step = application.WorkflowSteps.OrderBy(s => s.SequenceNumber)
                .FirstOrDefault(s => !new[] { "Approved", "Completed", "Complete" }.Contains(s.Status.Trim(), StringComparer.OrdinalIgnoreCase));
            if (step is null || !step.StepName.Trim().Equals("Home Affairs Verification", StringComparison.OrdinalIgnoreCase)
                || !new[] { "Pending", "In progress", "Submitted", "Under Review", "Rejected" }.Contains(step.Status.Trim(), StringComparer.OrdinalIgnoreCase)
                || new[] { "Cancelled", "Canceled", "Completed", "Archived" }.Contains(application.Status.Trim(), StringComparer.OrdinalIgnoreCase))
                return BadRequest(new { message = "Identity lookup is available during the Home Affairs Verification step." });

            var result = await lookups.GetAsync(application, externalUser, refresh, savedOnly);
            return result is null ? NoContent() : Ok(result);
        }
        catch (ArgumentException error)
        {
            logger.LogError(error, "External Home Affairs lookup failed for application {ApplicationId}", applicationId);
            return StatusCode(StatusCodes.Status400BadRequest, new { message = error.Message, traceId = HttpContext.TraceIdentifier });
        }
        catch (Exception error)
        {
            logger.LogError(error, "Unexpected external Home Affairs lookup failure for application {ApplicationId}", applicationId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Home Affairs lookup failed.", traceId = HttpContext.TraceIdentifier });
        }
    }
}
