// 生活区域の悪人グループの配置を計算する(第2版。plan.json に書く)
// ルール(ClaudeDocs/生活区域の悪人配置.md)
// ・1か所3〜5人。実行役・見張り(最大1人)・巡回(最大2人)
// ・連続奇襲: 実行役は壁ぎわで壁を向いて並ぶ。見張りは路地の入口側の端で外を向く
//   巡回は列の端から外へ往復する。外へ歩いている間・先で止まっている間は背中が列を向き、列から続けて奇襲できる
//   (2人の時は同じ長さ・速さ・止まる時間で、同時に外を向く)
// ・路地裏・建物同士の間を優先(道の中心からの距離が大きい所)。道沿いは足りない時だけ
// ・スタート地点(中央の広場)から、置いたグループの近くへ順に広げる(導線。どのグループからも次が近くに複数ある)
// ・外周(マップの東端・南端)は選ばれにくくする / 地面だけ(屋上には置かない)
const fs = require("fs");
const F = require("./field.js");
const data = JSON.parse(fs.readFileSync(__dirname + "/data.json", "utf8"));
const g = F.g;
const street = new Float32Array(new Uint8Array(fs.readFileSync(__dirname + "/street.bin")).buffer);
const streetDist = (x, z) => { const ix = Math.floor((x - g.X0) / g.C), iz = Math.floor((z - g.Z0) / g.C); if (ix < 0 || iz < 0 || ix >= g.NX || iz >= g.NZ) return 0; const d = street[iz * g.NX + ix]; return isFinite(d) ? d : 0; };

const SPREAD = +(process.env.SPREAD || 0.15);
const TARGET = +(process.argv[2] || 52);
const MIN_ALLEY = +(process.argv[3] || 0);   // これより道に近いグループは使わない(m。0で制限なし)
const START = [58, -15.5];            // 生活区域への降下の着地点(Field_Solo1 の Descent_生活区域)
const WALL_OFF = 1.1, SPACING = [2.6, 4.0], RANGE = 15, MIN_BACK = 75;
const POLICE_MIN = 25;                // 生活区域の外の警察(残すもの)から
const GROUP_MIN = +(process.env.GROUP_MIN || 26), LINK = 55, MEMBER_SEP = +(process.env.MEMBER_SEP || 12);
const MIN_APART = 2.2;   // 同じグループの2人の間(m)
const PATROL_WALL_OFF = 1.3, PATROL_START = 2.5, PATROL_LEN = [2.5, 6], PATROL_SPEED = 1.5, PATROL_STOP_FAR = 2.5, PATROL_STOP_NEAR = 0.5;
let rnd = +(process.env.SEED || 20261202); const rand = () => (rnd = (rnd * 1103515245 + 12345) % 2147483648) / 2147483648;
const deg = Math.PI / 180;
const fwd = yaw => [Math.sin(yaw * deg), Math.cos(yaw * deg)];
const yawOf = (dx, dz) => Math.atan2(dx, dz) / deg;
const angDiff = (a, b) => Math.abs(((a - b) % 360 + 540) % 360 - 180);

