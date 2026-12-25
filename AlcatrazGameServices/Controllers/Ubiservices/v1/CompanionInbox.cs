using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Alcatraz.Context;
using Alcatraz.GameServices.Companion;
using Microsoft.AspNetCore.Mvc;

namespace Alcatraz.GameServices.Controllers.Companion
{
    // The contactUrl of every connection. Phones and PC games post here to reach each other.
    [ApiController]
    [Route("v1/companion/inbox")]
    public class CompanionInboxController(MainDbContext dbContext) : ControllerBase
    {
        [HttpPost("{connectionId}")]
        public async Task<IActionResult> Post(string connectionId, [FromBody] JsonObject body)
        {
            var from = await CompanionAuth.GetProfileIdAsync(dbContext, Request.Headers.Authorization);
            if (from == null) return Unauthorized();

            var target = CompanionConnections.Get(connectionId);
            if (target == null) return NotFound();

            string applicationId = Request.Headers["Ubi-AppId"];
            var delivered = await CompanionConnections.SendAsync(target, from, applicationId ?? CompanionConnections.AndroidAppId,
                body["messageType"]?.ToString() ?? "", body["message"]?.ToString() ?? "");
            return delivered ? Ok(new { }) : StatusCode(410);
        }
    }
}
