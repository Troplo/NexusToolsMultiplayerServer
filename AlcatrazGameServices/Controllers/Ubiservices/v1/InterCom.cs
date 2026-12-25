using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Alcatraz.Context;
using Alcatraz.GameServices.Companion;
using Microsoft.AspNetCore.Mvc;

namespace Alcatraz.GameServices.Controllers.Companion
{
    // Quick Match tickets. {network} is the platform's sandbox, e.g. ws_wdogs_pc_master.
    [ApiController]
    [Route("{network}/public/InterComProtocol")]
    public class InterComController(MainDbContext dbContext) : ControllerBase
    {
        private static int _lastTicket;

        // params is JSON inside a string: {"params": "{\"level\": 1, \"ticket_id\": 0, ...}"}
        [HttpPost("OpenMatchmakingTicket")]
        public async Task<IActionResult> OpenMatchmakingTicket([FromBody] JsonObject body)
        {
            var profileId = await CompanionAuth.GetProfileIdAsync(dbContext, Request.Headers.Authorization);
            if (profileId == null) return Unauthorized();

            int id = Interlocked.Increment(ref _lastTicket);
            CompanionMatchmaking.Start(profileId, id, IsNewSearch(body));
            return Ok(new { ticket = new { id, awt = 5 } });
        }

        [HttpPost("CloseMatchmakingTicket")]
        public async Task<IActionResult> CloseMatchmakingTicket()
        {
            var profileId = await CompanionAuth.GetProfileIdAsync(dbContext, Request.Headers.Authorization);
            if (profileId == null) return Unauthorized();

            CompanionMatchmaking.Cancel(profileId);
            return Ok(new { result = new { status = 0 } });
        }

        // A renewal repeats the previous ticket's id.
        private static bool IsNewSearch(JsonObject body)
        {
            try
            {
                return JsonNode.Parse(body?["params"]?.ToString() ?? "{}")?["ticket_id"]?.ToString() == "0";
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }
}