// 残す警察 = 生活区域を通らないルート(生活区域を通るルートは作り直すので数えない)
const keepRoutes = data.routes.filter(r => !r.pts.some(p => inLife(p[0], p[1], 0)) || r.name === "PoliceSquad_M (55)");
function inLife(x, z, margin = 8) {
  const a = (Math.atan2(x, z) / deg + 360) % 360;
  if (a < 60.94 || a > 179.41) return false;
  const r = Math.hypot(x, z);
  const toEdge = Math.min(Math.sin((a - 60.94) * deg), Math.sin((179.41 - a) * deg)) * r;
  return toEdge >= margin && r > 60 && x < 300 && z > -305;
}
function policeDist(x, z) {
  let best = Infinity;
  for (const r of keepRoutes) { const p = r.pts; for (let i = 0; i < p.length; i++) { const a = p[i], b = p[(i + 1) % p.length]; const abx = b[0] - a[0], abz = b[1] - a[1], l2 = abx * abx + abz * abz; const t = l2 > 0 ? Math.max(0, Math.min(1, ((x - a[0]) * abx + (z - a[1]) * abz) / l2)) : 0; best = Math.min(best, Math.hypot(x - a[0] - abx * t, z - a[1] - abz * t)); } }
  return best;
}
// 新しい警察(police.json)から見えない所か: 見通しがあれば POLICE_SEE m 以上、建物で切れていれば POLICE_HIDDEN m 以上
const POLICE_SEE = 11, POLICE_HIDDEN = 5;
const newPolice = fs.existsSync(__dirname + "/police.json") && process.env.NO_POLICE !== "1" ? JSON.parse(fs.readFileSync(__dirname + "/police.json", "utf8")).routes : [];
function hiddenFromPolice(x, z) {
  for (const r of newPolice) { const p = r.pts; for (let i = 0; i < p.length; i++) {
    const a = p[i], b = p[(i + 1) % p.length]; const abx = b[0] - a[0], abz = b[1] - a[1], l2 = abx * abx + abz * abz;
    const t = l2 > 0 ? Math.max(0, Math.min(1, ((x - a[0]) * abx + (z - a[1]) * abz) / l2)) : 0;
    const cx = a[0] + abx * t, cz = a[1] + abz * t, d = Math.hypot(x - cx, z - cz);
    if (d < POLICE_HIDDEN) return false;
    if (d < POLICE_SEE && F.clearLine([cx, cz], [x, z], 0.1)) return false;
  } }
  return true;
}
// 通路の幅: (x, z)から yaw の向きと反対の向きへ、歩けなくなるまでの距離の合計(m。20mまで)
function widthAlong(x, z, yaw) {
  let sum = 0;
  for (const a of [0, 180]) {
    const d = fwd(yaw + a); let r = 0;
    for (; r < 20; r += 0.25) if (!F.isWalk(x + d[0] * r, z + d[1] * r)) break;
    sum += r;
  }
  return sum;
}
const NARROW = 7.5, NARROW_SIDE = 8;   // 路地・建物の間とみなす幅(実行役は正面〜背中 / 巡回・見張りは左右)
// 外周: 東端(x=300)・南端(z=-305)から40m以内ほど大きい
const perimeter = (x, z) => Math.max(0, 40 - Math.min(300 - x, z + 305)) / 40;

// 壁ぎわの立ち位置(壁から off m。壁を向く)。背中側は狭くてよい(路地)
function wallSpot(x, z, off = WALL_OFF) {
  for (let k = 0; k < 6; k++) {
    if (!F.isWalk(x, z)) return null;
    const yaw = F.wallYaw(x, z); if (yaw === null) return null;
    const d = F.wallDist(x, z), f = fwd(yaw);
    x += f[0] * (d - off); z += f[1] * (d - off);
  }
  if (!F.isWalk(x, z)) return null;
  const d = F.wallDist(x, z); if (d < off - 0.35 || d > off + 0.45) return null;
  const yaw = F.wallYaw(x, z); if (yaw === null) return null;
  if (!F.frontIsBuilding(x, z, yaw)) return null;
  const f = fwd(yaw);
  // 背後1.2mに立てる(奇襲の立ち位置)
  if (!F.isWalk(x - f[0] * 1.2, z - f[1] * 1.2) || F.wallDist(x - f[0] * 1.2, z - f[1] * 1.2) < 0.45) return null;
  return { x, z, yaw };
}
// 奇襲がつながるか: 前の悪人の背後(1.2m後ろ)に立った位置から、次の悪人の背中側(正面から MIN_BACK 度以上)が見える
function canChain(prev, next) {
  const pf = fwd(prev.yaw), px = prev.x - pf[0] * 1.2, pz = prev.z - pf[1] * 1.2;
  const dx = px - next.x, dz = pz - next.z, dist = Math.hypot(dx, dz);
  if (dist > RANGE || dist < 1.2) return false;
  if (angDiff(yawOf(dx, dz), next.yaw) < MIN_BACK) return false;
  return F.clearLine([px, pz], [next.x, next.z], 0.4);
}
// 最初の1人に、背後か横から近づけるか
function approachable(m) {
  const f = fwd(m.yaw);
  for (const a of [180, 120, 240]) {
    const d = fwd(m.yaw + a);
    if (F.clearLine([m.x + d[0] * 6, m.z + d[1] * 6], [m.x - f[0] * 0.2 + d[0] * 1.2, m.z - f[1] * 0.2 + d[1] * 1.2], 0.45)) return true;
  }
  return false;
}

