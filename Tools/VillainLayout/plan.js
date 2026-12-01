// 生活区域の悪人グループの配置を計算する(plan.json に書く)
// ・悪人は壁ぎわ(壁から WALL_OFF m)で壁を向く。同じ壁に沿って SPACING m おきに並ぶ
// ・見張りは列の端で、列と反対(外)を向く
// ・連続奇襲: 1人目の背後に立った位置から、次の悪人の背中側(正面から MIN_BACK 度以上)が見え、RANGE m 以内
// ・警察の巡回路から POLICE_MIN m 以上 / グループの中心どうしは GROUP_MIN m 以上
const fs = require("fs");
const F = require("./field.js");
const data = JSON.parse(fs.readFileSync(__dirname + "/data.json", "utf8"));

const WALL_OFF = 1.1, SPACING = [3.5, 5.0], RANGE = 15, MIN_BACK = 75, POLICE_MIN = 25, GROUP_MIN = 30, TARGET = +(process.argv[2] || 52);
const SEED = 12345;
let rnd = SEED; const rand = () => (rnd = (rnd * 1103515245 + 12345) % 2147483648) / 2147483648;

const deg = Math.PI / 180;
const fwd = yaw => [Math.sin(yaw * deg), Math.cos(yaw * deg)];
const angDiff = (a, b) => { let d = ((a - b) % 360 + 540) % 360 - 180; return Math.abs(d); };
// 生活区域の扇形(中心は原点。60.94〜179.41度)の内側か(境目から margin m 以上)
function inLife(x, z, margin = 8) {
  const a = (Math.atan2(x, z) / deg + 360) % 360;
  if (a < 60.94 || a > 179.41) return false;
  const r = Math.hypot(x, z);
  const toEdge = Math.min(Math.sin((a - 60.94) * deg), Math.sin((179.41 - a) * deg)) * r;
  return toEdge >= margin && r > 70 && x < 300 && z > -305;
}
function policeDist(x, z) {
  let best = Infinity;
  for (const r of data.routes) {
    const pts = r.pts;
    for (let i = 0; i < pts.length; i++) {
      const a = pts[i], b = pts[(i + 1) % pts.length];
      const abx = b[0] - a[0], abz = b[1] - a[1], l2 = abx * abx + abz * abz;
      const t = l2 > 0 ? Math.max(0, Math.min(1, ((x - a[0]) * abx + (z - a[1]) * abz) / l2)) : 0;
      best = Math.min(best, Math.hypot(x - a[0] - abx * t, z - a[1] - abz * t));
    }
  }
  return best;
}
// 壁ぎわの立ち位置か(壁から WALL_OFF m 前後)。壁を向く向きを返す
function wallSpot(x, z) {
  if (!F.isWalk(x, z)) return null;
  const d = F.wallDist(x, z);
  if (d < 0.8 || d > 1.6) return null;
  const yaw = F.wallYaw(x, z);
  if (yaw === null) return null;
  // 壁へ向かって WALL_OFF+1 m 先は歩けない(本当に壁がある)、背中側 4m は開けている
  const f = fwd(yaw);
  if (F.isWalk(x + f[0] * (d + 0.6), z + f[1] * (d + 0.6))) return null;
  if (!F.frontIsBuilding(x, z, yaw)) return null;
  if (!F.isWalk(x - f[0] * 4, z - f[1] * 4) || F.wallDist(x - f[0] * 3, z - f[1] * 3) < 1.2) return null;
  return { x, z, yaw };
}
// 壁から決まった距離に寄せる
function snapToWall(x, z) {
  for (let k = 0; k < 6; k++) {
    const yaw = F.wallYaw(x, z); if (yaw === null) return null;
    const d = F.wallDist(x, z), f = fwd(yaw);
    x += f[0] * (d - WALL_OFF); z += f[1] * (d - WALL_OFF);
  }
  return wallSpot(x, z);
}
// 奇襲できるか: 前の悪人の背後(1.2m後ろ)に立った位置から、次の悪人の背中側が見えるか
function canChain(prev, next) {
  const pf = fwd(prev.yaw);
  const px = prev.x - pf[0] * 1.2, pz = prev.z - pf[1] * 1.2;
  const dx = px - next.x, dz = pz - next.z, dist = Math.hypot(dx, dz);
  if (dist > RANGE || dist < 1.5) return false;
  const toPlayer = Math.atan2(dx, dz) / deg;
  if (angDiff(toPlayer, next.yaw) < MIN_BACK) return false;
  return F.clearLine([px, pz], [next.x, next.z]);
}
// 開けた所から最初の1人に近づけるか(背後8m・横から)
function approachable(m) {
  const f = fwd(m.yaw);
  return F.clearLine([m.x - f[0] * 8, m.z - f[1] * 8], [m.x - f[0] * 1.2, m.z - f[1] * 1.2], 0.6);
}
// 囲まれ具合(路地らしさ): 16方向のうち12m以内に壁がある方向の数
function enclosure(x, z) {
  let n = 0;
  for (let k = 0; k < 16; k++) { const a = k * 22.5 * deg; for (let r = 1; r <= 12; r += 0.5) { if (!F.isWalk(x + Math.sin(a) * r, z + Math.cos(a) * r)) { n++; break; } } }
  return n;
}

