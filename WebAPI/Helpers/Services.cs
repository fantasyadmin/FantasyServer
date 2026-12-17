using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using ClassLibrary2;
using NLog;

namespace WebAPI.Helpers
{
    /// <summary>Outcome of a business operation: HTTP status + body. Controllers only translate it to a response.</summary>
    public class ServiceResult
    {
        public HttpStatusCode Status { get; private set; }
        public object Body { get; private set; }

        public static ServiceResult Ok(object body) { return new ServiceResult { Status = HttpStatusCode.OK, Body = body }; }
        public static ServiceResult Fail(HttpStatusCode status, string message) { return new ServiceResult { Status = status, Body = message }; }
    }

    /// <summary>
    /// Everything the app needs after sign-in: the player, the active league (the requested one, otherwise the first the player
    /// joined), the player's team in it, the league members and the list of all the player's leagues. Shared by LogIn and Me.
    /// </summary>
    public class ProfileService
    {
        private readonly bgroup89_prod_Entities db;
        public ProfileService(bgroup89_prod_Entities db) { this.db = db; }

        public ServiceResult Build(int userId, int? leagueId)
        {
            Player p1 = db.Player.FirstOrDefault(p => p.user_id == userId);
            if (p1 == null) return ServiceResult.Fail(HttpStatusCode.NotFound, "User profile is incomplete (no player, league or fantasy team)");

            var memberships = db.Listed_in.Where(l => l.user_id == userId).OrderBy(l => l.registration_date).ToList();
            Listed_in ls1 = leagueId == null ? memberships.FirstOrDefault() : memberships.FirstOrDefault(l => l.league_id == leagueId.Value);
            if (ls1 == null) return ServiceResult.Fail(HttpStatusCode.NotFound, leagueId == null
                ? "User profile is incomplete (no player, league or fantasy team)" : "You are not a member of this league");

            League l1 = db.League.FirstOrDefault(l => l.league_id == ls1.league_id);
            Fantasy_team fs = l1 == null ? null : db.Fantasy_team.FirstOrDefault(f => f.league_id == l1.league_id && f.user_id == userId);
            if (l1 == null || fs == null)
                return ServiceResult.Fail(HttpStatusCode.NotFound, "User profile is incomplete (no player, league or fantasy team)");

            var positions = GameStore.PositionsForLeague(db, l1.league_id);
            var mine = GameStore.GetPlayerExtra(db, userId);
            int defaultMinutes = db.Database.SqlQuery<int>("select default_game_minutes from dbo.League where league_id=@p0", l1.league_id).FirstOrDefault();
            var usres_in_league = db.Listed_in
                .Join(db.Fantasy_team, f => f.user_id, p => p.user_id, (f, p) => new { Listed_in = f, Fantasy_team = p })
                .Where(fp => fp.Listed_in.league_id == l1.league_id && fp.Fantasy_team.league_id == l1.league_id)
                .Select(x => new
                {
                    x.Listed_in.user_id,
                    x.Listed_in.nickname,
                    x.Listed_in.Player.player_score,
                    x.Listed_in.Player.picture,
                    x.Listed_in.Player.total_assists,
                    x.Listed_in.Player.total_goals_recieved,
                    x.Listed_in.Player.total_goals_scored,
                    x.Listed_in.Player.total_pen_missed,
                    x.Listed_in.Player.total_wins,
                    x.Listed_in.Player.games_played,
                    league_manager = x.Listed_in.is_manager,
                    x.Fantasy_team.team_id,
                    x.Fantasy_team.team_points
                }).ToList()
                .Select(x => new
                {
                    x.user_id, x.nickname, x.player_score, x.picture, x.total_assists, x.total_goals_recieved, x.total_goals_scored,
                    x.total_pen_missed, x.total_wins, x.games_played, x.league_manager, x.team_id, x.team_points,
                    main_position = positions.ContainsKey(x.user_id) ? positions[x.user_id].main_position : null,
                    positions = positions.ContainsKey(x.user_id) ? GameStore.SplitPositions(positions[x.user_id].preferred_positions) : new string[0]
                }).ToList();

            var leagueIds = memberships.Select(m => m.league_id).ToList();
            var names = db.League.Where(l => leagueIds.Contains(l.league_id)).ToDictionary(l => l.league_id, l => l.league_name);
            var leagues = memberships.Select(m => new { m.league_id, league_name = names.ContainsKey(m.league_id) ? names[m.league_id] : "", league_manager = m.is_manager }).ToList();

            return ServiceResult.Ok(new
            {
                p1.user_id,
                token = JwtToken.Create(p1.user_id),
                p1.nickname,
                p1.picture,
                positions = mine == null ? new string[0] : GameStore.SplitPositions(mine.preferred_positions),
                main_position = mine == null ? null : mine.main_position,
                onboarded = mine != null && mine.onboarded_at != null,
                onboarding_step = mine == null ? 0 : (int)mine.onboarding_step,
                default_game_minutes = defaultMinutes,
                league_manager = ls1.is_manager,   // manager of THIS league
                p1.player_score,
                p1.total_assists,
                p1.total_goals_recieved,
                p1.total_goals_scored,
                p1.total_pen_missed,
                p1.total_wins,
                p1.games_played,
                usres_in_league,
                leagues,
                l1.league_id,
                l1.league_name,
                l1.league_picture,
                l1.league_rules,
                l1.invite_url,
                fs.team_budget,
                fs.team_id,
                fs.team_points
            });
        }
    }

