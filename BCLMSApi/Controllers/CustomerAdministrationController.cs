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
