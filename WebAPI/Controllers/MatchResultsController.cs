using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class MatchResultsController : BaseApiController
    {
        // GET: api/MatchResults  (body: user_id, match_id)
        public HttpResponseMessage Get(JObject matchData)
        {
            try
            {
                Active_in ac1 = Find(matchData, out HttpResponseMessage error);
                if (error != null) return error;

                Player p1 = db.Player.FirstOrDefault(p => p.user_id == ac1.user_id);
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    ac1.user_id,
                    nickname = p1 == null ? null : p1.nickname,
                    picture = p1 == null ? null : p1.picture,
                    ac1.league_id,
                    ac1.match_id,
                    ac1.wins,
                    ac1.pen_missed,
                    ac1.match_color,
                    ac1.goals_scored,
                    ac1.goals_recieved,
                    ac1.assists
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // POST: api/MatchResults  - a player submits the results form of a match (waits for the manager's approval)
        public HttpResponseMessage Post(JObject matchData)
        {
            try
            {
                int? userId = Int(matchData, "user_id"), matchId = Int(matchData, "match_id");
                if (userId == null || matchId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "user_id and match_id are required");

                if (!IsSelf(userId))
                    return Forbidden();

                string invalid = InvalidResults(matchData);
                if (invalid != null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, invalid);

                Active_in incoming = matchData.ToObject<Active_in>();

                if (db.Active_in.Any(a => a.user_id == userId.Value && a.match_id == matchId.Value))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Can't submit more than 1 Match Results form. Please wait for League Manager's approval, or Edit your existing form");

                Match match = db.Match.FirstOrDefault(m => m.match_id == matchId.Value);
                if (match == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found");

                if (!db.Listed_in.Any(l => l.user_id == userId.Value && l.league_id == match.league_id))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Player is not a member of this match's league");

                Active_in ac1 = new Active_in
                {
                    assists = incoming.assists,
                    goals_recieved = incoming.goals_recieved,
                    goals_scored = incoming.goals_scored,
                    match_color = incoming.match_color,
                    pen_missed = incoming.pen_missed,
                    wins = incoming.wins,
                    league_id = match.league_id,          // taken from the match, not trusted from the client
                    match_id = match.match_id,
                    user_id = userId.Value
                };
                db.Active_in.Add(ac1);
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, Result(ac1), JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // PUT: api/MatchResults  - the player edits a form that was not approved yet
        public HttpResponseMessage Put(JObject matchData)
        {
            try
            {
                Active_in ac1 = Find(matchData, out HttpResponseMessage error);
                if (error != null) return error;

                if (ac1.apporval_status != 0)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "These results were already approved and can't be edited");

                string invalid = InvalidResults(matchData);
                if (invalid != null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, invalid);

                Active_in incoming = matchData.ToObject<Active_in>();
                ac1.assists = incoming.assists;
                ac1.goals_recieved = incoming.goals_recieved;
                ac1.goals_scored = incoming.goals_scored;
                ac1.match_color = incoming.match_color;
                ac1.pen_missed = incoming.pen_missed;
                if (matchData["wins"] != null) ac1.wins = incoming.wins;   // wins used to be ignored on edit
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, Result(ac1), JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // DELETE: api/MatchResults  - withdraw a form that was not approved yet (it used to return OK without deleting anything)
        public HttpResponseMessage Delete(JObject matchData)
        {
            try
            {
                Active_in ac1 = Find(matchData, out HttpResponseMessage error);
                if (error != null) return error;

                if (ac1.apporval_status != 0)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "These results were already approved and can't be deleted");

                object deleted = Result(ac1);
                db.Active_in.Remove(ac1);
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, deleted, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        private Active_in Find(JObject data, out HttpResponseMessage error)
        {
            error = null;
            int? userId = Int(data, "user_id"), matchId = Int(data, "match_id");
            if (userId == null || matchId == null)
            {
                error = Request.CreateResponse(HttpStatusCode.BadRequest, "user_id and match_id are required");
                return null;
            }

            Active_in ac1 = db.Active_in.FirstOrDefault(a => a.user_id == userId.Value && a.match_id == matchId.Value);
            if (ac1 == null)
                error = Request.CreateResponse(HttpStatusCode.NotFound, "Match results were not found");
            else if (!IsSelf(userId) && !IsManager(ac1.league_id))
            {
                error = Forbidden();
                return null;
            }
            return ac1;
        }

        private static object Result(Active_in ac1)
        {
            return new
            {
                ac1.user_id,
                ac1.match_id,
                ac1.league_id,
                ac1.wins,
                ac1.pen_missed,
                ac1.match_color,
                ac1.goals_scored,
                ac1.goals_recieved,
                ac1.assists
            };
        }
    }
}
