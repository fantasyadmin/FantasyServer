$ErrorActionPreference='Stop'
# End-to-end: positions, onboarding, scorekeepers, live games (3 teams), results hand-off. Needs the local DB + IIS Express on :50123 and the demo league 1007.
$base='http://localhost:50123/api'; $script:pass=0; $script:fail=0
function Sql($q){ $c=New-Object Data.SqlClient.SqlConnection "Server=localhost\SQLEXPRESS;Database=bgroup89_local;Integrated Security=true;TrustServerCertificate=true"; $c.Open(); $m=$c.CreateCommand(); $m.CommandText=$q; $r=$m.ExecuteScalar(); $c.Close(); $r }
function Api($ep,$obj,$tok){ $h=@{}; if($tok){$h['Authorization']="Bearer $tok"}
  try { $r=Invoke-WebRequest "$base/$ep" -Method Post -Body ($obj|ConvertTo-Json -Depth 8) -ContentType 'application/json; charset=utf-8' -Headers $h -UseBasicParsing; [pscustomobject]@{Status=[int]$r.StatusCode;Body=$r.Content} }
  catch { $resp=$_.Exception.Response; $txt=''; if($resp){ $sr=New-Object IO.StreamReader($resp.GetResponseStream()); $txt=$sr.ReadToEnd() }; [pscustomobject]@{Status=[int]$resp.StatusCode;Body=$txt} } }
function J($r){ $r.Body | ConvertFrom-Json }
function Check($n,$c,$x=''){ if($c){$script:pass++;"PASS  $n"}else{$script:fail++;"FAIL  $n   $x"} }
function LoginId($uid){ $e=Sql "select email from [User] where user_id=$uid"; $r=Api 'LogIn/5' @{email=$e;password='Demo1234!'}; (J $r) }
$L=1007
# the test changes positions and onboarding of demo players: remember them and put them back at the end
function SqlRows($q){ $c=New-Object Data.SqlClient.SqlConnection "Server=localhost\SQLEXPRESS;Database=bgroup89_local;Integrated Security=true;TrustServerCertificate=true"; $c.Open(); $a=New-Object Data.SqlClient.SqlDataAdapter($q,$c); $t=New-Object Data.DataTable; [void]$a.Fill($t); $c.Close(); ,$t }
$saved=SqlRows "select user_id, preferred_positions, main_position, onboarding_step, convert(varchar(33), onboarded_at, 126) onboarded_at from Player where user_id in (select user_id from Listed_in where league_id=$L)"
function Lit($v){ if($v -is [DBNull] -or $null -eq $v){ 'null' } else { "'" + ([string]$v).Replace("'","''") + "'" } }
$mgr=(Api 'LogIn/5' @{email='demo.alon@test.local';password='Demo1234!'}) | % { J $_ }

# ---------- positions + onboarding ----------
$r=Api 'Positions' @{positions=@('GK','DEF');main='DEF'}; Check 'Positions without token rejected' ($r.Status -in 401,403) "$($r.Status)"
$r=Api 'Positions' @{positions=@('GK','XX')} $mgr.token; Check 'Unknown position -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'Positions' @{positions=@('GK','DEF','MID','FWD')} $mgr.token; Check 'More than 3 positions -> 400' ($r.Status -eq 400)
$r=Api 'Positions' @{positions=@('ANY','GK')} $mgr.token; Check 'Flexible mixed with others -> 400' ($r.Status -eq 400)
$r=Api 'Positions' @{positions=@('GK','DEF');main='FWD'} $mgr.token; Check 'Main must be among chosen -> 400' ($r.Status -eq 400)
$r=Api 'Positions' @{positions=@('GK','DEF');main='DEF'} $mgr.token; Check 'Positions saved' ($r.Status -eq 200 -and (J $r).main_position -eq 'DEF') "$($r.Status) $($r.Body)"
$me=(Api 'Me' @{} $mgr.token) | % { J $_ }
Check 'Profile returns the positions' (@($me.positions).Count -eq 2 -and $me.main_position -eq 'DEF') ($me.positions -join ',')
Check 'Profile lists positions of league members' (@($me.usres_in_league | ? { $_.user_id -eq $mgr.user_id })[0].main_position -eq 'DEF')
$r=Api 'Onboarding' @{step=9} $mgr.token; Check 'Onboarding bad step -> 400' ($r.Status -eq 400)
Sql "update Player set onboarded_at=null where user_id=$($mgr.user_id)" | Out-Null
$r=Api 'Onboarding' @{step=2} $mgr.token; Check 'Onboarding step saved' ($r.Status -eq 200 -and (J $r).onboarding_step -eq 2 -and (J $r).onboarded -eq $false)
$r=Api 'Onboarding' @{done=$true} $mgr.token; Check 'Onboarding finished' ((J $r).onboarded -eq $true)
Sql "update Player set preferred_positions=null, main_position=null, onboarding_step=0, onboarded_at=null where user_id=$($mgr.user_id)" | Out-Null

