using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using DSFServices.DDL.Models;
using QNetZ;
using QNetZ.DDL;
using RDVServices;

namespace DSFServices.Services
{
	public class MatchMakingRequest
	{
		public uint PID { get; set; }
		public QClient Client { get; set; }
		public PlayerSuggestionData Data { get; set; }
		public int RequestId { get; set; }
	}

	public class MatchResultData
	{
		public uint mission_id { get; set; }
		public int bounty_level { get; set; }
		public int xp { get; set; }
		public uint host_request_id { get; set; }
		public uint assignation_id { get; set; }
		public int sub_mission_id { get; set; }
		public string session_id { get; set; }
		public string host_profile_id { get; set; }
		public int notoriety { get; set; }
		public int role { get; set; }
		public uint request_id { get; set; }
		public int group_id { get; set; }
		public int hack_defense { get; set; }
	}

	internal enum MatchStage
	{
		Testing,
		CreatingHost,
		Offering
	}

	internal class PendingMatch
	{
		public MatchResultData MatchResult { get; set; }
		public MatchResultData HostMatchResult { get; set; }
		public QClient GuestClient { get; set; }
		public QClient HostClient { get; set; }
		public uint QosId { get; set; }
		public bool IsImplicitHost { get; set; }
		public bool IsInvasion { get; set; }
		public GameSessionData Session { get; set; }
		public MatchStage Stage { get; set; }
		public NotificationEvent Notification { get; set; }
		public long Deadline { get; set; }
	}

	public static class MatchMakingManager
	{
		private static readonly List<MatchMakingRequest> MatchmakingQueue = new List<MatchMakingRequest>();
		private static readonly List<PendingMatch> PendingMatches = new List<PendingMatch>();
		public static readonly object SessionLock = new object();
		
		private static ulong CombineHighLow(uint high, uint low)
		{
			ulong merged = ((ulong)high << 32) | low;
			return merged;
		}
		
		// For the ctOS Mobile matchmaking, which runs outside this class.
		public static List<MatchMakingRequest> QueueSnapshot() { lock (SessionLock) return MatchmakingQueue.ToList(); }
		public static bool RemoveRequest(MatchMakingRequest request) { lock (SessionLock) return MatchmakingQueue.Remove(request); }

		// Hacking and tailing are invader-vs-target modes: two invaders must never be matched with each other.
		private static bool IsInvaderMode(int mode) => mode == (int)GameMode.MPHacking || mode == (int)GameMode.MPTailing;

