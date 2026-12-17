using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    /// <summary>Manager: builds a draft split of the CONFIRMED players into team_count teams (balanced by player_score, or random).</summary>
    public class SplitTeamsController : BaseApiController
    {
        // POST: api/SplitTeams  (body: match_id, team_count, mode = balanced | random, seed optional)
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                int? me = CurrentUserId; int? matchId = Int(body, "match_id"); int? k = Int(body, "team_count");
                string mode = ((string)body["mode"] ?? "balanced").Trim().ToLowerInvariant();
                if (me == null) return Forbidden();
                if (matchId == null || k == null || (mode != "balanced" && mode != "random"))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "match_id, team_count and mode (balanced or random) are required");

                AttendanceStore.EnsureSchema(db);
                var m = db.Match.FirstOrDefault(x => x.match_id == matchId.Value);
                if (m == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found");
                if (!IsManager(m.league_id)) return Forbidden();

                var ids = AttendanceStore.ConfirmedIds(db, m.match_id);
                if (k.Value < 2 || k.Value > 8) return Request.CreateResponse(HttpStatusCode.BadRequest, "Choose between 2 and 8 teams");
                if (ids.Count < k.Value * 2)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Not enough confirmed players for " + k.Value + " teams (at least 2 per team)");

                var scores = db.Player.Where(p => ids.Contains(p.user_id)).Select(p => new { p.user_id, p.player_score }).ToList();
                var keepers = new HashSet<int>(GameStore.PositionsForLeague(db, m.league_id).Where(kv => GameStore.SplitPositions(kv.Value.preferred_positions).Contains("GK")).Select(kv => kv.Key));
                var players = ids.Select(id => new SplitPlayer { Id = id, Score = (double)scores.First(s => s.user_id == id).player_score, Keeper = keepers.Contains(id) }).ToList();

                int seed = (int?)body["seed"] ?? new Random().Next();
                var teams = TeamSplitter.Split(players, k.Value, seed, mode == "balanced");

                var map = new Dictionary<int, int>();
                for (int i = 0; i < teams.Count; i++) foreach (var p in teams[i]) map[p.Id] = i + 1;
                AttendanceStore.SaveSplit(db, m.match_id, k.Value, mode, seed, TeamSplitter.Spread(teams), false, map);

                return Request.CreateResponse(HttpStatusCode.OK, AttendanceStore.Roster(db, m, me.Value, true), JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e) { return ServerError(e, "SplitTeams failed"); }
        }
    }

    /// <summary>Manager: saves a hand-edited split and (optionally) publishes it to the players.</summary>
    public class SaveSplitController : BaseApiController
    {
        // POST: api/SaveSplit  (body: match_id, publish, teams: [ { team_no, user_ids: [] } ])
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                int? me = CurrentUserId; int? matchId = Int(body, "match_id");
                bool publish = (bool?)body["publish"] ?? false;
                var arr = body["teams"] as JArray;
                if (me == null) return Forbidden();
                if (matchId == null || arr == null || arr.Count < 2 || arr.Count > 8)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "match_id and 2-8 teams are required");

                AttendanceStore.EnsureSchema(db);
                var m = db.Match.FirstOrDefault(x => x.match_id == matchId.Value);
                if (m == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found");
                if (!IsManager(m.league_id)) return Forbidden();

                var confirmed = AttendanceStore.ConfirmedIds(db, m.match_id);
                var map = new Dictionary<int, int>();
                int k = arr.Count;
                var teamSets = new List<List<int>>();
                for (int i = 0; i < k; i++)
                {
                    var ids = ((arr[i]["user_ids"] as JArray) ?? new JArray()).Select(x => (int)x).ToList();
                    if (ids.Count == 0) return Request.CreateResponse(HttpStatusCode.BadRequest, "Every team needs at least one player");
                    foreach (int id in ids)
                    {
                        if (!confirmed.Contains(id)) return Request.CreateResponse(HttpStatusCode.BadRequest, "Only confirmed players can be placed in a team");
                        if (map.ContainsKey(id)) return Request.CreateResponse(HttpStatusCode.BadRequest, "A player appears in two teams");
                        map[id] = i + 1;
                    }
                    teamSets.Add(ids);
                }
                if (publish && confirmed.Any(id => !map.ContainsKey(id)))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Place every confirmed player in a team before publishing");

                var scores = db.Player.Where(p => map.Keys.Contains(p.user_id)).Select(p => new { p.user_id, p.player_score }).ToList();
                var teams = teamSets.Select(ids => ids.Select(id => new SplitPlayer { Id = id, Score = (double)scores.First(s => s.user_id == id).player_score }).ToList()).ToList();

                var old = AttendanceStore.GetSplit(db, m.match_id);
                AttendanceStore.SaveSplit(db, m.match_id, k, "manual", old != null ? old.seed : 0, TeamSplitter.Spread(teams), publish, map);

                return Request.CreateResponse(HttpStatusCode.OK, AttendanceStore.Roster(db, m, me.Value, true), JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e) { return ServerError(e, "SaveSplit failed"); }
        }
    }
}
