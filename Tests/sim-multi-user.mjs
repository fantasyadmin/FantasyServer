// Multi-device simulation against the local server: 12 league members act at the same time on one matchday
// (attendance, split, scorekeepers, a live game with spectators, rotation, submit) plus abuse cases.
// Run:  node Tests/sim-multi-user.mjs      (needs IIS Express on :50123, local DB, demo league 1007)
import { execFileSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';

const BASE = process.env.SIM_BASE || 'http://localhost:50123/api';
const PW = 'Demo1234!';
const L = 1007;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const sql = (q) => execFileSync('sqlcmd', ['-S', 'localhost\\SQLEXPRESS', '-d', 'bgroup89_local', '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-Q', `set nocount on; ${q}`], { encoding: 'utf8' }).trim();

const lat = {};            // endpoint -> [ms]
const results = [];        // { ok, name, detail }
const notes = [];
const ok = (name, cond, detail = '') => { results.push({ ok: !!cond, name, detail }); console.log(`${cond ? 'PASS' : 'FAIL'}  ${name}${cond ? '' : '   ' + detail}`); return !!cond; };
const note = (name, text) => { notes.push({ name, text }); console.log(`NOTE  ${name}: ${text}`); };
const section = (t) => console.log(`\n=== ${t} ===`);

async function api(ep, body, tok, opts = {}) {
  const t0 = performance.now();
  let status = 0, text = '', json = null;
  try {
    const res = await fetch(`${BASE}/${ep}`, { method: 'POST', headers: { 'Content-Type': 'application/json; charset=utf-8', ...(tok ? { Authorization: `Bearer ${tok}` } : {}) }, body: opts.raw ?? JSON.stringify(body ?? {}) });
    status = res.status; text = await res.text();
    try { json = JSON.parse(text); } catch { /* plain text error */ }
  } catch (e) { text = String(e); }
  const ms = performance.now() - t0;
  (lat[ep.split('/')[0]] ||= []).push(ms);
  return { status, json, text, ms };
}
const pct = (a, p) => { const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(s.length * p))]; };
const fivexx = () => results.filter((r) => /5xx/.test(r.name));

// ---------------------------------------------------------------- users
const EMAILS = ['demo.alon', 'demo.boaz', 'demo.gil', ...Array.from({ length: 8 }, (_, i) => `demo.p${i + 1}`)].map((e) => `${e}@test.local`);
const server = { five: 0 };
const track = (r) => { if (r.status >= 500) { server.five++; if (server.five <= 12) console.log(`  [5xx] ${r.status} ${r.text.slice(0, 200)}`); } return r; };

