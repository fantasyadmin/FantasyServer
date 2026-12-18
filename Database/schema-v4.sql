-- schema-v4: live games, scorekeepers and player positions.
-- Idempotent. The API runs the same statements on first use (GameStore.EnsureSchema), so running this file is optional,
-- but it is the reference for the DB and is used when preparing a fresh database.
SET XACT_ABORT ON;
GO
IF COL_LENGTH('dbo.Player','preferred_positions') IS NULL ALTER TABLE dbo.Player ADD preferred_positions varchar(20) NULL;
IF COL_LENGTH('dbo.Player','main_position') IS NULL ALTER TABLE dbo.Player ADD main_position varchar(3) NULL;
IF COL_LENGTH('dbo.Player','onboarded_at') IS NULL
BEGIN
  ALTER TABLE dbo.Player ADD onboarded_at datetime2 NULL;
  -- everyone who already plays counts as onboarded; only people who join from now on see the tour
  EXEC('update dbo.Player set onboarded_at=sysutcdatetime()');
END
IF COL_LENGTH('dbo.Player','onboarding_step') IS NULL ALTER TABLE dbo.Player ADD onboarding_step tinyint NOT NULL CONSTRAINT DF_Player_onboarding_step DEFAULT 0;
IF COL_LENGTH('dbo.League','default_game_minutes') IS NULL ALTER TABLE dbo.League ADD default_game_minutes int NOT NULL CONSTRAINT DF_League_default_game_minutes DEFAULT 20;
IF COL_LENGTH('dbo.Match','duration_min') IS NULL ALTER TABLE dbo.Match ADD duration_min int NULL;
GO
IF OBJECT_ID('dbo.Match_scorekeeper') IS NULL
CREATE TABLE dbo.Match_scorekeeper(
  match_id int NOT NULL, team_no int NOT NULL, user_id int NOT NULL,
  CONSTRAINT PK_Match_scorekeeper PRIMARY KEY(match_id,team_no),
  CONSTRAINT UX_Match_scorekeeper_user UNIQUE(match_id,user_id));
IF OBJECT_ID('dbo.Game') IS NULL
CREATE TABLE dbo.Game(
  game_id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Game PRIMARY KEY,
  match_id int NOT NULL, league_id int NOT NULL, game_no int NOT NULL,
  team_a int NOT NULL, team_b int NOT NULL, duration_min int NOT NULL,
  paused_total_ms bigint NOT NULL CONSTRAINT DF_Game_paused DEFAULT 0,
  status varchar(10) NOT NULL, started_at datetime2 NOT NULL, paused_at datetime2 NULL, ended_at datetime2 NULL,
  scorekeeper_user_id int NOT NULL, gk_a_user_id int NULL, gk_b_user_id int NULL,
  CONSTRAINT UX_Game_match_no UNIQUE(match_id,game_no),
  CONSTRAINT CK_Game_status CHECK(status IN ('live','paused','finished','submitted')),
  CONSTRAINT CK_Game_teams CHECK(team_a<>team_b),
  CONSTRAINT CK_Game_duration CHECK(duration_min BETWEEN 1 AND 180));
IF OBJECT_ID('dbo.Game_event') IS NULL
CREATE TABLE dbo.Game_event(
  event_id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Game_event PRIMARY KEY,
  game_id int NOT NULL CONSTRAINT FK_Game_event_Game REFERENCES dbo.Game(game_id),
  seq int NOT NULL, type varchar(20) NOT NULL, team_no int NULL, user_id int NULL, assist_user_id int NULL,
  game_second int NOT NULL, client_event_id varchar(40) NOT NULL, voided bit NOT NULL CONSTRAINT DF_Game_event_voided DEFAULT 0,
  created_by int NOT NULL, created_at datetime2 NOT NULL CONSTRAINT DF_Game_event_created DEFAULT SYSUTCDATETIME(),
  CONSTRAINT UX_Game_event_seq UNIQUE(game_id,seq),
  CONSTRAINT UX_Game_event_client UNIQUE(game_id,client_event_id));
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_Game_one_active' AND object_id=OBJECT_ID('dbo.Game'))
CREATE UNIQUE INDEX UX_Game_one_active ON dbo.Game(match_id) WHERE status IN ('live','paused');
GO
-- "forgot password": the temporary password waits here and only replaces the real one when it is used
IF OBJECT_ID('dbo.Password_reset') IS NULL
CREATE TABLE dbo.Password_reset(
  user_id int NOT NULL CONSTRAINT PK_Password_reset PRIMARY KEY,
  password_hash varchar(200) NOT NULL,
  created_at datetime2 NOT NULL CONSTRAINT DF_Password_reset_created DEFAULT SYSUTCDATETIME());
GO
-- set when a goal is added, cancelled or restored after the final whistle
IF COL_LENGTH('dbo.Game_event','after_end') IS NULL ALTER TABLE dbo.Game_event ADD after_end bit NOT NULL CONSTRAINT DF_Game_event_after_end DEFAULT 0;
GO
PRINT N'schema-v4 applied';
