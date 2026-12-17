-- Removes everything the e2e scripts create (accounts e2e_*@test.local and leagues only they belong to). Safe to re-run.
SET XACT_ABORT ON;
BEGIN TRAN;
DECLARE @u TABLE (id int PRIMARY KEY);
INSERT @u SELECT user_id FROM [User] WHERE email LIKE 'e2e[_]%@test.local';
DECLARE @l TABLE (id int PRIMARY KEY);
INSERT @l SELECT DISTINCT x.league_id FROM Listed_in x WHERE x.user_id IN (SELECT id FROM @u)
    AND NOT EXISTS (SELECT 1 FROM Listed_in o WHERE o.league_id = x.league_id AND o.user_id NOT IN (SELECT id FROM @u));
INSERT @l SELECT DISTINCT f.league_id FROM Fantasy_team f WHERE f.user_id IN (SELECT id FROM @u) AND f.league_id NOT IN (SELECT id FROM @l)
    AND NOT EXISTS (SELECT 1 FROM Listed_in o WHERE o.league_id = f.league_id AND o.user_id NOT IN (SELECT id FROM @u));

IF OBJECT_ID('Match_team') IS NOT NULL
BEGIN
    DELETE FROM Match_team WHERE user_id IN (SELECT id FROM @u) OR match_id IN (SELECT match_id FROM Match WHERE league_id IN (SELECT id FROM @l));
    DELETE FROM Match_attendance WHERE user_id IN (SELECT id FROM @u) OR match_id IN (SELECT match_id FROM Match WHERE league_id IN (SELECT id FROM @l));
    DELETE FROM Match_split WHERE match_id IN (SELECT match_id FROM Match WHERE league_id IN (SELECT id FROM @l));
END
IF OBJECT_ID('Game') IS NOT NULL
BEGIN
    DELETE FROM Game_event WHERE game_id IN (SELECT game_id FROM Game WHERE league_id IN (SELECT id FROM @l));
    DELETE FROM Game WHERE league_id IN (SELECT id FROM @l);
    DELETE FROM Match_scorekeeper WHERE user_id IN (SELECT id FROM @u) OR match_id IN (SELECT match_id FROM Match WHERE league_id IN (SELECT id FROM @l));
END
DELETE FROM Active_in WHERE user_id IN (SELECT id FROM @u) OR league_id IN (SELECT id FROM @l);
DELETE FROM Match WHERE league_id IN (SELECT id FROM @l);
UPDATE Fantasy_team SET player1 = NULL WHERE player1 IN (SELECT id FROM @u);
UPDATE Fantasy_team SET player2 = NULL WHERE player2 IN (SELECT id FROM @u);
UPDATE Fantasy_team SET player3 = NULL WHERE player3 IN (SELECT id FROM @u);
UPDATE Fantasy_team SET player4 = NULL WHERE player4 IN (SELECT id FROM @u);
DELETE FROM Fantasy_team WHERE user_id IN (SELECT id FROM @u) OR league_id IN (SELECT id FROM @l);
DELETE FROM Listed_in WHERE user_id IN (SELECT id FROM @u) OR league_id IN (SELECT id FROM @l);
DELETE FROM Player WHERE user_id IN (SELECT id FROM @u);
DELETE FROM [User] WHERE user_id IN (SELECT id FROM @u);
DELETE FROM League WHERE league_id IN (SELECT id FROM @l);
DELETE FROM Confirm WHERE email LIKE 'e2e[_]%';
COMMIT;
