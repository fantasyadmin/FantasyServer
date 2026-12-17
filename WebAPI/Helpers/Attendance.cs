using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using ClassLibrary2;

namespace WebAPI.Helpers
{
    /// <summary>One player as the splitter sees them.</summary>
    public class SplitPlayer { public int Id; public double Score; public bool Keeper; }

    /// <summary>
    /// Splits confirmed players into k teams. "balanced" keeps team sizes within 1 of each other and the sums of
    /// player_score as equal as possible (greedy + pair swaps); a seed makes a split reproducible, a new seed shuffles ties.
    /// </summary>
    public static class TeamSplitter
    {
        public static List<List<SplitPlayer>> Split(List<SplitPlayer> players, int k, int seed, bool balanced)
        {
            var rnd = new Random(seed);
            var shuffled = players.OrderBy(p => rnd.Next()).ToList();
            var teams = Enumerable.Range(0, k).Select(i => new List<SplitPlayer>()).ToList();

            if (!balanced)
            {
                for (int i = 0; i < shuffled.Count; i++) teams[i % k].Add(shuffled[i]);
                return teams;
            }

            int n = shuffled.Count, baseSize = n / k, extra = n % k;
            // Goalkeepers first: at most one per team, so every team can have somebody in goal. They are locked in place
            // (only swapped with another keeper) so the swaps below cannot undo this.
            var locked = new HashSet<int>();
            foreach (var p in shuffled.Where(x => x.Keeper).OrderByDescending(x => x.Score).Take(k))
            {
                int extraUsed = teams.Count(t => t.Count > baseSize);
                var pick = teams.Where(t => !t.Any(x => locked.Contains(x.Id)) && (t.Count < baseSize || (t.Count == baseSize && extraUsed < extra)))
                                .OrderBy(t => t.Sum(x => x.Score)).ThenBy(t => t.Count).FirstOrDefault();
                if (pick == null) continue;
                pick.Add(p); locked.Add(p.Id);
            }
            foreach (var p in shuffled.Where(x => !locked.Contains(x.Id)).OrderByDescending(x => x.Score))
            {
                int extraUsed = teams.Count(t => t.Count > baseSize);
                var pick = teams.Where(t => t.Count < baseSize || (t.Count == baseSize && extraUsed < extra))
                                .OrderBy(t => t.Sum(x => x.Score)).ThenBy(t => t.Count).First();
                pick.Add(p);
            }

            for (int round = 0; round < 300; round++)
            {
                double current = Spread(teams);
                if (current <= 0.0001) break;
                double best = current; int ba = -1, bb = -1, ia = -1, ib = -1;
                for (int a = 0; a < k; a++)
                    for (int b = a + 1; b < k; b++)
                        for (int x = 0; x < teams[a].Count; x++)
                            for (int y = 0; y < teams[b].Count; y++)
                            {
                                if (locked.Contains(teams[a][x].Id) != locked.Contains(teams[b][y].Id)) continue;
                                Swap(teams, a, x, b, y);
                                double s = Spread(teams);
                                Swap(teams, a, x, b, y);
                                if (s < best - 0.0001) { best = s; ba = a; bb = b; ia = x; ib = y; }
                            }
                if (ba < 0) break;
                Swap(teams, ba, ia, bb, ib);
            }
            return teams;
        }

        /// <summary>Gap between the strongest and the weakest team (lower is fairer).</summary>
        public static double Spread(List<List<SplitPlayer>> teams)
        {
            if (teams.Count == 0) return 0;
            var sums = teams.Select(t => t.Sum(x => x.Score)).ToList();
            return sums.Max() - sums.Min();
        }

        private static void Swap(List<List<SplitPlayer>> t, int a, int x, int b, int y)
        {
            var tmp = t[a][x]; t[a][x] = t[b][y]; t[b][y] = tmp;
        }
    }

    public class AttRow { public int user_id { get; set; } public string status { get; set; } public DateTime updated_at { get; set; } }
    public class TeamRow { public int user_id { get; set; } public int team_no { get; set; } }
    public class SplitRow
    {
        public int team_count { get; set; } public string mode { get; set; } public int seed { get; set; }
        public double balance_score { get; set; } public bool published { get; set; } public DateTime updated_at { get; set; }
    }