// 巡回: 列の端 end から外(out)へ往復する。S(列の端からPATROL_START m) → F(さらに len m)
function buildPatrol(end, out) {
  const s0 = [end.x + out[0] * PATROL_START, end.z + out[1] * PATROL_START];
  const S = wallSpot(s0[0], s0[1], PATROL_WALL_OFF);
  if (!S) return null;
  for (let len = PATROL_LEN[1]; len >= PATROL_LEN[0]; len -= 0.5) {
    const Fp = wallSpot(S.x + out[0] * len, S.z + out[1] * len, PATROL_WALL_OFF);
    if (!Fp) continue;
    if (!F.clearLine([S.x, S.z], [Fp.x, Fp.z], 0.45)) continue;
    const outYaw = yawOf(Fp.x - S.x, Fp.z - S.z);
    if (angDiff(outYaw, yawOf(out[0], out[1])) > 25) continue;
    // 外へ歩いている間(始め・途中・先)の位置。どれも背中が列を向く
    const samples = [0, 0.5, 1].map(t => ({ x: S.x + (Fp.x - S.x) * t, z: S.z + (Fp.z - S.z) * t, yaw: outYaw }));
    return { S: [S.x, S.z], F: [Fp.x, Fp.z], yaw: outYaw, len: Math.hypot(Fp.x - S.x, Fp.z - S.z), samples };
  }
  return null;
}