		public static void CheckMatches()
		{
			lock (SessionLock)
			{
				var queue = MatchmakingQueue.ToList();
				QLog.WriteLine(1, $"Matchmaking: Checking for matches. Queue size: {queue.Count}");

				foreach (var p1 in queue)
				{
					if (!MatchmakingQueue.Contains(p1)) continue;

					bool joinedExisting = false;
					foreach (var session in GameSessions.SessionList)
					{
						// session.GameMode = GameMode.Freeroam;
						QLog.WriteLine(1, "Matchmaking queue" + p1.PID + " " + session.HostPID + " " + p1.Data.game_mode + " " + session.GameMode);
						if (session.HostPID == p1.PID || PendingMatches.Any(m => m.IsInvasion &&
							m.Session.HostPID == session.HostPID)) continue;

						int sessionGameMode = -1;
						if (session.Attributes.TryGetValue((uint)GameSessionAttributeType.GameMode, out uint gmVal))
						{
							sessionGameMode = (int)gmVal;
						}
						else
						{
							sessionGameMode = (int)session.GameMode;
						}

					
// #if DEBUG
						// bool tntPrecheck = true;
// #else
						bool TryMatch(GameSessionAttributeType key, uint expected)
						{
							return session.Attributes.TryGetValue((uint)key, out var value) && value == expected;
						}

						bool TryMatchModsHashV2(ulong expected)
						{
							uint high;
							session.Attributes.TryGetValue((uint)GameSessionAttributeType.TNT_ModsHashStdHigh, out high);
							uint low;
							session.Attributes.TryGetValue((uint)GameSessionAttributeType.TNT_ModsHashStdLow, out low);
							return expected == CombineHighLow(high, low);
						}

						
						bool hasIgnoreSessionSettings =
							(p1.Data.tnt_userSettings & UserSetting.AllowMatchingDifferentSessionSettings)
							== UserSetting.AllowMatchingDifferentSessionSettings;
						
						bool hasIgnoreGraphicsMods =
							(p1.Data.tnt_sessionSettings & SessionSetting.AllowModsMarkedAsGraphics)
							== SessionSetting.AllowModsMarkedAsGraphics;

						bool tntPrecheck =
							TryMatch(GameSessionAttributeType.TNT_Version, p1.Data.tnt_version) &&
							// TryMatch(GameSessionAttributeType.TNT_ModsHashStd, p1.Data.tnt_modsHashStd) &&
							TryMatchModsHashV2(CombineHighLow(p1.Data.tnt_modsHashStdHigh, p1.Data.tnt_modsHashStd)) &&
							(hasIgnoreGraphicsMods || TryMatch(GameSessionAttributeType.TNT_ModsHashGfx, p1.Data.tnt_modsHashGfx)) &&
							 (TryMatch(GameSessionAttributeType.TNT_SessionSettings, (uint)p1.Data.tnt_sessionSettings) || hasIgnoreSessionSettings);
// #endif
						
						bool isSessionExactMatch = sessionGameMode != (int)GameMode.SinglePlayer && !IsInvaderMode(sessionGameMode) &&
							sessionGameMode == p1.Data.game_mode;
						bool isSessionInvasionMatch = (p1.Data.game_mode == (int)GameMode.MPHacking || p1.Data.game_mode == (int)GameMode.MPTailing) && sessionGameMode == 0 && p1.Data.allow_direct_invasion;
						bool isPublic =
							session.Attributes.TryGetValue((uint)GameSessionAttributeType.TNT_AdvertisePublicly,
								out uint advertisePublicly) && advertisePublicly == 1;

						if (!tntPrecheck) continue;
						if (isSessionInvasionMatch && session.AllParticipants.Any(pid => pid != session.HostPID)) continue;

						if (((isSessionExactMatch && isPublic) || isSessionInvasionMatch))
						{
							var hostInfo = NetworkPlayers.GetPlayerInfoByPID(session.HostPID);
							if (hostInfo != null && hostInfo.PlayerURLs.Count > 0)
							{
								var hostRequest = MatchmakingQueue.FirstOrDefault(x => x.PID == session.HostPID);
								if (isSessionInvasionMatch && hostRequest != null && hostRequest.Data.game_mode != (int)GameMode.SinglePlayer)
									continue;
								var dummyHost = new MatchMakingRequest()
								{
									PID = session.HostPID,
									Client = hostInfo.Client,
									Data = hostRequest?.Data ?? p1.Data,
									RequestId = hostRequest != null ? hostRequest.RequestId : new Random().Next(999999)
								};

								DoMatch(dummyHost, p1, session, hostInfo, NetworkPlayers.GetPlayerInfoByPID(p1.PID), isSessionInvasionMatch);
								MatchmakingQueue.Remove(p1);
								if (isSessionInvasionMatch && hostRequest != null)
									MatchmakingQueue.Remove(hostRequest);
								joinedExisting = true;
								break;
							}
						}
					}

					if (joinedExisting) continue;

					foreach (var p2 in queue)
					{
						if (p1.PID == p2.PID) continue;
						if (!MatchmakingQueue.Contains(p2)) continue;

						QLog.WriteLine(1, "Matchmaking queue" + p1.PID + " " + p2.PID + " " + p1.Data.game_mode + " " + p2.Data.game_mode);
										
						bool hasIgnoreSessionSettingsP1 =
							(p1.Data.tnt_userSettings & UserSetting.AllowMatchingDifferentSessionSettings)
							== UserSetting.AllowMatchingDifferentSessionSettings;
						bool hasIgnoreGraphicsModsP1 =
							(p1.Data.tnt_sessionSettings & SessionSetting.AllowModsMarkedAsGraphics)
							== SessionSetting.AllowModsMarkedAsGraphics;
						bool hasIgnoreSessionSettingsP2 =
							(p2.Data.tnt_userSettings & UserSetting.AllowMatchingDifferentSessionSettings)
							== UserSetting.AllowMatchingDifferentSessionSettings;
						bool hasIgnoreGraphicsModsP2 =
							(p2.Data.tnt_sessionSettings & SessionSetting.AllowModsMarkedAsGraphics)
							== SessionSetting.AllowModsMarkedAsGraphics;
						bool hasIgnoreSessionSettings = hasIgnoreSessionSettingsP1 && hasIgnoreSessionSettingsP2;
						bool hasIgnoreGraphicsMods = hasIgnoreGraphicsModsP1 && hasIgnoreGraphicsModsP2;
						
						bool tntPrecheck =
							p1.Data.tnt_modsHashStd == p2.Data.tnt_modsHashStd &&
							p1.Data.tnt_modsHashStdHigh == p2.Data.tnt_modsHashStdHigh &&
							p1.Data.tnt_version == p2.Data.tnt_version &&
							(hasIgnoreGraphicsMods || p1.Data.tnt_modsHashGfx == p2.Data.tnt_modsHashGfx) &&
							(hasIgnoreSessionSettings || p1.Data.tnt_sessionSettings == p2.Data.tnt_sessionSettings);
						
						bool isExactMatch = p1.Data.game_mode != (int)GameMode.SinglePlayer && !IsInvaderMode(p1.Data.game_mode) &&
							p1.Data.game_mode == p2.Data.game_mode;
						bool isInvasionMatch = ((p1.Data.game_mode == (int)GameMode.MPHacking || p1.Data.game_mode == (int)GameMode.MPTailing) && p2.Data.game_mode == (int)GameMode.SinglePlayer && p2.Data.allow_direct_invasion) ||
											   ((p2.Data.game_mode == (int)GameMode.MPHacking || p2.Data.game_mode == (int)GameMode.MPTailing) && p1.Data.game_mode == (int)GameMode.SinglePlayer && p1.Data.allow_direct_invasion);

						if (!tntPrecheck) continue;

						if (isExactMatch || isInvasionMatch)
						{
							if (isInvasionMatch && GameSessions.SessionList.Any(s =>
								s.HostPID == (p1.Data.game_mode == 0 ? p1.PID : p2.PID) &&
								s.AllParticipants.Any(pid => pid != s.HostPID))) continue;
							var p1Session = GameSessions.SessionList.FirstOrDefault(x => x.HostPID == p1.PID);
							var p1Info = NetworkPlayers.GetPlayerInfoByPID(p1.PID);
							var p2Session = GameSessions.SessionList.FirstOrDefault(x => x.HostPID == p2.PID);
							var p2Info = NetworkPlayers.GetPlayerInfoByPID(p2.PID);

							if (isInvasionMatch)
							{
								// The host MUST be the player in SinglePlayer (game_mode == 0)
								if (p1.Data.game_mode == (int)GameMode.SinglePlayer && p1Info?.PlayerURLs.Count > 0)
								{
									DoMatch(p1, p2, p1Session, p1Info, p2Info, true);
									MatchmakingQueue.Remove(p1);
									MatchmakingQueue.Remove(p2);
									break;
								}
								else if (p2.Data.game_mode == (int)GameMode.SinglePlayer && p2Info?.PlayerURLs.Count > 0)
								{
									DoMatch(p2, p1, p2Session, p2Info, p1Info, true);
									MatchmakingQueue.Remove(p1);
									MatchmakingQueue.Remove(p2);
									break;
								}
							}
							else
							{
								// For exact matches, anyone can be host
								if (p1Info?.PlayerURLs.Count > 0)
								{
									DoMatch(p1, p2, p1Session, p1Info, p2Info, false);
									MatchmakingQueue.Remove(p1);
									MatchmakingQueue.Remove(p2);
									break;
								}
								else if (p2Info?.PlayerURLs.Count > 0)
								{
									DoMatch(p2, p1, p2Session, p2Info, p1Info, false);
									MatchmakingQueue.Remove(p1);
									MatchmakingQueue.Remove(p2);
									break;
								}
							}
						}
					}
				}
			}
		}