function wipeMatch(M) { sql(`delete from Game_event where game_id in (select game_id from Game where match_id=${M}); delete from Game where match_id=${M}; delete from Match_scorekeeper where match_id=${M}; delete from Active_in where match_id=${M}; delete from Match_team where match_id=${M}; delete from Match_attendance where match_id=${M}; delete from Match_split where match_id=${M}; delete from Match where match_id=${M}`); }
section('S1  Login storm (11 devices at once, 3 rounds)');
const users = [];
for (let round = 0; round < 3; round++) {
  const rs = await Promise.all(EMAILS.map((email) => api('LogIn/5', { email, password: PW }).then(track)));
  ok(`login round ${round + 1}: all ${EMAILS.length} succeed`, rs.every((r) => r.status === 200 && r.json && r.json.token), rs.map((r) => r.status).join(','));
  if (round === 2) rs.forEach((r, i) => users.push({ email: EMAILS[i], ...r.json }));
}
const mgr = users[0];
// the run approves real results (S8), which moves stats, prices and fantasy points: snapshot them and put them back at the end
const STAT_COLS = 'games_played,total_goals_scored,total_assists,total_goals_recieved,total_wins,total_pen_missed,player_score';
const TEAM_COLS = 'team_points,team_budget,player1,player2,player3,player4';
const snap = (q) => sql(q).split(/\r?\n/).map((s) => s.trim()).filter(Boolean).map((s) => s.split('|'));   // one short line per row (sqlcmd cuts long values)
const snapPlayers = snap(`select concat_ws('|', user_id, ${STAT_COLS}) from Player where user_id in (select user_id from Listed_in where league_id=${L})`);
const snapTeams = snap(`select concat_ws('|', team_id, ${TEAM_COLS.split(',').map((c) => `isnull(cast(${c} as varchar), 'null')`).join(', ')}) from Fantasy_team where league_id=${L}`);
const savedPositions = Object.fromEntries(sql(`select cast(user_id as varchar)+'|'+isnull(preferred_positions,'')+'|'+isnull(main_position,'')+'|'+cast(onboarding_step as varchar)+'|'+isnull(convert(varchar(33), onboarded_at, 126),'') from Player where user_id in (${users.map((u) => u.user_id).join(',')})`).split(/\r?\n/).filter(Boolean).map((l) => { const [id, pos, main, step, at] = l.trim().split('|'); return [id, { pos, main, step, at }]; }));
note('login latency', `p50 ${pct(lat['LogIn'], 0.5).toFixed(0)}ms, p95 ${pct(lat['LogIn'], 0.95).toFixed(0)}ms (PBKDF2 is intentionally slow)`);
const bad = [];
for (let i = 0; i < 8; i++) bad.push((await api('LogIn/5', { email: 'ghost.nobody@test.local', password: 'x' + i })).status);
ok('repeated wrong passwords get throttled (429)', bad.includes(429), bad.join(','));
const wrong = await api('LogIn/5', { email: EMAILS[5], password: 'nope' });
ok('wrong password -> 4xx not 5xx', wrong.status >= 400 && wrong.status < 500, `${wrong.status}`);
const okAfter = await api('LogIn/5', { email: EMAILS[5], password: PW });
ok('one wrong attempt does not lock a real user', okAfter.status === 200, `${okAfter.status}`);
const inj = await api('LogIn/5', { email: "' OR 1=1 --", password: "' OR '1'='1" });
ok('SQL injection in login rejected without 5xx', inj.status >= 400 && inj.status < 500, `${inj.status}`);

// ---------------------------------------------------------------- matchday
section('S2  Attendance race (11 devices answer, flip and double-tap)');
const d = new Date(Date.now() + 3 * 86400000).toISOString().slice(0, 10);
// leftovers of earlier (also crashed) runs carry the sim's signature: 22:30 at this exact spot
for (const old of sql(`select match_id from Match where league_id=${L} and match_time='22:30:00' and lat=32.08 and lng=34.78`).split(/\s+/).filter(Boolean)) wipeMatch(old);
await api('Match', { league_id: L, match_date: d, match_time: '22:30:00', team_color1: 'blue', team_color2: 'red', lat: 32.08, lng: 34.78 }, mgr.token);
const MID = Number(sql(`select top 1 match_id from Match where league_id=${L} and match_date='${d}' and match_time='22:30:00' order by match_id desc`));
ok('match created', MID > 0, `${MID}`);
const want = {};   // user -> last status
const statuses = ['yes', 'no', 'yes', 'yes', 'no', 'yes'];
await Promise.all(users.map(async (u, i) => {
  // the 3 last users never answer
  if (i >= 9) return;
  let last = null;
  for (let k = 0; k < 6; k++) { last = statuses[(i + k) % statuses.length]; const r = track(await api('Attendance', { match_id: MID, status: last }, u.token)); if (r.status !== 200) ok(`attendance answer ${u.email}`, false, `${r.status} ${r.text.slice(0, 80)}`); }
  want[u.user_id] = last;
}));
// the same device taps "yes" 8 times in parallel
const dbl = await Promise.all(Array.from({ length: 8 }, () => api('Attendance', { match_id: MID, status: 'yes' }, users[9].token).then(track)));
ok('double-tap x8 on one device: no 5xx', dbl.every((r) => r.status === 200), dbl.map((r) => r.status).join(','));
want[users[9].user_id] = 'yes';
const ro = await api('Roster', { match_id: MID }, mgr.token);
const yesW = Object.values(want).filter((s) => s === 'yes').length, noW = Object.values(want).filter((s) => s === 'no').length;
ok('roster counts match the last answer of every device', ro.json && ro.json.counts.yes === yesW && ro.json.counts.no === noW, `server ${JSON.stringify(ro.json && ro.json.counts)} expected yes=${yesW} no=${noW}`);
const ghost = await api('Attendance', { match_id: MID, status: 'yes' }, null);
ok('attendance without token rejected', [401, 403].includes(ghost.status), `${ghost.status}`);
const t1 = await api('LogIn/5', { email: 't1@test.local', password: PW });
if (t1.json && t1.json.token) {
  const o = await api('Attendance', { match_id: MID, status: 'yes' }, t1.json.token);
  ok('outsider (other league) cannot answer', o.status === 403, `${o.status}`);
  const o2 = await api('GameState', { match_id: MID }, t1.json.token);
  ok('outsider cannot read the live game state', o2.status === 403, `${o2.status}`);
  const o3 = await api('Roster', { match_id: MID }, t1.json.token);
  ok('outsider cannot read the roster', o3.status === 403, `${o3.status}`);
}