    /// <summary>Attendance + team split storage (plain SQL; tables are created on first use, see Database/match-attendance.sql).</summary>
    public static class AttendanceStore
    {
        private static bool ready;
        private static readonly object gate = new object();

        public static void EnsureSchema(bgroup89_prod_Entities db)
        {
            if (ready) return;
            lock (gate)
            {
                if (ready) return;
                db.Database.ExecuteSqlCommand(@"
IF OBJECT_ID('dbo.Match_attendance') IS NULL
CREATE TABLE dbo.Match_attendance(
  match_id int NOT NULL, user_id int NOT NULL, status varchar(8) NOT NULL, updated_at datetime2 NOT NULL,
  CONSTRAINT PK_Match_attendance PRIMARY KEY(match_id,user_id));
IF OBJECT_ID('dbo.Match_split') IS NULL
CREATE TABLE dbo.Match_split(
  match_id int NOT NULL PRIMARY KEY, team_count int NOT NULL, mode varchar(10) NOT NULL, seed int NOT NULL,
  balance_score float NOT NULL, published bit NOT NULL, updated_at datetime2 NOT NULL);
IF OBJECT_ID('dbo.Match_team') IS NULL
CREATE TABLE dbo.Match_team(
  match_id int NOT NULL, user_id int NOT NULL, team_no int NOT NULL,
  CONSTRAINT PK_Match_team PRIMARY KEY(match_id,user_id));");
                ready = true;
            }
        }

        /// <summary>Match has a composite key (match_id, league_id), so no cascading FK: delete the answers and the split explicitly.</summary>
        public static void DeleteForMatches(bgroup89_prod_Entities db, string matchIdsSql, params object[] args)
        {
            EnsureSchema(db);
            db.Database.ExecuteSqlCommand("delete from dbo.Match_team where match_id in (" + matchIdsSql + ")", args);
            db.Database.ExecuteSqlCommand("delete from dbo.Match_split where match_id in (" + matchIdsSql + ")", args);
            db.Database.ExecuteSqlCommand("delete from dbo.Match_attendance where match_id in (" + matchIdsSql + ")", args);
        }

        public static List<AttRow> Attendance(bgroup89_prod_Entities db, int matchId)
        {
            return db.Database.SqlQuery<AttRow>("select user_id, status, updated_at from dbo.Match_attendance where match_id=@p0", matchId).ToList();
        }

        public static List<int> ConfirmedIds(bgroup89_prod_Entities db, int matchId)
        {
            return db.Database.SqlQuery<int>("select user_id from dbo.Match_attendance where match_id=@p0 and status='yes'", matchId).ToList();
        }

        public static void SetStatus(bgroup89_prod_Entities db, int matchId, int userId, string status)
        {
            if (status == "none")
                db.Database.ExecuteSqlCommand("delete from dbo.Match_attendance where match_id=@p0 and user_id=@p1", matchId, userId);
            else
                db.Database.ExecuteSqlCommand(@"
MERGE dbo.Match_attendance WITH (HOLDLOCK) AS t USING (SELECT @p0 AS match_id, @p1 AS user_id) AS s ON t.match_id=s.match_id AND t.user_id=s.user_id
WHEN MATCHED THEN UPDATE SET status=@p2, updated_at=SYSUTCDATETIME()
WHEN NOT MATCHED THEN INSERT(match_id,user_id,status,updated_at) VALUES(@p0,@p1,@p2,SYSUTCDATETIME());", matchId, userId, status);

            // Someone who is no longer coming drops out of the team split (a published split stays consistent).
            if (status != "yes")
                db.Database.ExecuteSqlCommand("delete from dbo.Match_team where match_id=@p0 and user_id=@p1", matchId, userId);
        }

        public static SplitRow GetSplit(bgroup89_prod_Entities db, int matchId)
        {
            return db.Database.SqlQuery<SplitRow>("select team_count, mode, seed, balance_score, published, updated_at from dbo.Match_split where match_id=@p0", matchId).FirstOrDefault();
        }

        public static List<TeamRow> GetTeams(bgroup89_prod_Entities db, int matchId)
        {
            return db.Database.SqlQuery<TeamRow>("select user_id, team_no from dbo.Match_team where match_id=@p0", matchId).ToList();
        }

        /// <summary>Replaces the split of a match (all or nothing).</summary>
        public static void SaveSplit(bgroup89_prod_Entities db, int matchId, int teamCount, string mode, int seed, double balance, bool published, Dictionary<int, int> userTeam)
        {
            using (var tx = db.Database.BeginTransaction())
            {
                GameStore.Lock(db, "match-split-" + matchId);   // two managers (or a double click) replacing the split at once
                db.Database.ExecuteSqlCommand("delete from dbo.Match_team where match_id=@p0", matchId);
                db.Database.ExecuteSqlCommand("delete from dbo.Match_split where match_id=@p0", matchId);
                db.Database.ExecuteSqlCommand("insert into dbo.Match_split(match_id,team_count,mode,seed,balance_score,published,updated_at) values(@p0,@p1,@p2,@p3,@p4,@p5,SYSUTCDATETIME())",
                    matchId, teamCount, mode, seed, balance, published);
                foreach (var kv in userTeam)
                    db.Database.ExecuteSqlCommand("insert into dbo.Match_team(match_id,user_id,team_no) values(@p0,@p1,@p2)", matchId, kv.Key, kv.Value);
                tx.Commit();
            }
        }

        /// <summary>The roster a screen needs: every member with their answer, counts, and (when allowed) the team split.</summary>
        public static object Roster(bgroup89_prod_Entities db, Match m, int viewerId, bool viewerIsManager)
        {
            var members = db.Listed_in.Where(l => l.league_id == m.league_id)
                .Select(l => new { l.user_id, l.nickname, l.Player.player_score, l.Player.picture }).ToList();
            var att = Attendance(db, m.match_id).ToDictionary(a => a.user_id);
            var split = GetSplit(db, m.match_id);
            var teams = GetTeams(db, m.match_id);
            var pos = GameStore.PositionsForLeague(db, m.league_id);

            var list = members.Select(x => new
            {
                x.user_id, x.nickname, x.player_score, x.picture,
                main_position = pos.ContainsKey(x.user_id) ? pos[x.user_id].main_position : null,
                positions = pos.ContainsKey(x.user_id) ? GameStore.SplitPositions(pos[x.user_id].preferred_positions) : new string[0],
                status = att.ContainsKey(x.user_id) ? att[x.user_id].status : "none",
                team_no = (int?)(teams.Any(t => t.user_id == x.user_id) && (viewerIsManager || (split != null && split.published)) ? teams.First(t => t.user_id == x.user_id).team_no : (int?)null)
            }).OrderBy(x => x.status == "yes" ? 0 : x.status == "none" ? 1 : 2).ThenBy(x => x.nickname).ToList();

            DateTime latest = att.Values.Select(a => a.updated_at).DefaultIfEmpty(DateTime.MinValue).Max();
            if (split != null && split.updated_at > latest) latest = split.updated_at;

            bool showSplit = split != null && (viewerIsManager || split.published);
            var scores = members.ToDictionary(x => x.user_id, x => x.player_score);
            object splitBody = null;
            if (showSplit)
            {
                splitBody = new
                {
                    split.team_count, split.mode, split.published, balance = split.balance_score,
                    teams = Enumerable.Range(1, split.team_count).Select(n => new
                    {
                        team_no = n,
                        user_ids = teams.Where(t => t.team_no == n).Select(t => t.user_id).ToList(),
                        total = teams.Where(t => t.team_no == n && scores.ContainsKey(t.user_id)).Sum(t => (double)scores[t.user_id])
                    }).ToList()
                };
            }

            return new
            {
                m.match_id, m.league_id,
                version = latest.Ticks.ToString(),
                counts = new { yes = list.Count(x => x.status == "yes"), no = list.Count(x => x.status == "no"), none = list.Count(x => x.status == "none") },
                my_status = att.ContainsKey(viewerId) ? att[viewerId].status : "none",
                members = list,
                split = splitBody
            };
        }
    }
}