// 1グループ分を作る(種の位置から壁に沿って並べる)
function buildGroup(seed, size, withGuard) {
  const execCount = withGuard ? size - 1 : size;
  const members = [{ ...seed, t: "exec" }];
  // 壁に沿って両側へ伸ばす(片側ずつ試す)
  for (const dir of [1, -1]) {
    let cur = members[dir === 1 ? members.length - 1 : 0];
    while (members.length < execCount) {
      const f = fwd(cur.yaw), tan = [f[1] * dir, -f[0] * dir];
      const step = SPACING[0] + rand() * (SPACING[1] - SPACING[0]);
      const s = snapToWall(cur.x + tan[0] * step, cur.z + tan[1] * step);
      if (!s || angDiff(s.yaw, cur.yaw) > 35) break;
      if (members.some(m => Math.hypot(m.x - s.x, m.z - s.z) < 2.8)) break;
      if (!F.clearLine([cur.x, cur.z], [s.x, s.z], 0.4)) break;
      const n = { ...s, t: "exec" };
      if (dir === 1) members.push(n); else members.unshift(n);
      cur = n;
    }
  }
  if (members.length < execCount) return null;
  if (withGuard) {
    // 列の端の先に、列と反対を向いて立つ(壁から少し離れる)
    const endIdx = rand() < 0.5 ? 0 : members.length - 1, end = members[endIdx];
    const other = members[endIdx === 0 ? 1 : members.length - 2];
    const out = [end.x - other.x, end.z - other.z], L = Math.hypot(...out); out[0] /= L; out[1] /= L;
    const f = fwd(end.yaw);
    const gx = end.x + out[0] * 3.8 - f[0] * 0.8, gz = end.z + out[1] * 3.8 - f[1] * 0.8;
    if (!F.isWalk(gx, gz) || F.wallDist(gx, gz) < 0.9) return null;
    const gyaw = Math.atan2(out[0], out[1]) / deg;
    const guard = { x: gx, z: gz, yaw: gyaw, t: "guard" };
    if (!F.clearLine([end.x, end.z], [gx, gz], 0.4)) return null;
    if (endIdx === 0) members.unshift(guard); else members.push(guard);
  }
  // 順番どおり(どちらの端からでも)連続で奇襲できるか
  const fwdOk = members.every((m, i) => i === 0 || canChain(members[i - 1], m));
  const rev = [...members].reverse();
  const revOk = rev.every((m, i) => i === 0 || canChain(rev[i - 1], m));
  if (!fwdOk && !revOk) return null;
  const startOk = (fwdOk && approachable(members[0])) || (revOk && approachable(rev[0]));
  if (!startOk) return null;
  // 警察・エリア
  for (const m of members) { if (!inLife(m.x, m.z) || policeDist(m.x, m.z) < POLICE_MIN) return null; }
  const cx = members.reduce((a, m) => a + m.x, 0) / members.length, cz = members.reduce((a, m) => a + m.z, 0) / members.length;
  return { c: [cx, cz], m: members, both: fwdOk && revOk, encl: enclosure(cx, cz), police: Math.min(...members.map(m => policeDist(m.x, m.z))) };
}

