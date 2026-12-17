-- Recommended indexes / constraints (NOT executed automatically - review and run manually after a backup).
-- The cleanup script already removed the duplicate e-mails, so the unique index can be created.

-- Login / register / forgot-password look users up by e-mail.
CREATE UNIQUE INDEX UX_User_email ON [User](email);

-- Register checks the confirmation code by (email, code).
CREATE INDEX IX_Confirm_email ON Confirm(email, confirmation_code);

-- Match schedule screens: last / next match of a league ordered by date.
CREATE INDEX IX_Match_league_date ON Match(league_id, match_date) INCLUDE (match_time);

-- Manager approval screen: pending result forms of a league.
CREATE INDEX IX_Active_in_league_status ON Active_in(league_id, apporval_status);

-- Prevent a player from joining the same league twice / having two teams in one league.
-- (Check for existing duplicates first:  SELECT user_id, league_id, COUNT(*) FROM Fantasy_team GROUP BY user_id, league_id HAVING COUNT(*) > 1)
-- CREATE UNIQUE INDEX UX_Fantasy_team_user_league ON Fantasy_team(user_id, league_id);
