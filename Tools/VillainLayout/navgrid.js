// 焼いたNavMesh(Field.prefab のNavMesh)から、歩ける所の格子を作る(meshgrid.js の代わり。ゲームと同じ歩ける範囲になる)
// ・地面の高さ(MAX_Y m 未満)のポリゴンだけを使う(駅・高架の上は入れない = 駅の下に置く)
// ・NavMeshは体の半径の分だけ壁から離れているので、壁までの距離 = NavMeshの縁までの距離
// 使い方: BOUNDS=x0,z0,x1,z1 node navgrid.js [NavMeshのアセット]   → walk.json・walk.bin・reach.bin・wall.bin・crack.bin・hgt.bin
const fs = require("fs");
const N = require("./navmesh.js");
const MAX_Y = 4;
const file = process.argv[2] || __dirname + "/../../Assets/Programmer/Prefab/Field/Field/NavMesh-NavMesh.asset";
const b = (process.env.BOUNDS || "-340,-340,340,340").split(",").map(Number);
const L = { X0: b[0], X1: b[2], Z0: b[1], Z1: b[3], C: 0.25 }; L.NX = Math.round((L.X1 - L.X0) / L.C); L.NZ = Math.round((L.Z1 - L.Z0) / L.C);
const { NX, NZ, C, X0, Z0 } = L, n = NX * NZ;
const reach = new Uint8Array(n), hgt = new Float32Array(n).fill(0.05);

const { polys } = N.load(file);
let used = 0;
for (const p of polys) {
  if (Math.max(...p.v.map(v => v[1])) >= MAX_Y) continue;
  used++;
  const xs = p.v.map(v => v[0]), zs = p.v.map(v => v[2]);
  const ix0 = Math.max(0, Math.floor((Math.min(...xs) - X0) / C)), ix1 = Math.min(NX - 1, Math.floor((Math.max(...xs) - X0) / C));
  const iz0 = Math.max(0, Math.floor((Math.min(...zs) - Z0) / C)), iz1 = Math.min(NZ - 1, Math.floor((Math.max(...zs) - Z0) / C));
  for (let iz = iz0; iz <= iz1; iz++) for (let ix = ix0; ix <= ix1; ix++) {
    const x = X0 + (ix + 0.5) * C, z = Z0 + (iz + 0.5) * C;
    let inside = false;
    for (let i = 0, j = p.v.length - 1; i < p.v.length; j = i++) {
      const a = p.v[i], c = p.v[j];
      if ((a[2] > z) !== (c[2] > z) && x < (c[0] - a[0]) * (z - a[2]) / (c[2] - a[2]) + a[0]) inside = !inside;
    }
    if (!inside) continue;
    reach[iz * NX + ix] = 1;
    hgt[iz * NX + ix] = p.v.reduce((s, v) => s + v[1], 0) / p.v.length;
  }
}

// NavMeshの縁までの距離(m。縦→横の2回で正確に求める)
const INF = 1e9, d = new Float64Array(n);
for (let i = 0; i < n; i++) d[i] = reach[i] ? 1e7 : 0;
const pass = (len, get, set) => {
  const f = new Float64Array(len), v = new Int32Array(len), zz = new Float64Array(len + 1);
  let k = 0; for (let q = 0; q < len; q++) f[q] = get(q);
  v[0] = 0; zz[0] = -INF; zz[1] = INF;
  for (let q = 1; q < len; q++) { let s; do { s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2 * q - 2 * v[k]); } while (s <= zz[k] && --k >= 0); k++; v[k] = q; zz[k] = s; zz[k + 1] = INF; }
  k = 0; for (let q = 0; q < len; q++) { while (zz[k + 1] < q) k++; set(q, (q - v[k]) * (q - v[k]) + f[v[k]]); }
};
for (let x = 0; x < NX; x++) pass(NZ, q => d[q * NX + x], (q, val) => { d[q * NX + x] = val; });
for (let z = 0; z < NZ; z++) pass(NX, q => d[z * NX + q], (q, val) => { d[z * NX + q] = val; });
const wall = new Float32Array(n);
for (let i = 0; i < n; i++) wall[i] = reach[i] ? Math.sqrt(d[i]) * C - C / 2 : 0;

fs.writeFileSync(__dirname + "/walk.json", JSON.stringify(L));
fs.writeFileSync(__dirname + "/walk.bin", Buffer.from(reach.buffer));
fs.writeFileSync(__dirname + "/reach.bin", Buffer.from(reach.buffer));
fs.writeFileSync(__dirname + "/wall.bin", Buffer.from(wall.buffer));
fs.writeFileSync(__dirname + "/crack.bin", Buffer.from(new Uint8Array(n).buffer));
fs.writeFileSync(__dirname + "/hgt.bin", Buffer.from(hgt.buffer));
console.log("ポリゴン", used, "/", polys.length, "格子", NX, NZ, "歩ける", (reach.reduce((a, v) => a + v, 0) * C * C).toFixed(0) + "m²");