		private static void DoMatch(MatchMakingRequest host, MatchMakingRequest guest, GameSessionData hostSession, PlayerInfo hostInfo, PlayerInfo guestInfo, bool isInvasionMatch = false)
		{
			QLog.WriteLine(1, $"Matchmaking: Found match! Host PID: {host.PID}, Guest PID: {guest.PID}, GameMode: {host.Data.game_mode}");

			bool isImplicitHost = isInvasionMatch || hostSession == null;

			// Reserve an ID without advertising a placeholder session. WD1 compares
			// the proposed session ID with the live session ID when leaving.
			if (isImplicitHost)
			{
				hostSession = new GameSessionData { HostPID = host.PID, TypeID = 1 };
				do
				{
					hostSession.Id = hostSession.GenerateId();
				} while (hostSession.Id == 0 || GameSessions.SessionList.Any(s => s.Id == hostSession.Id)
					|| PendingMatches.Any(m => m.Session.Id == hostSession.Id));
			}

			var qosResult = new
			{
				qos_target = hostInfo.PlayerURLs.Count > 0 ? hostInfo.PlayerURLs[0].urlString + "," : "",
				qos_id = host.RequestId,
				qos_target_profile_id = qUUID.FromPID(host.PID).ToString() + ",",
				qos_target_2 = hostInfo.PlayerURLs.Count > 1 ? hostInfo.PlayerURLs[1].urlString + "," : "",
				request_id = guest.RequestId
			};

			var matchResult = new MatchResultData
			{
				mission_id = host.Data.mission_id,
				bounty_level = host.Data.bounty_level,
				xp = host.Data.xp,
				host_request_id = (uint)host.RequestId,
				assignation_id = (uint)host.RequestId,
				sub_mission_id = host.Data.sub_mission_id,
				session_id = hostSession.Id.ToString(),
				host_profile_id = DBHelper.GetUserByPID(host.PID).Guid.ToString(),
				notoriety = host.Data.notoriety,
				role = guest.Data.game_mode == (int)GameMode.MPTailing ? 2 : 1,
				request_id = (uint)guest.RequestId,
				group_id = 250231,
				hack_defense = host.Data.hack_defense
			};

			var hostMatchResult = new MatchResultData
			{
				mission_id = host.Data.mission_id,
				bounty_level = guest.Data.bounty_level,
				xp = guest.Data.xp,
				host_request_id = (uint)host.RequestId,
				assignation_id = (uint)host.RequestId,
				sub_mission_id = host.Data.sub_mission_id,
				session_id = hostSession.Id.ToString(),
				host_profile_id = DBHelper.GetUserByPID(guest.PID).Guid.ToString(),
				notoriety = guest.Data.notoriety,
				role = 0,
				request_id = (uint)host.RequestId,
				group_id = 250231,
				hack_defense = guest.Data.hack_defense
			};

			var match = new PendingMatch
			{
				MatchResult = matchResult,
				HostMatchResult = hostMatchResult,
				GuestClient = guest.Client,
				HostClient = host.Client,
				QosId = (uint)host.RequestId,
				IsImplicitHost = isImplicitHost,
				IsInvasion = isInvasionMatch,
				Session = hostSession
			};
			PendingMatches.Add(match);
			Schedule(match, MatchStage.Testing, guest.Client, 1, qosResult, 4500);
		}

