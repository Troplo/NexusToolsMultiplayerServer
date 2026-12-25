using System;
using System.Linq;
using System.Threading.Tasks;
using Alcatraz.Context;
using Alcatraz.GameServices.Companion;
using Microsoft.AspNetCore.Mvc;

namespace Alcatraz.GameServices.Controllers.Companion
{
    // ctOS Mobile player data. Everything is a GET with "?<record>.<key>=<value>" parameters, and the answers are
    // the app's own records under their four letter names (prog = progression, ctls = contacts, ...).
    [ApiController]
    [Route("WDOGS_COMPANION_LNCH_A/public/companionplayer/v1")]
    public class CompanionPlayerController(MainDbContext dbContext) : ControllerBase
    {
        private async Task<IActionResult> WithPlayer(Func<CompanionPlayer, object> action)
        {
            var profileId = await CompanionAuth.GetProfileIdAsync(dbContext, Request.Headers.Authorization);
            if (profileId == null) return Unauthorized();
            return Ok(await CompanionPlayerStore.UpdateAsync(dbContext, profileId, action));
        }

        private string Text(string key) => Request.Query[key].ToString();
        private int Number(string key) => int.TryParse(Request.Query[key], out var value) ? value : 0;

        private static object Contacts(CompanionPlayer player) =>
            new { values = player.contacts.Select(x => new { cntc = x }).ToArray() };

        // The app stays on its loading screen if any of the six is missing.
        [HttpGet("get_player_data")]
        public Task<IActionResult> GetPlayerData() => WithPlayer(player => new
        {
            xpdf = CompanionRules.LevelXp,
            prdf = CompanionRules.UpgradeCosts,
            acdf = CompanionRules.AchievementGoals,
            player.prog,
            player.achv,
            ctls = Contacts(player),
        });

        [HttpGet("submit_events")]
        public Task<IActionResult> SubmitEvents() => WithPlayer(player =>
        {
            CompanionRules.ApplyMatch(player, key => Number($"gmev.{key}"), DateTime.UtcNow);
            return new { player.prog, player.achv };
        });

        [HttpGet("buy_upgrade")]
        public Task<IActionResult> BuyUpgrade() => WithPlayer(player =>
        {
            CompanionRules.BuyUpgrades(player, tree => Number($"prup.{tree}lv"));
            return new { player.prog };
        });

        [HttpGet("get_contacts")]
        public Task<IActionResult> GetContacts() => WithPlayer(player => new { ctls = Contacts(player) });

        [HttpGet("add_contact")]
        public Task<IActionResult> AddContact() => WithPlayer(player =>
        {
            var contact = new CompanionContact { rmfr = Number("cntc.rmfr"), ctdl = Number("cntc.ctdl"), csid = Text("cntc.csid") };
            player.contacts.RemoveAll(x => x.csid == contact.csid);
            player.contacts.Add(contact);
            return new { cntc = contact };
        });

        [HttpGet("remove_contact")]
        public Task<IActionResult> RemoveContact() => WithPlayer(player =>
        {
            var contact = new CompanionContact { rmfr = Number("cntc.rmfr"), ctdl = Number("cntc.ctdl"), csid = Text("cntc.csid") };
            player.contacts.RemoveAll(x => x.csid == contact.csid);
            return new { cntc = contact };
        });

        // Sent when the notification settings change. No notifications are sent yet, so nothing is kept.
        [HttpGet("update_player_info")]
        public Task<IActionResult> UpdatePlayerInfo() => WithPlayer(_ => new
        {
            pifo = new
            {
                gmvs = Number("pifo.gmvs"),
                ntac = Number("pifo.ntac"),
                dtpe = Text("pifo.dtpe"),
                dtkn = Text("pifo.dtkn"),
                lgco = Text("pifo.lgco"),
                utos = Number("pifo.utos"),
                dtkh = Text("pifo.dtkh")
            }
        });

        // Codes are not supported yet, so rcss (success) is always 0.
        [HttpGet("redeem_code")]
        public Task<IActionResult> RedeemCode() => WithPlayer(player => new
        {
            rdcd = new
            {
                rcpr = Text("rdcd.rcpr"),
                rcvl = Text("rdcd.rcvl"),
                dtpe = Text("rdcd.dtpe"),
                lgco = Text("rdcd.lgco"),
                rcss = 0,
                rcms = "The code you entered is not valid.",
                rcpu = ""
            },
            player.prog,
        });

        // The PC game's "notify my mobile followers". Not supported yet: nobody is notified.
        [HttpPost("/WDOGS_COMPANION_LNCH_A/public/devicemessaging/v1/message_followers")]
        public Task<IActionResult> MessageFollowers() => WithPlayer(_ => new { fmss = new { succ = 1, flct = 0 } });
    }
}
