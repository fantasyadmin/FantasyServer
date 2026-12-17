$ErrorActionPreference='Stop'
$base='http://localhost:50123/api'; $script:pass=0; $script:fail=0
function Sql($q){ $c=New-Object Data.SqlClient.SqlConnection "Server=localhost\SQLEXPRESS;Database=bgroup89_local;Integrated Security=true;TrustServerCertificate=true"; $c.Open(); $m=$c.CreateCommand(); $m.CommandText=$q; $r=$m.ExecuteScalar(); $c.Close(); $r }
function Api($ep,$obj,$tok){ $h=@{}; if($tok){$h['Authorization']="Bearer $tok"}
  try { $r=Invoke-WebRequest "$base/$ep" -Method Post -Body ($obj|ConvertTo-Json -Depth 8) -ContentType 'application/json; charset=utf-8' -Headers $h -UseBasicParsing; [pscustomobject]@{Status=[int]$r.StatusCode;Body=$r.Content} }
  catch { $resp=$_.Exception.Response; $txt=''; if($resp){ $sr=New-Object IO.StreamReader($resp.GetResponseStream()); $txt=$sr.ReadToEnd() }; [pscustomobject]@{Status=[int]$resp.StatusCode;Body=$txt} } }
function J($r){ $r.Body | ConvertFrom-Json }
function Check($n,$c,$x=''){ if($c){$script:pass++;"PASS  $n"}else{$script:fail++;"FAIL  $n   $x"} }
function Login($e){ $r=Api 'LogIn/5' @{email=$e;password='Demo1234!'}; (J $r) }
$mgr=Login 'demo.alon@test.local'; $boaz=Login 'demo.boaz@test.local'
$L=1007
Sql "delete from Match where league_id=1007 and match_date=cast(dateadd(day,1,getdate()) as date) and match_time='20:00:00'" | Out-Null
# a fresh match tomorrow 20:00 for this test
$tomorrow=(Get-Date).AddDays(1).ToString('yyyy-MM-dd')
$r=Api 'Match' @{league_id=$L;match_date=$tomorrow;match_time='20:00:00';team_color1='blue';team_color2='red';lat=32.08;lng=34.78} $mgr.token
$nm=Api 'NextMatch' @{league_id=$L} $mgr.token; $mid=(J $nm).match_id
Api 'Roster' @{match_id=$mid} $mgr.token | Out-Null
Sql "delete from Match_attendance where match_id=$mid; delete from Match_team where match_id=$mid; delete from Match_split where match_id=$mid" | Out-Null
$r=Api 'Roster' @{match_id=$mid} $mgr.token
Check 'Roster before any answer: all pending' ((J $r).counts.none -eq 12 -and (J $r).counts.yes -eq 0) "$($r.Status) $($r.Body.Substring(0,[Math]::Min(150,$r.Body.Length)))"
$r=Api 'Attendance' @{match_id=$mid;status='maybe'} $boaz.token; Check 'Bad status -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'Attendance' @{match_id=$mid;status='yes'}; Check 'Attendance without token -> rejected' ($r.Status -in 401,403) "$($r.Status)"
$r=Api 'Attendance' @{match_id=$mid;status='yes'} $boaz.token; $j=J $r
Check 'Player confirms attendance' ($r.Status -eq 200 -and $j.my_status -eq 'yes' -and $j.counts.yes -eq 1) "$($r.Status)"
$r=Api 'Attendance' @{match_id=$mid;status='no'} $boaz.token; Check 'Player changes mind (no)' ((J $r).my_status -eq 'no' -and (J $r).counts.no -eq 1)
$r=Api 'Attendance' @{match_id=$mid;status='yes'} $boaz.token
$outsider=Login 't1@test.local'
if($outsider.token){ $r=Api 'Attendance' @{match_id=$mid;status='yes'} $outsider.token; Check 'Non-member cannot answer' ($r.Status -eq 403) "$($r.Status)" }
# everyone else says yes except 2 who decline
$r=Api 'Attendance' @{match_id=$mid;status='yes'} $mgr.token
$ids = (Sql "select string_agg(cast(user_id as varchar),',') from Listed_in where league_id=$L and user_id not in ($($mgr.user_id),$($boaz.user_id))").Split(',')
$i=0; foreach($u in $ids){ $st= if($i -lt 2){'no'}else{'yes'}; Sql "merge Match_attendance t using (select $mid m,$u u) s on t.match_id=s.m and t.user_id=s.u when matched then update set status='$st',updated_at=sysutcdatetime() when not matched then insert(match_id,user_id,status,updated_at) values($mid,$u,'$st',sysutcdatetime());" | Out-Null; $i++ }
$r=Api 'Roster' @{match_id=$mid} $mgr.token; $ro=J $r; $yes=$ro.counts.yes
Check 'Roster counts confirmed / declined' ($yes -eq 10 -and $ro.counts.no -eq 2) "yes=$yes no=$($ro.counts.no)"
$v1=$ro.version
# split
$r=Api 'SplitTeams' @{match_id=$mid;team_count=2;mode='balanced'} $boaz.token; Check 'Split by non-manager -> 403' ($r.Status -eq 403) "$($r.Status)"
$r=Api 'SplitTeams' @{match_id=$mid;team_count=1;mode='balanced'} $mgr.token; Check 'Split with 1 team -> 400' ($r.Status -eq 400)
$r=Api 'SplitTeams' @{match_id=$mid;team_count=6;mode='balanced'} $mgr.token; Check 'Too many teams for 10 players -> 400' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'SplitTeams' @{match_id=$mid;team_count=2;mode='balanced'} $mgr.token; $sp=(J $r).split
$sizes=@($sp.teams | % { @($_.user_ids).Count })
Check 'Balanced split into 2 teams of 5' ($r.Status -eq 200 -and $sizes[0] -eq 5 -and $sizes[1] -eq 5) "$($sizes -join ',')"
$allIds=@($sp.teams | % { $_.user_ids }) ; $conf=(Sql "select string_agg(cast(user_id as varchar),',') from Match_attendance where match_id=$mid and status='yes'").Split(',')
Check 'Only confirmed players are placed (each once)' (($allIds | Sort) -join ',' -eq (($conf | % {[int]$_}) | Sort) -join ',') "$($allIds -join ',')"
Check 'Balanced gap is small (<= 4 points)' ($sp.balance -le 4) "balance=$($sp.balance)"
Check 'Draft is not published' ($sp.published -eq $false)
$r=Api 'Roster' @{match_id=$mid} $boaz.token; Check 'Players do not see an unpublished split' ($null -eq (J $r).split) 
$r=Api 'SplitTeams' @{match_id=$mid;team_count=2;mode='random'} $mgr.token; Check 'Random split works' ($r.Status -eq 200 -and (J $r).split.mode -eq 'random')
$r=Api 'SplitTeams' @{match_id=$mid;team_count=3;mode='balanced'} $mgr.token; $sp3=(J $r).split; $s3=@($sp3.teams | % { @($_.user_ids).Count }) | Sort
Check '3 teams: sizes differ by at most 1' ($r.Status -eq 200 -and ($s3[-1]-$s3[0]) -le 1) "$($s3 -join ',')"
Check '3 teams: balanced gap is small' ($sp3.balance -le 6) "balance=$($sp3.balance)"
# manual edit + publish
$t1=@($sp.teams[0].user_ids); $r=Api 'SplitTeams' @{match_id=$mid;team_count=2;mode='balanced'} $mgr.token; $sp=(J $r).split
$a=@($sp.teams[0].user_ids); $b=@($sp.teams[1].user_ids)
$swapA=@($a[1..($a.Count-1)])+@($b[0]); $swapB=@($b[1..($b.Count-1)])+@($a[0])
$r=Api 'SaveSplit' @{match_id=$mid;publish=$false;teams=@(@{team_no=1;user_ids=$swapA},@{team_no=2;user_ids=$swapB})} $mgr.token
Check 'Manual edit saved' ($r.Status -eq 200 -and (J $r).split.mode -eq 'manual') "$($r.Status) $($r.Body)"
$declined=Sql "select top 1 user_id from Match_attendance where match_id=$mid and status='no'"
$r=Api 'SaveSplit' @{match_id=$mid;publish=$false;teams=@(@{team_no=1;user_ids=@($swapA+$declined)},@{team_no=2;user_ids=$swapB})} $mgr.token
Check 'Cannot place a player who is not coming' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'SaveSplit' @{match_id=$mid;publish=$true;teams=@(@{team_no=1;user_ids=$swapA},@{team_no=2;user_ids=@($swapB[0])})} $mgr.token
Check 'Cannot publish with players left out' ($r.Status -eq 400) "$($r.Status)"
$r=Api 'SaveSplit' @{match_id=$mid;publish=$true;teams=@(@{team_no=1;user_ids=$swapA},@{team_no=2;user_ids=$swapB})} $mgr.token
Check 'Publish' ($r.Status -eq 200 -and (J $r).split.published -eq $true) "$($r.Status) $($r.Body)"
$r=Api 'Roster' @{match_id=$mid} $boaz.token; $pr=J $r
Check 'Players see the published split and their team' ($pr.split -ne $null -and ($pr.members | ? { $_.user_id -eq $boaz.user_id }).team_no -in 1,2)
# a player who drops after publishing leaves the split, and the version changes
$r=Api 'Attendance' @{match_id=$mid;status='no'} $boaz.token
$r=Api 'Roster' @{match_id=$mid} $mgr.token; $after=J $r
Check 'Player who drops leaves the split' (@($after.split.teams | % { $_.user_ids }) -notcontains $boaz.user_id)
Check 'Roster version changes after an answer' ($after.version -ne $v1) "$v1 -> $($after.version)"
# cleanup the test match
Sql "delete from Match_team where match_id=$mid; delete from Match_split where match_id=$mid; delete from Match_attendance where match_id=$mid; delete from Match where match_id=$mid" | Out-Null
"`nRESULT: $script:pass passed, $script:fail failed"