		private static NotificationEvent Event(int code, object result)
		{
			return new NotificationEvent
			{
				m_strParam = JsonConvert.SerializeObject(new
				{
					code,
					@params = new { json_result = JsonConvert.SerializeObject(result) },
					facility = "ServerMatchMaking"
				})
			};
		}

		private static void Schedule(PendingMatch match, MatchStage stage, QClient client, int code, object result, uint delay)
		{
			if (match.Notification != null)
				NotificationQueue.Cancel(match.Notification);
			match.Stage = stage;
			match.Deadline = System.Environment.TickCount64 + 60000;
			match.Notification = Event(code, result);
			NotificationQueue.AddNotification(match.Notification, client, delay);
		}

		public static int Enqueue(PlayerInfo player, PlayerSuggestionData data)
		{
			lock (SessionLock)
			{
				player.GameData(); // Register disconnect cleanup even before joining a session.
				var client = player.Client;
				MatchmakingQueue.RemoveAll(r => r.Client == client);
				foreach (var match in PendingMatches.Where(m => m.GuestClient == client ||
					(m.IsInvasion && m.HostClient == client && data.game_mode != (int)GameMode.SinglePlayer)).ToList())
					Abort(match, client, "Request replaced");

				var activeHost = PendingMatches.FirstOrDefault(m => m.IsInvasion && m.HostClient == client);
				if (activeHost != null)
					return (int)activeHost.HostMatchResult.request_id;

				int id;
				do
				{
					id = Random.Shared.Next(1, 1000000);
				} while (MatchmakingQueue.Any(r => r.RequestId == id) ||
					PendingMatches.Any(m => m.QosId == id || m.MatchResult.request_id == id));

				MatchmakingQueue.Add(new MatchMakingRequest { PID = player.PID, Client = client, Data = data, RequestId = id });
				CheckMatches();
				return id;
			}
		}

