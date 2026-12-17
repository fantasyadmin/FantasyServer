-- Makes "league manager" a property of the MEMBERSHIP (Listed_in) instead of the player.
-- Additive and safe for the currently deployed server: the new column has a default, and the old
-- Player.league_manager column is kept (the new code keeps it as "manages at least one league").
-- Rollback:  ALTER TABLE Listed_in DROP CONSTRAINT DF_Listed_in_is_manager; ALTER TABLE Listed_in DROP COLUMN is_manager;
-- Run the two batches in order (GO separates batches).

IF COL_LENGTH('dbo.Listed_in', 'is_manager') IS NULL
    ALTER TABLE dbo.Listed_in ADD is_manager bit NOT NULL CONSTRAINT DF_Listed_in_is_manager DEFAULT 0;
GO

SET XACT_ABORT ON;
BEGIN TRAN;

-- 1. A flagged player is a manager of the league they registered to FIRST (the league they created at sign-up).
--    Before this change the flag leaked into every other league the player joined later.
UPDATE li SET is_manager = 1
FROM Listed_in li
JOIN Player p ON p.user_id = li.user_id
WHERE p.league_manager = 1
  AND li.registration_date = (SELECT MIN(x.registration_date) FROM Listed_in x WHERE x.user_id = li.user_id);

-- 2. Safety net: a league that had a flagged member must not end up without a manager.
UPDATE li SET is_manager = 1
FROM Listed_in li
JOIN Player p ON p.user_id = li.user_id
WHERE p.league_manager = 1
  AND NOT EXISTS (SELECT 1 FROM Listed_in m WHERE m.league_id = li.league_id AND m.is_manager = 1)
  AND EXISTS (SELECT 1 FROM Listed_in f JOIN Player pf ON pf.user_id = f.user_id WHERE f.league_id = li.league_id AND pf.league_manager = 1);

-- 3. Refuse to commit if any league that had a manager lost it.
IF EXISTS (
    SELECT 1 FROM League l
    WHERE EXISTS (SELECT 1 FROM Listed_in f JOIN Player pf ON pf.user_id = f.user_id WHERE f.league_id = l.league_id AND pf.league_manager = 1)
      AND NOT EXISTS (SELECT 1 FROM Listed_in m WHERE m.league_id = l.league_id AND m.is_manager = 1))
    RAISERROR('a league lost its manager', 16, 1);

COMMIT TRAN;
GO
