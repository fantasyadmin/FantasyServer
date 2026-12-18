$ErrorActionPreference='Continue'
$base="http://localhost:50123/api"
$script:pass=0;$script:fail=0
function Sql($q){ $c=New-Object Data.SqlClient.SqlConnection "Server=localhost\SQLEXPRESS;Database=bgroup89_local;Integrated Security=true;TrustServerCertificate=true"; $c.Open(); $m=$c.CreateCommand(); $m.CommandText=$q; $r=$m.ExecuteScalar(); $c.Close(); $r }
function Api($ep,$method,$obj,$tok){
  $h=@{}; if($tok){$h.Authorization="Bearer $tok"}
  $body= if($obj -ne $null){ $obj | ConvertTo-Json -Compress } else { $null }
  try{ $r=Invoke-WebRequest "$base/$ep" -Method $method -Body $body -ContentType 'application/json; charset=utf-8' -Headers $h -UseBasicParsing
       [pscustomobject]@{Status=[int]$r.StatusCode; Body=$r.Content} }
  catch{ $resp=$_.Exception.Response; $txt=''; if($_.ErrorDetails){ $txt=$_.ErrorDetails.Message } elseif($resp){ $txt=(New-Object IO.StreamReader $resp.GetResponseStream()).ReadToEnd() }
       [pscustomobject]@{Status=[int]$resp.StatusCode; Body=$txt} } }
function Check($name,$cond,$extra=''){ if($cond){$script:pass++; "PASS  $name"} else {$script:fail++; "FAIL  $name   $extra"} }
function J($r){ try{ $r.Body | ConvertFrom-Json }catch{ $null } }

$stamp=Get-Date -Format 'HHmmss'
$eA="e2e_a_$stamp@test.local"; $eB="e2e_b_$stamp@test.local"; $pw="Passw0rd!1"

# ---- registration (confirmation codes inserted straight into the LOCAL DB; no email is sent)
Sql "insert into Confirm(email,confirmation_code) values('$eA',111111),('$eB',222222)" | Out-Null
$r=Api 'Register' 'POST' @{email=$eA;password=$pw;nickname='E2E-A';league_id=0;confirmation_code=111111}
$a=J $r; Check 'Register A (new league)' ($r.Status -eq 200 -and $a.token) "$($r.Status) $($r.Body)"
$tokA=$a.token; $uA=$a.user_id; $L=$a.league_id
$r=Api 'Register' 'POST' @{email=$eB;password=$pw;nickname='E2E-B';league_id=$L;confirmation_code=222222}
$b=J $r; Check 'Register B (joins league)' ($r.Status -eq 200 -and $b.token) "$($r.Status) $($r.Body)"
$tokB=$b.token; $uB=$b.user_id
$r=Api 'Register' 'POST' @{email=$eB;password=$pw;nickname='dup';league_id=$L;confirmation_code=222222}
Check 'Register with used code rejected' ($r.Status -in 400,404) "$($r.Status)"
$r=Api 'Register' 'POST' @{email="x$stamp@test.local";password='123';nickname='x';league_id=0;confirmation_code=1}
Check 'Register weak password rejected' ($r.Status -eq 400) "$($r.Status)"

# ---- password hashing in DB
$hash=Sql "select password from [User] where user_id=$uA"
Check 'Password stored as PBKDF2 (v2$)' ($hash -like 'v2$*') $hash

# ---- login
$r=Api 'LogIn/5' 'POST' @{email=$eA;password=$pw}; $la=J $r
Check 'LogIn A ok + token' ($r.Status -eq 200 -and $la.token) "$($r.Status)"
Check 'A is league manager' ($la.league_manager -eq $true) "$($r.Body.Substring(0,[Math]::Min(200,$r.Body.Length)))"
$r=Api 'LogIn/5' 'POST' @{email=$eB;password=$pw}; $lb=J $r
Check 'LogIn B ok, not manager' ($r.Status -eq 200 -and $lb.league_manager -ne $true)
$tokA=$la.token; $tokB=$lb.token; $teamA=$la.team_id; $teamB=$lb.team_id
$r=Api 'LogIn/5' 'POST' @{email=$eA;password='wrong-pass'}; Check 'LogIn wrong password -> 401' ($r.Status -eq 401 -and $r.Body -match 'Wrong email or password') "$($r.Status)"