    /// <summary>Fantasy-team operations (buy / sell players). Shared by ManageFantasyTeam and AddPlayer.</summary>
    public class TeamService
    {
        private readonly bgroup89_prod_Entities db;
        private readonly Logger logger;

        public TeamService(bgroup89_prod_Entities db, Logger logger) { this.db = db; this.logger = logger; }

        public ServiceResult Get(int teamId)
        {
            Fantasy_team ft = db.Fantasy_team.FirstOrDefault(f => f.team_id == teamId);
            if (ft == null) return ServiceResult.Fail(HttpStatusCode.NotFound, "Team not found");
            return ServiceResult.Ok(TeamResponse(ft));
        }

        /// <summary>
        /// The market is closed while results of a recent match wait for approval; otherwise somebody could buy a player
        /// who is already known to have had a great match before his price and the team points are updated.
        /// </summary>
        private bool MarketClosed(int leagueId)
        {
            DateTime since = DateTime.Now.AddDays(-GameEconomy.MarketLockDays);
            return db.Active_in.Any(a => a.league_id == leagueId && a.apporval_status == 0 && a.Match.match_date >= since);
        }

        public ServiceResult Buy(int teamId, int playerId)
        {
            Fantasy_team ft = db.Fantasy_team.FirstOrDefault(a => a.team_id == teamId);
            if (ft == null) return ServiceResult.Fail(HttpStatusCode.NotFound, "Team not found");

            Player p1 = db.Player.FirstOrDefault(p => p.user_id == playerId);
            if (p1 == null) return ServiceResult.Fail(HttpStatusCode.NotFound, "Player not found");

            if (MarketClosed(ft.league_id))
                return ServiceResult.Fail(HttpStatusCode.BadRequest, "The transfer market is closed until the manager approves the latest match results");

            // A team may only buy players that belong to its own league.
            if (!db.Listed_in.Any(l => l.user_id == p1.user_id && l.league_id == ft.league_id))
                return ServiceResult.Fail(HttpStatusCode.BadRequest, "Player is not a member of this league");

            if (ft.player1 == p1.user_id || ft.player2 == p1.user_id || ft.player3 == p1.user_id || ft.player4 == p1.user_id)
                return ServiceResult.Fail(HttpStatusCode.BadRequest, "Player Already in team!");

            if (ft.team_budget < p1.player_score)
                return ServiceResult.Fail(HttpStatusCode.BadRequest, "Team Budget is too low to buy this player");

            if (ft.player1 == null) ft.player1 = p1.user_id;
            else if (ft.player2 == null) ft.player2 = p1.user_id;
            else if (ft.player3 == null) ft.player3 = p1.user_id;
            else if (ft.player4 == null) ft.player4 = p1.user_id;
            else return ServiceResult.Fail(HttpStatusCode.BadRequest, "Not Enough room in team to buy player, sell a player and try again");

            ft.team_budget -= p1.player_score;
            db.SaveChanges();

            logger.Info("Player " + p1.user_id + " added to team " + ft.team_id);
            return ServiceResult.Ok(TeamResponse(ft));
        }

        public ServiceResult Sell(int teamId, int playerId)
        {
            Fantasy_team ft = db.Fantasy_team.FirstOrDefault(a => a.team_id == teamId);
            if (ft == null) return ServiceResult.Fail(HttpStatusCode.NotFound, "Team not found");

            Player p1 = db.Player.FirstOrDefault(p => p.user_id == playerId);
            if (p1 == null) return ServiceResult.Fail(HttpStatusCode.NotFound, "Player not found");

            if (MarketClosed(ft.league_id))
                return ServiceResult.Fail(HttpStatusCode.BadRequest, "The transfer market is closed until the manager approves the latest match results");

            bool removed = false;
            if (ft.player1 == p1.user_id) { ft.player1 = null; removed = true; }
            if (ft.player2 == p1.user_id) { ft.player2 = null; removed = true; }
            if (ft.player3 == p1.user_id) { ft.player3 = null; removed = true; }
            if (ft.player4 == p1.user_id) { ft.player4 = null; removed = true; }

            // Only refund when the player was really on the team (previously any id added money to the budget).
            if (!removed) return ServiceResult.Fail(HttpStatusCode.BadRequest, "Player is not in this team");

            ft.team_budget += p1.player_score;
            db.SaveChanges();

            logger.Info("Player " + p1.user_id + " removed from team " + ft.team_id);
            return ServiceResult.Ok(TeamResponse(ft));
        }

