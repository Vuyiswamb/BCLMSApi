using Microsoft.AspNetCore.Mvc;
using System.Reflection;

namespace BCLMSApi.Controllers;

[ApiController]
[Route("api/health")]
public class HealthController : ControllerBase
{
    [HttpGet]
    [HttpGet("database")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult CheckHealth()
    {
        return Ok(new { success = true, message = "We are good." });
    }

    [HttpGet("version")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Version()
    {
        var assembly = typeof(HealthController).Assembly;
        var filePath = assembly.Location;
        var fileVersion = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        var informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var buildUtc = string.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath)
            ? (DateTime?)null
            : System.IO.File.GetLastWriteTimeUtc(filePath);

        return Ok(new
        {
            assembly = assembly.GetName().Name,
            fileVersion,
            informationalVersion,
            buildUtc,
            environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Unknown"
        });
    }
}