function buildGroup(seed, plan) {
  const { exec, guard, patrol } = plan;
  const row = [{ ...seed, t: "exec" }];
  for (const dir of [1, -1]) {
    let cur = row[dir === 1 ? row.length - 1 : 0];
    while (row.length < exec) {
      const f = fwd(cur.yaw), tan = [f[1] * dir, -f[0] * dir];
      const step = SPACING[0] + rand() * (SPACING[1] - SPACING[0]);
      const s = wallSpot(cur.x + tan[0] * step, cur.z + tan[1] * step);
      if (!s || angDiff(s.yaw, cur.yaw) > 35) break;
      if (row.some(m => Math.hypot(m.x - s.x, m.z - s.z) < 2.6)) break;
      if (!F.clearLine([cur.x, cur.z], [s.x, s.z], 0.4)) break;
      const n = { ...s, t: "exec" };
      if (dir === 1) row.push(n); else row.unshift(n);
      cur = n;
    }
  }
  if (row.length < exec) return null;
  // 列の向き(端から外へ)
  const outOf = (endIdx) => {
    const e = row[endIdx], f = fwd(e.yaw);
    if (row.length > 1) { const o = row[endIdx === 0 ? 1 : row.length - 2]; const v = [e.x - o.x, e.z - o.z], L = Math.hypot(...v); return [v[0] / L, v[1] / L]; }
    return endIdx === 0 ? [-f[1], f[0]] : [f[1], -f[0]];
  };
  // 入口側の端 = 道に近い方(見張りはそちら)
  const entrance = row.length === 1 ? (streetDist(...offsetBy(row[0], outOf(0), 4)) <= streetDist(...offsetBy(row[0], outOf(row.length - 1), 4)) ? 0 : row.length - 1)
    : (streetDist(row[0].x, row[0].z) <= streetDist(row[row.length - 1].x, row[row.length - 1].z) ? 0 : row.length - 1);
  const deep = entrance === 0 ? row.length - 1 : 0;
  // 端から外への向き。実行役が1人の時は、道に近い向きを入口側、その反対を奥側にする(同じ向きにすると重なる)
  let outE = outOf(entrance), outD = outOf(deep);
  if (row.length === 1) { const back = [-outE[0], -outE[1]]; if (streetDist(...offsetBy(row[0], back, 4)) < streetDist(...offsetBy(row[0], outE, 4))) outE = back; outD = [-outE[0], -outE[1]]; }
  let head = null, tail = null;   // 列の前(入口側)・後ろ(奥側)に付く人
  const patrols = [];
  // 巡回: 2人なら両端、1人なら奥側(見張りがいれば奥、いなければ奥)
  const patrolEnds = patrol === 2 ? ["E", "D"] : patrol === 1 ? ["D"] : [];
  for (const side of patrolEnds) {
    const p = buildPatrol(row[side === "E" ? entrance : deep], side === "E" ? outE : outD);
    if (!p) return null;
    const m = { x: p.S[0], z: p.S[1], yaw: p.yaw, t: "patrol", route: [p.S, p.F], len: p.len, samples: p.samples };
    patrols.push(m);
    if (side === "E") head = m; else tail = m;
  }
  if (patrol === 2 && patrols.length === 2) {
    // 2人はタイミングをそろえる(同じ長さ)
    const len = Math.min(patrols[0].len, patrols[1].len);
    for (const p of patrols) { const d = [(p.route[1][0] - p.route[0][0]) / p.len, (p.route[1][1] - p.route[0][1]) / p.len]; p.route[1] = [p.route[0][0] + d[0] * len, p.route[0][1] + d[1] * len]; p.len = len; p.samples = [0, 0.5, 1].map(t => ({ x: p.route[0][0] + d[0] * len * t, z: p.route[0][1] + d[1] * len * t, yaw: p.yaw })); }
  }
  if (guard) {
    if (head) return null;
    const e = row[entrance], o = outE, f = fwd(e.yaw);
    const gx = e.x + o[0] * 3.6 - f[0] * 0.8, gz = e.z + o[1] * 3.6 - f[1] * 0.8;
    if (!F.isWalk(gx, gz) || F.wallDist(gx, gz) < 0.8 || !F.clearLine([e.x, e.z], [gx, gz], 0.4)) return null;
    head = { x: gx, z: gz, yaw: yawOf(o[0], o[1]), t: "guard" };
  }
  // 奇襲の順番: 前(入口側の見張り・巡回) → 列(入口側から奥へ) → 後ろ(奥の巡回)
  const ordered = entrance === 0 ? row : [...row].reverse();
  // 巡回は外へ歩いている間の位置ごとに確かめる
  const variants = [];
  const sampleCount = 3;
  for (let s = 0; s < sampleCount; s++) {
    const pos = m => m && m.t === "patrol" ? { ...m, x: m.samples[s].x, z: m.samples[s].z } : m;
    variants.push([pos(head), ...ordered, pos(tail)].filter(Boolean));
  }
  let fwdOk = true, revOk = true;
  for (const seq of variants) {
    for (let i = 0; i < seq.length; i++) for (let j = 0; j < i; j++) if (Math.hypot(seq[i].x - seq[j].x, seq[i].z - seq[j].z) < MIN_APART) return null;   // 重ならない
    if (!seq.every((m, i) => i === 0 || canChain(seq[i - 1], m))) fwdOk = false;
    const rev = [...seq].reverse();
    if (!rev.every((m, i) => i === 0 || canChain(rev[i - 1], m))) revOk = false;
  }
  if (!fwdOk && !revOk) return null;
  const seq0 = variants[0];
  if (!((fwdOk && approachable(seq0[0])) || (revOk && approachable(seq0[seq0.length - 1])))) return null;
  const members = [head, ...ordered, tail].filter(Boolean);
  // 場所の条件
  const pts = [];
  for (const m of members) { pts.push([m.x, m.z]); if (m.route) pts.push(m.route[1]); }
  for (const p of pts) { if (!inLife(p[0], p[1]) || policeDist(p[0], p[1]) < POLICE_MIN || !hiddenFromPolice(p[0], p[1]) || F.nearCrack(p[0], p[1], 0.8)) return null; }
  const cx = members.reduce((a, m) => a + m.x, 0) / members.length, cz = members.reduce((a, m) => a + m.z, 0) / members.length;
  const alley = Math.min(...pts.map(p => streetDist(p[0], p[1])));
  // 路地・建物の間か: 実行役は正面〜背中の幅、巡回(道全体)・見張りは左右の幅が狭い
  for (const m of members) {
    if (m.t === "exec") { if (widthAlong(m.x, m.z, m.yaw) > NARROW) return null; continue; }
    const at = m.route ? [m.route[0], m.route[1], [(m.route[0][0] + m.route[1][0]) / 2, (m.route[0][1] + m.route[1][1]) / 2]] : [[m.x, m.z]];
    for (const q of at) if (widthAlong(q[0], q[1], m.yaw + 90) > NARROW_SIDE) return null;
  }
  return { c: [cx, cz], m: members, both: fwdOk && revOk, alley, peri: perimeter(cx, cz), patrol: patrols.length };
}
function offsetBy(m, d, L) { return [m.x + d[0] * L, m.z + d[1] * L]; }