# ---------- a 3-team evening ----------
$tomorrow=(Get-Date).AddDays(2).ToString('yyyy-MM-dd')
Sql "delete from Match where league_id=$L and match_date=cast('$tomorrow' as date) and match_time='21:00:00'" | Out-Null
Api 'Match' @{league_id=$L;match_date=$tomorrow;match_time='21:00:00';team_color1='blue';team_color2='red';lat=32.08;lng=34.78} $mgr.token | Out-Null
$mid=[int](Sql "select top 1 match_id from Match where league_id=$L and match_date=cast('$tomorrow' as date) and match_time='21:00:00' order by match_id desc")
Sql "delete from Active_in where match_id=$mid" | Out-Null
$ids=(Sql "select string_agg(cast(user_id as varchar),',') from Listed_in where league_id=$L").Split(',') | % {[int]$_}
foreach($u in $ids){ Sql "merge Match_attendance t using (select $mid m,$u u) s on t.match_id=s.m and t.user_id=s.u when matched then update set status='yes',updated_at=sysutcdatetime() when not matched then insert(match_id,user_id,status,updated_at) values($mid,$u,'yes',sysutcdatetime());" | Out-Null }
$st=Api 'GameState' @{match_id=$mid} $mgr.token
Check 'GameState before any split: no teams, cannot start' ($st.Status -eq 200 -and (J $st).phase -eq 'none' -and (J $st).can_start -eq $false -and (J $st).why_not -eq 'no_teams') $st.Body
$gks=@($ids | Select -First 3)
Sql "update Player set preferred_positions='GK', main_position='GK' where user_id in ($($gks -join ','))" | Out-Null
$sp=Api 'SplitTeams' @{match_id=$mid;team_count=3;mode='balanced'} $mgr.token
$teams=@((J $sp).split.teams)
$pub=Api 'SaveSplit' @{match_id=$mid;publish=$true;teams=@($teams | % { @{team_no=$_.team_no;user_ids=@($_.user_ids)} })} $mgr.token
Check 'Teams split into 3 and published' ($pub.Status -eq 200 -and (J $pub).split.published) "$($pub.Status) $($pub.Body)"
$TM=@{}; foreach($tt in (J $pub).split.teams){ $TM[[int]$tt.team_no]=@($tt.user_ids) }
Check 'Smart split: every team gets exactly one goalkeeper' ((@(1,2,3 | % { @($TM[$_] | ? { $_ -in $gks }).Count }) -join ',') -eq '1,1,1') (@(1,2,3 | % { @($TM[$_] | ? { $_ -in $gks }).Count }) -join ',')