section('S3  Split + publish (manager double-click, 9 players read at once)');
const yesIds = users.filter((u) => want[u.user_id] === 'yes').map((u) => u.user_id);
// make sure at least 9 confirmed so 3 teams of 3 are possible
for (const u of users) if (yesIds.length < 9 && want[u.user_id] !== 'yes') { await api('Attendance', { match_id: MID, status: 'yes' }, u.token); want[u.user_id] = 'yes'; yesIds.push(u.user_id); }
for (const u of users.slice(9)) { if (want[u.user_id] !== 'yes' && yesIds.length < 9) { await api('Attendance', { match_id: MID, status: 'yes' }, u.token); want[u.user_id] = 'yes'; yesIds.push(u.user_id); } }
const sp = await Promise.all(Array.from({ length: 4 }, () => api('SplitTeams', { match_id: MID, team_count: 3, mode: 'balanced' }, mgr.token).then(track)));
ok('manager double-click on split x4: no 5xx', sp.every((r) => r.status === 200), sp.map((r) => r.status).join(','));
const spOk = sp.find((r) => r.status === 200);
if (!spOk) { console.log('split never succeeded: ' + sp.map((r) => r.text.slice(0, 150)).join(' | ')); wipeMatch(MID); process.exit(2); }
const split = spOk.json.split;
const teams = split.teams.map((t) => ({ team_no: t.team_no, user_ids: t.user_ids }));
const noneS = await api('SplitTeams', { match_id: MID, team_count: 3, mode: 'balanced' }, users[1].token);
ok('player cannot split teams', noneS.status === 403, `${noneS.status}`);
const ro2 = await api('Roster', { match_id: MID }, users[1].token);
ok('players do not see an unpublished split', ro2.json && !ro2.json.split, '');
const pub = await api('SaveSplit', { match_id: MID, publish: true, teams }, mgr.token);
ok('split published', pub.status === 200 && pub.json.split.published, `${pub.status} ${pub.text.slice(0, 120)}`);
const TM = {}; for (const t of teams) TM[t.team_no] = t.user_ids;
const teamOf = {}; for (const n of [1, 2, 3]) TM[n].forEach((id) => { teamOf[id] = n; });
const views = await Promise.all(users.filter((u) => teamOf[u.user_id]).map((u) => api('Roster', { match_id: MID }, u.token).then((r) => ({ u, r }))));
ok('every confirmed player sees the same published teams and his own', views.every(({ u, r }) => r.json && r.json.split && JSON.stringify(r.json.split.teams.map((t) => [...t.user_ids].sort())) === JSON.stringify(teams.map((t) => [...t.user_ids].sort())) && r.json.members.find((m) => m.user_id === u.user_id).team_no === teamOf[u.user_id]), 'mismatch');
const edit = await api('SaveSplit', { match_id: MID, publish: true, teams: [{ team_no: 1, user_ids: [teams[0].user_ids[0], teams[1].user_ids[0]] }, { team_no: 2, user_ids: [teams[1].user_ids[0]] }, { team_no: 3, user_ids: [] }] }, mgr.token);
ok('SaveSplit with a player in two teams / empty team is rejected', edit.status >= 400 && edit.status < 500, `${edit.status} ${edit.text.slice(0, 100)}`);

