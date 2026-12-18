using System;

namespace Alcatraz.Context.Entities
{
    // One native tracking event. Retaining its identity makes retries idempotent
    // and lets the PDA's weekly and monthly boards share the same source.
    public class LeaderboardSample
    {
        public uint PlayerId { get; set; }
        public string EventKey { get; set; }
        public string Board { get; set; }
        public DateTime RecordedAt { get; set; }
        public int Value { get; set; }
    }
}