$plain=@($TM[1] | ? { $_ -ne $mgr.user_id })[0]
$boaz=LoginId $plain
$r=Api 'Scorekeepers' @{match_id=$mid;team_no=1;user_id=$plain} $boaz.token; Check 'Player cannot choose scorekeepers -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'Scorekeepers' @{match_id=$mid;team_no=1;user_id=$TM[2][0]} $mgr.token; Check 'Scorekeeper must belong to the team -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'Scorekeepers' @{match_id=$mid;team_no=0;user_id=$TM[1][0]} $mgr.token; Check 'Evening scorekeeper not allowed with 3 teams -> 400' ($r.Status -eq 400)
$r=Api 'Scorekeepers' @{match_id=$mid;auto=$true} $mgr.token; $sk=@((J $r).scorekeepers)
Check 'Auto-select gives one scorekeeper per team' ($r.Status -eq 200 -and $sk.Count -eq 3) $r.Body
$skOf=@{}; foreach($s in $sk){ $skOf[[int]$s.team_no]=[int]$s.user_id }
$tok=@{}; foreach($n in 1,2,3){ $tok[$n]=(LoginId $skOf[$n]).token }
$st=J (Api 'GameState' @{match_id=$mid} $tok[3])
Check 'Scorekeeper of team 3 may start game 1 (teams 1 vs 2)' ($st.can_start -eq $true -and $st.my_scorekeeper_team -eq 3) $st.why_not
$st1=J (Api 'GameState' @{match_id=$mid} $tok[1])
Check 'Scorekeeper of a playing team gets a start button only when it is their turn' ($st1.can_start -eq $true) 'team1 sk can start a game against 2,3 - allowed for the very first game'
$plainTok=$null; foreach($c in @($TM[1] | ? { $_ -notin $skOf.Values })){ $lg=LoginId $c; if($lg.token){ $plainTok=$lg.token; break } }
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=2} $plainTok; Check 'A normal player cannot start a game -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=2} $mgr.token; Check 'The manager cannot start unless chosen -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=3} $tok[3]; Check 'Scorekeeper cannot start a game his own team plays -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=1} $tok[3]; Check 'Same team twice -> 400' ($r.Status -eq 400)
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=2;gk_a=$TM[2][0]} $tok[3]; Check 'Goalkeeper from the other team -> 400' ($r.Status -eq 400)
$gkA=$TM[1][0]; $gkB=$TM[2][0]
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=2;gk_a=$gkA;gk_b=$gkB;duration_min=15} $tok[3]; $g=(J $r).game
Check 'Game 1 starts (1 vs 2, 15 minutes)' ($r.Status -eq 200 -and $g.status -eq 'live' -and $g.duration_min -eq 15 -and $g.i_am_scorekeeper) "$($r.Status) $($r.Body)"
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=2} $tok[3]; Check 'Second start while live -> 409' ($r.Status -eq 409) "$($r.Status)"
$gid=$g.game_id
$cid={ [guid]::NewGuid().ToString('N') }
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=1;user_id=$TM[1][1];assist_user_id=$TM[1][2]} $plainTok; Check 'Only the scorekeeper may record events -> 403' ($r.Status -eq 403) "$($r.Status)"
$ev1=&$cid
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=$ev1;type='goal';team_no=1;user_id=$TM[1][1];assist_user_id=$TM[1][2]} $tok[3]; $g=(J $r).game
Check 'Goal with assist recorded, score 1-0' ($r.Status -eq 200 -and $g.score_a -eq 1 -and $g.score_b -eq 0) "$($r.Status) $($r.Body)"
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=$ev1;type='goal';team_no=1;user_id=$TM[1][1];assist_user_id=$TM[1][2]} $tok[3]; $g=(J $r).game
Check 'Same event sent twice does not duplicate' ($g.score_a -eq 1 -and @($g.events | ? { $_.type -eq 'goal' }).Count -eq 1)
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=1;user_id=$TM[1][1];assist_user_id=$TM[1][1]} $tok[3]; Check 'Cannot assist your own goal -> 400' ($r.Status -eq 400)
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=1;user_id=$TM[1][1];assist_user_id=$TM[2][1]} $tok[3]; Check 'Assist from the other team -> 400' ($r.Status -eq 400)
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=3;user_id=$TM[3][1]} $tok[3]; Check 'Event for a team that is not playing -> 400' ($r.Status -eq 400)
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=2;user_id=$TM[1][1]} $tok[3]; Check 'Scorer not in that team -> 400' ($r.Status -eq 400)
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=2;user_id=$TM[2][1]} $tok[3]
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='own_goal';team_no=2;user_id=$TM[2][2]} $tok[3]; $g=(J $r).game
Check 'Own goal counts for the other team (2-1)' ($g.score_a -eq 2 -and $g.score_b -eq 1) "$($g.score_a)-$($g.score_b)"
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='pen_missed';team_no=1;user_id=$TM[1][3]} $tok[3]
$last=@((J $r).game.events | ? { $_.type -eq 'own_goal' })[0].event_id
$r=Api 'GameEvent' @{game_id=$gid;event_id=$last;void=$true} $tok[3]; $g=(J $r).game
Check 'Cancelling an event updates the score (1-1)' ($g.score_a -eq 1 -and $g.score_b -eq 1) "$($g.score_a)-$($g.score_b)"
$r=Api 'GameControl' @{game_id=$gid;action='pause'} $tok[3]; Check 'Pause' ((J $r).game.status -eq 'paused') $r.Body
$e1=(J (Api 'GameState' @{match_id=$mid} $tok[3])).game.elapsed_ms; Start-Sleep 2; $e2=(J (Api 'GameState' @{match_id=$mid} $tok[3])).game.elapsed_ms
Check 'The clock stands still while paused' ($e1 -eq $e2) "$e1 vs $e2"
$r=Api 'GameControl' @{game_id=$gid;action='resume'} $tok[3]; Check 'Resume' ((J $r).game.status -eq 'live')
Start-Sleep 1; $e3=(J (Api 'GameState' @{match_id=$mid} $tok[3])).game.elapsed_ms; Check 'The clock runs again after resume' ($e3 -gt $e2) "$e2 -> $e3"
$r=Api 'GameControl' @{game_id=$gid;action='extend';minutes=0} $tok[3]; Check 'Extra time must be 1-10 -> 400' ($r.Status -eq 400)
$r=Api 'GameControl' @{game_id=$gid;action='extend';minutes=3} $tok[3]; Check 'Extra time adds minutes' ((J $r).game.duration_min -eq 18)
$r=Api 'GameControl' @{game_id=$gid;action='announce';kind='last_minute'} $tok[3]; $r2=Api 'GameControl' @{game_id=$gid;action='announce';kind='last_minute'} $tok[3]
Check 'Announcement is stored once' ($r.Status -eq 200 -and @((J $r2).game.events | ? { $_.type -eq 'last_minute' }).Count -eq 1)
$r=Api 'GameControl' @{game_id=$gid;action='pause'} $plainTok; Check 'Only the scorekeeper controls the clock -> 403' ($r.Status -eq 403)
$r=Api 'GameControl' @{game_id=$gid;action='handover';user_id=$skOf[1]} $tok[3]; Check 'Only the manager can hand over the game -> 403' ($r.Status -eq 403)
$r=Api 'GameControl' @{game_id=$gid;action='handover';user_id=$skOf[1]} $mgr.token; Check 'Manager hands the game to another scorekeeper' ((J $r).game.scorekeeper.user_id -eq $skOf[1]) $r.Body
$r=Api 'GameControl' @{game_id=$gid;action='handover';user_id=$skOf[3]} $mgr.token
$r=Api 'GameControl' @{game_id=$gid;action='finish'} $tok[3]; $g=(J $r).game
Check 'Game 1 finished 1-1' ($g.status -eq 'finished' -and $g.score_a -eq 1 -and $g.score_b -eq 1) $r.Body
Check 'After the game there is a review phase' ((J (Api 'GameState' @{match_id=$mid} $tok[3])).phase -eq 'review')
$stn=J (Api 'GameState' @{match_id=$mid} $tok[3]); Check 'Next game suggestion has a waiting team' (@($stn.next.waiting).Count -ge 1) ($stn.next | ConvertTo-Json -Compress)

