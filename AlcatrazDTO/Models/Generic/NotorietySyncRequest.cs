namespace Alcatraz.DTO.Models.v20260526
{
    public class NotorietySyncRequest
    {
		public int delta { get; set; }
		public int points { get; set; }
		public uint sid { get; set; }
		public int gm { get; set; }
        public uint missionId { get; set; }
        public System.Guid requestId { get; set; }
    }
}