# ---- auth enforcement
$r=Api 'TeamsInLeague' 'POST' @{league_id=$L} $null;      Check 'No token -> 401' ($r.Status -eq 401)
$r=Api 'TeamsInLeague' 'POST' @{league_id=$L} $tokA;      Check 'With token -> 200' ($r.Status -eq 200)

# ---- legacy SHA256 login upgrade
$sha=[Convert]::ToBase64String([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes('LegacyPw1')))
Sql "update [User] set password='$sha' where user_id=$uB" | Out-Null
$r=Api 'LogIn/5' 'POST' @{email=$eB;password='LegacyPw1'}; Check 'Legacy SHA256 login works' ($r.Status -eq 200)
Check 'Legacy hash upgraded to v2' ((Sql "select password from [User] where user_id=$uB") -like 'v2$*')
$tokB=(J $r).token

# ---- change password
$r=Api 'ChangePassword' 'POST' @{user_id=$uA;old_password='bad';password='NewPassw0rd!'} $tokA; Check 'ChangePassword wrong old -> rejected' ($r.Status -in 400,401,403) "$($r.Status)"
$r=Api 'ChangePassword' 'POST' @{user_id=$uB;old_password=$pw;password='NewPassw0rd!'} $tokA; Check 'ChangePassword other user -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'ChangePassword' 'POST' @{user_id=$uA;old_password=$pw;password='NewPassw0rd!'} $tokA; Check 'ChangePassword ok' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'LogIn/5' 'POST' @{email=$eA;password='NewPassw0rd!'}; Check 'Login with new password' ($r.Status -eq 200)

# ---- matches
$d=(Get-Date).AddDays(3).ToString('yyyy-MM-dd')
$m=@{league_id=$L;match_date=$d;match_time='20:00:00';lat=32.3;lng=34.9;team_color1='red';team_color2='blue'}
$r=Api 'Match' 'POST' $m $tokB; Check 'Match create by non-manager -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'Match' 'POST' $m $tokA; Check 'Match create by manager -> 200' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'NextMatch' 'POST' @{league_id=$L} $tokB; $nm=J $r; Check 'NextMatch returns it' ($r.Status -eq 200 -and $nm.match_id) "$($r.Status)"
$mid=$nm.match_id
$r=Api 'LastMatch' 'POST' @{league_id=$L} $tokB; Check 'LastMatch (none yet) -> 404' ($r.Status -eq 404) "$($r.Status)"
$bad=$m.Clone(); $bad.match_date='not-a-date'; $r=Api 'Match' 'POST' $bad $tokA; Check 'Match bad date -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'Match' 'PUT' @{match_id=$mid;team_color1='green'} $tokA; Check 'Match edit by manager' ($r.Status -eq 200) "$($r.Status) $($r.Body)"

# ---- economy: price, buy, lock, points
Check 'New player starts at price 20' ((Sql "select player_score from Player where user_id=$uB") -eq 20)
$r=Api 'AddPlayer' 'POST' @{user_id=$uB;team_id=$teamA} $tokA; $t=J $r
Check 'Buy player at price 20' ($r.Status -eq 200 -and $t.team_budget -eq 80) "$($r.Status) $($r.Body)"
$r=Api 'AddPlayer' 'POST' @{user_id=$uB;team_id=$teamA} $tokA; Check 'Buy same player twice -> rejected' ($r.Status -ne 200) "$($r.Status)"
$r=Api 'AddPlayer' 'POST' @{user_id=$uA;team_id=$teamB} $tokA; Check 'Buy into someone elses team -> 403' ($r.Status -eq 403) "$($r.Status)"