section('S4  Scorekeepers and the start race');
const aut = await api('Scorekeepers', { match_id: MID, auto: true }, mgr.token);
const sk = {}; (aut.json.scorekeepers || []).forEach((s) => { sk[s.team_no] = s.user_id; });
ok('auto scorekeepers: one per team', Object.keys(sk).length === 3, aut.text.slice(0, 120));
const U = (id) => users.find((u) => u.user_id === id);
const skTok = { 1: U(sk[1]).token, 2: U(sk[2]).token, 3: U(sk[3]).token };
const plain = users.filter((u) => teamOf[u.user_id] && !Object.values(sk).includes(u.user_id));
const spectators = plain.slice(0, 5);
const gkOf = (n) => TM[n][0];
const startBody = { match_id: MID, team_a: 1, team_b: 2, gk_a: gkOf(1), gk_b: gkOf(2), duration_min: 8 };
const race = await Promise.all([
  api('GameStart', startBody, skTok[3]), api('GameStart', startBody, skTok[3]), api('GameStart', startBody, skTok[3]),
  api('GameStart', startBody, skTok[1]), api('GameStart', startBody, skTok[2]), api('GameStart', startBody, spectators[0].token), api('GameStart', startBody, mgr.token),
].map((p) => p.then(track)));
const wins = race.filter((r) => r.status === 200).length;
ok('start race: exactly one start succeeds', wins === 1, race.map((r) => r.status).join(','));
const winnerIdx = race.findIndex((r) => r.status === 200);
ok('start race: the winner is the waiting team scorekeeper', [0, 1, 2].includes(winnerIdx) || (winnerIdx === 6 && mgr.user_id === sk[3]), `winner request #${winnerIdx}`);
ok('start race: other starters get 403/409, never 5xx', race.every((r) => [200, 403, 409].includes(r.status)), race.map((r) => r.status).join(','));
const gs = await api('GameState', { match_id: MID }, skTok[3]);
const G = gs.json.game; const GID = G.game_id;
ok('game is live with 1 game row (no duplicates from the race)', gs.json.phase === 'live' && Number(sql(`select count(*) from Game where match_id=${MID}`)) === 1, sql(`select count(*) from Game where match_id=${MID}`));