// ---- 候補を作る ----
const cands = [];
for (let x = 60; x <= 320; x += 2) for (let z = -320; z <= 180; z += 2) {
  const jx = x + (rand() - 0.5) * 1.5, jz = z + (rand() - 0.5) * 1.5;
  if (!inLife(jx, jz)) continue;
  const s = snapToWall(jx, jz);
  if (!s) continue;
  const r = rand(), size = r < 0.3 ? 3 : r < 0.7 ? 4 : 5;
  const withGuard = rand() < 0.55;
  const grp = buildGroup(s, size, withGuard) || buildGroup(s, size, !withGuard) || (size > 3 ? buildGroup(s, size - 1, false) : null);
  if (grp) cands.push(grp);
}
// 路地らしい所・両方向から奇襲できる所・警察から遠い所を優先
for (const c of cands) c.score = c.encl * 1.0 + (c.both ? 3 : 0) + Math.min(c.police, 60) / 20 + c.m.length * 0.3;
cands.sort((a, b) => b.score - a.score);
// ---- 選ぶ(中心どうし GROUP_MIN m 以上) ----
const chosen = [];
for (const c of cands) {
  if (chosen.length >= TARGET) break;
  if (chosen.some(o => Math.hypot(o.c[0] - c.c[0], o.c[1] - c.c[1]) < GROUP_MIN)) continue;
  if (chosen.some(o => o.m.some(a => c.m.some(b => Math.hypot(a.x - b.x, a.z - b.z) < 12)))) continue;
  chosen.push(c);
}
for (let pass = 0; pass < 6; pass++) {
  const near = c => chosen.filter(o => o !== c && Math.hypot(o.c[0] - c.c[0], o.c[1] - c.c[1]) <= 55).length;
  const lonely = chosen.filter(c => near(c) < 2);
  if (!lonely.length) break;
  for (const c of lonely) { chosen.splice(chosen.indexOf(c), 1); c.banned = true; }
  for (const c of cands) {
    if (chosen.length >= TARGET) break;
    if (c.banned || chosen.includes(c)) continue;
    if (chosen.some(o => Math.hypot(o.c[0] - c.c[0], o.c[1] - c.c[1]) < GROUP_MIN)) continue;
    if (chosen.some(o => o.m.some(a => c.m.some(b => Math.hypot(a.x - b.x, a.z - b.z) < 12)))) continue;
    if (chosen.filter(o => Math.hypot(o.c[0] - c.c[0], o.c[1] - c.c[1]) <= 55).length < 2) continue;
    chosen.push(c);
  }
}
// 近い順につなぐ(表示用): 近傍の数
const nb = c => chosen.filter(o => o !== c && Math.hypot(o.c[0] - c.c[0], o.c[1] - c.c[1]) <= 55).length;
const groups = chosen.map((c, i) => ({ name: "G" + (i + 1), c: c.c.map(v => +v.toFixed(2)), both: c.both, encl: c.encl, police: +c.police.toFixed(1), nb: nb(c),
  m: c.m.map(m => ({ x: +m.x.toFixed(2), z: +m.z.toFixed(2), y: +F.height(m.x, m.z).toFixed(3), yaw: +m.yaw.toFixed(1), t: m.t })) }));
fs.writeFileSync(__dirname + "/plan.json", JSON.stringify({ groups }, null, 1));
const sizes = {}; for (const g of groups) { const k = g.m.length + (g.m.some(m => m.t === "guard") ? "(見張り有)" : ""); sizes[k] = (sizes[k] || 0) + 1; }
console.log("候補", cands.length, "選んだ", groups.length, sizes);
console.log("近傍(55m以内)の数:", groups.map(g => g.nb).join(" "));
console.log("警察まで最小:", Math.min(...groups.map(g => g.police)).toFixed(1), "m / 両方向OK:", groups.filter(g => g.both).length);
