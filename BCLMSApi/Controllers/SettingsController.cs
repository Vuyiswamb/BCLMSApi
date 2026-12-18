using BCLMSApi.Data;
using BCLMSApi.Models;
using BCLMSApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace BCLMSApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SettingsController(ISystemSettingsService settingsService, IUserTokenService userTokenService, BankMePaymentService bankMe, InvoiceRepository invoices, IFormalBusinessService applications, ExternalSystemClientService externalSystems) : ControllerBase
{
    [HttpGet("external-systems")]
    public async Task<ActionResult<IReadOnlyList<ExternalSystemClientResponse>>> GetExternalSystems()
    {
        if (!userTokenService.IsSuperUserToken(Request.Headers.Authorization)) return Forbid();
        return Ok(await externalSystems.ListAsync());
    }

    [HttpPost("external-systems")]
    public async Task<ActionResult<ExternalSystemClientCreatedResponse>> CreateExternalSystem(ExternalSystemClientCreateRequest request)
    {
        var user = userTokenService.GetValidTokenPayload(Request.Headers.Authorization);
        if (user is null || !user.IsSuperUser) return Forbid();
        try { return Ok(await externalSystems.CreateAsync(request, user.UserId, user.DisplayName)); }
        catch (ArgumentException error) { return BadRequest(new { message = error.Message }); }
        catch (InvalidOperationException error) { return Conflict(new { message = error.Message }); }
    }

    [HttpPut("external-systems/{id:int}/active")]
    public async Task<ActionResult<ExternalSystemClientResponse>> SetExternalSystemActive(int id, [FromBody] ExternalSystemClientActiveRequest request)
    {
        if (!userTokenService.IsSuperUserToken(Request.Headers.Authorization)) return Forbid();
        var result = await externalSystems.SetActiveAsync(id, request.IsActive);
        return result is null ? NotFound() : Ok(result);
    }
    [HttpGet("bankme-diagnostics")]
    public ActionResult<BankMeDiagnostics> GetBankMeDiagnostics()
    {
        if (!userTokenService.IsSuperUserToken(Request.Headers.Authorization)) return Forbid();
        return Ok(bankMe.GetDiagnostics());
    }

    [HttpPost("bankme-diagnostics/test")]
    public async Task<ActionResult> TestBankMe([FromBody] BankMeDiagnosticsTestRequest request, CancellationToken cancellationToken)
    {
        var user = userTokenService.GetValidTokenPayload(Request.Headers.Authorization);
        if (user is null || !user.IsSuperUser) return Forbid();
        var application = await applications.GetInternalApplicationDetailAsync(request.ApplicationId, user);
        var invoice = await invoices.GetAsync(request.ApplicationId);
        if (application is null || invoice is null) return NotFound(new { message = "Application invoice not found." });
        try
        {
            var result = await bankMe.CreateTokenAsync(application, invoice, cancellationToken);
            return Ok(new { success = true, tokenReceived = !string.IsNullOrWhiteSpace(result.Token), iframeUrl = result.IframeUrl, origin = result.Origin, requestSummary = bankMe.LastRequestSummary });
        }
        catch (BankMeRequestException error)
        {
            return BadRequest(new { success = false, message = error.Message, providerStatus = error.StatusCode, providerReason = error.Reason, providerResponse = error.ResponseBody, requestSummary = bankMe.LastRequestSummary, exceptionType = error.GetType().Name, innerException = error.InnerException?.Message });
        }
        catch (InvalidOperationException error) { return BadRequest(new { success = false, message = error.Message, requestSummary = bankMe.LastRequestSummary, exceptionType = error.GetType().Name, innerException = error.InnerException?.Message }); }
        catch (Exception error) { return StatusCode(StatusCodes.Status502BadGateway, new { success = false, message = "The BankME diagnostic request failed before a response was received.", requestSummary = bankMe.LastRequestSummary, exceptionType = error.GetType().Name, exceptionMessage = error.Message, innerException = error.InnerException?.Message }); }
    }

    [HttpGet("email")]
    public async Task<ActionResult<EmailSettingsResponse>> GetEmailSettings()
    {
        if (!userTokenService.IsSuperUserToken(Request.Headers.Authorization))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Super User access is required to view settings." });
        }

        return Ok(await settingsService.GetEmailSettingsAsync());
    }

    [HttpPut("email")]
    public async Task<ActionResult<EmailSettingsResponse>> UpdateEmailSettings(EmailSettingsUpdateRequest request)
    {
        if (!userTokenService.IsSuperUserToken(Request.Headers.Authorization))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Super User access is required to update settings." });
        }

        return Ok(await settingsService.UpdateEmailSettingsAsync(request));
    }

    [HttpGet("hanis")]
    public async Task<ActionResult<HanisSettingsResponse>> GetHanisSettings()
    {
        if (!userTokenService.IsSuperUserToken(Request.Headers.Authorization)) return StatusCode(StatusCodes.Status403Forbidden, new { message = "Super User access is required to view settings." });
        return Ok(await settingsService.GetHanisSettingsAsync());
    }

    [HttpPut("hanis")]
    public async Task<ActionResult<HanisSettingsResponse>> UpdateHanisSettings(HanisSettingsUpdateRequest request)
    {
        if (!userTokenService.IsSuperUserToken(Request.Headers.Authorization)) return StatusCode(StatusCodes.Status403Forbidden, new { message = "Super User access is required to update settings." });
        return Ok(await settingsService.UpdateHanisSettingsAsync(request));
    }
}

public sealed class BankMeDiagnosticsTestRequest { public int ApplicationId { get; set; } }
public sealed class ExternalSystemClientActiveRequest { public bool IsActive { get; set; } }
