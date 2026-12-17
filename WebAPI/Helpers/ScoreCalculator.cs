using System;
using ClassLibrary2;

namespace WebAPI.Helpers
{
    /// <summary>
    /// The game economy in one place (see GAME_ECONOMY.md). Everything is integer based and linear in the stored totals,
    /// so a player's value can always be recomputed from Player.total_* / games_played.
    ///
    ///  * Fantasy points  - what a player earned in a match; a fantasy team earns the points of its 4 players.
    ///  * Price           - Player.player_score; what the player costs in the transfer market. It follows the player's
    ///                      average fantasy points (shrunk towards the league average for players with few games) and
    ///                      can move by at most MaxPriceMove after every approved match.
    /// </summary>
    public static class GameEconomy
    {
        // ---- fantasy points per match
        public const int PointsPlayed = 4;        // showed up and played
        public const int PointsWin = 6;           // per win
        public const int PointsGoal = 8;
        public const int PointsAssist = 6;
        public const int PointsPenMissed = -4;
        public const int PointsGoalConceded = -1; // goals conceded while playing as goalkeeper

        // ---- market
        public const int StartingBudget = 100;
        public const int StartPrice = 20;         // price of a player with no games (and the "typical player" prior)
        public const int MinPrice = 8;
        public const int MaxPrice = 40;
        public const int MaxPriceMove = 5;        // max change of a price after one approved match
        public const int PriorGames = 3;          // how many "typical" games a newcomer is assumed to have played
        public const int MarketLockDays = 7;      // pending results older than this no longer lock the market

        public static int MatchPoints(Active_in a)
        {
            return PointsPlayed + a.wins * PointsWin + a.goals_scored * PointsGoal + a.assists * PointsAssist
                 + a.pen_missed * PointsPenMissed + a.goals_recieved * PointsGoalConceded;
        }

        /// <summary>All fantasy points the player ever earned (sum of MatchPoints over the approved matches).</summary>
        public static int TotalPoints(Player p)
        {
            return p.games_played * PointsPlayed + p.total_wins * PointsWin + p.total_goals_scored * PointsGoal
                 + p.total_assists * PointsAssist + p.total_pen_missed * PointsPenMissed + p.total_goals_recieved * PointsGoalConceded;
        }

        /// <summary>The price the player "deserves" from the totals: average points per game, shrunk towards StartPrice.</summary>
        public static int TargetPrice(Player p)
        {
            double avg = (TotalPoints(p) + (double)PriorGames * StartPrice) / (p.games_played + PriorGames);
            return Clamp((int)Math.Round(avg, MidpointRounding.AwayFromZero), MinPrice, MaxPrice);
        }

        /// <summary>The next price after a match: towards the target, but never by more than MaxPriceMove.</summary>
        public static int NextPrice(int currentPrice, Player p)
        {
            int cur = currentPrice <= 0 ? StartPrice : currentPrice;
            int move = Clamp(TargetPrice(p) - cur, -MaxPriceMove, MaxPriceMove);
            return Clamp(cur + move, MinPrice, MaxPrice);
        }

        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    /// <summary>The radar chart of the app (the three rates are per game; the "score" is the player's price).</summary>
    public static class ScoreCalculator
    {
        public struct Rates
        {
            public int Attack, Goalie, TeamPlayer, Score;
        }

        public static Rates Calculate(Player p)
        {
            if (p.games_played <= 0) return new Rates { Score = p.player_score };

            double gp = p.games_played;
            // Attack: goals (minus missed penalties) per game, TeamPlayer: wins and assists per game,
            // Goalie: 20 for a keeper who concedes nothing, falling as he concedes more (0 = never kept goal).
            int attack = Math.Max(0, (int)Math.Round((p.total_goals_scored * GameEconomy.PointsGoal + p.total_pen_missed * GameEconomy.PointsPenMissed) / gp));
            int teamPlayer = Math.Max(0, (int)Math.Round((p.total_wins * GameEconomy.PointsWin + p.total_assists * GameEconomy.PointsAssist) / gp));
            int goalie = p.total_goals_recieved <= 0 ? 0 : (int)Math.Round(20.0 / (1 + p.total_goals_recieved / gp));

            return new Rates { Attack = attack, Goalie = goalie, TeamPlayer = teamPlayer, Score = p.player_score };
        }
    }

    public static class MatchFormat
    {
        /// <summary>Colors are stored in nchar(10) columns (space padded); the app only needs the first word.</summary>
        public static string FirstWord(string color)
        {
            if (color == null) return null;
            string t = color.Trim();
            int idx = t.IndexOf(' ');
            return idx > 0 ? t.Substring(0, idx) : t;
        }

        /// <summary>Culture independent (it used to depend on the server's regional settings).</summary>
        public static string Date(DateTime d)
        {
            return d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
