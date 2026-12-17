using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    /// <summary>Shared pieces of the live-game endpoints: who may see a match, and the state a screen needs.</summary>
    public abstract class GameBaseController : BaseApiController
    {
        protected HttpResponseMessage Json(object body) { return Request.CreateResponse(HttpStatusCode.OK, body, JsonMediaTypeFormatter.DefaultMediaType); }
        protected HttpResponseMessage Bad(string msg) { return Request.CreateResponse(HttpStatusCode.BadRequest, msg); }
        protected HttpResponseMessage Deny(string msg) { return Request.CreateResponse(HttpStatusCode.Forbidden, msg); }
        protected HttpResponseMessage Conflict(string msg) { return Request.CreateResponse(HttpStatusCode.Conflict, msg); }

        /// <summary>The match, when the caller belongs to its league (otherwise an error answer is set).</summary>
        protected Match MemberMatch(int? matchId, out HttpResponseMessage error)
        {
            error = null;
            int? me = CurrentUserId;
            if (me == null) { error = Forbidden(); return null; }
            if (matchId == null) { error = Bad("match_id is required"); return null; }
            GameStore.EnsureSchema(db);
            AttendanceStore.EnsureSchema(db);
            var m = db.Match.FirstOrDefault(x => x.match_id == matchId.Value);
            if (m == null) { error = Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found"); return null; }
            if (!db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == m.league_id)) { error = Forbidden(); return null; }
            return m;
        }

        protected int DefaultMinutes(int matchId)
        {
            return db.Database.SqlQuery<int>("select isnull(m.duration_min, l.default_game_minutes) from dbo.Match m join dbo.League l on l.league_id=m.league_id where m.match_id=@p0", matchId).FirstOrDefault();
        }

        protected static DateTime Utc(DateTime d) { return DateTime.SpecifyKind(d, DateTimeKind.Utc); }

        /// <summary>Adds an event with the next sequence number; a repeated client_event_id returns the existing one (no duplicates).</summary>
        protected EventRow AddEvent(int gameId, string type, int? teamNo, int? userId, int? assistId, int second, string clientId, int createdBy)
        {
            for (int attempt = 1; ; attempt++)
            try
            {
                using (var tx = db.Database.BeginTransaction())
                {
                    GameStore.Lock(db, "game-events-" + gameId);   // one writer at a time per game: no duplicate seq, no deadlocks
                    var existing = db.Database.SqlQuery<int>("select event_id from dbo.Game_event where game_id=@p0 and client_event_id=@p1", gameId, clientId).FirstOrDefault();
                    if (existing == 0)
                    {
                        int seq = db.Database.SqlQuery<int>("select isnull(max(seq),0)+1 from dbo.Game_event where game_id=@p0", gameId).First();
                        db.Database.ExecuteSqlCommand(
                            "insert into dbo.Game_event(game_id,seq,type,team_no,user_id,assist_user_id,game_second,client_event_id,created_by,after_end) " +
                            "values(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8, case when @p2<>'finish' and exists(select 1 from dbo.Game where game_id=@p0 and status='finished') then 1 else 0 end)",
                            gameId, seq, type, (object)teamNo ?? DBNull.Value, (object)userId ?? DBNull.Value, (object)assistId ?? DBNull.Value, second, clientId, createdBy);
                    }
                    tx.Commit();
                }
                break;
            }
            catch (Exception e)
            {
                if (GameStore.IsDeadlock(e) && attempt < 4) { System.Threading.Thread.Sleep(40 * attempt); continue; }
                if (!IsDuplicate(e)) throw;
                break;
            }
            return GameStore.Events(db, gameId).First(x => x.client_event_id == clientId);
        }

        protected static bool IsDuplicate(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
            {
                var sql = x as SqlException;
                if (sql != null && (sql.Number == 2627 || sql.Number == 2601)) return true;
            }
            return false;
        }

        protected Dictionary<int, int> UserTeams(int matchId)
        {
            return AttendanceStore.GetTeams(db, matchId).ToDictionary(t => t.user_id, t => t.team_no);
        }

        /// <summary>Everything a live-game screen needs, from the server's point of view of "now".</summary>
        protected object BuildState(Match m, int me)
        {
            DateTime now = GameStore.Now(db);
            var split = AttendanceStore.GetSplit(db, m.match_id);
            var teamRows = AttendanceStore.GetTeams(db, m.match_id);
            int k = split == null ? 0 : split.team_count;
            bool manager = IsManager(m.league_id);
            bool published = split != null && split.published;
            var games = GameStore.Games(db, m.match_id);
            var evMap = games.ToDictionary(g => g.game_id, g => GameStore.Events(db, g.game_id));
            var members = db.Listed_in.Where(l => l.league_id == m.league_id).Select(l => new { l.user_id, l.nickname, l.Player.picture }).ToList();
            var nick = members.ToDictionary(x => x.user_id, x => x.nickname);
            var pics = members.ToDictionary(x => x.user_id, x => x.picture);
            var pos = GameStore.PositionsForLeague(db, m.league_id);
            Func<int?, string> nameOf = id => id != null && nick.ContainsKey(id.Value) ? nick[id.Value] : null;

            var sks = GameStore.Scorekeepers(db, m.match_id);
            int? myTeam = sks.Where(s => s.user_id == me).Select(s => (int?)s.team_no).FirstOrDefault();
            var active = games.FirstOrDefault(g => g.status == "live" || g.status == "paused");
            var review = games.Where(g => g.status == "finished").OrderBy(g => g.game_no).LastOrDefault();
            var shown = active ?? review;
            var next = GameStore.NextSuggestion(games, evMap, k);

            bool canStart = false; string whyNot = null;
            if (k < 2 || split == null) whyNot = "no_teams";
            else if (!published) whyNot = "not_published";
            else if (active != null) whyNot = "game_in_progress";
            else if (games.Count > 0 && games.OrderBy(g => g.game_no).Last().status == "submitted") whyNot = "submitted";
            else if (myTeam == null) whyNot = "not_scorekeeper";
            else if (k == 2 && myTeam != 0) whyNot = "not_turn";
            else if (k >= 3 && myTeam == 0) whyNot = "not_turn";
            else
            {
                canStart = true;
                var finished = games.Where(g => g.status != "live" && g.status != "paused").ToList();
                if (k == 3 && finished.Count > 0)
                {
                    var waiting = next.waiting;
                    if (waiting.Count == 0 || waiting[0] != myTeam.Value) { canStart = false; whyNot = "not_turn"; }
                }
            }

            object gameBody = null;
            if (shown != null)
            {
                var ev = evMap[shown.game_id];
                var sc = GameStore.Score(shown, ev);
                long elapsed = GameStore.ElapsedMs(shown, now);
                gameBody = new
                {
                    shown.game_id, shown.game_no, shown.team_a, shown.team_b, shown.status, shown.duration_min,
                    elapsed_ms = elapsed, remaining_ms = (long)shown.duration_min * 60000L - elapsed,
                    score_a = sc[0], score_b = sc[1],
                    started_at = Utc(shown.started_at),
                    scorekeeper = new { user_id = shown.scorekeeper_user_id, nickname = nameOf(shown.scorekeeper_user_id) },
                    gk_a = shown.gk_a_user_id, gk_b = shown.gk_b_user_id,
                    i_am_scorekeeper = shown.scorekeeper_user_id == me,
                    events = ev.Select(e => new
                    {
                        e.event_id, e.seq, e.type, e.team_no, e.user_id, nickname = nameOf(e.user_id), e.assist_user_id, assist_nickname = nameOf(e.assist_user_id),
                        e.game_second, e.voided, e.client_event_id, e.after_end
                    }).ToList(),
                    // goals added, cancelled or restored after the final whistle (corrections are allowed until the results are sent)
                    changed_after_end = ev.Count(e => e.after_end)
                };
            }

            bool seeTeams = published || manager || myTeam != null;
            var teams = !seeTeams ? null : Enumerable.Range(1, k).Select(n => new
            {
                team_no = n,
                players = teamRows.Where(t => t.team_no == n).Select(t => new
                {
                    t.user_id, nickname = nameOf(t.user_id), picture = pics.ContainsKey(t.user_id) ? pics[t.user_id] : null,
                    main_position = pos.ContainsKey(t.user_id) ? pos[t.user_id].main_position : null,
                    positions = pos.ContainsKey(t.user_id) ? GameStore.SplitPositions(pos[t.user_id].preferred_positions) : new string[0]
                }).OrderBy(p => p.nickname).ToList()
            }).ToList();

            string phase = active != null ? "live" : review != null ? "review" : games.Count > 0 ? "submitted" : "none";
            return new
            {
                server_now = Utc(now), match_id = m.match_id, league_id = m.league_id,
                match_date = m.match_date, match_time = m.match_time.ToString(@"hh\:mm"),
                team_count = k, published, phase,
                default_minutes = DefaultMinutes(m.match_id),
                scorekeepers = sks.Select(s => new { s.team_no, s.user_id, nickname = nameOf(s.user_id) }).ToList(),
                my_scorekeeper_team = myTeam, can_start = canStart, why_not = whyNot,
                next, standings = k >= 2 ? GameStore.Standings(games, evMap, k) : null,
                game = gameBody,
                games_played = games.Count(g => g.status == "finished" || g.status == "submitted"),
                teams
            };
        }
    }

    // ------------------------------------------------------------------ positions + onboarding

    public class PositionsController : GameBaseController
    {
        // POST: api/Positions  (body: positions = ["GK","DEF"], main = "DEF") - the caller sets the roles they like to play
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                int? me = CurrentUserId; if (me == null) return Forbidden();
                GameStore.EnsureSchema(db);
                var rawList = body["positions"] as JArray ?? new JArray();
                if (rawList.Count > 3) return Bad("Choose up to 3 positions");
                var list = rawList.Select(x => ((string)x ?? "").Trim().ToUpperInvariant()).Distinct().ToList();
                if (list.Any(p => !GameStore.PositionCodes.Contains(p))) return Bad("Unknown position");
                if (list.Count > 3) return Bad("Choose up to 3 positions");
                if (list.Contains("ANY") && list.Count > 1) return Bad("Flexible can't be combined with other positions");
                string main = ((string)body["main"] ?? "").Trim().ToUpperInvariant();
                if (list.Count == 0) main = null;
                else if (main == "") main = list[0];
                else if (!list.Contains(main)) return Bad("The main position must be one of the chosen positions");

                db.Database.ExecuteSqlCommand("update dbo.Player set preferred_positions=@p0, main_position=@p1 where user_id=@p2",
                    list.Count == 0 ? (object)DBNull.Value : string.Join(",", list), (object)main ?? DBNull.Value, me.Value);
                return Json(new { positions = list, main_position = main });
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    public class OnboardingController : GameBaseController
    {
        // POST: api/Onboarding  (body: step 0..3 or done = true)
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                int? me = CurrentUserId; if (me == null) return Forbidden();
                GameStore.EnsureSchema(db);
                bool done = body["done"] != null && (bool)body["done"];
                int? step = Int(body, "step");
                if (!done && (step == null || step < 0 || step > 3)) return Bad("step must be between 0 and 3");
                if (done)
                    db.Database.ExecuteSqlCommand("update dbo.Player set onboarding_step=3, onboarded_at=isnull(onboarded_at, sysutcdatetime()) where user_id=@p0", me.Value);
                else
                    db.Database.ExecuteSqlCommand("update dbo.Player set onboarding_step=@p0 where user_id=@p1 and onboarded_at is null", (byte)step.Value, me.Value);
                var p = GameStore.GetPlayerExtra(db, me.Value);
                return Json(new { onboarded = p != null && p.onboarded_at != null, onboarding_step = p == null ? 0 : (int)p.onboarding_step });
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    // ------------------------------------------------------------------ settings + scorekeepers

    public class GameSettingsController : GameBaseController
    {
        // POST: api/GameSettings  (body: league_id, default_game_minutes) or (match_id, duration_min) - manager only
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                int? me = CurrentUserId; if (me == null) return Forbidden();
                GameStore.EnsureSchema(db);
                int? leagueId = Int(body, "league_id"), matchId = Int(body, "match_id");
                if (matchId != null)
                {
                    var m = db.Match.FirstOrDefault(x => x.match_id == matchId.Value);
                    if (m == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found");
                    if (!IsManager(m.league_id)) return Forbidden();
                    int? mins = Int(body, "duration_min");
                    if (mins != null && (mins < 1 || mins > 120)) return Bad("Game length must be between 1 and 120 minutes");
                    db.Database.ExecuteSqlCommand("update dbo.Match set duration_min=@p0 where match_id=@p1", (object)mins ?? DBNull.Value, matchId.Value);
                    return Json(new { match_id = matchId.Value, duration_min = DefaultMinutes(matchId.Value) });
                }
                if (leagueId == null) return Bad("league_id or match_id is required");
                if (!IsManager(leagueId.Value)) return Forbidden();
                int? d = Int(body, "default_game_minutes");
                if (d == null || d < 1 || d > 120) return Bad("Game length must be between 1 and 120 minutes");
                db.Database.ExecuteSqlCommand("update dbo.League set default_game_minutes=@p0 where league_id=@p1", d.Value, leagueId.Value);
                return Json(new { league_id = leagueId.Value, default_game_minutes = d.Value });
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    public class ScorekeepersController : GameBaseController
    {
        // POST: api/Scorekeepers  (body: match_id, team_no, user_id | user_id = null to clear | auto = true) - manager only
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                HttpResponseMessage err; var m = MemberMatch(Int(body, "match_id"), out err); if (err != null) return err;
                if (!IsManager(m.league_id)) return Deny("Only the league manager can choose scorekeepers");
                var split = AttendanceStore.GetSplit(db, m.match_id);
                if (split == null) return Bad("Teams were not split for this match");
                if (db.Database.SqlQuery<int>("select count(*) from dbo.Game where match_id=@p0 and status in ('live','paused')", m.match_id).First() > 0)
                    return Conflict("A game is in progress");
                var teams = UserTeams(m.match_id);
                int k = split.team_count;

                if (body["auto"] != null && (bool)body["auto"])
                {
                    var past = db.Database.SqlQuery<SkRow>("select scorekeeper_user_id as user_id, count(*) as team_no from dbo.Game where league_id=@p0 group by scorekeeper_user_id", m.league_id)
                        .ToDictionary(x => x.user_id, x => x.team_no);
                    var have = GameStore.Scorekeepers(db, m.match_id);
                    var slots = k == 2 ? new[] { 0 } : Enumerable.Range(1, k).ToArray();
                    foreach (int t in slots)
                    {
                        if (have.Any(h => h.team_no == t)) continue;
                        var taken = GameStore.Scorekeepers(db, m.match_id).Select(h => h.user_id).ToList();
                        // team 0 (an evening scorekeeper of a 2-team night) is picked among those who are coming but not in a team yet, else any player.
                        var coming = AttendanceStore.ConfirmedIds(db, m.match_id);
                        var pool = t == 0
                            ? coming.Where(u => !taken.Contains(u)).OrderByDescending(u => teams.ContainsKey(u) ? 0 : 1).ToList()
                            : teams.Where(kv => kv.Value == t).Select(kv => kv.Key).Where(u => !taken.Contains(u)).ToList();
                        if (pool.Count == 0) continue;
                        int pick = pool.OrderByDescending(u => past.ContainsKey(u) ? past[u] : 0).ThenBy(u => u).First();
                        db.Database.ExecuteSqlCommand("insert into dbo.Match_scorekeeper(match_id,team_no,user_id) values(@p0,@p1,@p2)", m.match_id, t, pick);
                    }
                    return Json(new { scorekeepers = GameStore.Scorekeepers(db, m.match_id) });
                }

                int? teamNo = Int(body, "team_no"), userId = Int(body, "user_id");
                if (teamNo == null || teamNo < 0 || teamNo > k) return Bad("team_no is invalid");
                if (k == 2 && teamNo != 0) return Bad("In a two-team match choose one scorekeeper for the evening");
                if (k > 2 && teamNo == 0) return Bad("Choose a scorekeeper for each team");
                if (userId == null)
                {
                    db.Database.ExecuteSqlCommand("delete from dbo.Match_scorekeeper where match_id=@p0 and team_no=@p1", m.match_id, teamNo.Value);
                    return Json(new { scorekeepers = GameStore.Scorekeepers(db, m.match_id) });
                }
                if (teamNo == 0)
                {
                    if (!AttendanceStore.ConfirmedIds(db, m.match_id).Contains(userId.Value)) return Bad("The scorekeeper must be coming to the match");
                }
                else if (!teams.ContainsKey(userId.Value) || teams[userId.Value] != teamNo.Value) return Bad("The player does not belong to this team");

                using (var tx = db.Database.BeginTransaction())
                {
                    db.Database.ExecuteSqlCommand("delete from dbo.Match_scorekeeper where match_id=@p0 and (team_no=@p1 or user_id=@p2)", m.match_id, teamNo.Value, userId.Value);
                    db.Database.ExecuteSqlCommand("insert into dbo.Match_scorekeeper(match_id,team_no,user_id) values(@p0,@p1,@p2)", m.match_id, teamNo.Value, userId.Value);
                    tx.Commit();
                }
                return Json(new { scorekeepers = GameStore.Scorekeepers(db, m.match_id) });
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    // ------------------------------------------------------------------ the game itself

    public class GameStateController : GameBaseController
    {
        // POST: api/GameState  (body: match_id)
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                HttpResponseMessage err; var m = MemberMatch(Int(body, "match_id"), out err); if (err != null) return err;
                return Json(BuildState(m, CurrentUserId.Value));
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    public class GameStartController : GameBaseController
    {
        // POST: api/GameStart  (body: match_id, team_a, team_b, gk_a, gk_b, duration_min) - only the scorekeeper whose team waits
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                HttpResponseMessage err; var m = MemberMatch(Int(body, "match_id"), out err); if (err != null) return err;
                int me = CurrentUserId.Value;
                var split = AttendanceStore.GetSplit(db, m.match_id);
                if (split == null || split.team_count < 2) return Bad("Teams were not split for this match");
                if (!split.published) return Bad("Publish the teams before starting a game");
                int k = split.team_count;
                var sks = GameStore.Scorekeepers(db, m.match_id);
                int? myTeam = sks.Where(s => s.user_id == me).Select(s => (int?)s.team_no).FirstOrDefault();
                const string notYou = "Only the scorekeeper of the waiting team can start the game";
                if (myTeam == null) return Deny(notYou);

                int? a = Int(body, "team_a"), b = Int(body, "team_b");
                if (a == null || b == null || a == b || a < 1 || b < 1 || a > k || b > k) return Bad("Choose two different teams");
                if (k == 2 ? myTeam != 0 : (myTeam == 0 || myTeam == a || myTeam == b)) return Deny(notYou);

                var games = GameStore.Games(db, m.match_id);
                if (games.Any(g => g.status == "live" || g.status == "paused")) return Conflict("A game is already in progress");
                if (k == 3 && games.Count > 0)
                {
                    var evMap = games.ToDictionary(g => g.game_id, g => GameStore.Events(db, g.game_id));
                    var waiting = GameStore.NextSuggestion(games, evMap, k).waiting;
                    if (waiting.Count == 0 || waiting[0] != myTeam.Value) return Deny("It is not your team's turn to keep score");
                }

                var teams = UserTeams(m.match_id);
                int? gkA = Int(body, "gk_a"), gkB = Int(body, "gk_b");
                if (gkA != null && (!teams.ContainsKey(gkA.Value) || teams[gkA.Value] != a.Value)) return Bad("The goalkeeper is not in the team");
                if (gkB != null && (!teams.ContainsKey(gkB.Value) || teams[gkB.Value] != b.Value)) return Bad("The goalkeeper is not in the team");
                int minutes = Int(body, "duration_min") ?? DefaultMinutes(m.match_id);
                if (minutes < 1 || minutes > 120) return Bad("Game length must be between 1 and 120 minutes");

                int no = games.Count == 0 ? 1 : games.Max(g => g.game_no) + 1;
                try
                {
                    db.Database.ExecuteSqlCommand(
                        "insert into dbo.Game(match_id,league_id,game_no,team_a,team_b,duration_min,status,started_at,scorekeeper_user_id,gk_a_user_id,gk_b_user_id) values(@p0,@p1,@p2,@p3,@p4,@p5,'live',sysutcdatetime(),@p6,@p7,@p8)",
                        m.match_id, m.league_id, no, a.Value, b.Value, minutes, me, (object)gkA ?? DBNull.Value, (object)gkB ?? DBNull.Value);
                }
                catch (Exception e)
                {
                    if (IsDuplicate(e)) return Conflict("A game is already in progress");
                    throw;
                }
                return Json(BuildState(m, me));
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    public class GameEventController : GameBaseController
    {
        private static readonly string[] Allowed = { "goal", "own_goal", "pen_missed", "gk_change" };

        // POST: api/GameEvent  (body: game_id, client_event_id, type, team_no, user_id, assist_user_id, game_second)
        //                      or (body: game_id, event_id, void = true|false) to cancel / restore an event
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                int? me = CurrentUserId; if (me == null) return Forbidden();
                GameStore.EnsureSchema(db);
                int? gameId = Int(body, "game_id");
                var g = gameId == null ? null : GameStore.GetGame(db, gameId.Value);
                if (g == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Game was not found");
                if (!db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == g.league_id)) return Forbidden();
                if (g.scorekeeper_user_id != me.Value) return Deny("Only the scorekeeper of this game can do this");
                if (g.status == "submitted") return Bad("The results of this game were already sent for approval");
                var m = db.Match.First(x => x.match_id == g.match_id);

                if (body["event_id"] != null)
                {
                    int eventId = (int)body["event_id"];
                    bool v = body["void"] == null || (bool)body["void"];
                    var e0 = GameStore.Events(db, g.game_id).FirstOrDefault(x => x.event_id == eventId);
                    if (e0 == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Event was not found");
                    if (!(e0.type == "goal" || e0.type == "own_goal" || e0.type == "pen_missed")) return Bad("This event can't be cancelled");
                    db.Database.ExecuteSqlCommand(
                        "update dbo.Game_event set after_end = case when voided<>@p0 and @p2='finished' then 1 else after_end end, voided=@p0 where event_id=@p1",
                        v, eventId, g.status);
                    return Json(BuildState(m, me.Value));
                }

                string type = ((string)body["type"] ?? "").Trim();
                string clientId = ((string)body["client_event_id"] ?? "").Trim();
                if (!Allowed.Contains(type)) return Bad("Unknown event type");
                if (clientId.Length == 0 || clientId.Length > 40) return Bad("client_event_id is required");
                int? teamNo = Int(body, "team_no"), userId = Int(body, "user_id"), assist = Int(body, "assist_user_id");
                if (teamNo == null || (teamNo != g.team_a && teamNo != g.team_b)) return Bad("The team is not playing in this game");
                if (userId == null) return Bad("user_id is required");
                var teams = UserTeams(g.match_id);
                if (!teams.ContainsKey(userId.Value) || teams[userId.Value] != teamNo.Value) return Bad("The player does not belong to this team");
                if (type == "goal" && assist != null)
                {
                    if (assist == userId) return Bad("A player can't assist their own goal");
                    if (!teams.ContainsKey(assist.Value) || teams[assist.Value] != teamNo.Value) return Bad("The assisting player must be in the same team");
                }
                if (type != "goal") assist = null;

                int second = (int)(GameStore.ElapsedMs(g, GameStore.Now(db)) / 1000);
                int? given = Int(body, "game_second");
                if (given != null && given >= 0 && given <= second) second = given.Value;   // a late (queued) event keeps its own second; one from the future is replaced by the server clock

                AddEvent(g.game_id, type, teamNo, userId, assist, second, clientId, me.Value);
                if (type == "gk_change") { /* applied when totals are computed */ }
                return Json(BuildState(m, me.Value));
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    public class GameControlController : GameBaseController
    {
        // POST: api/GameControl  (body: game_id, action = pause | resume | extend | finish | announce | handover, minutes, kind, user_id)
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                int? me = CurrentUserId; if (me == null) return Forbidden();
                GameStore.EnsureSchema(db);
                int? gameId = Int(body, "game_id");
                var g = gameId == null ? null : GameStore.GetGame(db, gameId.Value);
                if (g == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Game was not found");
                if (!db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == g.league_id)) return Forbidden();
                var m = db.Match.First(x => x.match_id == g.match_id);
                string action = ((string)body["action"] ?? "").Trim();
                DateTime now = GameStore.Now(db);
                int second = (int)(GameStore.ElapsedMs(g, now) / 1000);
                string cid = Guid.NewGuid().ToString("N");

                if (action == "handover")
                {
                    if (!IsManager(g.league_id)) return Deny("Only the league manager can change the scorekeeper");
                    int? to = Int(body, "user_id");
                    if (to == null || !GameStore.Scorekeepers(db, g.match_id).Any(s => s.user_id == to.Value)) return Bad("The new scorekeeper must be one of the match scorekeepers");
                    if (g.status == "submitted") return Bad("The results of this game were already sent for approval");
                    db.Database.ExecuteSqlCommand("update dbo.Game set scorekeeper_user_id=@p0 where game_id=@p1", to.Value, g.game_id);
                    return Json(BuildState(m, me.Value));
                }

                if (g.scorekeeper_user_id != me.Value) return Deny("Only the scorekeeper of this game can do this");
                bool active = g.status == "live" || g.status == "paused";
                switch (action)
                {
                    case "pause":
                        if (g.status != "live") return Conflict("The game is not running");
                        if (db.Database.ExecuteSqlCommand("update dbo.Game set status='paused', paused_at=sysutcdatetime() where game_id=@p0 and status='live'", g.game_id) > 0)
                            AddEvent(g.game_id, "pause", null, null, null, second, cid, me.Value);
                        break;
                    case "resume":
                        if (g.status != "paused") return Conflict("The game is not paused");
                        if (db.Database.ExecuteSqlCommand("update dbo.Game set status='live', paused_total_ms=paused_total_ms+datediff_big(millisecond, paused_at, sysutcdatetime()), paused_at=null where game_id=@p0 and status='paused'", g.game_id) > 0)
                            AddEvent(g.game_id, "resume", null, null, null, second, cid, me.Value);
                        break;
                    case "extend":
                        if (!active) return Conflict("The game is over");
                        int? mins = Int(body, "minutes");
                        if (mins == null || mins < 1 || mins > 10) return Bad("Extra time must be between 1 and 10 minutes");
                        if (g.duration_min + mins.Value > 120) return Bad("A game can't be longer than 120 minutes");
                        db.Database.ExecuteSqlCommand("update dbo.Game set duration_min=duration_min+@p0 where game_id=@p1", mins.Value, g.game_id);
                        AddEvent(g.game_id, "extend", null, null, null, second, cid, me.Value);
                        break;
                    case "announce":
                        if (!active) return Conflict("The game is over");
                        string kind = ((string)body["kind"] ?? "").Trim();
                        if (kind != "last_minute" && kind != "last_attack") return Bad("Unknown announcement");
                        AddEvent(g.game_id, kind, null, null, null, second, g.game_id + "-" + kind + "-" + g.duration_min, me.Value);
                        break;
                    case "finish":
                        if (!active) return Conflict("The game is already over");
                        if (db.Database.ExecuteSqlCommand(
                            "update dbo.Game set status='finished', ended_at=sysutcdatetime(), paused_total_ms=paused_total_ms+case when paused_at is null then 0 else datediff_big(millisecond, paused_at, sysutcdatetime()) end, paused_at=null where game_id=@p0 and status in ('live','paused')", g.game_id) > 0)
                            AddEvent(g.game_id, "finish", null, null, null, second, g.game_id + "-finish", me.Value);
                        break;
                    default:
                        return Bad("Unknown action");
                }
                return Json(BuildState(m, me.Value));
            }
            catch (Exception e) { return Failed(e); }
        }
    }

    public class GameSubmitController : GameBaseController
    {
        // POST: api/GameSubmit  (body: match_id) - turns the games of the match into results waiting for the manager's approval
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                if (body == null) return Bad("The request data is invalid");
                HttpResponseMessage err; var m = MemberMatch(Int(body, "match_id"), out err); if (err != null) return err;
                int me = CurrentUserId.Value;
                bool isSk = GameStore.Scorekeepers(db, m.match_id).Any(s => s.user_id == me);
                if (!isSk && !IsManager(m.league_id)) return Deny("Only a scorekeeper or the league manager can send the results");

                using (var tx = db.Database.BeginTransaction())
                {
                GameStore.Lock(db, "game-submit-" + m.match_id);   // a double tap or manager + scorekeeper at once must not write the rows twice
                var games = GameStore.Games(db, m.match_id);
                if (games.Any(g => g.status == "live" || g.status == "paused")) return Conflict("A game is still in progress");
                var todo = games.Where(g => g.status == "finished").ToList();
                if (todo.Count == 0)
                {
                    if (games.Any(g => g.status == "submitted")) return Json(new { created = 0, updated = 0, skipped = 0, games = 0, already_sent = true });   // a double tap or the other person got there first
                    return Bad("There are no finished games to send");
                }

                var userTeam = UserTeams(m.match_id);
                var totals = GameStore.Totals(db, games, userTeam);
                int created = 0, updated = 0, skipped = 0;
                foreach (var kv in totals)
                {
                    if (!db.Listed_in.Any(l => l.user_id == kv.Key && l.league_id == m.league_id)) continue;
                    var t = kv.Value;
                    var row = db.Active_in.FirstOrDefault(a => a.user_id == kv.Key && a.match_id == m.match_id);
                    if (row == null)
                    {
                        string color = userTeam.ContainsKey(kv.Key) ? "team" + userTeam[kv.Key] : "blue";
                        db.Active_in.Add(new Active_in
                        {
                            user_id = kv.Key, match_id = m.match_id, league_id = m.league_id, match_color = color,
                            wins = t.wins, goals_scored = t.goals, assists = t.assists, pen_missed = t.pen_missed, goals_recieved = t.conceded
                        });
                        created++;
                    }
                    else if (row.apporval_status == 0)
                    {
                        row.wins = t.wins; row.goals_scored = t.goals; row.assists = t.assists; row.pen_missed = t.pen_missed; row.goals_recieved = t.conceded;
                        updated++;
                    }
                    else skipped++;
                }
                db.SaveChanges();
                db.Database.ExecuteSqlCommand("update dbo.Game set status='submitted' where match_id=@p0 and status='finished'", m.match_id);
                tx.Commit();
                return Json(new { created, updated, skipped, games = todo.Count });
                }
            }
            catch (Exception e) { return Failed(e); }
        }
    }
}
