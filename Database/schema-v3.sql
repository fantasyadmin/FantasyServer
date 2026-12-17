-- Schema hardening v3 (idempotent: safe to run more than once).
-- Indexes for the queries the API runs on every screen, constraints that stop impossible data,
-- and a creation time on confirmation codes so they expire. The EF model (EDMX) does not need to change:
-- the new column has a default and EF ignores columns it does not map.

SET XACT_ABORT ON;
BEGIN TRAN;

-- ---------- uniqueness ----------
-- One account per e-mail (login, register and forgot-password look users up by e-mail).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_User_email')
    CREATE UNIQUE INDEX UX_User_email ON [User](email);

-- One fantasy team per player per league.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Fantasy_team_user_league')
    CREATE UNIQUE INDEX UX_Fantasy_team_user_league ON Fantasy_team(user_id, league_id);

-- The original design keys Player on (nickname, user_id) and Listed_in on (user_id, nickname, league_id).
-- The EF model keeps those keys; these unique indexes add the real rules: one Player row per user, one membership per league.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Player_user')
    CREATE UNIQUE INDEX UX_Player_user ON Player(user_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Listed_in_user_league')
    CREATE UNIQUE INDEX UX_Listed_in_user_league ON Listed_in(user_id, league_id) INCLUDE (is_manager, registration_date);

-- ---------- indexes for the hot queries ----------
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Confirm_email')
    CREATE INDEX IX_Confirm_email ON Confirm(email, confirmation_code);

-- Next / last match of a league.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Match_league_date')
    CREATE INDEX IX_Match_league_date ON Match(league_id, match_date) INCLUDE (match_time);

-- Manager approval screen and the "market closed" check: pending results of a league.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Active_in_league_status')
    CREATE INDEX IX_Active_in_league_status ON Active_in(league_id, apporval_status);

-- ---------- data rules ----------
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Active_in_non_negative')
    ALTER TABLE Active_in ADD CONSTRAINT CK_Active_in_non_negative
        CHECK (wins >= 0 AND goals_scored >= 0 AND assists >= 0 AND pen_missed >= 0 AND goals_recieved >= 0);

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Fantasy_team_budget')
    ALTER TABLE Fantasy_team ADD CONSTRAINT CK_Fantasy_team_budget CHECK (team_budget >= 0);

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Player_score')
    ALTER TABLE Player ADD CONSTRAINT CK_Player_score CHECK (player_score >= 0);

-- The four squad slots must point at real players.
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Fantasy_team_player1')
    ALTER TABLE Fantasy_team ADD CONSTRAINT FK_Fantasy_team_player1 FOREIGN KEY (player1) REFERENCES Player(user_id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Fantasy_team_player2')
    ALTER TABLE Fantasy_team ADD CONSTRAINT FK_Fantasy_team_player2 FOREIGN KEY (player2) REFERENCES Player(user_id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Fantasy_team_player3')
    ALTER TABLE Fantasy_team ADD CONSTRAINT FK_Fantasy_team_player3 FOREIGN KEY (player3) REFERENCES Player(user_id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Fantasy_team_player4')
    ALTER TABLE Fantasy_team ADD CONSTRAINT FK_Fantasy_team_player4 FOREIGN KEY (player4) REFERENCES Player(user_id);

-- ---------- confirmation codes expire ----------
IF COL_LENGTH('Confirm', 'created_at') IS NULL
    ALTER TABLE Confirm ADD created_at datetime2 NOT NULL CONSTRAINT DF_Confirm_created_at DEFAULT SYSUTCDATETIME();

COMMIT;