section('S5  Live game: scorekeeper burst + 5 spectators polling + duplicate (offline replay) events');
const evs = [];
const pickScorer = (team) => TM[team][1 + Math.floor(Math.random() * (TM[team].length - 1))];
for (let i = 0; i < 36; i++) {
  const t = Math.random() < 0.5 ? 1 : 2; const kind = Math.random();
  if (kind < 0.7) { const scorer = pickScorer(t); const assister = TM[t].find((x) => x !== scorer); evs.push({ type: 'goal', team_no: t, user_id: scorer, assist_user_id: Math.random() < 0.6 ? assister : undefined }); }
  else if (kind < 0.85) evs.push({ type: 'own_goal', team_no: t, user_id: pickScorer(t) });
  else evs.push({ type: 'pen_missed', team_no: t, user_id: pickScorer(t) });
}
evs.forEach((e, i) => { e.client_event_id = randomUUID(); e.game_second = i * 7; e.game_id = GID; });
let a = 0, b = 0; for (const e of evs) { if (e.type === 'goal') (e.team_no === 1 ? a++ : b++); if (e.type === 'own_goal') (e.team_no === 1 ? b++ : a++); }
const polls = []; let stopPolls = false; const seen = [];
const pollers = spectators.map((sp, k) => (async () => {
  let lastEl = -1;
  while (!stopPolls) {
    const r = track(await api('GameState', { match_id: MID }, sp.token));
    if (r.status === 200 && r.json.game) { polls.push(r.ms); seen.push({ t: performance.now(), a: r.json.game.score_a, b: r.json.game.score_b, n: r.json.game.events.length, el: r.json.game.elapsed_ms });
      if (r.json.game.elapsed_ms < lastEl - 50) ok(`spectator ${k} clock never goes backwards`, false, `${lastEl} -> ${r.json.game.elapsed_ms}`); lastEl = r.json.game.elapsed_ms; }
    else if (r.status !== 200) ok(`spectator ${k} poll`, false, `${r.status}`);
    await sleep(250);
  }
})());
const tSend = performance.now();
const resp = [];
for (let i = 0; i < evs.length; i += 8) {
  const burst = evs.slice(i, i + 8);
  const dupes = burst.slice(0, 3);   // a flaky connection re-sends the first three
  const rs = await Promise.all([...burst, ...dupes].map((e) => api('GameEvent', e, skTok[3]).then(track)));
  resp.push(...rs);
}
ok('burst of 36 events (+12 duplicates): no 5xx and all accepted', resp.every((r) => r.status === 200), [...new Set(resp.map((r) => r.status))].join(','));
await sleep(600); stopPolls = true; await Promise.all(pollers);
const fin = (await api('GameState', { match_id: MID }, skTok[3])).json.game;
ok(`final score equals the expected ${a}-${b} despite parallel + duplicate sends`, fin.score_a === a && fin.score_b === b, `server ${fin.score_a}-${fin.score_b}`);
const scoring = fin.events.filter((e) => ['goal', 'own_goal', 'pen_missed'].includes(e.type));
ok('duplicates stored once (36 scoring events)', scoring.length === 36, `${scoring.length}`);
const seqs = fin.events.map((e) => e.seq);
ok('event seq numbers are unique', new Set(seqs).size === seqs.length, '');
const last = seen[seen.length - 1];
ok('spectators converged on the final score', last && last.a === a && last.b === b, JSON.stringify(last));
const staleSpread = Math.max(...seen.map((s) => s.n)) - Math.min(...seen.map((s) => s.n));
note('spectator view', `${polls.length} polls, p50 ${pct(polls, 0.5).toFixed(0)}ms, p95 ${pct(polls, 0.95).toFixed(0)}ms; sending took ${(performance.now() - tSend).toFixed(0)}ms for 48 requests`);
const sp0 = await api('GameEvent', { ...evs[0], client_event_id: randomUUID() }, spectators[0].token);
ok('spectator cannot record an event', sp0.status === 403, `${sp0.status}`);
const mg = await api('GameEvent', { ...evs[0], client_event_id: randomUUID() }, mgr.token);
if (Object.values(sk).includes(mgr.user_id)) note('manager is a scorekeeper this run', 'skipped the manager-cannot-record check'); else ok('manager (not scorekeeper) cannot record an event', mg.status === 403, `${mg.status}`);
const fz = [
  ['negative game_second', { ...evs[0], client_event_id: randomUUID(), game_second: -5 }],
  ['huge game_second', { ...evs[0], client_event_id: randomUUID(), game_second: 2147483000 }],
  ['unknown type', { ...evs[0], client_event_id: randomUUID(), type: 'hattrick' }],
  ['missing client_event_id', { ...evs[0], client_event_id: undefined }],
  ['string as user_id', { ...evs[0], client_event_id: randomUUID(), user_id: 'abc' }],
  ['absurd client_event_id (5000 chars)', { ...evs[0], client_event_id: 'x'.repeat(5000) }],
  ['SQL in client_event_id', { ...evs[0], client_event_id: "'; drop table Game; --" }],
];
for (const [n, body] of fz) { const r = track(await api('GameEvent', body, skTok[3])); note(`fuzz ${n}`, `${r.status} ${r.text.slice(0, 70)}`); ok(`fuzz "${n}" -> no 5xx`, r.status < 500, `${r.status}`); }
const scoreAfterFuzz = (await api('GameState', { match_id: MID }, skTok[3])).json.game;
note('fuzz side effects', `score after fuzz ${scoreAfterFuzz.score_a}-${scoreAfterFuzz.score_b}, events ${scoreAfterFuzz.events.length} (was ${fin.events.length})`);
const spoof = await api('GameState', { match_id: MID }, 'garbage.token.value');
ok('garbage token rejected', [401, 403].includes(spoof.status), `${spoof.status}`);