# game 2: score so team 1 wins game 1 differently -> make game 1 a win for team 1 by adding a goal
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=1;user_id=$TM[1][1]} $tok[3]
Check 'Events can still be added after the whistle until submitted' ((J $r).game.score_a -eq 2) $r.Body
$stn=J (Api 'GameState' @{match_id=$mid} $tok[3]); $loser=[int]$stn.next.waiting[0]
Check 'Team 2 (the loser) leaves, team 1 stays' ($loser -eq 2 -and $stn.next.team_a -eq 1 -and $stn.next.team_b -eq 3) ($stn.next | ConvertTo-Json -Compress)
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=3} $tok[3]; Check 'Team 3 scorekeeper cannot start game 2 (their team plays) -> 403' ($r.Status -eq 403)
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=3} $tok[1]; Check 'Team 1 scorekeeper cannot start game 2 (their team plays) -> 403' ($r.Status -eq 403)
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=3;gk_a=$gkA} $tok[2]; $g2=(J $r).game
Check 'The scorekeeper of the team that left starts game 2' ($r.Status -eq 200 -and $g2.game_no -eq 2) "$($r.Status) $($r.Body)"
Api 'GameEvent' @{game_id=$g2.game_id;client_event_id=(&$cid);type='goal';team_no=3;user_id=$TM[3][1]} $tok[2] | Out-Null
$r=Api 'GameEvent' @{game_id=$g2.game_id;client_event_id=(&$cid);type='goal';team_no=3;user_id=$TM[3][1];assist_user_id=$TM[3][2]} $tok[2]
Api 'GameControl' @{game_id=$g2.game_id;action='finish'} $tok[2] | Out-Null
$stn=J (Api 'GameState' @{match_id=$mid} $tok[2])
$row1=@($stn.standings | ? { $_.team_no -eq 1 })[0]; $row3=@($stn.standings | ? { $_.team_no -eq 3 })[0]
Check 'Evening table: team 3 beat team 1 (2-0 in game 2)' ($row3.won -eq 1 -and $row3.points -eq 3 -and $row1.played -eq 2 -and $row1.won -eq 1) ($stn.standings | ConvertTo-Json -Compress)

