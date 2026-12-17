-- Attendance (who is coming) and team split per match. The API also creates these on first use (idempotent).
IF OBJECT_ID('dbo.Match_attendance') IS NULL
CREATE TABLE dbo.Match_attendance(
  match_id int NOT NULL, user_id int NOT NULL, status varchar(8) NOT NULL, updated_at datetime2 NOT NULL,
  CONSTRAINT PK_Match_attendance PRIMARY KEY(match_id,user_id));
IF OBJECT_ID('dbo.Match_split') IS NULL
CREATE TABLE dbo.Match_split(
  match_id int NOT NULL PRIMARY KEY, team_count int NOT NULL, mode varchar(10) NOT NULL, seed int NOT NULL,
  balance_score float NOT NULL, published bit NOT NULL, updated_at datetime2 NOT NULL);
IF OBJECT_ID('dbo.Match_team') IS NULL
CREATE TABLE dbo.Match_team(
  match_id int NOT NULL, user_id int NOT NULL, team_no int NOT NULL,
  CONSTRAINT PK_Match_team PRIMARY KEY(match_id,user_id));
