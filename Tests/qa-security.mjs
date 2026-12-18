// Security QA against the local server: what a signed-in user of ANOTHER league can reach, forged tokens,
// oversized / malformed requests, error leakage and the email rate limits.
// Run:  node Tests/qa-security.mjs      (needs IIS Express on :50123, local DB with demo league 1007, Mail.Mode=file)
import { execFileSync } from 'node:child_process';

const BASE = process.env.SIM_BASE || 'http://localhost:50123/api';
const PW = 'Demo1234!';
const L = 1007;
const sql = (q) => execFileSync('sqlcmd', ['-S', 'localhost\\SQLEXPRESS', '-d', 'bgroup89_local', '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-Q', `set nocount on; ${q}`], { encoding: 'utf8' }).trim();

const results = [];
const ok = (name, cond, detail = '') => { results.push({ ok: !!cond, name }); console.log(`${cond ? 'PASS' : 'FAIL'}  ${name}${cond ? '' : '   ' + detail}`); return !!cond; };
const note = (name, text) => console.log(`NOTE  ${name}: ${text}`);
const section = (t) => console.log(`\n=== ${t} ===`);

async function api(ep, body, tok, { method = 'POST', raw, headers = {} } = {}) {
  try {
    const res = await fetch(`${BASE}/${ep}`, {
      method,
      headers: { 'Content-Type': 'application/json; charset=utf-8', ...(tok ? { Authorization: `Bearer ${tok}` } : {}), ...headers },
      body: method === 'GET' ? undefined : (raw ?? JSON.stringify(body ?? {})),
    });
    const text = await res.text(); let json = null; try { json = JSON.parse(text); } catch { /* text */ }
    return { status: res.status, text, json, headers: res.headers };
  } catch (e) { return { status: 0, text: String(e), json: null, headers: new Headers() }; }
}
const login = async (email) => (await api('LogIn/5', { email, password: PW })).json;

// ---------------------------------------------------------------- setup: an outsider with a league of their own
const stamp = Date.now();
const OUT = `qa_out_${stamp}@test.local`;
const hash = sql(`select password from [User] where email='demo.alon@test.local'`);
const outIds = sql(`
set xact_abort on; begin tran;
declare @u int, @l int;
insert into [User](email,password) values('${OUT}','${hash}'); set @u=scope_identity();
insert into Player(user_id,nickname,league_manager,player_score,games_played,total_assists,total_goals_recieved,total_goals_scored,total_pen_missed,total_wins) values(@u,'QA outsider',1,20,0,0,0,0,0,0);
insert into League(league_name,invite_url,games_played) values('QA other league','',0); set @l=scope_identity();
insert into Listed_in(league_id,user_id,nickname,registration_date,is_manager) values(@l,@u,'QA outsider',getdate(),1);
insert into Fantasy_team(user_id,league_id,team_budget,team_points) values(@u,@l,100,0);
commit;
select cast(@u as varchar)+','+cast(@l as varchar);`).split(',').map(Number);
const [outUser, outLeague] = outIds;
const cleanup = () => sql(`if object_id('dbo.Password_reset') is not null delete from Password_reset where user_id=${outUser}; delete from Fantasy_team where user_id=${outUser}; delete from Listed_in where user_id=${outUser}; delete from Player where user_id=${outUser}; delete from [User] where user_id=${outUser}; delete from League where league_id=${outLeague}; delete from Confirm where email like 'qa[_]%'`);