const chosen = [];
// ---- 候補 ----
const cands = [];
const SEED_STEP = +(process.env.SEED_STEP || 1.5);
for (let x = 60; x <= 300; x += SEED_STEP) for (let z = -305; z <= 170; z += SEED_STEP) {
  const jx = x + (rand() - 0.5), jz = z + (rand() - 0.5);
  if (!inLife(jx, jz)) continue;
  const s = wallSpot(jx, jz); if (!s) continue;
  // 人数と役割: 巡回0・1・2人のそれぞれで、作れる組み合わせを1つずつ候補にする(3〜5人。実行役は1人以上)
  const r = rand(), total = r < 0.3 ? 3 : r < 0.65 ? 4 : 5;
  for (const patrol of [0, 1, 2]) {
    const guardFirst = rand() < 0.5 ? [1, 0] : [0, 1];
    for (const guard of patrol === 2 ? [0] : guardFirst) {
      let made = null;
      for (const t of [total, total - 1, total + 1].filter(v => v >= 3 && v <= 5)) {
        const exec = t - patrol - guard; if (exec < 1) continue;
        made = buildGroup(s, { exec, guard, patrol }); if (made) break;
      }
      if (made) { cands.push(made); break; }
    }
  }
}
for (let i = cands.length - 1; i >= 0; i--) if (cands[i].alley < MIN_ALLEY) cands.splice(i, 1);
if (process.env.DEBUG) { const b = {}; for (const c of cands) { const k = Math.round(c.c[1] / 30) * 30; b[k] = (b[k] || 0) + 1; } console.log("候補(z帯ごと)", JSON.stringify(b)); }
for (const c of cands) {
  c.exec = c.m.filter(m => m.t === "exec").length;
  c.guard = c.m.some(m => m.t === "guard");
  c.score = Math.min(c.alley, 10) * 0.6 + (c.both ? 1.5 : 0) + (c.exec >= 2 ? 1 : 0) + c.m.length * 0.9 + (c.guard ? 0.8 : 0) - c.peri * 5;
}
// 役割の割合(選びながら合わせる): 巡回ありのグループ 65% / 巡回2人のグループ 30% / 見張りありのグループ 40%
const want = { patrolAny: 0.8, patrol2: 0.3, guard: 0.4 };
function mixBonus(c) {
  const n = chosen.length + 1;
  const share = (k, f) => (chosen.filter(f).length + (k ? 1 : 0)) / n;
  let b = 0;
  b -= Math.abs(share(c.patrol > 0, o => o.patrol > 0) - want.patrolAny) * 10;
  b -= Math.abs(share(c.patrol === 2, o => o.patrol === 2) - want.patrol2) * 10;
  b -= Math.abs(share(c.guard, o => o.guard) - want.guard) * 8;
  return b;
}

