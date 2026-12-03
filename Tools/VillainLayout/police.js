// 生活区域の警察(ソロ)の巡回ルートを計算する(police.json に書く)
// ・生活区域を通る今のルートは消して作り直す(中央の広場を回る PoliceSquad_M (55) は他の区域にもまたがるので残す)
// ・ルートは道(壁から STREET_WALL m 以上の広い所)の交差点を結んで、街区を囲む周回にする(角は3〜5か所)
// ・悪人(巡回の道も含む)から FREE m 以上離す。建物で見通しが切れていれば HIDDEN m 以上でよい
// ・生活区域の道ができるだけ広く入るように選ぶ(ルートから COVER m 以内の道の広さで数える)
const fs = require("fs");
const F = require("./field.js");
const data = JSON.parse(fs.readFileSync(__dirname + "/data.json", "utf8"));
// IGNORE=1: 悪人を考えずに道だけで決める(先に警察を決めて、悪人をその後に置く時)
const IGNORE = process.env.IGNORE === "1";
const plan = IGNORE ? { groups: [] } : JSON.parse(fs.readFileSync(__dirname + "/plan.json", "utf8"));
const COVER_TARGET = +(process.env.COVER_TARGET || 1);   // 道のこの割合まで入ったら止める
const STREET_WALL = 3, LINE_CLEAR = 2.5, FREE = +(process.env.FREE || 11), HIDDEN = +(process.env.HIDDEN || 5), COVER = +(process.env.COVER || 12), MAX_ROUTES = +(process.argv[2] || 10), VIEW = 10;
const deg = Math.PI / 180;
function inLife(x, z, margin = 6) {
  const a = (Math.atan2(x, z) / deg + 360) % 360;
  if (a < 60.94 || a > 179.41) return false;
  const r = Math.hypot(x, z);
  return Math.min(Math.sin((a - 60.94) * deg), Math.sin((179.41 - a) * deg)) * r >= margin && r > 50 && x < 300 && z > -305;
}
const removed = data.routes.filter(r => r.name !== "PoliceSquad_M (55)" && r.pts.some(p => inLife(p[0], p[1], 0))).map(r => r.name);

// 悪人の位置(巡回は道全体を細かく)
const villains = [];
for (const g of plan.groups) for (const m of g.m) {
  villains.push([m.x, m.z]);
  if (m.route) { const [a, b] = m.route; for (let t = 0; t <= 1.001; t += 0.25) villains.push([a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t]); }
}
// 線分(a-b)が悪人から十分離れているか
function segFree(a, b) {
  const L = Math.hypot(b[0] - a[0], b[1] - a[1]), n = Math.max(1, Math.ceil(L / 2));
  for (let k = 0; k <= n; k++) {
    const p = [a[0] + (b[0] - a[0]) * k / n, a[1] + (b[1] - a[1]) * k / n];
    for (const v of villains) {
      const d = Math.hypot(v[0] - p[0], v[1] - p[1]);
      if (d >= FREE) continue;
      if (d < HIDDEN) return false;
      if (F.clearLine(p, v, 0.1)) return false;   // 見通しがある
    }
  }
  return true;
}
const streetLine = (a, b) => F.clearLine(a, b, LINE_CLEAR);

