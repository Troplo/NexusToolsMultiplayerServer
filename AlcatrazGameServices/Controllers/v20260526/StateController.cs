using Alcatraz.DTO.Models.v20260526;
using Microsoft.AspNetCore.Mvc;
using QNetZ;

namespace Alcatraz.GameServices.Controllers.v20260526
{
    [ApiController]
    [Route("api/v{version}/state")]
    public class StateController : ControllerBase
    {
        [HttpGet("")]
        public IActionResult State()
        {
            var config = QConfiguration.Instance;
            var maintenance = config.MaintenanceConfig;
            return Ok(new StateResponse
            {
                environment = (Alcatraz.DTO.Models.v20260526.Environment)config.Environment,
                maintenanceConfig = new Alcatraz.DTO.Models.v20260526.MaintenanceConfig
                {
                    title = maintenance?.title ?? string.Empty,
                    message = maintenance?.message ?? string.Empty,
                    enabled = maintenance?.enabled ?? false
                },
                websiteBaseUrl = config.ServerBaseUrl,
                allowGuestAccounts = config.AllowGuestAccounts,
                allowRegistrations = config.AllowRegistrations
            });
        }
    }
}