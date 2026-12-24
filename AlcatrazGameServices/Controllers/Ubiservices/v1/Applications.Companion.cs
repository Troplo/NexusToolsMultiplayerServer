using System.Linq;
using Alcatraz.GameServices.Companion;
using Microsoft.AspNetCore.Mvc;
using QNetZ;

namespace Alcatraz.GameServices.Controllers.Ubiservices.V1
{
    // ctOS Mobile gets a configuration of its own; it needs other services and sandboxes than the PC game.
    public partial class ApplicationsController
    {
        private static readonly string[] CompanionSwitches =
        {
            "Connection", "ContentFiltering", "Entities", "Event", "Everything", "ExtendSession", "FriendsLookup",
            "FriendsProposal", "FriendsRequest", "FriendsSuggestions", "KeepAlive", "Localization", "Messaging",
            "Presence", "Profiles", "SocialfeedRead", "SocialfeedWrite", "Uplay", "UplayFriends", "UplayPassport",
            "UplayWin", "UseNonBlockingHttpRequestsPS4", "Users",
        };

        private static readonly (string Name, string Path)[] CompanionResources =
        {
            ("all_profiles/entities", "/{version}/profiles/entities"),
            ("all_spaces/entities", "/{version}/spaces/entities"),
            ("certificates", "/{version}/certificates"),
            ("connections", "/{version}/profiles/{profileId}/connections"),
            ("events", "/{version}/profiles/{profileId}/events"),
            ("friends", "/{version}/profiles/me/friends"),
            ("profiles", "/{version}/profiles"),
            ("profiles/actions", "/{version}/profiles/{profileId}/actions"),
            ("profiles/entities", "/{version}/profiles/{profileId}/entities"),
            ("profiles/rewards", "/{version}/profiles/{profileId}/rewards"),
            ("spaces/actions", "/{version}/spaces/{spaceId}/actions"),
            ("spaces/entities", "/{version}/spaces/{spaceId}/entities"),
            ("spaces/rewards", "/{version}/spaces/{spaceId}/rewards"),
            ("wall", "/{version}/profiles/{profileId}/wall"),
            ("wall/comments", "/{version}/profiles/{profileId}/wall/{postId}/comments"),
            ("wall/likes", "/{version}/profiles/{profileId}/wall/{postId}/likes"),
            ("all_connections", "/{version}/profiles/connections"),
        };

        private static readonly string[] CompanionEvents =
        {
            "COMP_CURRENCY_EARN", "COMP_CURRENCY_SPEND", "COMP_END_APP_USE", "COMP_HEAT_EARNED", "COMP_HEAT_SPEND", "COMP_MM_STOP",
            "COMP_NOTIF_RECEIVE", "COMP_NOTIF_REPLY", "COMPCHALLENGE", "COMPSESSION", "context.start", "context.stop",
        };

        // One matchmaking sandbox per platform; they all end up at InterComController.
        private static readonly string[] CompanionNetworks =
        {
            "ws_wdogs_pc_master", "ws_wdogs_ps4_master", "ws_wdogs_ps3_master",
            "ws_wdogs_xboxone_master", "ws_wdogs_x360_master", "ws_wdogs_wiiu_master",
        };

        private bool IsCompanion(string applicationId) =>
            CompanionConnections.IsCompanionApp(applicationId) ||
            Request.Headers.UserAgent == "UbiServices_SDK_HTTP_Client_1.3.23.1_Android";

        private IActionResult CompanionConfiguration()
        {
            var baseUrl = QConfiguration.Instance.CompanionHttpBase;
            return Ok(new
            {
                configuration = new
                {
                    featuresSwitches = CompanionSwitches.Select(name => new { name, value = true }),
                    resources = new[] { new { name = "profiles2", url = baseUrl + "/{version}/profiles", version = 1 } },
                    gatewayResources = CompanionResources
                        .Select(x => new { url = baseUrl + x.Path, name = x.Name, version = 1 })
                        .Append(new { url = QConfiguration.Instance.CompanionWsBase, name = "websocket/server", version = 1 }),
                    sdkConfig = new { httpSafetySleepTime = 0, keepAliveTimeoutMin = 10, timeoutSec = 30 },
                    platformConfig = new
                    {
                        uplayGameCode = "WD",
                        applicationId = CompanionConnections.AndroidAppId,
                        spaceId = "375124ab-c707-42b3-a229-826184e33d2a",
                        platform = "ANDROID",
                        environment = "prod"
                    },
                    legacyUrls = new[]
                    {
                        new { url = "https://{env}friendsservice.ubi.com/friendsservice.svc/REST/", name = "friends" },
                        new { url = "https://{env}signupservice.ubi.com/PublicSignupService.svc/REST/", name = "signup" },
                        new { url = "https://{env}wspuplay-ext.ubi.com/UplayServices/ShareServices/GameClientServices.svc/REST/JSON/", name = "uplayShare" },
                        new { url = "https://{env}wspuplay-ext.ubi.com/UplayServices/WinServices/GameClientServices.svc/REST/JSON/", name = "uplayWin" },
                        new { url = "https://{env}wspuplay.ubi.com/UplayServices/ShareServices/ClientServices.svc/REST/JSON/", name = "uplayWinPlural" },
                    },
                    sandboxes = CompanionNetworks
                        .Select(name => new { name, friendlyName = name, url = $"{baseUrl}/{name}" })
                        .Append(new { name = "ws_wdogs_companion_lnch_a", friendlyName = "ws_wdogs_comp_master", url = baseUrl + "/WDOGS_COMPANION_LNCH_A" }),
                    events = new
                    {
                        queues = new[] { "A", "B", "C" }.Select(name => new { name, sendPeriodMilliseconds = 30000 }),
                        tags = CompanionEvents.Select(name => new { name, value = true })
                    },
                    punch = new { },
                    uplayServices = new[]
                    {
                        new { url = "https://secure.ubi.com/UplayServices/UplayFacade/DownloadServicesRESTXML.svc/REST/XML/?url", name = "DownloadServiceUrl" },
                        new { url = "http://static8.ubi.com/u/Uplay/", name = "DynContentBaseUrl" },
                        new { url = "http://static8.ubi.com/private/{env}/", name = "DynContentSecureBaseUrl" },
                        new { url = "http://static8.ubi.com/private/{env}/u/Uplay/Packages/linkapp/1.1/", name = "LinkappBaseUrl" },
                        new { url = "http://static8.ubi.com/private/{env}/u/Uplay/", name = "MovieBaseUrl" },
                        new { url = "http://static8.ubi.com/private/{env}/u/Uplay/Packages/1.5-Share-rc/", name = "PackageBaseUrl" },
                        new { url = "https://{env}uplay.ubi.com/UplayServices/UplayFacade/ProfileServicesFacadeRESTXML.svc/REST/", name = "WebServiceBaseUrl" },
                    }
                }
            });
        }
    }
}
