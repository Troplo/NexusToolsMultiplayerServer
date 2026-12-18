using System.Collections.Generic;
using QNetZ.DDL;

namespace DSFServices.DDL.Models.Leaderboard;

public class LeaderboardSortProp
{
    public string Name { get; set; }
    public ushort Type { get; set; }
}

public class LeaderboardEntry
{
    public uint Rank { get; set; }
    public qUUID PID { get; set; }
    public int Score { get; set; }
}

public class LeaderboardOverviewResult
{
    public List<LeaderboardEntry> TopEntries { get; set; }
    public LeaderboardEntry EstimatedUserPosition { get; set; }
    public List<LeaderboardEntry> UserPositions { get; set; }
    public uint TotalPlayers { get; set; }
}

public class PlayerSessionScore
{
    public qUUID PlayerId { get; set; }
    public int NotorietyDelta { get; set; }
    public int InitialNotoriety { get; set; }
    public uint EndCase { get; set; }
    public uint VictimFlags { get; set; }
}

public class PlayerSessionInformation
{
    public string SessionId { get; set; }
    public List<qUUID> Participants { get; set; }
    public uint EndReason { get; set; }
    public uint Completion { get; set; }
    public byte LocalHasBounty { get; set; }
    public uint MissionType { get; set; }
    public List<PlayerSessionScore> Scores { get; set; }
}