// ---- 交差点: 道の中心で、3方向以上へ道が続いている所 ----
const nodes = [];
for (let x = 40; x <= 300; x += 3) for (let z = -310; z <= 170; z += 3) {
  if (!inLife(x, z, 0) || !F.isWalk(x, z) || F.wallDist(x, z) < STREET_WALL + 0.5) continue;
  let dirs = 0;
  for (let k = 0; k < 8; k++) { const a = k * 45 * deg; if (streetLine([x, z], [x + Math.sin(a) * 18, z + Math.cos(a) * 18])) dirs++; }
  if (dirs >= 3) nodes.push([x, z, dirs]);   // T字路・十字路(細い通りの交差点は斜めがふさがるので3方向以上)
}
// 近い交差点はまとめる(一番広く見渡せる所を残す)
nodes.sort((a, b) => b[2] - a[2] || F.wallDist(b[0], b[1]) - F.wallDist(a[0], a[1]));
const inter = [];
for (const n of nodes) if (!inter.some(o => Math.hypot(o[0] - n[0], o[1] - n[1]) < 14)) inter.push(n);
// ---- 交差点どうしの道(まっすぐ通れて、悪人から離れている) ----
const edges = inter.map(() => []);
for (let i = 0; i < inter.length; i++) for (let j = i + 1; j < inter.length; j++) {
  const a = inter[i], b = inter[j], L = Math.hypot(a[0] - b[0], a[1] - b[1]);
  if (L < 15 || L > 130) continue;
  if (!streetLine(a, b) || !segFree(a, b)) continue;
  edges[i].push(j); edges[j].push(i);
}
// ---- 周回(3〜5角)を探す ----
const cross = (o, a, b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
function simple(poly) {
  const n = poly.length;
  for (let i = 0; i < n; i++) for (let j = i + 1; j < n; j++) {
    if (Math.abs(i - j) <= 1 || (i === 0 && j === n - 1)) continue;
    const a = poly[i], b = poly[(i + 1) % n], c = poly[j], d = poly[(j + 1) % n];
    if (cross(a, b, c) * cross(a, b, d) < 0 && cross(c, d, a) * cross(c, d, b) < 0) return false;
  }
  return true;
}
// 角がどれもほぼ直角(曲がる角度が45〜135度)か(細い三角形・ほぼ一直線の角を除く)
function rightAngles(poly) {
  for (let i = 0; i < poly.length; i++) {
    const a = poly[(i + poly.length - 1) % poly.length], b = poly[i], c = poly[(i + 1) % poly.length];
    const v1 = [b[0] - a[0], b[1] - a[1]], v2 = [c[0] - b[0], c[1] - b[1]];
    const cos = (v1[0] * v2[0] + v1[1] * v2[1]) / (Math.hypot(...v1) * Math.hypot(...v2));
    const turn = Math.acos(Math.max(-1, Math.min(1, cos))) / deg;
    if (turn < 45 || turn > 135) return false;
  }
  return true;
}
const area = poly => Math.abs(poly.reduce((s, p, i) => { const q = poly[(i + 1) % poly.length]; return s + p[0] * q[1] - q[0] * p[1]; }, 0)) / 2;
const perim = poly => poly.reduce((s, p, i) => { const q = poly[(i + 1) % poly.length]; return s + Math.hypot(q[0] - p[0], q[1] - p[1]); }, 0);
const loops = [], seen = new Set();
function dfs(path) {
  const last = path[path.length - 1];
  for (const nx of edges[last]) {
    if (nx === path[0] && path.length >= 3) {
      const key = [...path].sort((a, b) => a - b).join(",");
      if (seen.has(key)) continue;
      const poly = path.map(i => inter[i]);
      // まっすぐすぎる角(ほぼ一直線)は角に数えない
      if (!simple(poly) || !rightAngles(poly)) continue;
      const P = perim(poly), A = area(poly);
      if (P < 110 || P > 300 || A < 600 || A / P < 7) continue;   // 細長すぎる周回(ほぼ往復)は使わない
      seen.add(key); loops.push({ idx: [...path], poly, P, A });
      continue;
    }
    if (path.includes(nx) || path.length >= 5 || nx < path[0]) continue;
    dfs([...path, nx]);
  }
}
for (let i = 0; i < inter.length; i++) dfs([i]);

if (process.env.DEBUG) { const bands = {}; for (const n of inter) { const k = Math.round(n[1] / 30) * 30; bands[k] = (bands[k] || 0) + 1; } console.log("交差点(z帯ごと)", JSON.stringify(bands)); const south = inter.filter(n => n[1] < -180); console.log("南の交差点", south.length, south.map(n => "(" + n[0] + "," + n[1] + ")").join(" ")); console.log("南の道", south.map(n => edges[inter.indexOf(n)].length).join(" ")); console.log("南の周回", loops.filter(l => l.poly.every(q => q[1] < -150)).length); }
// ---- 道の広さ(数える所): 生活区域の道の中心を3mおきに ----
const streetCells = [];
for (let x = 40; x <= 300; x += 3) for (let z = -310; z <= 170; z += 3) if (inLife(x, z, 0) && F.isWalk(x, z) && F.wallDist(x, z) >= STREET_WALL) streetCells.push([x, z]);
const distToPoly = (p, poly) => { let best = Infinity; for (let i = 0; i < poly.length; i++) { const a = poly[i], b = poly[(i + 1) % poly.length]; const abx = b[0] - a[0], abz = b[1] - a[1], l2 = abx * abx + abz * abz; const t = l2 > 0 ? Math.max(0, Math.min(1, ((p[0] - a[0]) * abx + (p[1] - a[1]) * abz) / l2)) : 0; best = Math.min(best, Math.hypot(p[0] - a[0] - abx * t, p[1] - a[1] - abz * t)); } return best; };
for (const l of loops) l.cover = new Set(streetCells.map((c, i) => distToPoly(c, l.poly) <= COVER ? i : -1).filter(i => i >= 0));
// ---- 選ぶ: まだ入っていない道が一番増えるルートから(重なりすぎは選ばない) ----
const covered = new Set(), chosen = [];
while (chosen.length < MAX_ROUTES) {
  let best = null;
  for (const l of loops) {
    if (chosen.includes(l)) continue;
    let gain = 0; for (const i of l.cover) if (!covered.has(i)) gain++;
    if (gain < l.cover.size * +(process.env.NEW_SHARE || 0.6)) continue;   // 新しく入る道がこの割合より少ないルートは選ばない(散らす)
    const value = gain - l.P * 0.05 + (l.poly.length === 4 ? 10 : 0);   // 小さめの周回・角が4つの周回を少し優先
    if (!best || value > best.value) best = { l, gain, value };
  }
  if (process.env.DEBUG && (!best || best.gain < 15)) {
    const top = loops.filter(l => !chosen.includes(l)).map(l => { let g = 0; for (const i of l.cover) if (!covered.has(i)) g++; return [g, l.cover.size, Math.round(l.P)]; }).sort((a, b) => b[0] - a[0]).slice(0, 8);
    console.log("止まった: 残りの上位(新しい道, 全体, 周長)", JSON.stringify(top));
  }
  if (!best || best.gain < 15) break;
  chosen.push(best.l); for (const i of best.l.cover) covered.add(i);
  if (covered.size >= streetCells.length * COVER_TARGET) break;
}
// 角の順番: 最初の角が生活区域の中に入るように
const routes = chosen.map((l, i) => {
  let pts = l.poly.map(p => [+p[0].toFixed(2), +p[1].toFixed(2), +F.height(p[0], p[1]).toFixed(3)]);
  const k = pts.findIndex(p => inLife(p[0], p[1], 10)); if (k > 0) pts = [...pts.slice(k), ...pts.slice(0, k)];
  return { name: "PoliceSquad_Life_" + String(i + 1).padStart(2, "0"), view: VIEW, pts, perimeter: +l.P.toFixed(0) };
});
fs.writeFileSync(__dirname + "/police.json", JSON.stringify({ removed, routes }, null, 1));
console.log("消すルート:", removed.join(", ") || "なし");
console.log("交差点", inter.length, "道", edges.reduce((a, e) => a + e.length, 0) / 2, "周回の候補", loops.length);
console.log("選んだ", routes.length, "本 / 生活区域の道のうち、警察の巡回から", COVER, "m以内:", (covered.size / streetCells.length * 100).toFixed(0) + "%");
for (const r of routes) console.log(" ", r.name, r.pts.length + "角", r.perimeter + "m");