section('S6  Control races (scorekeeper + manager at the same time)');
const ctl = await Promise.all([
  api('GameControl', { game_id: GID, action: 'pause' }, skTok[3]), api('GameControl', { game_id: GID, action: 'pause' }, skTok[3]),
  api('GameControl', { game_id: GID, action: 'resume' }, skTok[3]), api('GameControl', { game_id: GID, action: 'extend', minutes: 1 }, skTok[3]),
  api('GameControl', { game_id: GID, action: 'extend', minutes: 1 }, skTok[3]), api('GameControl', { game_id: GID, action: 'pause' }, mgr.token),
].map((p) => p.then(track)));
note('control race statuses', ctl.map((r) => r.status).join(','));
ok('control race: no 5xx', ctl.every((r) => r.status < 500), ctl.map((r) => r.status).join(','));
let st = (await api('GameState', { match_id: MID }, skTok[3])).json.game;
if (st.status === 'paused') await api('GameControl', { game_id: GID, action: 'resume' }, skTok[3]);
st = (await api('GameState', { match_id: MID }, skTok[3])).json.game;
ok('game is live after the race', st.status === 'live', st.status);
const el1 = st.elapsed_ms; await sleep(1200); const el2 = (await api('GameState', { match_id: MID }, spectators[1].token)).json.game.elapsed_ms;
ok('spectator clock advances ~1.2s per 1.2s', el2 - el1 > 1000 && el2 - el1 < 2000, `${el2 - el1}ms`);
const vtarget = scoring[0];
const vr = await Promise.all(Array.from({ length: 6 }, (_, i) => api('GameEvent', { game_id: GID, event_id: vtarget.event_id, void: i % 2 === 0 }, skTok[3]).then(track)));
ok('parallel void/restore of one event: no 5xx', vr.every((r) => r.status === 200), vr.map((r) => r.status).join(','));
const afterV = (await api('GameState', { match_id: MID }, skTok[3])).json.game;
const recomputed = (() => { let x = 0, y = 0; for (const e of afterV.events) { if (e.voided) continue; if (e.type === 'goal') (e.team_no === afterV.team_a ? x++ : y++); if (e.type === 'own_goal') (e.team_no === afterV.team_a ? y++ : x++); } return [x, y]; })();
ok('score stays consistent with non-voided events after the void race', afterV.score_a === recomputed[0] && afterV.score_b === recomputed[1], `${afterV.score_a}-${afterV.score_b} vs ${recomputed}`);
const fin2 = await Promise.all([api('GameControl', { game_id: GID, action: 'finish' }, skTok[3]), api('GameControl', { game_id: GID, action: 'finish' }, skTok[3]), api('GameControl', { game_id: GID, action: 'finish' }, skTok[3])].map((p) => p.then(track)));
note('triple finish statuses', fin2.map((r) => r.status).join(','));
ok('triple finish: no 5xx', fin2.every((r) => r.status < 500));
const finEvents = (await api('GameState', { match_id: MID }, skTok[3])).json.game.events.filter((e) => e.type === 'finish').length;
ok('finish event recorded once', finEvents === 1, `${finEvents}`);
const lateId = randomUUID().slice(0, 36);
const late = await api('GameEvent', { ...evs[1], client_event_id: lateId }, skTok[3]);
ok('correction after finish accepted', late.status === 200, `${late.status} ${late.text.slice(0, 60)}`);
const lateGame = late.json?.game;
const lateEv = lateGame?.events?.find((e) => e.client_event_id === lateId);
ok('correction after finish is flagged', lateEv?.after_end === true && lateGame.changed_after_end === 1, `after_end=${lateEv?.after_end} count=${lateGame?.changed_after_end}`);
ok('events before the whistle are not flagged', lateGame?.events?.filter((e) => e.after_end).length === 1);
const pAfter = await api('GameControl', { game_id: GID, action: 'pause' }, skTok[3]);
ok('pause after finish rejected (4xx)', pAfter.status >= 400 && pAfter.status < 500, `${pAfter.status}`);