// ---- スタートから広げて選ぶ ----
const dist2 = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
const conflicts = c => chosen.some(o => dist2(o.c, c.c) < GROUP_MIN || o.m.some(a => c.m.some(b => Math.hypot(a.x - b.x, a.z - b.z) < MEMBER_SEP)));
let link = LINK;
while (chosen.length < TARGET) {
  let best = null;
  for (const c of cands) {
    if (chosen.includes(c) || conflicts(c)) continue;
    let near;
    if (chosen.length === 0) near = dist2(c.c, START) <= 130 ? 1 : 0;
    else near = chosen.filter(o => dist2(o.c, c.c) <= link).length;
    if (!near) continue;
    // つながりが多い所(分かれ道)と、スタートに近い所を少し優先
    // 置いたグループから離れている所ほど優先(区域全体に散らす。つながる距離の中で)
    const apart = chosen.length ? Math.min(...chosen.map(o => dist2(o.c, c.c))) : 0;
    const s = c.score + mixBonus(c) + Math.min(near, 3) * 0.5 - dist2(c.c, START) / 400 + apart * SPREAD;
    if (!best || s > best.s) best = { c, s };
  }
  if (!best) {
    if (link < 75) { link += 10; continue; }
    if (link < 1000) { link = 1000; continue; }   // つながる候補が無ければ、一番近い所から続ける(つながりの数が0になるだけ)
    break;
  }
  chosen.push(best.c);
}
const nb = c => chosen.filter(o => o !== c && dist2(o.c, c.c) <= LINK).length;
const groups = chosen.map((c, i) => ({
  name: "G" + (i + 1), c: c.c.map(v => +v.toFixed(2)), both: c.both, alley: +c.alley.toFixed(1), peri: +c.peri.toFixed(2), nb: nb(c),
  m: c.m.map(m => ({ x: +m.x.toFixed(2), z: +m.z.toFixed(2), y: +F.height(m.x, m.z).toFixed(3), yaw: +m.yaw.toFixed(1), t: m.t,
    ...(m.route ? { route: m.route.map(p => [+p[0].toFixed(2), +p[1].toFixed(2), +F.height(p[0], p[1]).toFixed(3)]), speed: PATROL_SPEED, stopFar: PATROL_STOP_FAR, stopNear: PATROL_STOP_NEAR } : {}) })),
}));
fs.writeFileSync(__dirname + "/plan.json", JSON.stringify({ start: START, groups }, null, 1));
const roles = { exec: 0, guard: 0, patrol: 0 }; for (const gr of groups) for (const m of gr.m) roles[m.t]++;
console.log("グループ: 巡回あり", groups.filter(x => x.m.some(m => m.t === "patrol")).length, "/ 巡回2人", groups.filter(x => x.m.filter(m => m.t === "patrol").length === 2).length, "/ 見張りあり", groups.filter(x => x.m.some(m => m.t === "guard")).length, "/ 人数", JSON.stringify(groups.reduce((a, x) => (a[x.m.length] = (a[x.m.length] || 0) + 1, a), {})));
console.log("候補", cands.length, "選んだ", groups.length, "役割", roles, "巡回あり", groups.filter(x => x.m.some(m => m.t === "patrol")).length, "グループ");
console.log("路地(道の中心から6m以上):", groups.filter(x => x.alley >= 6).length, "/ 3m以上:", groups.filter(x => x.alley >= 3).length, "/ 外周(東端・南端から40m以内):", groups.filter(x => x.peri > 0).length);
console.log("近傍(55m以内)の数:", groups.map(x => x.nb).join(" "), " 両方向:", groups.filter(x => x.both).length);
