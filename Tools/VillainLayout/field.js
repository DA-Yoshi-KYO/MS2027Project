// 歩ける範囲(つながっている所)・壁までの距離・高さ・警察の巡回路までの距離を持つ
const fs = require("fs");
const g = JSON.parse(fs.readFileSync(__dirname + "/walk.json", "utf8"));
const { X0, Z0, C, NX, NZ } = g;
const reach = new Uint8Array(fs.readFileSync(__dirname + "/reach.bin"));
const walkAll = new Uint8Array(fs.readFileSync(__dirname + "/walk.bin"));
const hgt = new Float32Array(new Uint8Array(fs.readFileSync(__dirname + "/hgt.bin")).buffer);
// 壁までの距離(8近傍のダイクストラ近似, m)
const wall = new Float32Array(NX * NZ).fill(Infinity);
let frontier = [];
for (let i = 0; i < NX * NZ; i++) if (!reach[i]) { wall[i] = 0; frontier.push(i); }
// バケット式
const D = [[1, 0, 1], [-1, 0, 1], [0, 1, 1], [0, -1, 1], [1, 1, Math.SQRT2], [1, -1, Math.SQRT2], [-1, 1, Math.SQRT2], [-1, -1, Math.SQRT2]];
{
  const heap = []; const push = (d, i) => { heap.push([d, i]); let k = heap.length - 1; while (k > 0) { const p = (k - 1) >> 1; if (heap[p][0] <= heap[k][0]) break; [heap[p], heap[k]] = [heap[k], heap[p]]; k = p; } };
  const pop = () => { const top = heap[0], last = heap.pop(); if (heap.length) { heap[0] = last; let k = 0; for (;;) { const l = 2 * k + 1, r = l + 1; let m = k; if (l < heap.length && heap[l][0] < heap[m][0]) m = l; if (r < heap.length && heap[r][0] < heap[m][0]) m = r; if (m === k) break; [heap[m], heap[k]] = [heap[k], heap[m]]; k = m; } } return top; };
  for (const i of frontier) { const ix = i % NX, iz = (i / NX) | 0; for (const [dx, dz] of D) { const x = ix + dx, z = iz + dz; if (x < 0 || z < 0 || x >= NX || z >= NZ) continue; const j = z * NX + x; if (reach[j] && wall[j] > 0.5) { wall[j] = 0.5; push(0.5, j); } } }
  while (heap.length) { const [d, i] = pop(); if (d > wall[i] || d > 40) continue; const ix = i % NX, iz = (i / NX) | 0; for (const [dx, dz, w] of D) { const x = ix + dx, z = iz + dz; if (x < 0 || z < 0 || x >= NX || z >= NZ) continue; const j = z * NX + x; const nd = d + w * C; if (nd < wall[j]) { wall[j] = nd; push(nd, j); } } }
}
const cell = (x, z) => { const ix = Math.floor((x - X0) / C), iz = Math.floor((z - Z0) / C); if (ix < 0 || iz < 0 || ix >= NX || iz >= NZ) return -1; return iz * NX + ix; };
const isWalk = (x, z) => { const i = cell(x, z); return i >= 0 && reach[i] === 1; };
const wallDist = (x, z) => { const i = cell(x, z); return i < 0 ? 0 : wall[i]; };
const height = (x, z) => { const i = cell(x, z); return i < 0 ? NaN : hgt[i]; };
// 壁の向き(壁までの距離が減る方向 = 壁へ向かう向き)。yaw(度, 0=+z, 90=+x)
function wallYaw(x, z) {
  const e = 0.5, gx = wallDist(x + e, z) - wallDist(x - e, z), gz = wallDist(x, z + e) - wallDist(x, z - e);
  if (Math.hypot(gx, gz) < 1e-6) return null;
  return Math.atan2(-gx, -gz) * 180 / Math.PI;
}
// 2点の間が、太さclearanceで通れるか(見通し)
function clearLine(a, b, clearance = 0.45) {
  const L = Math.hypot(b[0] - a[0], b[1] - a[1]), n = Math.max(2, Math.ceil(L / 0.25));
  for (let k = 0; k <= n; k++) { const t = k / n, x = a[0] + (b[0] - a[0]) * t, z = a[1] + (b[1] - a[1]) * t; if (!isWalk(x, z) || wallDist(x, z) < clearance) return false; }
  return true;
}
// 正面(yaw)が建物か: 壁の先 maxLen m 以内に、また歩ける所(建物の中・反対側の道)がある。無ければマップの端
function frontIsBuilding(x, z, yaw, maxLen = 35) {
  const f = [Math.sin(yaw * Math.PI / 180), Math.cos(yaw * Math.PI / 180)];
  let inWall = false;
  for (let r = 0.5; r <= maxLen; r += 0.5) {
    const i = cell(x + f[0] * r, z + f[1] * r); if (i < 0) return false;
    if (!reach[i] && !walkAll[i]) inWall = true;
    else if (!reach[i] && walkAll[i]) return true;   // 建物の中の床
    else if (reach[i] && inWall) return true;          // 反対側の道
    else if (reach[i] && !inWall && r > 2.5) { inWall = false; }
  }
  return false;
}
module.exports = { frontIsBuilding,  isWalk, wallDist, height, wallYaw, clearLine, g };
