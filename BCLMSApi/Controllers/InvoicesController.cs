using System.Text.Json;
using BCLMSApi.Data;
using BCLMSApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace BCLMSApi.Controllers;

[ApiController]
[Route("api/invoices")]
public class InvoicesController(InvoiceRepository repository, IUserTokenService tokens, IFormalBusinessService applications, BankMePaymentService bankMe) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult> Save(InvoiceRequest request)
    {
        if (tokens.GetValidTokenPayload(Request.Headers.Authorization) is null) return Unauthorized();
        if (request.ApplicationId <= 0 || request.Lines.Count == 0)
        {
            return BadRequest(new { message = "A valid application and at least one invoice line are required." });
        }

        try
        {
            await repository.SaveAsync(request.ApplicationId, request.PaymentReference, request.GlAccountNumber, JsonSerializer.Serialize(request.Lines));
            return Ok();
        }
        catch (InvalidOperationException error)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = error.Message });
        }
    }
    [HttpGet("{applicationId:int}")]
    public async Task<ActionResult> Get(int applicationId)
    {
        var user = tokens.GetValidTokenPayload(Request.Headers.Authorization);

        if (user is null) return Unauthorized();
        var application = await applications.GetInternalApplicationDetailAsync(applicationId, user);
        if (application is null) return NotFound();
        var invoice = await repository.GetAsync(applicationId);

        // Assisted applications used to skip invoice creation. Backfill an
        // outstanding invoice for completed applications so the owner can pay
        // without requiring an official to recreate the invoice manually.
        if (invoice is null && IsPaymentEligible(application.Status) && application.ApplicationFee is > 0)
        {
            const string glAccountNumber = "000000000081171206861";
            var line = new InvoiceLineRequest
            {
                ItemCode = application.LicenceType,
                Description = "Application fee",
                Amount = application.ApplicationFee.Value,
            };
            await repository.SaveAsync(applicationId, application.TrackingNumber, glAccountNumber, JsonSerializer.Serialize(new[] { line }));
            invoice = await repository.GetAsync(applicationId);
        }

        return invoice is null ? Ok(new { paymentReference = "", glAccountNumber = "", paymentStatus = "Unavailable", lines = Array.Empty<object>() }) : Ok(invoice);

    }

    private static bool IsPaymentEligible(string? status) =>
        status is not null && new[] { "approved", "completed", "complete", "licence issued" }
            .Contains(status.Trim(), StringComparer.OrdinalIgnoreCase);

    [HttpPost("{applicationId:int}/bankme-token")]
    public async Task<ActionResult<BankMeTokenResponse>> CreateBankMeToken(int applicationId, CancellationToken cancellationToken)
    {
        var user = tokens.GetValidTokenPayload(Request.Headers.Authorization);
        if (user is null) return Unauthorized();
        if (!user.IsCustomer) return Forbid();
        var application = await applications.GetInternalApplicationDetailAsync(applicationId, user);
        var invoice = await repository.GetAsync(applicationId);
        if (application is null || invoice is null) return NotFound(new { message = "Application invoice not found." });

        try { return Ok(await bankMe.CreateTokenAsync(application, invoice, cancellationToken)); }
        catch (InvalidOperationException error) { return BadRequest(new { message = error.Message }); }
    }

    [HttpPost("bankme-webhook")]
    [IgnoreAntiforgeryToken]
    public async Task<ActionResult> BankMeWebhook(CancellationToken cancellationToken)
    {
        await using var bodyStream = new MemoryStream();
        await Request.Body.CopyToAsync(bodyStream, cancellationToken);
        var rawBody = bodyStream.ToArray();
        if (!bankMe.IsValidWebhook(rawBody, Request.Headers["X-Webhook-Signature"].FirstOrDefault())) return Unauthorized();
        BankMeWebhookPayload? payload;
        try { payload = JsonSerializer.Deserialize<BankMeWebhookPayload>(rawBody, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
        catch (JsonException) { return BadRequest(); }
        if (payload is null || string.IsNullOrWhiteSpace(payload.GroupReference) || string.IsNullOrWhiteSpace(payload.Status)) return BadRequest();
        await bankMe.CompleteWebhookAsync(payload.GroupReference, payload.PaymentUuid, payload.Status, payload.TotalAmount);
        return Ok();
    }
    [HttpGet("{applicationId:int}/transactions")]
    public async Task<ActionResult> Transactions(int applicationId)
    { if (tokens.GetValidTokenPayload(Request.Headers.Authorization) is null) return Unauthorized(); return Ok(await repository.GetTransactionsAsync(applicationId)); }
    [HttpPost("{applicationId:int}/confirm-payment")]
    public async Task<ActionResult> Confirm(int applicationId)
    { var user = tokens.GetValidTokenPayload(Request.Headers.Authorization); if (user is null || user.IsCustomer) return Forbid(); return await repository.ConfirmAsync(applicationId, user.UserId) ? Ok() : NotFound(); }
}
public class InvoiceRequest{public int ApplicationId{get;set;}public string PaymentReference{get;set;}="";public string GlAccountNumber{get;set;}="";public List<InvoiceLineRequest> Lines{get;set;}=[];}
public class InvoiceLineRequest{public string ItemCode{get;set;}="";public string Description{get;set;}="";public decimal Amount{get;set;}}