		public static void OnQoSResult(QClient client, uint qosId, int qosResult)
		{
			lock (SessionLock)
			{
				var match = PendingMatches.FirstOrDefault(m => m.GuestClient == client && m.QosId == qosId && m.Stage == MatchStage.Testing);
				if (match == null) return;
				if (qosResult < 0)
					Abort(match, null, "QoS failed");
				else if (match.IsImplicitHost)
					Schedule(match, MatchStage.CreatingHost, match.HostClient, 0, match.HostMatchResult, 500);
				else
					Schedule(match, MatchStage.Offering, client, 0, match.MatchResult, 500);
			}
		}

		public static void RegisterSession(QClient host, GameSessionData session)
		{
			lock (SessionLock)
			{
				var mode = session.Attributes.GetValueOrDefault((uint)GameSessionAttributeType.GameMode);
				var slots = session.Attributes.GetValueOrDefault((uint)GameSessionAttributeType.PublicSlots);
				var match = PendingMatches.FirstOrDefault(m => m.Stage == MatchStage.CreatingHost &&
					m.HostClient == host && m.Session.TypeID == session.TypeID && !GameSessions.SessionList.Contains(m.Session) &&
					(!m.IsInvasion || (mode == (uint)GameMode.SinglePlayer && slots is 0 or 2)));
				if (match != null)
				{
					host.PlayerInfo.GameData().CanceledInvasion = default;
					session.Id = match.Session.Id;
					match.Session = session;
				}
				else if (session.TypeID == 1 && mode == (uint)GameMode.SinglePlayer && slots == 2)
				{
					// A host may already be executing CreateSession when the guest cancels.
					// Acknowledge the original ID without publishing an abandoned lobby.
					var data = host.PlayerInfo.GameData();
					var canceled = data.CanceledInvasion;
					data.CanceledInvasion = default;
					if (canceled.Deadline > System.Environment.TickCount64)
					{
						session.Id = canceled.Id;
						return;
					}
				}
				session.Attributes[(uint)GameSessionAttributeType.TNT_DirectJoinCode] = session.Id;
				GameSessions.SessionList.Add(session);
			}
		}

		public static void ParticipantsChanged(GameSessionData session)
		{
			lock (SessionLock)
			{
				foreach (var match in PendingMatches.Where(m => m.Session == session).ToList())
				{
					if (match.GuestClient.PlayerInfo is PlayerInfo guest && session.AllParticipants.Contains(guest.PID))
					{
						// From this point the normal game session owns its lifecycle.
						PendingMatches.Remove(match);
						NotificationQueue.Cancel(match.Notification);
					}
					else if (match.Stage == MatchStage.CreatingHost && session.AllParticipants.Contains(session.HostPID))
						Schedule(match, MatchStage.Offering, match.GuestClient, 0, match.MatchResult, 500);
				}
			}
		}

		public static void Deny(QClient client, uint propositionId)
		{
			lock (SessionLock)
			{
				var match = PendingMatches.FirstOrDefault(m => m.MatchResult.assignation_id == propositionId &&
					(m.GuestClient == client || (m.IsImplicitHost && m.HostClient == client)));
				if (match != null) Abort(match, client, "Proposition denied");
			}
		}

