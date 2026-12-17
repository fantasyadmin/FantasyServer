-- Game economy v2 migration (see GAME_ECONOMY.md).  Run ONCE per database, inside a backup window.
--  * every player gets a price from his real totals (0 games = 20, otherwise 8..40)
--  * "new season": fantasy rosters are emptied, budgets back to 100 and team points to 0
--    (old rosters were bought at the old prices - mostly 0 - and the old team_points were never maintained).
-- Formula (must match GameEconomy.cs):
--   points = games*4 + wins*6 + goals*8 + assists*6 + pen_missed*(-4) + goals_conceded*(-1)
--   price  = clamp(round((points + 3*20) / (games + 3)), 8, 40)
SET XACT_ABORT ON;
BEGIN TRAN;

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID('dbo.Player') AND c.name = 'player_score')
    ALTER TABLE dbo.Player ADD CONSTRAINT DF_Player_player_score DEFAULT 20 FOR player_score;

UPDATE dbo.Player SET player_score =
    CASE WHEN x.price < 8 THEN 8 WHEN x.price > 40 THEN 40 ELSE x.price END
FROM dbo.Player p
CROSS APPLY (SELECT CAST(ROUND((CAST(p.games_played * 4 + p.total_wins * 6 + p.total_goals_scored * 8 + p.total_assists * 6
                                      - p.total_pen_missed * 4 - p.total_goals_recieved + 60 AS float)) / (p.games_played + 3), 0) AS int) AS price) x;

UPDATE dbo.Fantasy_team SET player1 = NULL, player2 = NULL, player3 = NULL, player4 = NULL, team_budget = 100, team_points = 0;

SELECT COUNT(*) AS players, MIN(player_score) AS min_price, MAX(player_score) AS max_price FROM dbo.Player;
COMMIT;
