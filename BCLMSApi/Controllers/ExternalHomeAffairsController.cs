using BCLMSApi.Models;
using BCLMSApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace BCLMSApi.Controllers;

[ApiController]
[Route("api/external/home-affairs")]
public class ExternalHomeAffairsController(
    IFormalBusinessService applications,
    HomeAffairsLookupStore lookups,
    IHanisVerificationService hanis,
    ExternalHomeAffairsAuditStore audit,
    ExternalHomeAffairsAuthenticator authenticator,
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

    [HttpGet("persons/{idNumber}/lookup")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> SavedByPerson(string idNumber) => LookupByIdentityCore(idNumber, null);

    [HttpPost("persons/{idNumber}/lookup")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> LookupByPerson(string idNumber, [FromQuery] bool refresh = false, [FromBody] ExternalPersonLookupRequest? request = null)
        => LookupByIdentityCore(idNumber, request);

    private Task<IActionResult> LookupCore(int applicationId, bool refresh, bool savedOnly)
    {
        if (applicationId <= 0) return Task.FromResult<IActionResult>(BadRequest(new { message = "Select a valid application." }));
        return LookupCore(
            user => applications.GetInternalApplicationDetailAsync(applicationId, user),
            refresh, savedOnly, $"application {applicationId}");
    }

    private Task<IActionResult> LookupByIdentityCore(string idNumber, ExternalPersonLookupRequest? request)
    {
        if (string.IsNullOrWhiteSpace(idNumber)) return Task.FromResult<IActionResult>(BadRequest(new { message = "A person ID number is required." }));
        return LookupPersonCore(idNumber, request);
    }

    private async Task<IActionResult> LookupPersonCore(string idNumber, ExternalPersonLookupRequest? request)
    {
        if (!environment.IsDevelopment() && !Request.IsHttps)
            return StatusCode(StatusCodes.Status400BadRequest, new { message = "HTTPS is required." });

        var authenticatedClient = await authenticator.AuthenticateAsync(Request);
        if (authenticatedClient is null)
        {
            Response.Headers.WWWAuthenticate = "HMAC";
            return Unauthorized(new { message = "A valid signed external request is required." });
        }

        try
        {
            var cleanId = idNumber.Trim();
            var firstName = request?.FirstName?.Trim() ?? "";
            var lastName = request?.LastName?.Trim() ?? "";
            var applicantName = $"{firstName} {lastName}".Trim();
            var result = await hanis.LookupAsync(cleanId, applicantName, authenticatedClient.ExternalUserName);
            var idExists = result.Success == true && result.ErrorCode == 0 && string.Equals(result.IdNumber, cleanId, StringComparison.Ordinal);
            var nameMatches = HanisVerificationService.NamesMatch(result, applicantName);
            var isAlive = result.IsDeceased == false && result.IsIdBlocked == false && result.IsOnNpr == true;
            var reasons = new List<string>();
            if (!idExists) reasons.Add("The ID number was not found or could not be confirmed.");
            if (!nameMatches) reasons.Add("The Home Affairs name does not match the person’s first name and surname.");
            if (result.IsDeceased == true) reasons.Add("Home Affairs records the person as deceased.");
            if (result.IsIdBlocked == true) reasons.Add("Home Affairs records the ID as blocked.");
            if (result.IsOnNpr != true) reasons.Add("The person is not recorded as active on the population register.");
            var verified = idExists && nameMatches && isAlive;
            var reason = verified ? null : string.Join(" ", reasons);
            await audit.RecordAsync(authenticatedClient.ExternalSystemUserId, cleanId, applicantName, idExists, nameMatches, isAlive, verified, reason, result.HanisTransactionId);
            result.CanApprove = verified;
            result.VerificationMessage = verified ? "Verified: the ID, name and life-status checks passed." : reason ?? "Not Verified.";
            return Ok(new { verificationStatus = verified ? "Verified" : "Not Verified", verificationReason = reason, idExists, nameMatches, isAlive, result });
        }
        catch (ArgumentException error)
        {
            await audit.RecordAsync(authenticatedClient.ExternalSystemUserId, idNumber.Trim(), $"{request?.FirstName} {request?.LastName}".Trim(), false, false, false, false, error.Message, null);
            logger.LogError(error, "External Home Affairs person lookup failed for person ID {IdNumber}", idNumber);
            return StatusCode(StatusCodes.Status400BadRequest, new { message = error.Message, traceId = HttpContext.TraceIdentifier });
        }
        catch (Exception error)
        {
            logger.LogError(error, "Unexpected external Home Affairs person lookup failure for person ID {IdNumber}", idNumber);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Home Affairs lookup failed.", traceId = HttpContext.TraceIdentifier });
        }
    }

    private async Task<IActionResult> LookupCore(
        Func<UserTokenPayload, Task<InternalApplicationDetailResponse?>> loadApplication,
        bool refresh, bool savedOnly, string lookupDescription)
    {
        if (!environment.IsDevelopment() && !Request.IsHttps)
            return StatusCode(StatusCodes.Status400BadRequest, new { message = "HTTPS is required." });

        var authenticatedClient = await authenticator.AuthenticateAsync(Request);
        if (authenticatedClient is null)
        {
            Response.Headers.WWWAuthenticate = "HMAC";
            return Unauthorized(new { message = "A valid signed external request is required." });
        }

        try
        {
            var externalUser = new UserTokenPayload
            {
                UserId = authenticatedClient.ExternalSystemUserId,
                Username = authenticatedClient.ExternalUserName,
                DisplayName = authenticatedClient.ExternalUserDisplayName,
                Groups = ["External Home Affairs"],
                HasAllRegions = true
            };

            var application = await loadApplication(externalUser);
            if (application is null)
                return NotFound(new { message = "Application not found or unavailable." });

            var step = application.WorkflowSteps.OrderBy(s => s.SequenceNumber)
                .FirstOrDefault(s => !new[] { "Approved", "Completed", "Complete" }.Contains(s.Status.Trim(), StringComparer.OrdinalIgnoreCase));
            if (step is null || !step.StepName.Trim().Equals("Home Affairs Verification", StringComparison.OrdinalIgnoreCase)
                || !new[] { "Pending", "In progress", "Submitted", "Under Review", "Rejected" }.Contains(step.Status.Trim(), StringComparer.OrdinalIgnoreCase)
                || new[] { "Cancelled", "Canceled", "Completed", "Archived" }.Contains(application.Status.Trim(), StringComparer.OrdinalIgnoreCase))
                return BadRequest(new { message = "Identity lookup is available during the Home Affairs Verification step." });

            var result = await lookups.GetAsync(application, externalUser, refresh, savedOnly, authenticatedClient.ExternalSystemUserId);
            return result is null ? NoContent() : Ok(result);
        }
        catch (ArgumentException error)
        {
            logger.LogError(error, "External Home Affairs lookup failed for {LookupDescription}", lookupDescription);
            return StatusCode(StatusCodes.Status400BadRequest, new { message = error.Message, traceId = HttpContext.TraceIdentifier });
        }
        catch (Exception error)
        {
            logger.LogError(error, "Unexpected external Home Affairs lookup failure for {LookupDescription}", lookupDescription);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Home Affairs lookup failed.", traceId = HttpContext.TraceIdentifier });
        }
    }
}
