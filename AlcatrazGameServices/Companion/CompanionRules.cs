using System;
using System.Collections.Generic;
using System.Linq;

namespace Alcatraz.GameServices.Companion
{
    // Progression. Ubisoft's numbers went away with its servers, so XP and prices are our own; the achievement
    // goals come from the descriptions in the app.
    public static class CompanionRules
    {
        private const int MaxLevel = 50;
        // patrol, interceptor, SUV, SWAT, ctOS, helicopter
        private static readonly string[] Trees = { "pt", "in", "su", "sw", "cc", "ch" };

        public static readonly Dictionary<string, int> LevelXp =
            Enumerable.Range(1, MaxLevel).ToDictionary(level => $"l{level}", level => 250 * (level - 1) * level);

        public static readonly Dictionary<string, int> UpgradeCosts =
            Trees.SelectMany(tree => Enumerable.Range(1, 4), (tree, level) => (tree, level))
                .ToDictionary(x => $"{x.tree}l{x.level}", x => x.level);

        public static readonly Dictionary<string, int> AchievementGoals = new()
        {
            ["winr"] = 1, ["swin"] = 10, ["mwin"] = 50, ["uwin"] = 100, // wins
            ["lsev"] = 7, ["fred"] = 5, // wins in one day, days in a row with a win
            ["frsh"] = 50, ["apms"] = 100, ["apst"] = 10, ["htpw"] = 100, ["nlst"] = 50,
            ["lbud"] = 100, ["fsnf"] = 100, ["hvdt"] = 100, ["sknd"] = 100, // units dispatched, by type
            ["ysnp"] = 50, ["hqkg"] = 1, ["jsap"] = 1, ["pops"] = 1,
            ["offc"] = 10, ["capt"] = 25, ["chef"] = 50, // levels
            ["ywrm"] = 1, ["lvdc"] = 1, // unused by the app
        };

        public static void BuyUpgrades(CompanionPlayer player, Func<string, int> wantedLevel)
        {
            var wanted = Trees.ToDictionary(tree => tree, tree => Math.Clamp(wantedLevel(tree), player.prog[tree + "lv"], 4));
            int cost = wanted.Sum(x => UpgradeCosts.Where(c => c.Key.StartsWith(x.Key) && c.Value > player.prog[x.Key + "lv"] && c.Value <= x.Value).Sum(c => c.Value));
            if (cost > player.prog["skpt"]) return;

            foreach (var (tree, level) in wanted) player.prog[tree + "lv"] = level;
            player.prog["skpt"] -= cost;
        }

        // The counters the app sends after a match (gmev).
        public static void ApplyMatch(CompanionPlayer player, Func<string, int> counter, DateTime utcNow)
        {
            int Count(string key) => Math.Clamp(counter(key), 0, 1000);
            int Sum(params string[] keys) => keys.Sum(Count);

            int gatesLeft = Count("wrmg"); // 0 when the runner made it
            int runnerKills = Count("plkl");
            int devices = Sum("ablu", "abru", "agtu", "atlu", "aspu", "arsu");
            int steamPipes = Count("aspu");
            int deviceHits = Sum("vhbl", "vhtl", "vhsp", "vhrs");
            int heat = Count("hpcl");
            int redispatches = Count("plrd");
            int units = Sum("ppds", "pids", "psds", "pwds");

            var before = new Dictionary<string, int>(player.achv);
            player.prog["votd"] = 0; // first win of the day

            if (Count("ccrm") == 0) // achievements only count official challenges
            {
                if (gatesLeft > 0)
                {
                    Add("winr"); Add("swin"); Add("mwin"); Add("uwin");
                    CountWinDay(player, counter("utos"), utcNow);
                    AtLeast("lsev", player.winsThatDay);
                    AtLeast("fred", player.winDayStreak);
                    if (gatesLeft > 4) Add("ysnp");
                    if (units > 0 && devices == 0) Add("hqkg");
                    if (units == 0 && devices > 0) Add("jsap");
                    if (units == 0 && steamPipes > 0 && devices == steamPipes) Add("pops");
                }
                Add("frsh", runnerKills);
                Add("apms", deviceHits);
                if (Count("vhbl") > 0 && Count("vhtl") > 0 && Count("vhsp") > 0) Add("apst");
                Add("htpw", heat);
                Add("nlst", redispatches);
                Add("lbud", Count("ppds"));
                Add("fsnf", Count("pids"));
                Add("hvdt", Count("psds"));
                Add("sknd", Count("pwds"));
            }

            int events = gatesLeft + runnerKills + devices + deviceHits + heat + redispatches + units + Count("shbr");
            AddXp(player, 100 + 5 * Math.Min(events, 200));
            foreach (var key in new[] { "offc", "capt", "chef" }) AtLeast(key, player.prog["lvl"]);

            // every achievement is worth one skill point
            player.prog["skpt"] += AchievementGoals.Count(x => before[x.Key] < x.Value && player.achv[x.Key] >= x.Value);

            void Add(string key, int amount = 1) => player.achv[key] += amount;
            void AtLeast(string key, int value) => player.achv[key] = Math.Max(player.achv[key], value);
        }

        private static void CountWinDay(CompanionPlayer player, int utcOffset, DateTime utcNow)
        {
            int day = (int)(utcNow.AddSeconds(Math.Clamp(utcOffset, -50400, 50400)) - DateTime.UnixEpoch).TotalDays;
            if (day != player.lastWinDay)
            {
                player.winDayStreak = day == player.lastWinDay + 1 ? player.winDayStreak + 1 : 1;
                player.lastWinDay = day;
                player.winsThatDay = 0;
                player.prog["votd"] = 1;
            }
            player.winsThatDay++;
        }

        private static void AddXp(CompanionPlayer player, int amount)
        {
            int xp = player.prog["xp"] += amount;
            player.prog["scor"] += amount;
            int level = Enumerable.Range(1, MaxLevel).Last(x => xp >= LevelXp[$"l{x}"]);
            player.prog["skpt"] += level - player.prog["lvl"];
            player.prog["lvl"] = level;
        }
    }
}