# ---------- submit ----------
$r=Api 'GameSubmit' @{match_id=$mid} $plainTok; Check 'A normal player cannot send results -> 403' ($r.Status -eq 403)
$r=Api 'GameSubmit' @{match_id=$mid} $tok[2]; $sub=J $r
Check 'Results are sent for approval' ($r.Status -eq 200 -and $sub.games -eq 2 -and $sub.created -ge 8) $r.Body
$scorer=$TM[1][1]
$ai=Sql "select concat(wins,'/',goals_scored,'/',assists,'/',goals_recieved,'/',apporval_status) from Active_in where match_id=$mid and user_id=$scorer"
Check 'Scorer row: 1 win, 2 goals, waiting approval' ($ai -eq '1/2/0/0/0') $ai
$astr=$TM[1][2]; $ai=Sql "select concat(assists,'/',wins) from Active_in where match_id=$mid and user_id=$astr"; Check 'Assist counted' ($ai -eq '1/1') $ai
$gk=$gkA; $ai=Sql "select concat(goals_recieved,'/',wins) from Active_in where match_id=$mid and user_id=$gk"; Check 'Goalkeeper of team 1 conceded 3 in total (1 + 2)' ($ai -like '3/*') $ai
$p3=$TM[3][1]; $ai=Sql "select concat(goals_scored,'/',wins) from Active_in where match_id=$mid and user_id=$p3"; Check 'Team 3 scorer: 2 goals and a win' ($ai -eq '2/1') $ai
Check 'Games are marked as sent' ([int](Sql "select count(*) from Game where match_id=$mid and status='submitted'") -eq 2)
$r=Api 'GameEvent' @{game_id=$gid;client_event_id=(&$cid);type='goal';team_no=1;user_id=$TM[1][1]} $tok[3]; Check 'No changes after sending for approval -> 400' ($r.Status -eq 400)
$r=Api 'GameSubmit' @{match_id=$mid} $tok[2]; Check 'Sending again is harmless (200, already sent)' ($r.Status -eq 200 -and (J $r).already_sent -eq $true) "$($r.Status) $($r.Body)"
$mr=Api 'MatchActiveInLeague' @{league_id=$L} $mgr.token
Check 'The manager sees them in the approval list' ($mr.Status -eq 200 -and $mr.Body -match "$scorer") "$($mr.Status)"

# ---------- two-team evening: one scorekeeper for the evening ----------
$sp=Api 'SplitTeams' @{match_id=$mid;team_count=2;mode='balanced'} $mgr.token
Check 'Re-split into 2 teams' ($sp.Status -eq 200)
$TM2=@{}; foreach($tt in (J $sp).split.teams){ $TM2[[int]$tt.team_no]=@($tt.user_ids) }
Api 'SaveSplit' @{match_id=$mid;publish=$true;teams=@($TM2.Keys | % { @{team_no=$_;user_ids=@($TM2[$_])} })} $mgr.token | Out-Null
Sql "delete from Match_scorekeeper where match_id=$mid" | Out-Null
$r=Api 'Scorekeepers' @{match_id=$mid;team_no=1;user_id=$TM2[1][0]} $mgr.token; Check '2-team evening: per-team scorekeeper not allowed -> 400' ($r.Status -eq 400)
$r=Api 'Scorekeepers' @{match_id=$mid;team_no=0;user_id=$TM2[1][0]} $mgr.token; Check '2-team evening: one evening scorekeeper' ($r.Status -eq 200 -and @((J $r).scorekeepers).Count -eq 1) $r.Body
$eve=(LoginId $TM2[1][0]).token
$r=Api 'GameStart' @{match_id=$mid;team_a=1;team_b=2;duration_min=10} $eve; Check '2-team evening: scorekeeper starts the game' ($r.Status -eq 200 -and (J $r).game.game_no -eq 3) "$($r.Status) $($r.Body)"
Api 'GameControl' @{game_id=(J $r).game.game_id;action='finish'} $eve | Out-Null

# ---------- cleanup ----------
foreach($p in $saved.Rows){ Sql "update Player set preferred_positions=$(Lit $p.preferred_positions), main_position=$(Lit $p.main_position), onboarding_step=$($p.onboarding_step), onboarded_at=$(Lit $p.onboarded_at) where user_id=$($p.user_id)" | Out-Null }
Sql "delete from Game_event where game_id in (select game_id from Game where match_id=$mid); delete from Game where match_id=$mid; delete from Match_scorekeeper where match_id=$mid; delete from Match_team where match_id=$mid; delete from Match_split where match_id=$mid; delete from Match_attendance where match_id=$mid; delete from Active_in where match_id=$mid; delete from Match where match_id=$mid" | Out-Null
"`nRESULT: $script:pass passed, $script:fail failed"
