using System;

namespace Alcatraz.Context.Entities
{
    public class LeaderboardSample
    {
        public uint PlayerId { get; set; }
        public string EventKey { get; set; }
        public string Board { get; set; }
        public DateTime RecordedAt { get; set; }
        public int Value { get; set; }
    }
}
