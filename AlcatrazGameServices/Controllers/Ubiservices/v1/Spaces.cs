using Microsoft.AspNetCore.Mvc;

namespace Alcatraz.GameServices.Controllers.Ubiservices.V1
{
    [ApiController]
    [Route("v1/spaces")]
    public class SpacesController : ControllerBase
    {
        // ctOS Mobile's own settings, once per platform: where Quick Match goes and which pages it links to.
        [HttpGet("entities")]
        [HttpGet("{spaceId}/entities")]
        public IActionResult GetEntities()
        {
            return Ok(new
            {
                entities = new[]
                {
                    CompanionConfig("28494686-e7ff-44df-a4c9-fd492954ac65", "759e2089-9726-4519-ac61-e221146e1fff", "iPhone", "2014-11-18T21:23:47.723Z", 28),
                    CompanionConfig("51796b73-77f6-4ce0-8704-39c09af8c04a", "87987649-94f6-4641-a3db-68629a86703a", "android", "2014-11-18T21:24:21.077Z", 20),
                }
            });
        }

        private object CompanionConfig(string entityId, string spaceId, string platform, string lastModified, int revision)
        {
            var site = $"{Request.Scheme}://{Request.Host}";
            return new
            {
                entityId,
                spaceId,
                type = "wd_companion_config",
                name = "custom_config",
                tags = new[] { "configs", platform, "loadbalancer" },
                obj = new
                {
                    version = 1,
                    // priority is the weight when a platform has more than one network
                    game_networks = new
                    {
                        xbl = new[]
                        {
                            new { friendly_name = "ws_wdogs_x360_master", priority = 80 },
                            new { friendly_name = "ws_wdogs_xboxone_master", priority = 220 }
                        },
                        psn = new[]
                        {
                            new { friendly_name = "ws_wdogs_ps3_master", priority = 100 },
                            new { friendly_name = "ws_wdogs_ps4_master", priority = 410 }
                        },
                        wiiu = new[] { new { friendly_name = "ws_wdogs_wiiu_master", priority = 1 } },
                        @default = new[] { new { friendly_name = "ws_wdogs_pc_master", priority = 10 } }
                    },
                    urls = new
                    {
                        create_account = $"{site}/Account/SignUp",
                        forgot_password = $"{site}/Account/SignIn",
                        has_accepted_latest_tos = "{protocol}://{env}signupservice.ubi.com/PublicSignupService.svc/REST/HasAcceptedLatestTOS?genomeId={genomeId}&token={token}",
                        link_first_parties = "http://account.uplay.com",
                        support = "{protocol}://{env}secure.ubi.com/register/mobile/UplaySupport.aspx?genomeId={genomeId}&lang={language}&NextURL={nextUrl}",
                        single_sign_on = "{protocol}://{env}externalsso.ubi.com/{appId}/Authenticate?genomeId={genomeId}&ts={timestamp}&encryptedToken64={token}&sig={signature}",
                        app_data_url_base = "{protocol}://d14qrtl02zrws3.cloudfront.net/{appDataFileName}"
                    }
                },
                lastModified,
                revision
            };
        }
    }
}
