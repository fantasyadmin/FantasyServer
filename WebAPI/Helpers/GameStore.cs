using System;
using System.Collections.Generic;
using System.Linq;
using ClassLibrary2;

namespace WebAPI.Helpers
{
    public class GameRow
    {
        public int game_id { get; set; } public int match_id { get; set; } public int league_id { get; set; } public int game_no { get; set; }
        public int team_a { get; set; } public int team_b { get; set; } public int duration_min { get; set; }
        public long paused_total_ms { get; set; } public string status { get; set; }
        public DateTime started_at { get; set; } public DateTime? paused_at { get; set; } public DateTime? ended_at { get; set; }
        public int scorekeeper_user_id { get; set; } public int? gk_a_user_id { get; set; } public int? gk_b_user_id { get; set; }
    }

    public class EventRow
    {
        public int event_id { get; set; } public int game_id { get; set; } public int seq { get; set; } public string type { get; set; }
        public int? team_no { get; set; } public int? user_id { get; set; } public int? assist_user_id { get; set; }
        public int game_second { get; set; } public string client_event_id { get; set; } public bool voided { get; set; }
        public int created_by { get; set; } public DateTime created_at { get; set; } public bool after_end { get; set; }
    }

    public class SkRow { public int team_no { get; set; } public int user_id { get; set; } }

    /// <summary>Plain-SQL storage for live games, scorekeepers and player positions (created on first use, see Database/schema-v4.sql).</summary>
    public static class GameStore
    {
        public static readonly string[] PositionCodes = { "GK", "DEF", "WB", "MID", "WNG", "FWD", "ANY" };
        private static bool ready;
        private static readonly object gate = new object();

