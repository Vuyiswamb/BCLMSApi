using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Transactions;
using BCLMSApi.Data;
using BCLMSApi.Models;
using BCLMSApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace BCLMSApi.Controllers;

[ApiController]
[Route("api/AssistedIntake")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AssistedIntakeController(AssistedIntakeRepository intakeRepository, IAuthService auth, IFormalBusinessService applications,
    WorkshopRepository workshopRepository, IUserTokenService tokens) : ControllerBase
{
    public static bool CanAssist(UserTokenPayload? user) => user is not null && !user.IsCustomer &&
        user.Groups.Any(group => new[] { "Super User", "Admin Officer", "Office Support" }.Contains(group, StringComparer.OrdinalIgnoreCase));

    private UserTokenPayload Staff() {
        var user = tokens.GetValidTokenPayload(Request.Headers.Authorization);
        if (!CanAssist(user)) throw new UnauthorizedAccessException("Office Support, Admin Officer or Super User access is required.");
        return user!;
    }

    private static TransactionScope Transaction() => new(TransactionScopeOption.Required,
        new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.Serializable, Timeout = TimeSpan.FromMinutes(2) },
        TransactionScopeAsyncFlowOption.Enabled);

    private static bool IsDuplicateUserException(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("UQ_Users_Username", StringComparison.OrdinalIgnoreCase)
                || (message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                    && message.Contains("dbo.Users", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<IActionResult> Execute(Func<Task<object>> action) {
        try { return Ok(await action()); }
        catch (UnauthorizedAccessException error) { return StatusCode(403, new { message = error.Message }); }
        catch (KeyNotFoundException error) { return NotFound(new { message = error.Message }); }
        catch (ArgumentException error) { return BadRequest(new { message = error.Message }); }
        catch (InvalidOperationException error) { return Conflict(new { message = error.Message }); }
        catch (WorkshopRepositoryException error) when (error.Number is 51001 or 51002 or 51003) { return BadRequest(new { message = error.Message }); }
    }

    [HttpGet]
    public Task<IActionResult> List() => Execute(async () => {
        var staff = Staff();
        return await intakeRepository.ListAsync(staff.UserId);
    });

    [HttpPost]
    public async Task<IActionResult> Start(AssistedRegistrationRequest request)
    {
        try
        {
            return await Execute(async () =>
            {
                var staff = Staff();
                if (!request.OwnerPresent)
                    throw new ArgumentException("Confirm that the business owner is present and has requested assistance.");

                var customer = request.Customer;
                if (customer is null ||
                    string.IsNullOrWhiteSpace(customer.FullName) || customer.FullName.Length > 150 ||
                    string.IsNullOrWhiteSpace(customer.IdNumber) || customer.IdNumber.Length > 80 ||
                    string.IsNullOrWhiteSpace(customer.Phone) || customer.Phone.Length > 40 ||
                    string.IsNullOrWhiteSpace(customer.Email) || customer.Email.Length > 80 ||
                    !new EmailAddressAttribute().IsValid(customer.Email))
                {
                    throw new ArgumentException("Enter the owner's name, ID or passport number, valid email address and phone number.");
                }

                using var transaction = Transaction();
                int customerId;
                if (request.ExistingCustomer)
                {
                    customerId = await intakeRepository.FindCustomerAsync(customer.Email)
                        ?? throw new KeyNotFoundException("No active Customer account was found for this email address.");
                }
                else
                {
                    // Create a normal customer account; never sign the operator in as the customer.
                    customerId = (await auth.RegisterCustomerAsync(customer, sendWelcomeEmail: false)).UserId;
                }

                var intakeId = await intakeRepository.CreateAsync(staff.UserId, customerId, customer.IdNumber, customer.Phone);
                transaction.Complete();
                return new { intakeId, message = "Customer account ready. The owner can sign in using their email address and password." };
            });
        }
        catch (InvalidOperationException error)
        {
            return Conflict(new { message = error.Message });
        }
        catch (Exception error) when (IsDuplicateUserException(error))
        {
            return Conflict(new
            {
                message = "An account with this email address already exists. Select Existing customer to continue with that account."
            });
        }
        catch (Exception)
        {
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { message = "Unable to start the assisted intake. Please try again or contact support." });
        }
    }

    [HttpGet("{intakeId:int}")]
    public Task<IActionResult> Get(int intakeId) => Execute(async () => {
        var staff = Staff();
        var intake = await Read(intakeId, staff);
        var businesses = await applications.GetCustomerBusinessesAsync(Customer(intake));
        var townships = await applications.GetTownshipsAsync();
        return new { intake.IntakeId, intake.FullName, intake.Email, intake.IdNumber, intake.Phone, intake.BusinessId, intake.ApplicationId,
            trackingNumber = intake.Response is null ? null : JsonSerializer.Deserialize<ApplicationSubmitResponse>(intake.Response)?.TrackingNumber,
            businesses = businesses.Where(business => townships.Any(township => township.TownshipId == business.TownshipId && InRegion(staff, township.RegionName))) };
    });

    [HttpPost("{intakeId:int}/business")]
    public Task<IActionResult> SaveBusiness(int intakeId, AssistedBusinessRequest request) => Execute(async () => {
        var staff = Staff();
        using var transaction = Transaction();
        var intake = await Read(intakeId, staff);
        if (intake.ApplicationId.HasValue) throw new ArgumentException("This intake already has an application.");
        CustomerBusinessResponse business;
        if (request.BusinessId.HasValue) {
            business = await applications.GetCustomerBusinessAsync(Customer(intake), request.BusinessId.Value)
                ?? throw new KeyNotFoundException("Business not found for this customer.");
            await CheckRegion(staff, business.TownshipId);
        } else {
            await CheckRegion(staff, request.Business.TownshipId);
            // A retry reuses the business already created for this intake.
            business = intake.BusinessId.HasValue
                ? await applications.GetCustomerBusinessAsync(Customer(intake), intake.BusinessId.Value) ?? throw new KeyNotFoundException()
                : await applications.CreateCustomerBusinessAsync(Customer(intake), request.Business);
        }
        await intakeRepository.LinkBusinessAsync(intakeId,business.BusinessId);
        transaction.Complete();
        return business;
    });

    [HttpPost("{intakeId:int}/workshop")]
    public Task<IActionResult> Workshop(int intakeId, AssistedWorkshopRequest request) => Execute(async () => {
        var staff = Staff();
        if (!request.AttendanceConfirmed) throw new ArgumentException("Confirm that the owner has attended the workshop.");
        using var transaction = Transaction();
        var intake = await Read(intakeId, staff);
        if (intake.ApplicationId.HasValue) throw new ArgumentException("This intake already has an application.");
        var business = await LinkedBusiness(intake, staff);
        await intakeRepository.RecordWorkshopAsync(intakeId,intake.CustomerUserId,business.BusinessId);
        transaction.Complete();
        return new { message = "Workshop attendance recorded." };
    });

    [HttpPost("{intakeId:int}/workshop-request")]
    public Task<IActionResult> RequestWorkshop(int intakeId, AssistedWorkshopRequest request) => Execute(async () => {
        var staff = Staff();
        var intake = await Read(intakeId, staff);
        if (intake.ApplicationId.HasValue) throw new ArgumentException("This intake already has an application.");
        var business = await LinkedBusiness(intake, staff);

        if (string.IsNullOrWhiteSpace(request.RequestedLicenceType))
            throw new ArgumentException("Select the non-Formal licence type for the workshop request.");
        if (request.RequestedLicenceType.Contains("Formal Business", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Workshop training is only required for non-Formal application types.");
        if (request.WorkshopMode is not ("Online" or "Physical"))
            throw new ArgumentException("Choose Online or Physical workshop attendance.");

        var requestId = await workshopRepository.CreateAsync(new WorkshopAttendanceRequestCreateRequest {
            BusinessId = business.BusinessId,
            RequestedLicenceType = request.RequestedLicenceType.Trim(),
            WorkshopMode = request.WorkshopMode,
            Notes = request.Notes
        }, intake.CustomerUserId);
        return await workshopRepository.GetByIdAsync(requestId)
            ?? throw new InvalidOperationException("Workshop request was created but could not be loaded.");
    });

    [HttpGet("{intakeId:int}/has-application")]
    public Task<IActionResult> HasApplication(int intakeId) => Execute(async () => {
        var staff = Staff();
        var intake = await Read(intakeId, staff);
        var business = await LinkedBusiness(intake, staff);
        return new { hasApplication = await applications.CustomerBusinessHasApplicationAsync(Customer(intake), business.BusinessId) };
    });

    [HttpPost("{intakeId:int}/application")]
    public Task<IActionResult> Submit(int intakeId, ApplicationSubmitRequest request) => Execute(async () => {
        var staff = Staff();
        var intake = await Read(intakeId, staff);
        var business = await LinkedBusiness(intake, staff);
        if (intake.Response is not null) return JsonSerializer.Deserialize<ApplicationSubmitResponse>(intake.Response)!;
        if (request.BusinessId != business.BusinessId) throw new ArgumentException("Select the business linked to this assisted intake.");
        var separateTradingLocation = request.LicenceType.Contains("Event", StringComparison.OrdinalIgnoreCase)
            || request.LicenceType.Contains("Food Vending", StringComparison.OrdinalIgnoreCase);
        var township = await CheckRegion(staff, separateTradingLocation ? request.TownshipId : business.TownshipId);
        request.TownshipId = township.TownshipId;
        request.RegionName = township.RegionName;
        request.AreaCategory = township.AreaCategory;
        request.WardNumber = township.WardNumber;
        request.ApplicantName = intake.FullName;
        request.Email = intake.Email;
        request.IdNumber = intake.IdNumber;
        request.Phone = intake.Phone;
        var result = await applications.SubmitApplicationAsync(request, intake.CustomerUserId);
        await intakeRepository.SaveApplicationAsync(intakeId,result.ApplicationId,JsonSerializer.Serialize(result));
        return result;
    });

    [HttpPost("{intakeId:int}/attachments")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public Task<IActionResult> Upload(int intakeId, [FromForm] AttachmentUploadRequest request) => Execute(async () => {
        var staff = Staff();
        var intake = await Read(intakeId, staff);
        await LinkedBusiness(intake, staff);
        if (!intake.ApplicationId.HasValue) throw new ArgumentException("Save the application before uploading documents.");
        var application = await applications.GetInternalApplicationDetailAsync(intake.ApplicationId.Value, Customer(intake))
            ?? throw new KeyNotFoundException("Application not found.");
        if (!InRegion(staff, application.RegionName)) throw new UnauthorizedAccessException("This application is outside your assigned regions.");
        return await applications.UploadAttachmentAsync(intake.ApplicationId.Value, request, Customer(intake));
    });

    private static bool InRegion(UserTokenPayload staff, string? region) => staff.IsSuperUser || staff.HasAllRegions ||
        (region is not null && staff.Regions.Contains(region, StringComparer.OrdinalIgnoreCase));

    private async Task<TownshipResponse> CheckRegion(UserTokenPayload staff, int? townshipId) {
        var township = (await applications.GetTownshipsAsync()).FirstOrDefault(item => item.TownshipId == townshipId)
            ?? throw new ArgumentException("Select a valid area / suburb.");
        if (!InRegion(staff, township.RegionName)) throw new UnauthorizedAccessException("This area is outside your assigned regions.");
        return township;
    }

    private static UserTokenPayload Customer(Intake intake) => new() { UserId = intake.CustomerUserId, DisplayName = intake.FullName,
        Username = intake.Email, Groups = ["Customer"] };

    private async Task<CustomerBusinessResponse> LinkedBusiness(Intake intake, UserTokenPayload staff) {
        if (!intake.BusinessId.HasValue) throw new ArgumentException("Select or register a business first.");
        var business = await applications.GetCustomerBusinessAsync(Customer(intake), intake.BusinessId.Value)
            ?? throw new KeyNotFoundException("Business not found for this customer.");
        await CheckRegion(staff, business.TownshipId);
        return business;
    }

    private async Task<Intake> Read(int intakeId, UserTokenPayload staff) {
        var row=await intakeRepository.GetAsync(intakeId,staff.UserId);return new Intake(row.IntakeId,row.CustomerUserId,row.FullName,row.Email,row.IdNumber,row.Phone,row.BusinessId,row.ApplicationId,row.Response);
    }

    private record Intake(int IntakeId, int CustomerUserId, string FullName, string Email, string IdNumber, string Phone, int? BusinessId, int? ApplicationId, string? Response);
}

public class AssistedRegistrationRequest {
    [Required] public RegisterCustomerRequest Customer { get; set; } = new();
    public bool ExistingCustomer { get; set; }
    public bool OwnerPresent { get; set; }
}
public class AssistedBusinessRequest {
    public int? BusinessId { get; set; }
    [Required] public CustomerBusinessSaveRequest Business { get; set; } = new();
}
public class AssistedWorkshopRequest {
    public bool AttendanceConfirmed { get; set; }
    public string RequestedLicenceType { get; set; } = string.Empty;
    public string WorkshopMode { get; set; } = "Physical";
    public string? Notes { get; set; }
}