        // One query for all four team members (was four separate queries per response).
        private object TeamResponse(Fantasy_team ft)
        {
            List<int> ids = new int?[] { ft.player1, ft.player2, ft.player3, ft.player4 }
                .Where(i => i != null).Select(i => i.Value).Distinct().ToList();

            var cards = db.Player.Where(p => ids.Contains(p.user_id)).Select(x => new
            {
                x.user_id,
                x.nickname,
                x.picture,
                x.player_score,
                x.games_played,
                x.total_assists,
                x.total_goals_recieved,
                x.total_goals_scored,
                x.total_pen_missed,
                x.total_wins
            }).ToList().ToDictionary(c => c.user_id);

            Func<int?, object> pick = id => id != null && cards.ContainsKey(id.Value) ? (object)cards[id.Value] : null;

            return new
            {
                ft.league_id,
                ft.team_id,
                ft.user_id,
                ft.team_budget,
                ft.team_points,
                player1 = pick(ft.player1),
                player2 = pick(ft.player2),
                player3 = pick(ft.player3),
                player4 = pick(ft.player4)
            };
        }
    }

    /// <summary>League membership operations. Shared by ManageLeague and DeletePL.</summary>
    public class LeagueService
    {
        private readonly bgroup89_prod_Entities db;
        private readonly Logger logger;

        public LeagueService(bgroup89_prod_Entities db, Logger logger) { this.db = db; this.logger = logger; }

        public object Members(int leagueId)
        {
            return db.Listed_in.Where(x => x.league_id == leagueId)
                .Select(x => new { x.user_id, x.nickname, x.Player.player_score, x.Player.picture }).ToList();
        }

        public ServiceResult Leave(int lid, int uid)
        {
            Listed_in ls = db.Listed_in.FirstOrDefault(p => p.user_id == uid && p.league_id == lid);
            if (ls == null) return ServiceResult.Fail(HttpStatusCode.NotFound, "Player not found");

            // A league must never be left without a manager while it still has members.
            if (ls.is_manager
                && db.Listed_in.Any(x => x.league_id == lid && x.user_id != uid)
                && !db.Listed_in.Any(x => x.league_id == lid && x.user_id != uid && x.is_manager))
                return ServiceResult.Fail(HttpStatusCode.BadRequest, "This is the only manager of the league. Appoint another manager before removing them.");

            League l1 = db.League.First(l => l.league_id == lid);
            Player p1 = db.Player.FirstOrDefault(p => p.user_id == uid);
            int score = p1 == null ? 0 : p1.player_score;

            // The player's own team IN THIS LEAGUE (it used to delete the first team of that user in any league).
            db.Fantasy_team.RemoveRange(db.Fantasy_team.Where(f => f.user_id == uid && f.league_id == lid).ToList());

            // Other teams in the league that own this player: free the slot and refund the price (each team, not just the first).
            var owners = db.Fantasy_team.Where(t => t.league_id == lid && t.user_id != uid &&
                (t.player1 == uid || t.player2 == uid || t.player3 == uid || t.player4 == uid)).ToList();
            foreach (var team in owners)
            {
                if (team.player1 == uid) team.player1 = null;
                if (team.player2 == uid) team.player2 = null;
                if (team.player3 == uid) team.player3 = null;
                if (team.player4 == uid) team.player4 = null;
                team.team_budget += score;
            }

            db.Active_in.RemoveRange(db.Active_in.Where(a => a.league_id == lid && a.user_id == uid).ToList());
            db.Listed_in.Remove(ls);

            // Player statistics are global: only reset them when the player no longer belongs to any league.
            if (p1 != null && !db.Listed_in.Any(x => x.user_id == uid && x.league_id != lid))
            {
                p1.player_score = GameEconomy.StartPrice;
                p1.games_played = 0;
                p1.total_assists = 0;
                p1.total_goals_recieved = 0;
                p1.total_goals_scored = 0;
                p1.total_pen_missed = 0;
                p1.total_wins = 0;
            }

            if (p1 != null)
                p1.league_manager = db.Listed_in.Any(x => x.user_id == uid && x.league_id != lid && x.is_manager);

            db.SaveChanges();   // one atomic save for the whole removal
            logger.Info("User " + uid + " removed from league " + lid);

            return ServiceResult.Ok(new
            {
                l1.league_id,
                l1.league_name,
                l1.league_picture,
                l1.league_rules,
                usres_in_league = Members(lid)
            });
        }
    }
}