		public static void WithdrawAvailability(QClient client)
		{
			// This call has no request ID and can follow an accepted proposition.
			// Only withdraw the passive SP listing, never a new outbound search.
			lock (SessionLock)
				MatchmakingQueue.RemoveAll(r => r.Client == client && r.Data.game_mode == (int)GameMode.SinglePlayer);
		}

		public static void Cancel(QClient client, uint requestId)
		{
			lock (SessionLock)
			{
				MatchmakingQueue.RemoveAll(r => r.Client == client && r.RequestId == requestId);
				foreach (var match in PendingMatches.Where(m =>
					(m.GuestClient == client && m.MatchResult.request_id == requestId) ||
					(m.IsImplicitHost && m.HostClient == client && m.HostMatchResult.request_id == requestId)).ToList())
					Abort(match, client, "Request canceled");
			}
		}

		public static void RemoveParticipant(GameSessionData session, uint pid, bool removedByHost = false)
		{
			lock (SessionLock)
			{
				if (session.HostPID == pid)
				{
					foreach (var match in PendingMatches.Where(m => m.Session == session).ToList())
						Abort(match, match.HostClient, "Host left");
				}

				// A delayed leave must never clear membership in a newer session.
				var data = NetworkPlayers.GetPlayerInfoByPID(pid)?.GameData();
				if (data?.CurrentSession != null && session.IsMatchingKey(data.CurrentSession))
				{
					data.LastRemovedSession = default;
					if (removedByHost && session.HostPID != pid && (session.Participants.Contains(pid) || session.PublicParticipants.Contains(pid)))
						data.LastRemovedSession = (data.CurrentSession, session.Participants.Contains(pid), System.Environment.TickCount64 + 10000);
					data.CurrentSession = null;
				}
				if (GameSessions.RemovePlayerFromSession(session, pid))
					GameSessions.SessionList.Remove(session);
			}
		}

		public static void Disconnect(QClient client)
		{
			lock (SessionLock)
			{
				MatchmakingQueue.RemoveAll(r => r.Client == client);
				foreach (var match in PendingMatches.Where(m => m.GuestClient == client || m.HostClient == client).ToList())
					Abort(match, client, "Player disconnected");
			}
		}

		public static void ExpireMatches()
		{
			lock (SessionLock)
			{
				long now = System.Environment.TickCount64;
				for (int i = PendingMatches.Count - 1; i >= 0; --i)
					if (PendingMatches[i].Deadline <= now)
						Abort(PendingMatches[i], null, "Matchmaking timed out");
			}
		}

		private static void Abort(PendingMatch match, QClient sender, string reason)
		{
			PendingMatches.Remove(match);
			bool unsent = NotificationQueue.Cancel(match.Notification);
			var session = match.Session;
			if (!unsent && match.IsInvasion && match.Stage == MatchStage.CreatingHost &&
				sender == match.GuestClient && !GameSessions.SessionList.Contains(session) &&
				match.HostClient.PlayerInfo is PlayerInfo host)
			{
				host.GameData().CanceledInvasion = (session.Id, System.Environment.TickCount64 + 5000);
			}
			QLog.WriteLine(1, $"Matchmaking: {reason}, proposition {match.QosId}, session {session.Id}.");

			if (match.IsInvasion && session.AllParticipants.All(pid => pid == session.HostPID) &&
				GameSessions.SessionList.Remove(session))
			{
				var data = match.HostClient.PlayerInfo?.GameData();
				if (data?.CurrentSession != null && session.IsMatchingKey(data.CurrentSession))
					data.CurrentSession = null;
			}

			if (sender != match.GuestClient)
				NotifyFailure(match.GuestClient, match.MatchResult.request_id, reason);
			if (match.IsImplicitHost && sender != match.HostClient)
				NotifyFailure(match.HostClient, match.HostMatchResult.request_id, reason);
		}

		private static void NotifyFailure(QClient client, uint requestId, string reason)
		{
			if (client.PlayerInfo == null) return;
			// WD1 ServerMatchMakingFailedEvent
			NotificationQueue.AddNotification(Event(4, new { request_id = requestId, reason = 0, reason_details = reason }), client, 0);
		}
	}
}
