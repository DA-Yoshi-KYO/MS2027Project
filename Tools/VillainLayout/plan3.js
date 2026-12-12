// プランナーが決めた「悪人のスペース」(spaces.json)に、悪人を配置する(plan.json に書く)
// ・1か所3〜5人(広さで決める)。実行役・見張り(最大1人)・巡回(最大2人)
// ・連続奇襲: 路地の入口から近づき、全員を続けて奇襲できる順番があること
//   奇襲のたびに、飛び込んだ側の手前 STRIKE m に立つ(CS_PlayerAmbush._strikeDistance)。そこから次の悪人が見えて、正面から MIN_BACK 度以上なら続けられる
//   巡回は、外へ歩いている間のどの位置(始め・途中・先)にいてもつながること
// ・位置と大きさが変わっていないスペースは、前の plan.json の配置をそのまま使う(--all を付けると全部計算し直す)
// 使い方: node plan3.js [試す回数] [--all]   (先に meshgrid.js・map_export.js)
//         SPACES=spaces_energy.json PLAN=plan_energy.json node plan3.js ...   で、別の区域のスペース・配置のファイルを使う
const fs = require("fs");
const F = require("./field.js");
const SPACES = process.env.SPACES || "spaces.json", PLAN = process.env.PLAN || "plan.json";
const { spaces } = JSON.parse(fs.readFileSync(__dirname + "/" + SPACES, "utf8"));
const data = JSON.parse(fs.readFileSync(__dirname + "/data.json", "utf8"));
const TRIALS = +(process.argv[2] || 2500), STRIKE = 1.2, RANGE = 15, MIN_BACK = 68, WALL_FACE = 1.3;
const PATROL = { min: 2.5, max: 6, speed: 1.5, stopFar: 2.5, stopNear: 0.5 };
// 立つ所の、歩ける範囲の縁からの最低の距離(m)。navgrid.js(NavMeshの格子)で計算する時は、壁に体がめり込んで見えないよう MIN_WALL=0.4 などにする
const MIN_WALL = +(process.env.MIN_WALL || 0);
let rnd = 20261204; const rand = () => { rnd = (Math.imul(rnd ^ (rnd >>> 15), 2246822519) + 0x9e3779b9) >>> 0; return ((rnd ^ (rnd >>> 13)) >>> 0) / 4294967296; };
const pick = a => a[Math.floor(rand() * a.length)], deg = Math.PI / 180;
const yawOf = (dx, dz) => Math.atan2(dx, dz) / deg, fwd = y => [Math.sin(y * deg), Math.cos(y * deg)], D = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
const angDiff = (a, b) => Math.abs(((a - b) % 360 + 540) % 360 - 180);
const clear = (a, b) => { const n = Math.ceil(D(a, b) / 0.2); for (let k = 1; k < n; k++) if (!F.isWalk(a[0] + (b[0] - a[0]) * k / n, a[1] + (b[1] - a[1]) * k / n)) return false; return true; };
// 警察の巡回路から10m以内で、見通しがあるか
function seen(x, z) {
  for (const r of data.routes) for (let i = 0; i < r.pts.length; i++) {
    const a = r.pts[i], b = r.pts[(i + 1) % r.pts.length], ux = b[0] - a[0], uz = b[1] - a[1], t = Math.max(0, Math.min(1, ((x - a[0]) * ux + (z - a[1]) * uz) / (ux * ux + uz * uz || 1)));
    const q = [a[0] + ux * t, a[1] + uz * t]; if (D(q, [x, z]) < 10 && clear(q, [x, z])) return true;
  }
  return false;
}
// スペースの中心から、歩いて何mか(0.5mの格子)。入口 = 歩いて10m前後の所(つながっている方向ごとに1つ)
function explore(cx, cz, w, d) {
  const key = (i, j) => i * 1000 + j, dist = new Map(), from = new Map(), P = (i, j) => [cx + i * 0.5, cz + j * 0.5];
  let q = []; for (let i = -Math.ceil(w); i <= Math.ceil(w); i++) for (let j = -Math.ceil(d); j <= Math.ceil(d); j++) { const p = P(i, j); if (Math.abs(p[0] - cx) <= w / 2 && Math.abs(p[1] - cz) <= d / 2 && F.isWalk(...p)) { dist.set(key(i, j), 0); q.push([i, j]); } }
  for (let h = 0; h < q.length; h++) { const [i, j] = q[h], dd = dist.get(key(i, j)); if (dd >= 11) continue; for (const [a, b] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) { const k = key(i + a, j + b); if (dist.has(k) || !F.isWalk(...P(i + a, j + b))) continue; dist.set(k, dd + 0.5); from.set(k, [i, j]); q.push([i + a, j + b]); } }
  const pool = q.map(([i, j]) => ({ p: P(i, j), d: dist.get(key(i, j)) }));
  const edge = q.filter(([i, j]) => { const v = dist.get(key(i, j)); return v >= 9.5 && v <= 10; }), entries = [];
  for (const e of edge) {
    if (entries.some(o => D(o.at, P(...e)) < 6)) continue;
    const path = []; for (let c = e; c; c = from.get(key(...c))) path.push(P(...c));
    entries.push({ at: P(...e), path: path.filter((_, k) => k % 4 === 0) });
  }
  return { pool, entries };
}
// 入口 e から近づいて、全員を続けて奇襲できるか
function chainFrom(e, ms) {
  const go = (P, left) => {
    if (!left) return true;
    for (let i = 0; i < ms.length; i++) if (left & (1 << i)) {
      const m = ms[i], v = [m.x, m.z], d = D(P, v);
      if (d > RANGE || d < 0.6 || angDiff(yawOf(P[0] - m.x, P[1] - m.z), m.yaw) < MIN_BACK || !clear(P, v)) continue;
      const k = Math.min(1, STRIKE / d);
      if (go([m.x + (P[0] - m.x) * k, m.z + (P[1] - m.z) * k], left & ~(1 << i))) return true;
    }
    return false;
  };
  // 入口から歩いて近づく途中のどこかから始める(悪人の2m手前まで)
  return e.path.some(P => ms.every(m => D(P, [m.x, m.z]) > 2) && go(P, (1 << ms.length) - 1));
}

