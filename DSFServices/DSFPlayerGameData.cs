using DSFServices.DDL.Models;
using QNetZ;
using System;
using System.Collections.Generic;

namespace DSFServices
{
	public class DSFPlayerGameData : IPlayerDataStore
	{
		public DSFPlayerGameData(PlayerInfo owner)
		{
			Owner = owner;

			CurrentGatheringId = uint.MaxValue;
			CurrentSession = null;
		}

		public readonly PlayerInfo Owner;

		public uint CurrentGatheringId { get; set; }
		public GameSessionKey CurrentSession { get; set; }
		internal (GameSessionKey Key, bool Private, long Until) LastRemovedSession { get; set; }
		internal (uint Id, long Deadline) CanceledInvasion { get; set; }
		internal (string Id, HashSet<Guid> Participants)? ScoringSession { get; set; }
		public PresenceElement CurrentPresence { get; set; }

		public void OnDropped()
		{
			// when player dropped, game data will be destroyed
			// so we need to remove player from game session and gatherings

			Services.MatchMakingManager.Disconnect(Owner.Client);
			PartySessions.UpdateGatheringParticipation(Owner, uint.MaxValue);
			GameSessions.UpdateSessionParticipation(Owner, null, false);
		}
	}

	public static class DSFPlayerInfoExtensions
	{
		public static DSFPlayerGameData GameData(this PlayerInfo plInfo)
		{
			return plInfo.GetData<DSFPlayerGameData>();
		}
	}
}