# ---- make match past (local DB only) then results flow
Sql "update [Match] set match_date=DATEADD(day,-2,match_date) where match_id=$mid" | Out-Null
Sql "update [Match] set match_date=DATEADD(day,-3,CAST(GETDATE() AS date)) where match_id=$mid" | Out-Null
$r=Api 'LastMatch' 'POST' @{league_id=$L} $tokB; Check 'LastMatch after match passed' ($r.Status -eq 200) "$($r.Status)"
$res=@{user_id=$uB;match_id=$mid;league_id=$L;pen_missed=0;wins=1;goals_scored=3;goals_recieved=0;assists=2;match_color='blue'}
$r=Api 'MatchResults' 'POST' ($res+@{}) $tokA; Check 'Results for another user -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'MatchResults' 'POST' $res $tokB; Check 'Results submit by player' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'MatchResults' 'POST' $res $tokB; Check 'Duplicate submit -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'MatchResults' 'PUT' @{user_id=$uB;match_id=$mid;goals_scored=4;wins=1;goals_recieved=0;assists=2;pen_missed=0} $tokB; Check 'Edit own results while pending' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'ManageFantasyTeam/5' 'PUT' @{user_id=$uB;team_id=$teamA} $tokA; Check 'Market closed while results are pending' ($r.Status -eq 400 -and (Sql "select count(*) from Fantasy_team where team_id=$teamA and (player1=$uB or player2=$uB)") -eq 1) "$($r.Status) $($r.Body)"
$r=Api 'MatchActiveInLeague' 'POST' @{league_id=$L} $tokA; Check 'Manager sees pending results' ($r.Status -eq 200 -and $r.Body -match 'goals_scored') "$($r.Status)"
$r=Api 'SmartCalc' 'POST' @{user_id=$uB;match_id=$mid;apporval_status=1} $tokB; Check 'Approve by non-manager -> 403' ($r.Status -eq 403) "$($r.Status)"
$before=Sql "select player_score from Player where user_id=$uB"
$r=Api 'SmartCalc' 'POST' @{user_id=$uB;match_id=$mid;apporval_status=1} $tokA; Check 'Approve by manager' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$after=Sql "select player_score from Player where user_id=$uB"; $gp=Sql "select games_played from Player where user_id=$uB"
Check 'Score changed / games_played=1' ($gp -eq 1) "score $before -> $after gp=$gp"
Check 'Approval returns match points = 54' ((J $r).match_points -eq 54) $r.Body
Check 'Team A earned 54 fantasy points' ((Sql "select team_points from Fantasy_team where team_id=$teamA") -eq 54)
Check 'Price moved 20 -> 25 (max +5)' ((Sql "select player_score from Player where user_id=$uB") -eq 25) "price=$(Sql "select player_score from Player where user_id=$uB")"
$r=Api 'SmartCalc' 'POST' @{user_id=$uB;match_id=$mid;apporval_status=0} $tokA; Check 'Cannot reject approved results' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'SmartCalc' 'POST' @{user_id=$uB;match_id=$mid;apporval_status=1} $tokA
$gp2=Sql "select games_played from Player where user_id=$uB"; Check 'Double approval is idempotent' ($gp2 -eq 1) "gp=$gp2 status=$($r.Status)"
$r=Api 'PlayerDiamond' 'POST' @{user_id=$uB} $tokA; Check 'PlayerDiamond' ($r.Status -eq 200) "$($r.Status)"

$r=Api 'ManageFantasyTeam/5' 'PUT' @{user_id=$uB;team_id=$teamA} $tokA; $t=J $r; Check 'Sell at current price 25 (budget 105)' ($r.Status -eq 200 -and $t.team_budget -eq 105) "$($r.Status) $($r.Body)"