        public static void EnsureSchema(bgroup89_prod_Entities db)
        {
            if (ready) return;
            lock (gate)
            {
                if (ready) return;
                db.Database.ExecuteSqlCommand(@"
IF COL_LENGTH('dbo.Player','preferred_positions') IS NULL ALTER TABLE dbo.Player ADD preferred_positions varchar(20) NULL;
IF COL_LENGTH('dbo.Player','main_position') IS NULL ALTER TABLE dbo.Player ADD main_position varchar(3) NULL;
IF COL_LENGTH('dbo.Player','onboarded_at') IS NULL
BEGIN
  ALTER TABLE dbo.Player ADD onboarded_at datetime2 NULL;
  -- everyone who already plays counts as onboarded; only people who join from now on see the tour
  EXEC('update dbo.Player set onboarded_at=sysutcdatetime()');
END
IF COL_LENGTH('dbo.Player','onboarding_step') IS NULL ALTER TABLE dbo.Player ADD onboarding_step tinyint NOT NULL CONSTRAINT DF_Player_onboarding_step DEFAULT 0;
IF COL_LENGTH('dbo.League','default_game_minutes') IS NULL ALTER TABLE dbo.League ADD default_game_minutes int NOT NULL CONSTRAINT DF_League_default_game_minutes DEFAULT 20;
IF COL_LENGTH('dbo.Match','duration_min') IS NULL ALTER TABLE dbo.Match ADD duration_min int NULL;");
                db.Database.ExecuteSqlCommand(@"
IF OBJECT_ID('dbo.Match_scorekeeper') IS NULL
CREATE TABLE dbo.Match_scorekeeper(
  match_id int NOT NULL, team_no int NOT NULL, user_id int NOT NULL,
  CONSTRAINT PK_Match_scorekeeper PRIMARY KEY(match_id,team_no),
  CONSTRAINT UX_Match_scorekeeper_user UNIQUE(match_id,user_id));
IF OBJECT_ID('dbo.Game') IS NULL
CREATE TABLE dbo.Game(
  game_id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Game PRIMARY KEY,
  match_id int NOT NULL, league_id int NOT NULL, game_no int NOT NULL,
  team_a int NOT NULL, team_b int NOT NULL, duration_min int NOT NULL,
  paused_total_ms bigint NOT NULL CONSTRAINT DF_Game_paused DEFAULT 0,
  status varchar(10) NOT NULL, started_at datetime2 NOT NULL, paused_at datetime2 NULL, ended_at datetime2 NULL,
  scorekeeper_user_id int NOT NULL, gk_a_user_id int NULL, gk_b_user_id int NULL,
  CONSTRAINT UX_Game_match_no UNIQUE(match_id,game_no),
  CONSTRAINT CK_Game_status CHECK(status IN ('live','paused','finished','submitted')),
  CONSTRAINT CK_Game_teams CHECK(team_a<>team_b),
  CONSTRAINT CK_Game_duration CHECK(duration_min BETWEEN 1 AND 180));
IF OBJECT_ID('dbo.Game_event') IS NULL
CREATE TABLE dbo.Game_event(
  event_id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Game_event PRIMARY KEY,
  game_id int NOT NULL CONSTRAINT FK_Game_event_Game REFERENCES dbo.Game(game_id),
  seq int NOT NULL, type varchar(20) NOT NULL, team_no int NULL, user_id int NULL, assist_user_id int NULL,
  game_second int NOT NULL, client_event_id varchar(40) NOT NULL, voided bit NOT NULL CONSTRAINT DF_Game_event_voided DEFAULT 0,
  created_by int NOT NULL, created_at datetime2 NOT NULL CONSTRAINT DF_Game_event_created DEFAULT SYSUTCDATETIME(),
  CONSTRAINT UX_Game_event_seq UNIQUE(game_id,seq),
  CONSTRAINT UX_Game_event_client UNIQUE(game_id,client_event_id));
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_Game_one_active' AND object_id=OBJECT_ID('dbo.Game'))
CREATE UNIQUE INDEX UX_Game_one_active ON dbo.Game(match_id) WHERE status IN ('live','paused');");
                // set when an event is added, cancelled or restored after the final whistle, so the manager can see the score was corrected
                db.Database.ExecuteSqlCommand(@"
IF COL_LENGTH('dbo.Game_event','after_end') IS NULL ALTER TABLE dbo.Game_event ADD after_end bit NOT NULL CONSTRAINT DF_Game_event_after_end DEFAULT 0;");
                ready = true;
            }
        }

        /// <summary>Serialises writers on one resource (a game, a match) for the rest of the current transaction. Must run inside a transaction.</summary>
        public static void Lock(bgroup89_prod_Entities db, string resource)
        {
            db.Database.ExecuteSqlCommand("declare @r int; exec @r = sp_getapplock @Resource=@p0, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000; if @r < 0 raiserror('Could not get the lock', 16, 1);", resource);
        }

        public static bool IsDeadlock(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
            { var s = x as System.Data.SqlClient.SqlException; if (s != null && s.Number == 1205) return true; }
            return false;
        }

        public static DateTime Now(bgroup89_prod_Entities db)
        {
            return db.Database.SqlQuery<DateTime>("select sysutcdatetime()").First();
        }

        // ---------- positions ----------
        public class PosRow { public int user_id { get; set; } public string preferred_positions { get; set; } public string main_position { get; set; } public byte onboarding_step { get; set; } public DateTime? onboarded_at { get; set; } }

        public static PosRow GetPlayerExtra(bgroup89_prod_Entities db, int userId)
        {
            EnsureSchema(db);
            return db.Database.SqlQuery<PosRow>("select user_id, preferred_positions, main_position, onboarding_step, onboarded_at from dbo.Player where user_id=@p0", userId).FirstOrDefault();
        }

        public static Dictionary<int, PosRow> PositionsForLeague(bgroup89_prod_Entities db, int leagueId)
        {
            EnsureSchema(db);
            return db.Database.SqlQuery<PosRow>(
                "select user_id, preferred_positions, main_position, onboarding_step, onboarded_at from dbo.Player where user_id in (select user_id from dbo.Listed_in where league_id=@p0)", leagueId)
                .ToDictionary(x => x.user_id);
        }

        public static string[] SplitPositions(string csv)
        {
            return string.IsNullOrEmpty(csv) ? new string[0] : csv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        // ---------- scorekeepers ----------
        public static List<SkRow> Scorekeepers(bgroup89_prod_Entities db, int matchId)
        {
            EnsureSchema(db);
            return db.Database.SqlQuery<SkRow>("select team_no, user_id from dbo.Match_scorekeeper where match_id=@p0", matchId).ToList();
        }

        // ---------- games ----------
        private const string GameCols = "game_id, match_id, league_id, game_no, team_a, team_b, duration_min, paused_total_ms, status, started_at, paused_at, ended_at, scorekeeper_user_id, gk_a_user_id, gk_b_user_id";

        public static List<GameRow> Games(bgroup89_prod_Entities db, int matchId)
        {
            EnsureSchema(db);
            return db.Database.SqlQuery<GameRow>("select " + GameCols + " from dbo.Game where match_id=@p0 order by game_no", matchId).ToList();
        }

        public static GameRow GetGame(bgroup89_prod_Entities db, int gameId)
        {
            EnsureSchema(db);
            return db.Database.SqlQuery<GameRow>("select " + GameCols + " from dbo.Game where game_id=@p0", gameId).FirstOrDefault();
        }

        public static List<EventRow> Events(bgroup89_prod_Entities db, int gameId)
        {
            EnsureSchema(db);
            return db.Database.SqlQuery<EventRow>(
                "select event_id, game_id, seq, type, team_no, user_id, assist_user_id, game_second, client_event_id, voided, created_by, created_at, after_end from dbo.Game_event where game_id=@p0 order by seq", gameId).ToList();
        }

        /// <summary>Milliseconds of play so far (pauses excluded), measured on the server clock.</summary>
        public static long ElapsedMs(GameRow g, DateTime now)
        {
            DateTime end = g.status == "live" ? now : (g.status == "paused" && g.paused_at != null ? g.paused_at.Value : (g.ended_at ?? now));
            long ms = (long)(end - g.started_at).TotalMilliseconds - g.paused_total_ms;
            return Math.Max(0, ms);
        }

        /// <summary>Score of a game from its (not voided) events. An own goal counts for the other team.</summary>
        public static int[] Score(GameRow g, IEnumerable<EventRow> events)
        {
            int a = 0, b = 0;
            foreach (var e in events.Where(x => !x.voided))
            {
                if (e.type == "goal") { if (e.team_no == g.team_a) a++; else if (e.team_no == g.team_b) b++; }
                else if (e.type == "own_goal") { if (e.team_no == g.team_a) b++; else if (e.team_no == g.team_b) a++; }
            }
            return new[] { a, b };
        }

        /// <summary>Who plays and who waits next (a suggestion): the winner stays, the loser (or on a draw the team with the longer streak) leaves.</summary>
        public class NextGame { public int team_a; public int team_b; public List<int> waiting; public int? leaving; }

        public static NextGame NextSuggestion(List<GameRow> games, Dictionary<int, List<EventRow>> events, int teamCount)
        {
            var finished = games.Where(g => g.status == "finished" || g.status == "submitted").OrderBy(g => g.game_no).ToList();
            if (teamCount < 2) return null;
            if (finished.Count == 0)
                return new NextGame { team_a = 1, team_b = 2, waiting = Enumerable.Range(3, Math.Max(0, teamCount - 2)).ToList() };

            var last = finished.Last();
            var sc = Score(last, events.ContainsKey(last.game_id) ? events[last.game_id] : new List<EventRow>());
            int stay, leave;
            if (sc[0] > sc[1]) { stay = last.team_a; leave = last.team_b; }
            else if (sc[1] > sc[0]) { stay = last.team_b; leave = last.team_a; }
            else
            {
                int sa = Streak(finished, last.team_a), sb = Streak(finished, last.team_b);
                if (sb > sa) { leave = last.team_b; stay = last.team_a; } else { leave = last.team_a; stay = last.team_b; }
            }
            var lastPlayed = new Dictionary<int, int>();
            for (int t = 1; t <= teamCount; t++) lastPlayed[t] = finished.Where(g => g.team_a == t || g.team_b == t).Select(g => g.game_no).DefaultIfEmpty(0).Max();
            var waitingOthers = Enumerable.Range(1, teamCount).Where(t => t != stay && t != leave).OrderBy(t => lastPlayed[t]).ToList();
            if (waitingOthers.Count == 0) return new NextGame { team_a = stay, team_b = leave, waiting = new List<int>() };
            int challenger = waitingOthers[0];
            var waiting = new List<int> { leave };
            waiting.AddRange(waitingOthers.Skip(1));
            return new NextGame { team_a = stay, team_b = challenger, waiting = waiting, leaving = leave };
        }

        private static int Streak(List<GameRow> finished, int team)
        {
            int n = 0;
            for (int i = finished.Count - 1; i >= 0; i--)
            {
                if (finished[i].team_a == team || finished[i].team_b == team) n++; else break;
            }
            return n;
        }

        public static object Standings(List<GameRow> games, Dictionary<int, List<EventRow>> events, int teamCount)
        {
            var rows = Enumerable.Range(1, teamCount).ToDictionary(t => t, t => new int[5]); // played, won, drawn, gf, ga
            foreach (var g in games.Where(x => x.status == "finished" || x.status == "submitted"))
            {
                var s = Score(g, events.ContainsKey(g.game_id) ? events[g.game_id] : new List<EventRow>());
                if (!rows.ContainsKey(g.team_a) || !rows.ContainsKey(g.team_b)) continue;
                rows[g.team_a][0]++; rows[g.team_b][0]++;
                rows[g.team_a][3] += s[0]; rows[g.team_a][4] += s[1]; rows[g.team_b][3] += s[1]; rows[g.team_b][4] += s[0];
                if (s[0] > s[1]) rows[g.team_a][1]++; else if (s[1] > s[0]) rows[g.team_b][1]++; else { rows[g.team_a][2]++; rows[g.team_b][2]++; }
            }
            return rows.Select(kv => new
            {
                team_no = kv.Key, played = kv.Value[0], won = kv.Value[1], drawn = kv.Value[2], lost = kv.Value[0] - kv.Value[1] - kv.Value[2],
                goals_for = kv.Value[3], goals_against = kv.Value[4], points = kv.Value[1] * 3 + kv.Value[2]
            }).OrderByDescending(x => x.points).ThenByDescending(x => x.goals_for - x.goals_against).ThenByDescending(x => x.goals_for).ToList();
        }

        public class PlayerTotals { public int goals, assists, pen_missed, wins, conceded, games; }

        /// <summary>Per-player totals over every game of the match (goalkeepers get the goals their team conceded while they kept goal).</summary>
        public static Dictionary<int, PlayerTotals> Totals(bgroup89_prod_Entities db, List<GameRow> games, Dictionary<int, int> userTeam)
        {
            var res = new Dictionary<int, PlayerTotals>();
            Func<int, PlayerTotals> T = id => { if (!res.ContainsKey(id)) res[id] = new PlayerTotals(); return res[id]; };
            foreach (var g in games.Where(x => x.status == "finished" || x.status == "submitted").OrderBy(x => x.game_no))
            {
                var ev = Events(db, g.game_id).Where(e => !e.voided).ToList();
                var sc = Score(g, ev);
                foreach (var kv in userTeam)
                {
                    if (kv.Value != g.team_a && kv.Value != g.team_b) continue;
                    var t = T(kv.Key); t.games++;
                    int mine = kv.Value == g.team_a ? sc[0] : sc[1], theirs = kv.Value == g.team_a ? sc[1] : sc[0];
                    if (mine > theirs) t.wins++;
                }
                var gk = new Dictionary<int, int?> { { g.team_a, g.gk_a_user_id }, { g.team_b, g.gk_b_user_id } };
                foreach (var e in ev)
                {
                    if (e.type == "gk_change" && e.team_no != null && e.user_id != null) { gk[e.team_no.Value] = e.user_id; continue; }
                    if (e.type == "goal" && e.user_id != null)
                    {
                        T(e.user_id.Value).goals++;
                        if (e.assist_user_id != null) T(e.assist_user_id.Value).assists++;
                        int other = e.team_no == g.team_a ? g.team_b : g.team_a;
                        if (gk.ContainsKey(other) && gk[other] != null) T(gk[other].Value).conceded++;
                    }
                    else if (e.type == "own_goal" && e.team_no != null)
                    {
                        if (gk.ContainsKey(e.team_no.Value) && gk[e.team_no.Value] != null) T(gk[e.team_no.Value].Value).conceded++;
                    }
                    else if (e.type == "pen_missed" && e.user_id != null) T(e.user_id.Value).pen_missed++;
                }
            }
            return res;
        }
    }
}