section('S7  Rotation: winner stays, loser leaves');
let state = (await api('GameState', { match_id: MID }, skTok[3])).json;
const g1 = state.game; const w1 = g1.score_a === g1.score_b ? null : g1.score_a > g1.score_b ? g1.team_a : g1.team_b;
note('game 1', `${g1.team_a} ${g1.score_a}-${g1.score_b} ${g1.team_b} winner ${w1}`);
const nx = state.next;
if (w1) ok('next game keeps the winner', nx.team_a === w1 || nx.team_b === w1, JSON.stringify(nx)); else note('game 1 drew', 'draw rule: longest streak leaves (first game: both equal)');
ok('team 3 (waited outside) plays next', nx.team_a === 3 || nx.team_b === 3, JSON.stringify(nx));
const nextSk = nx.waiting && nx.waiting[0];
ok('only the scorekeeper of the new waiting team may start game 2', state.can_start === (nextSk === 3), `can_start=${state.can_start} waiting=${nextSk}`);
const wrongSk = await api('GameStart', { match_id: MID, team_a: nx.team_a, team_b: nx.team_b, duration_min: 5 }, skTok[3 === nextSk ? 1 : 3]);
ok('wrong scorekeeper cannot start game 2', wrongSk.status === 403, `${wrongSk.status}`);
const g2 = await api('GameStart', { match_id: MID, team_a: nx.team_a, team_b: nx.team_b, duration_min: 5 }, skTok[nextSk]);
ok('game 2 starts with the proper scorekeeper', g2.status === 200, `${g2.status} ${g2.text.slice(0, 100)}`);
if (g2.status === 200) {
  const G2 = g2.json.game;
  for (let i = 0; i < 2; i++) await api('GameEvent', { game_id: G2.game_id, client_event_id: randomUUID(), type: 'goal', team_no: G2.team_a, user_id: TM[G2.team_a][1], game_second: 30 + i }, skTok[nextSk]);
  await api('GameControl', { game_id: G2.game_id, action: 'finish' }, skTok[nextSk]);
  state = (await api('GameState', { match_id: MID }, skTok[nextSk])).json;
  note('rotation after game 2', JSON.stringify(state.next));
  ok('standings table lists all 3 teams', state.standings && state.standings.length === 3, JSON.stringify(state.standings));
}

section('S8  Submit for approval (double submit) and the manager decision');
const sub = await Promise.all([api('GameSubmit', { match_id: MID }, skTok[3]), api('GameSubmit', { match_id: MID }, skTok[3]), api('GameSubmit', { match_id: MID }, mgr.token)].map((p) => p.then(track)));
note('triple submit statuses', sub.map((r) => r.status).join(','));
ok('triple submit: no 5xx and every tap answers 200', sub.every((r) => r.status === 200), sub.map((r) => r.status).join(','));
const dup = sql(`select count(*) from (select user_id from Active_in where match_id=${MID} group by user_id having count(*)>1) x`);
ok('no player has two result rows after the submit race', Number(dup) === 0, dup);
const rows = Number(sql(`select count(*) from Active_in where match_id=${MID}`));
ok('one Active_in row per player who played', rows === yesIds.length, `${rows} rows, ${yesIds.length} players`);
const pst = (await api('GameState', { match_id: MID }, skTok[3])).json;
ok('after submit the evening is closed (cannot start another game)', pst.can_start === false && pst.why_not === 'submitted', `${pst.can_start} ${pst.why_not}`);
const evAfter = await api('GameEvent', { game_id: GID, client_event_id: randomUUID(), type: 'goal', team_no: 1, user_id: TM[1][1], game_second: 5 }, skTok[3]);
ok('events on a submitted game rejected', evAfter.status >= 400 && evAfter.status < 500, `${evAfter.status}`);
const goalsDb = Number(sql(`select isnull(sum(goals_scored),0) from Active_in where match_id=${MID}`));
note('goals written to Active_in', `${goalsDb}`);
const decide = await api('SmartCalc', { user_id: yesIds[0], match_id: MID, apporval_status: 1 }, mgr.token);
note('manager approves one player', `${decide.status} ${decide.text.slice(0, 80)}`);
ok('manager approval works on the live-game rows', decide.status === 200, `${decide.status} ${decide.text.slice(0, 100)}`);
// the spectators can include the manager (when he is not a scorekeeper this run): ask a player who is not
const notMgr = users.find((u) => u.user_id !== mgr.user_id);
const decideP = await api('SmartCalc', { user_id: yesIds[1], match_id: MID, apporval_status: 1 }, notMgr.token);
ok('a player cannot approve results', decideP.status === 403, `${decideP.status}`);