# ---- manager flows
$r=Api 'EditLeague' 'POST' @{league_id=$L;league_name='E2E League';invite_url='https://x'} $tokB; Check 'EditLeague non-manager -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'EditLeague' 'POST' @{league_id=$L;league_name='E2E League';invite_url='https://x'} $tokA; Check 'EditLeague manager' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'DeletePL' 'POST' @{league_id=$L;user_id=$uA} $tokA; Check 'Cannot remove sole manager while members remain' ($r.Status -eq 400) "$($r.Status) $($r.Body)"
$r=Api 'ChangeManager' 'POST' @{user_id=$uB;league_id=$L} $tokB; Check 'ChangeManager by non-manager -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'ChangeManager' 'POST' @{user_id=$uB;league_id=$L} $tokA; Check 'ChangeManager by manager' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
Check 'B is manager in DB' ((Sql "select is_manager from Listed_in where user_id=$uB and league_id=$L") -eq 1)
$r=Api 'DeletePL' 'POST' @{league_id=$L;user_id=$uA} $tokB; Check 'Remove A after 2nd manager exists' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'ResetLeague' 'POST' @{league_id=$L} $tokA; Check 'ResetLeague by removed member -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'ResetLeague' 'POST' @{league_id=$L} $tokB; Check 'ResetLeague by manager' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
Check 'Reset: budget 100, points 0, price 20' ((Sql "select count(*) from Fantasy_team where team_id=$teamB and team_budget=100 and team_points=0") -eq 1 -and (Sql "select player_score from Player where user_id=$uB") -eq 20)

# ---- throttle
for($i=1;$i -le 6;$i++){ $r=Api 'LogIn/5' 'POST' @{email="nobody$stamp@test.local";password='x'} }
Check 'Login throttle -> 429 after repeated failures' ($r.Status -eq 429) "last=$($r.Status)"

# ---- review fixes: honest errors, validated results, expiring / unguessable codes
$r=Api 'SendEmail' 'POST' @{email=$eB}; Check 'SendEmail for a registered address -> 400 Email already exist' ($r.Status -eq 400 -and $r.Body -match 'Email already exist') "$($r.Status) $($r.Body)"
$r=Api 'SendEmail' 'POST' @{email='not-an-email'}; Check 'SendEmail invalid address -> 400' ($r.Status -eq 400) "$($r.Status)"
$eX="e2e_exp_$stamp@test.local"
Sql "insert into Confirm(email,confirmation_code,created_at) values('$eX',333333,dateadd(hour,-2,sysutcdatetime()))" | Out-Null
$r=Api 'Register' 'POST' @{email=$eX;password=$pw;nickname='E2E-X';league_id=0;confirmation_code=333333}; Check 'Expired confirmation code rejected' ($r.Status -eq 404) "$($r.Status)"
$eG="e2e_guess_$stamp@test.local"; Sql "insert into Confirm(email,confirmation_code) values('$eG',444444)" | Out-Null
for($i=1;$i -le 6;$i++){ $r=Api 'Register' 'POST' @{email=$eG;password=$pw;nickname='E2E-G';league_id=0;confirmation_code=100000+$i} }
Check 'Guessing codes -> 429 after 5 tries' ($r.Status -eq 429) "$($r.Status)"
$r=Api 'Register' 'POST' @{email=$eG;password=$pw;nickname='E2E-G';league_id=0;confirmation_code=444444}; Check 'Even the right code waits while locked' ($r.Status -eq 429) "$($r.Status)"
$man=J (Api 'LogIn/5' 'POST' @{email='demo.alon@test.local';password='Demo1234!'}); $pl=J (Api 'LogIn/5' 'POST' @{email='demo.p1@test.local';password='Demo1234!'})
$r=Api 'Match' 'POST' @{league_id=1007;match_date='2020-01-05';match_time='20:00';team_color1='blue';team_color2='red'} $man.token; $mx=(J $r).match_id
Check 'Manager creates a past match' ($r.Status -eq 200 -and $mx) "$($r.Status) $($r.Body)"
$r=Api 'MatchResults' 'POST' @{user_id=$pl.user_id;match_id=$mx;wins=1;goals_scored=-2;assists=0;pen_missed=0;goals_recieved=0;match_color='blue'} $pl.token
Check 'Negative result -> 400 with a clear message' ($r.Status -eq 400 -and $r.Body -match 'between 0 and 99') "$($r.Status) $($r.Body)"
$r=Api 'MatchResults' 'POST' @{user_id=$pl.user_id;match_id=$mx;wins=1;goals_scored='abc';assists=0;pen_missed=0;goals_recieved=0;match_color='blue'} $pl.token
Check 'Malformed number -> 400 (not a 500)' ($r.Status -eq 400 -and $r.Body -match 'invalid') "$($r.Status) $($r.Body)"
$r=Api 'MatchResults' 'POST' @{user_id=$pl.user_id;match_id=$mx;wins=1;goals_scored=2;assists=1;pen_missed=0;goals_recieved=3;match_color='blue'} $pl.token
Check 'Valid results submitted' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'ChangeResults' 'POST' @{user_id=$pl.user_id;match_id=$mx;wins=0;goals_scored=3;assists=1;pen_missed=0;goals_recieved=3;match_color='blue'} $man.token
Check 'Manager corrects pending results (incl. wins)' ($r.Status -eq 200 -and (J $r).goals_scored -eq 3 -and (J $r).wins -eq 0) "$($r.Status) $($r.Body)"
Sql "update Active_in set apporval_status=1 where match_id=$mx" | Out-Null
$r=Api 'ChangeResults' 'POST' @{user_id=$pl.user_id;match_id=$mx;wins=1;goals_scored=9;assists=1;pen_missed=0;goals_recieved=3;match_color='blue'} $man.token
Check 'Approved results cannot be changed' ($r.Status -eq 400 -and $r.Body -match 'already approved') "$($r.Status)"
$r=Api 'Match' 'POST' @{match_id=999999} $man.token
$r=Api 'NextMatch' 'POST' @{league_id='x'} $man.token; Check 'Garbage id -> 400 not 500' ($r.Status -eq 400) "$($r.Status) $($r.Body)"
Sql "delete from Active_in where match_id=$mx; delete from Match where match_id=$mx; delete from Confirm where email in ('$eX','$eG')" | Out-Null

