using System;
using System.Linq;
using RDVServices;
using QNetZ;
using QNetZ.Attributes;
using QNetZ.Interfaces;

namespace DSFServices.Services
{
    [RMCService(RMCProtocolId.NexusOnly, Name = "Tracking2Protocol")]
    public class Tracking2Service : RMCServiceBase
    {
        [RMCMethod(1, "GetStartupStats_V1")]
        public RMCResult GetStartupStats()
        { 
            using var db = DBHelper.GetDbContext();
            uint pid = Context.Client.PlayerInfo.PID;
            var points = db.Users.Where(u => u.Id == pid).Select(u => u.NotorietyPoints).SingleOrDefault();
            // Tracking2 expects a vector of (stat name, context, value, RDV date).
            return Result(new
            {
                stats = new[]
                {
                    new { name = LeaderboardStore.Notoriety, context = 0L, value = (long)points, date = DateTime.UtcNow }
                }.ToList()
            });
        }
    }
}