section('S9  Positions and onboarding from 11 devices at once');
const posSets = [['GK'], ['DEF', 'GK'], ['MID'], ['FWD', 'WNG'], ['ANY'], ['WB', 'DEF', 'MID']];
const pr = await Promise.all(users.map((u, i) => api('Positions', { positions: posSets[i % 6], main: posSets[i % 6][0] }, u.token).then(track)));
ok('12 parallel position saves all succeed', pr.every((r) => r.status === 200), pr.map((r) => r.status).join(','));
const mep = await Promise.all(users.map((u) => api('Me', {}, u.token)));
ok('every user reads back his own positions', mep.every((r, i) => r.json && JSON.stringify(r.json.positions) === JSON.stringify(posSets[i % 6])), 'mismatch');
const xss = await api('Positions', { positions: ['<script>'], main: '<script>' }, mgr.token);
ok('script payload as a position rejected', xss.status === 400, `${xss.status}`);
const big = await api('Positions', { positions: Array(5000).fill('GK') }, mgr.token);
ok('5000 positions rejected', big.status === 400, `${big.status}`);
const mal = await api('Positions', null, mgr.token, { raw: '{not json' });
ok('malformed JSON -> 4xx', mal.status >= 400 && mal.status < 500, `${mal.status}`);
const ob = await Promise.all(users.map((u) => api('Onboarding', { done: true }, u.token).then(track)));
ok('12 parallel onboarding completions', ob.every((r) => r.status === 200), ob.map((r) => r.status).join(','));

section('S10  Unauthenticated access to every new endpoint');
for (const ep of ['Positions', 'Onboarding', 'GameSettings', 'Scorekeepers', 'GameState', 'GameStart', 'GameEvent', 'GameControl', 'GameSubmit']) {
  const r = await api(ep, { match_id: MID, game_id: GID }, null);
  ok(`${ep} without a token -> 401/403`, [401, 403].includes(r.status), `${r.status}`);
}
const cross = await api('GameState', { match_id: 99999999 }, mgr.token);
ok('unknown match id -> 4xx', cross.status >= 400 && cross.status < 500, `${cross.status}`);
const crossG = await api('GameEvent', { game_id: 99999999, client_event_id: randomUUID(), type: 'goal', team_no: 1, user_id: 1 }, mgr.token);
ok('unknown game id -> 4xx', crossG.status >= 400 && crossG.status < 500, `${crossG.status}`);

// ---------------------------------------------------------------- cleanup + report
section('Cleanup');
sql(`delete from Game_event where game_id in (select game_id from Game where match_id=${MID}); delete from Game where match_id=${MID}; delete from Match_scorekeeper where match_id=${MID}; delete from Active_in where match_id=${MID}; delete from Match_team where match_id=${MID}; delete from Match_attendance where match_id=${MID}; delete from Match_split where match_id=${MID}; delete from Match where match_id=${MID}`);
// put back the positions the demo players had before the run (the demo relies on them, e.g. the goalkeeper)
for (const [uid, p] of Object.entries(savedPositions)) sql(`update Player set preferred_positions=${p.pos ? `'${p.pos}'` : 'null'}, main_position=${p.main ? `'${p.main}'` : 'null'}, onboarding_step=${p.step}, onboarded_at=${p.at ? `'${p.at}'` : 'null'} where user_id=${uid}`);
for (const [id, ...v] of snapPlayers) sql(`update Player set ${STAT_COLS.split(',').map((c, i) => `${c}=${v[i]}`).join(',')} where user_id=${id}`);
for (const [id, ...v] of snapTeams) sql(`update Fantasy_team set ${TEAM_COLS.split(',').map((c, i) => `${c}=${v[i]}`).join(',')} where team_id=${id}`);
console.log('match and its data removed; demo stats, prices and fantasy teams restored');

section('Latency per endpoint (ms)');
for (const [ep, a] of Object.entries(lat).sort()) console.log(`${ep.padEnd(14)} n=${String(a.length).padStart(3)}  p50=${pct(a, 0.5).toFixed(0).padStart(5)}  p95=${pct(a, 0.95).toFixed(0).padStart(5)}  max=${Math.max(...a).toFixed(0).padStart(5)}`);
const failed = results.filter((r) => !r.ok);
console.log(`\nRESULT: ${results.length - failed.length} passed, ${failed.length} failed; server 5xx responses: ${server.five}`);
failed.forEach((f) => console.log(`  FAIL ${f.name} :: ${f.detail}`));
process.exit(failed.length ? 1 : 0);