try {
  const mgr = await login('demo.alon@test.local');
  const plain = await login('demo.p3@test.local');
  const out = await login(OUT);
  ok('outsider can log in', !!out?.token);

  const teamIn = Number(sql(`select top 1 team_id from Fantasy_team where league_id=${L} order by team_id`));
  const playerIn = Number(sql(`select top 1 user_id from Listed_in where league_id=${L} and user_id<>${mgr.user_id} order by user_id`));
  const matchIn = Number(sql(`select top 1 match_id from Match where league_id=${L} order by match_id desc`));

  // ------------------------------------------------------------ reads
  section('A  Reading another league (outsider must get 403, a member 200)');
  const reads = [
    ['TeamsInLeague', { league_id: L }],
    ['NextMatch', { league_id: L }],
    ['LastMatch', { league_id: L }],
    ['GetFantasyTeam', { team_id: teamIn }],
    ['PlayerDiamond', { user_id: playerIn }],
    ['Roster', { match_id: matchIn }],
    ['GameState', { match_id: matchIn }],
    ['MatchActiveInLeague', { league_id: L }],
  ];
  for (const [ep, body] of reads) {
    const o = await api(ep, body, out.token);
    ok(`${ep}: outsider blocked (403)`, o.status === 403, `${o.status} ${o.text.slice(0, 80)}`);
    const m = await api(ep, body, mgr.token);
    ok(`${ep}: member still allowed`, m.status === 200 || m.status === 404, `${m.status} ${m.text.slice(0, 80)}`);
  }
  const me = await api('Me', { league_id: L }, out.token);
  ok('Me for a league I am not in does not show it', me.status >= 400 || me.json?.league?.league_id !== L, `${me.status} league=${me.json?.league?.league_id}`);

  // ------------------------------------------------------------ writes
  section('B  Changing another league / another player');
  const writes = [
    ['DeletePL', { league_id: L, user_id: playerIn }],
    ['ChangeManager', { league_id: L, user_id: out.user_id }],
    ['EditLeague', { league_id: L, league_name: 'hacked', invite_url: 'x' }],
    ['ResetLeague', { league_id: L }],
    ['Match', { league_id: L, match_date: '2030-01-01', match_time: '20:00:00', team_color1: 'blue', team_color2: 'red', lat: 1, lng: 1 }],
    ['EditPlayer', { user_id: playerIn, picture: 'https://evil.example/x.png' }],
    ['ChangePassword', { user_id: playerIn, old_password: PW, password: 'Hacked12345' }],
    ['AddPlayer', { team_id: teamIn, user_id: playerIn }],
    ['Attendance', { match_id: matchIn, status: 'yes' }],
    ['SplitTeams', { match_id: matchIn, team_count: 2 }],
    ['Scorekeepers', { match_id: matchIn, auto: true }],
    ['GameSettings', { league_id: L, default_game_minutes: 99 }],
  ];
  for (const [ep, body] of writes) {
    const o = await api(ep, body, out.token);
    ok(`${ep}: outsider rejected (4xx)`, o.status >= 400 && o.status < 500, `${o.status} ${o.text.slice(0, 80)}`);
  }
  const p2 = await api('EditPlayer', { user_id: playerIn, picture: 'https://evil.example/x.png' }, plain.token, { method: 'PUT' });
  ok('a member cannot change another member (EditPlayer PUT)', p2.status >= 400 && p2.status < 500, `${p2.status}`);
  const pic = sql(`select isnull(picture,'') from Player where user_id=${playerIn}`);
  ok('victim picture unchanged', !pic.includes('evil.example'), pic);
  const nm = sql(`select league_name from League where league_id=${L}`);
  ok('league name unchanged', nm !== 'hacked', nm);

  // ------------------------------------------------------------ tokens
  section('C  Forged and broken tokens');
  const [h, p, s] = mgr.token.split('.');
  const b64 = (o) => Buffer.from(JSON.stringify(o)).toString('base64url');
  const claims = JSON.parse(Buffer.from(p, 'base64url').toString());
  const forged = {
    'payload swapped to another user (old signature)': `${h}.${b64({ ...claims, sub: String(playerIn) })}.${s}`,
    'alg none': `${b64({ alg: 'none', typ: 'JWT' })}.${b64({ ...claims, sub: String(playerIn) })}.`,
    'alg HS512 header': `${b64({ alg: 'HS512', typ: 'JWT' })}.${p}.${s}`,
    'expired token, same user (unsigned)': `${h}.${b64({ ...claims, exp: 1 })}.${s}`,
    'garbage': 'not.a.token',
    'empty signature': `${h}.${p}.`,
  };
  for (const [name, tok] of Object.entries(forged)) {
    const r = await api('Me', {}, tok);
    ok(`token: ${name} -> 401/403`, r.status === 401 || r.status === 403, `${r.status}`);
  }
  const noBearer = await api('Me', {}, null, { headers: { Authorization: mgr.token } });
  ok('token without "Bearer" prefix rejected', noBearer.status === 401 || noBearer.status === 403, `${noBearer.status}`);

  // ------------------------------------------------------------ bad input
  section('D  Malformed and oversized requests, no leaked details');
  const big = await api('Positions', null, plain.token, { raw: JSON.stringify({ positions: ['GK'], pad: 'x'.repeat(6 * 1024 * 1024) }) });
  ok('6 MB body -> 4xx, not 5xx', big.status >= 400 && big.status < 500 || big.status === 0, `${big.status}`);
  const cases = { 'broken JSON': '{"match_id": ', 'array instead of object': '[1,2,3]', 'string number': '{"match_id":"abc"}', 'deep nesting': `{"a":${'['.repeat(5000)}${']'.repeat(5000)}}` };
  for (const [name, raw] of Object.entries(cases)) {
    const r = await api('Roster', null, plain.token, { raw });
    ok(`${name} -> 4xx`, r.status >= 400 && r.status < 500, `${r.status} ${r.text.slice(0, 80)}`);
    ok(`${name}: no stack trace or SQL in the answer`, !/(StackTrace|   at |System\.|SqlException|Exception)/.test(r.text), r.text.slice(0, 120));
  }
  const wrongVerb = await api('GameState', null, plain.token, { method: 'DELETE' });
  ok('unsupported verb -> 4xx', wrongVerb.status >= 400 && wrongVerb.status < 500, `${wrongVerb.status}`);
  const server = (await api('Me', {}, plain.token)).headers;
  note('response headers', `Server=${server.get('server') ?? '-'}  X-Powered-By=${server.get('x-powered-by') ?? '-'}  X-AspNet-Version=${server.get('x-aspnet-version') ?? '-'}`);

  // ------------------------------------------------------------ email limits
  section('E  Email flooding limits');
  const target = `qa_flood_${stamp}@test.local`;
  const codes = [];
  for (let i = 0; i < 7; i++) { const r = await api('SendEmail', { email: target }); codes.push(r.status); if (r.status === 429) break; }
  ok('confirmation codes to one address are capped (429)', codes.includes(429) && codes.filter((c) => c === 200).length <= 5, codes.join(','));
  const resets = [];
  for (let i = 0; i < 5; i++) { const r = await api('ForgotPassword', { email: OUT }); resets.push(r.status); if (r.status === 429) break; }
  ok('password resets to one address are capped (429)', resets.includes(429) && resets.filter((c) => c === 200).length <= 3, resets.join(','));
  const still = await api('LogIn/5', { email: OUT, password: PW });
  ok('after strangers request resets, the owner still logs in with the old password', still.status === 200, `${still.status}`);
} finally {
  cleanup();
  console.log('\n=== Cleanup ===\noutsider and their league removed');
}

const failed = results.filter((r) => !r.ok).length;
console.log(`\nRESULT: ${results.length - failed} passed, ${failed} failed`);
process.exit(failed ? 1 : 0);
