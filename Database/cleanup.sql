-- Fantasy-League data cleanup (one-off). Run inside ONE transaction; every step asserts the number of rows it touches
-- so nothing is committed if the data changed since the dry run.
-- Parameters (declared by the caller): @exp_dead, @exp_fix_team, @exp_fix_listed, @exp_orphan_listed, @exp_confirm
SET XACT_ABORT ON;
BEGIN TRAN;

-- 1. Dead-end accounts: no league registration, no fantasy team, no matches played, no stats, not used in any team.
SELECT u.user_id INTO #dead FROM [User] u
WHERE NOT EXISTS (SELECT 1 FROM Listed_in l WHERE l.user_id = u.user_id)
  AND NOT EXISTS (SELECT 1 FROM Fantasy_team f WHERE f.user_id = u.user_id
                  OR f.player1 = u.user_id OR f.player2 = u.user_id OR f.player3 = u.user_id OR f.player4 = u.user_id)
  AND NOT EXISTS (SELECT 1 FROM Active_in a WHERE a.user_id = u.user_id)
  AND NOT EXISTS (SELECT 1 FROM Player p WHERE p.user_id = u.user_id AND
                  (p.games_played > 0 OR p.player_score > 0 OR p.total_wins > 0 OR p.total_goals_scored > 0
                   OR p.total_assists > 0 OR p.total_pen_missed > 0 OR p.total_goals_recieved > 0));
IF (SELECT COUNT(*) FROM #dead) <> @exp_dead RAISERROR('dead-end user count changed', 16, 1);

-- 2. Repair: players registered to a league but without a fantasy team -> create the default team (budget 100, as Register does).
INSERT INTO Fantasy_team (team_budget, league_id, user_id, team_points)
SELECT DISTINCT 100, l.league_id, l.user_id, 0 FROM Listed_in l
WHERE EXISTS (SELECT 1 FROM [User] u WHERE u.user_id = l.user_id)
  AND EXISTS (SELECT 1 FROM Player p WHERE p.user_id = l.user_id)
  AND NOT EXISTS (SELECT 1 FROM Fantasy_team f WHERE f.user_id = l.user_id AND f.league_id = l.league_id);
IF @@ROWCOUNT <> @exp_fix_team RAISERROR('missing-team repair count changed', 16, 1);

-- 3. Repair: players with a team in a league but no Listed_in row for it.
INSERT INTO Listed_in (user_id, nickname, league_id, registration_date)
SELECT DISTINCT f.user_id, p.nickname, f.league_id, GETDATE() FROM Fantasy_team f
JOIN Player p ON p.user_id = f.user_id
WHERE NOT EXISTS (SELECT 1 FROM Listed_in l WHERE l.user_id = f.user_id AND l.league_id = f.league_id);
IF @@ROWCOUNT <> @exp_fix_listed RAISERROR('missing-Listed_in repair count changed', 16, 1);

-- 4. Listed_in rows that point to a user that no longer exists.
DELETE x FROM Listed_in x WHERE NOT EXISTS (SELECT 1 FROM [User] u WHERE u.user_id = x.user_id);
IF @@ROWCOUNT <> @exp_orphan_listed RAISERROR('orphan Listed_in count changed', 16, 1);

-- 5. Confirmation codes: drop codes of emails that already registered, and keep only the newest code per email.
DELETE c FROM Confirm c
WHERE EXISTS (SELECT 1 FROM [User] u WHERE u.email = c.email)
   OR c.code_id < (SELECT MAX(c2.code_id) FROM Confirm c2 WHERE c2.email = c.email);
IF @@ROWCOUNT <> @exp_confirm RAISERROR('Confirm row count changed', 16, 1);

-- 6. Delete the dead-end accounts (Player first: it references User).
DELETE FROM Player WHERE user_id IN (SELECT user_id FROM #dead);
DELETE FROM [User] WHERE user_id IN (SELECT user_id FROM #dead);
IF @@ROWCOUNT <> @exp_dead RAISERROR('deleted user count mismatch', 16, 1);

COMMIT TRAN;