# ---- cleanup test data (local DB)
$ids=Sql "select string_agg(user_id,',') from [User] where email like 'e2e_%@test.local'"
Sql "delete from Active_in where league_id=$L; delete from Match where league_id=$L; delete from Fantasy_team where league_id=$L; delete from Listed_in where league_id=$L; delete from Player where user_id in ($ids); delete from [User] where user_id in ($ids); delete from League where league_id=$L; delete from Confirm where email like 'e2e_%'" | Out-Null
# ---- mail flow (Mail.Mode=file: messages land in WebAPI\App_Data\outbox, nothing is sent)
$outbox=Join-Path $PSScriptRoot "..\WebAPI\App_Data\outbox"
function LastMail($who){ $f=Get-ChildItem $outbox -Filter "*_$who.html" | Sort LastWriteTime | Select -Last 1; if($f){ [IO.File]::ReadAllText($f.FullName,[Text.Encoding]::UTF8) } }
function MailCode($html){ if($html -match 'letter-spacing:6px[^>]*>([^<]+)<'){ $matches[1] } }
$eM="e2e_mail_$stamp@test.local"
$r=Api 'SendEmail' 'POST' @{email=$eM}; Check 'SendEmail ok' ($r.Status -eq 200) "$($r.Status)"
$m1=LastMail $eM; $c1=MailCode $m1
Check 'Confirmation mail written, 6-digit code' ($c1 -match '^\d{6}$') "$c1"
Check 'Mail is RTL Hebrew with logo' ($m1 -match 'dir="rtl"' -and $m1 -match 'אימות כתובת מייל' -and $m1 -match 'email-logo.png')
$r=Api 'SendEmail' 'POST' @{email=$eM}; $c2=MailCode (LastMail $eM)
$r=Api 'Register' 'POST' @{email=$eM;password=$pw;nickname='E2E-M';league_id=0;confirmation_code=[int]$c1}
if($c1 -ne $c2){ Check 'Older confirmation code rejected after resend' ($r.Status -in 400,404) "$($r.Status)" } else { Check 'Resend produced a code' $true }
$r=Api 'Register' 'POST' @{email=$eM;password=$pw;nickname='E2E-M';league_id=0;confirmation_code=[int]$c2}
Check 'Register with emailed code ok' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'ForgotPassword' 'POST' @{email="nobody_$stamp@test.local"}; Check 'ForgotPassword unknown email -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'ForgotPassword' 'POST' @{email=$eM}; Check 'ForgotPassword ok' ($r.Status -eq 200) "$($r.Status)"
$fm=LastMail $eM; $tmp=MailCode $fm
Check 'Reset mail has a temporary password' ($tmp.Length -ge 8 -and $fm -match 'סיסמה חדשה') "$tmp"
# a stranger can request a reset for any address, so the old password must keep working until the mailbox owner uses the new one
$r=Api 'LogIn/5' 'POST' @{email=$eM;password=$pw}; Check 'After a reset request the old password still works' ($r.Status -eq 200) "$($r.Status)"
$r=Api 'LogIn/5' 'POST' @{email=$eM;password=$tmp}; Check 'Login with emailed temp password' ($r.Status -eq 200) "$($r.Status)"
$r=Api 'LogIn/5' 'POST' @{email=$eM;password=$pw}; Check 'Once the temp password is used, the old one stops working' ($r.Status -eq 401) "$($r.Status)"
$r=Api 'LogIn/5' 'POST' @{email=$eM;password=$tmp}; Check 'The temp password is now the password' ($r.Status -eq 200) "$($r.Status)"
$codes=@(); foreach($i in 1..4){ $s=(Api 'ForgotPassword' 'POST' @{email=$eM}).Status; $codes+=$s; if($s -eq 429){ break } }
Check 'Reset emails to one address are capped (429)' ($codes -contains 429) "$($codes -join ',')"
Sql "delete from Password_reset where user_id=(select user_id from [User] where email='$eM')" | Out-Null
# ---- join another league (user eM already owns a league of their own; join the demo league 1007)
$lm=Api 'LogIn/5' 'POST' @{email=$eM;password=$tmp}; $lmj=J $lm; $tokM=$lmj.token; $uM=$lmj.user_id
$r=Api 'JoinLeague' 'POST' @{league_id=1007} $tokM; Check 'JoinLeague ok' ($r.Status -eq 200) "$($r.Status) $($r.Body)"
$r=Api 'JoinLeague' 'POST' @{league_id=1007} $tokM; Check 'JoinLeague twice -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'JoinLeague' 'POST' @{league_id=99999999} $tokM; Check 'JoinLeague unknown league -> 404' ($r.Status -eq 404) "$($r.Status)"
$r=Api 'JoinLeague' 'POST' @{league_id=1007}; Check 'JoinLeague without token -> 403/401' ($r.Status -in 401,403) "$($r.Status)"
$r=Api 'Me' 'POST' @{league_id=1007} $tokM; $mj=J $r
Check 'Me lists both leagues, player in 1007 is not manager' (@($mj.leagues).Count -eq 2 -and $mj.league.league_manager -ne $true) "$($r.Body.Substring(0,[Math]::Min(200,$r.Body.Length)))"
$tm=Sql "select count(*) from Fantasy_team where user_id=$uM"
Check 'Joiner got a separate fantasy team per league' ($tm -eq 2) "$tm"
Sql "delete from Fantasy_team where user_id=$uM; delete from Listed_in where user_id=$uM; delete from Player where user_id=$uM; delete from [User] where user_id=$uM" | Out-Null
sqlcmd -S "localhost\SQLEXPRESS" -d bgroup89_local -E -I -b -i (Join-Path $PSScriptRoot "cleanup-test-data.sql") | Out-Null
Check 'Test data cleaned up' ((Sql "select count(*) from [User] where email like 'e2e[_]%'") -eq 0)
"`nRESULT: $script:pass passed, $script:fail failed"