// 役割の割合をならす: か所ごとに[巡回, 見張り]を置きたいか(1 / -1)。巡回は約2/3、見張りは約1/3
const want = [[1, -1], [1, 1], [-1, -1], [1, -1], [1, -1], [-1, 1]];
const groups = [], failed = [], made = [];
const before = process.argv.includes("--all") || !fs.existsSync(__dirname + "/" + PLAN) ? [] : JSON.parse(fs.readFileSync(__dirname + "/" + PLAN, "utf8")).groups.filter(g => g.space);
for (const [no, w, d, area, cx, cz] of spaces) {
  const same = before.find(g => g.c[0] === cx && g.c[1] === cz && g.space[0] === w && g.space[1] === d);
  if (same) { groups.push({ ...same, name: "G" + no }); continue; }
  made.push(no);
  const { pool, entries } = explore(cx, cz, w, d);
  const ok = pool.filter(q => !F.nearCrack(q.p[0], q.p[1], 0.5) && F.wallDist(q.p[0], q.p[1]) >= MIN_WALL);
  const inside = ok.filter(q => q.d === 0), near = ok.filter(q => q.d <= 3);
  const size = area < 22 ? [3] : area < 45 ? [3, 4, 4] : [4, 5, 5];
  let best = null;
  for (let t = 0; t < TRIALS && near.length; t++) {   // スペースの近くに歩ける所が無ければ置けない
    const total = pick(size), patrols = pick([0, 0, 1, 1, 1, 2]), guard = rand() < 0.4 ? 1 : 0;
    if (total - patrols - guard < (total >= 4 ? 2 : 1)) continue;   // 4人以上なら実行役は2人以上
    const gap = t < TRIALS * 0.7 ? 2.2 : 1.7, ms = [];
    // 立つ所: できるだけスペースの中。入りきらなければ3m以内の路地
    const put = list => { for (let k = 0; k < 12; k++) { const p = pick(list && list.length ? list : near).p; if (ms.every(m => D(p, [m.x, m.z]) >= gap)) return p; } return null; };
    let bad = false;
    for (let i = 0; i < total && !bad; i++) {
      const type = i < total - patrols - guard ? "exec" : i < total - patrols ? "guard" : "patrol";
      const p = put(inside) || put(near); if (!p) { bad = true; break; }
      const m = { x: p[0], z: p[1], t: type };
      if (type === "exec") { const wy = F.wallYaw(m.x, m.z); m.wall = F.wallDist(m.x, m.z) <= WALL_FACE && wy !== null; m.yaw = m.wall ? wy : Math.floor(rand() * 8) * 45; }
      else if (type === "guard") { const e = entries.length ? pick(entries) : null; m.yaw = e ? yawOf(e.at[0] - m.x, e.at[1] - m.z) : Math.floor(rand() * 8) * 45; }
      else {
        const L = PATROL.min + rand() * (PATROL.max - PATROL.min), far = ok.filter(q => Math.abs(D(q.p, p) - L) < 0.4 && q.d <= 9); if (!far.length) { bad = true; break; }
        const f = pick(far).p; if (!clear(p, f)) { bad = true; break; }
        m.route = [p, f]; m.yaw = yawOf(f[0] - p[0], f[1] - p[1]);
      }
      ms.push(m);
    }
    if (bad) continue;
    // 2人の巡回は同じ長さにそろえる(同時に外を向く)
    const ps = ms.filter(m => m.route); if (ps.length === 2) { const L = Math.min(...ps.map(m => D(...m.route))); for (const m of ps) { const k = L / D(...m.route); m.route[1] = [m.x + (m.route[1][0] - m.x) * k, m.z + (m.route[1][1] - m.z) * k]; } }
    let ways = entries.length, apart = 9;
    for (const s of ps.length ? [0, 0.5, 1] : [0]) {
      const at = ms.map(m => m.route ? { ...m, x: m.x + (m.route[1][0] - m.x) * s, z: m.z + (m.route[1][1] - m.z) * s } : m);
      for (let i = 0; i < at.length; i++) for (let j = 0; j < i; j++) apart = Math.min(apart, Math.hypot(at[i].x - at[j].x, at[i].z - at[j].z));
      if (apart < Math.min(gap, 1.7)) { ways = 0; break; }
      ways = Math.min(ways, entries.filter(e => chainFrom(e, at)).length); if (!ways) break;
    }
    if (!ways) continue;
    const inN = ms.filter(m => Math.abs(m.x - cx) <= w / 2 + 0.3 && Math.abs(m.z - cz) <= d / 2 + 0.3).length / ms.length, ex = ms.filter(m => m.t === "exec");
    const score = Math.min(ways, 3) * 1.2 + inN * 3 + ms.length * 0.5 + want[groups.length % want.length][0] * (ps.length ? 1 : -1) * 0.8 + want[groups.length % want.length][1] * (guard ? 1 : -1) * 0.8 + ex.length * 0.25 + (ps.length === 2 ? 0.1 : 0) + ex.filter(m => m.wall).length / ex.length * 1.5 + Math.min(apart, 3) * 0.4;
    if (!best || score > best.score) { const sn = ms.filter(m => (m.route || [[m.x, m.z]]).some(p => seen(...p))).length; const sc = score - sn * 1.5; if (!best || sc > best.score) best = { score: sc, ms, ways, entries: entries.length, apart, inN, seen: sn }; }
  }
  if (!best) { failed.push(no); continue; }
  const h = (x, z) => +F.height(x, z).toFixed(3), r = v => +v.toFixed(2);
  groups.push({ name: "G" + no, c: [cx, cz], space: [w, d], ways: best.ways, entries: best.entries, apart: r(best.apart), inside: r(best.inN), seen: best.seen,
    m: best.ms.map(m => ({ x: r(m.x), z: r(m.z), y: h(m.x, m.z), yaw: +m.yaw.toFixed(1), t: m.t, ...(m.route ? { route: m.route.map(p => [r(p[0]), r(p[1]), h(...p)]), speed: PATROL.speed, stopFar: PATROL.stopFar, stopNear: PATROL.stopNear } : {}) })) });
}
fs.writeFileSync(__dirname + "/" + PLAN, JSON.stringify({ start: [58, -15.5], groups }, null, 1));
const n = k => groups.flatMap(g => g.m).filter(m => m.t === k).length, c = f => groups.filter(f).length, sz = {}; for (const g of groups) sz[g.m.length] = (sz[g.m.length] || 0) + 1;
console.log("計算した番号", made.join(" ") || "なし");
console.log("配置できた", groups.length, "/", spaces.length, failed.length ? "できなかった: " + failed.join(" ") : "");
console.log("合計", n("exec") + n("guard") + n("patrol"), "人 実行役", n("exec"), "見張り", n("guard"), "巡回", n("patrol"), "/ 人数", JSON.stringify(sz), "/ 巡回あり", c(g => g.m.some(m => m.t === "patrol")), "か所");
console.log("2方向以上から連続奇襲できる", c(g => g.ways >= 2), "/ スペースの中に全員", c(g => g.inside === 1), "/ 一番近い2人", Math.min(...groups.map(g => g.apart)), "m / 警察から見える所に立つ", groups.filter(g => g.seen).map(g => g.name.slice(1)).join(" ") || "なし");
