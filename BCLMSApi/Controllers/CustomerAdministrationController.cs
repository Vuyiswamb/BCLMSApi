using BCLMSApi.Data;
using BCLMSApi.Models;
using BCLMSApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace BCLMSApi.Controllers;

[ApiController]
[Route("api/customer-administration")]
public sealed class CustomerAdministrationController(
    CustomerAdministrationRepository repository,
    IFormalBusinessService businessService,
    IUserTokenService tokens) : ControllerBase
{
    private UserTokenPayload Admin()
    {
        var user = tokens.GetValidTokenPayload(Request.Headers.Authorization);
        if (user is null || (!user.IsSuperUser && !user.Groups.Contains("Admin Officer", StringComparer.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException("Administrator access is required.");
        return user;
    }

    [HttpGet("businesses")]
    public async Task<ActionResult<List<AdminCustomerBusinessResponse>>> List(CancellationToken cancellationToken)
    {
        try
        {
            var user = Admin();
            var townships = await businessService.GetTownshipsAsync();
            return Ok((await repository.ListBusinessesAsync(cancellationToken))
                .Where(item => InRegion(user, item.RegionName))
                .ToList());
        }
        catch (UnauthorizedAccessException error) { return StatusCode(403, new { message = error.Message }); }
    }

    [HttpGet("traders")]
    public async Task<ActionResult<List<AdminTraderResponse>>> Traders(CancellationToken cancellationToken)
    {
        try
        {
            var user = Admin();
            var traders = await repository.ListTradersAsync(cancellationToken);
            foreach (var trader in traders)
                trader.Businesses = trader.Businesses.Where(item => InRegion(user, item.RegionName)).ToList();
            return Ok(traders);
        }
        catch (UnauthorizedAccessException error) { return StatusCode(403, new { message = error.Message }); }
    }

    [HttpPost("traders/{userId:int}/businesses")]
    public async Task<ActionResult<AdminCustomerBusinessResponse>> CreateBusiness(int userId, AdminCustomerBusinessCreateRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var user = Admin();
            if (userId <= 0 || string.IsNullOrWhiteSpace(request.BusinessName) || request.BusinessName.Length > 200
                || string.IsNullOrWhiteSpace(request.PhysicalAddress) || request.PhysicalAddress.Length > 300)
                return BadRequest(new { message = "Business name and physical address are required." });
            var township = (await businessService.GetTownshipsAsync()).FirstOrDefault(item => item.TownshipId == request.TownshipId);
            if (township is null) return BadRequest(new { message = "Select a valid area / suburb." });
            if (!InRegion(user, township.RegionName)) return StatusCode(403, new { message = "This area is outside your assigned regions." });
            var result = await repository.CreateBusinessAsync(userId, request, cancellationToken);
            return result is null ? BadRequest(new { message = "The company could not be captured." }) : Ok(result);
        }
        catch (UnauthorizedAccessException error) { return StatusCode(403, new { message = error.Message }); }
    }

    [HttpGet("traders/{userId:int}/applications")]
    public async Task<ActionResult<List<AdminTraderApplicationResponse>>> TraderApplications(int userId, [FromQuery] int? businessId, CancellationToken cancellationToken)
    {
        try
        {
            var user = Admin();
            if (userId <= 0) return BadRequest(new { message = "Select a valid trader." });
            var trader = (await repository.ListTradersAsync(cancellationToken)).FirstOrDefault(item => item.UserId == userId);
            if (trader is null) return NotFound(new { message = "Trader not found." });
            if (businessId.HasValue && !trader.Businesses.Any(item => item.BusinessId == businessId.Value && InRegion(user, item.RegionName)))
                return NotFound(new { message = "Company not found." });
            var applications = await repository.ListTraderApplicationsAsync(userId, businessId, cancellationToken);
            if (!user.IsSuperUser && !user.HasAllRegions && !businessId.HasValue)
            {
                var visibleBusinessIds = trader.Businesses
                    .Where(item => InRegion(user, item.RegionName))
                    .Select(item => item.BusinessId)
                    .ToHashSet();
                applications = applications
                    .Where(item => !item.BusinessId.HasValue || visibleBusinessIds.Contains(item.BusinessId.Value))
                    .ToList();
            }
            return Ok(applications);
        }
        catch (UnauthorizedAccessException error) { return StatusCode(403, new { message = error.Message }); }
    }

    [HttpPut("businesses/{businessId:int}")]
    public async Task<ActionResult<AdminCustomerBusinessResponse>> Update(int businessId, AdminCustomerBusinessUpdateRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var user = Admin();
            if (businessId <= 0 || string.IsNullOrWhiteSpace(request.BusinessName) || request.BusinessName.Length > 200 || string.IsNullOrWhiteSpace(request.PhysicalAddress) || request.PhysicalAddress.Length > 300)
                return BadRequest(new { message = "Business name and physical address are required." });
            var township = (await businessService.GetTownshipsAsync()).FirstOrDefault(item => item.TownshipId == request.TownshipId);
            if (township is null) return BadRequest(new { message = "Select a valid area / suburb." });
            if (!InRegion(user, township.RegionName)) return StatusCode(403, new { message = "This area is outside your assigned regions." });
            var existing = (await repository.ListBusinessesAsync(cancellationToken)).FirstOrDefault(item => item.BusinessId == businessId);
            if (existing is null || !InRegion(user, existing.RegionName)) return NotFound(new { message = "Business not found." });
            var result = await repository.UpdateBusinessAsync(businessId, request, cancellationToken);
            return result is null ? NotFound(new { message = "Business not found." }) : Ok(result);
        }
        catch (UnauthorizedAccessException error) { return StatusCode(403, new { message = error.Message }); }
    }

    private static bool InRegion(UserTokenPayload user, string? region) => user.IsSuperUser || user.HasAllRegions || (region is not null && user.Regions.Contains(region, StringComparer.OrdinalIgnoreCase));
}
