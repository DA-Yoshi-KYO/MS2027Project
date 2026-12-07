// 背景モデル(export_mesh.py で書き出した .tri)から、地面の歩ける場所を作る
// (NavMeshがまだ焼き直されていない時でも、今のマップの形で計算できる。NavMeshと同じく、体の半径の分だけ壁から離す)
// 使い方: node meshgrid.js <.triのフォルダ>   → 生活区域の格子(walk.bin・reach.bin・hgt.bin・walk.json)を書く
//         他のスクリプトからは build(フォルダ) でマップ全体の格子を使う
const fs = require("fs"), path = require("path");
const SCALE = 100;                 // 取り込み設定(globalScale 100)
const AGENT_RADIUS = 0.5;          // ProjectSettings/NavMeshAreas の agentRadius
const X0 = -350, Z0 = -350, C = 0.25, N = 2800;
const SLICES = [0.9, 1.4, 1.9];    // 体に当たる高さ(agentClimb 0.75m より上、agentHeight 2m より下)
const WALLS = ["Area_01_Boxes", "Area_01_Mesh", "BG_Area_02_Bld", "BG_Area_03_Bld", "BG_Main_Bld", "BG_Highway", "BG_Railway", "BG_UniqueMesh"];
const GROUND = ["BG_Area", "BG_Road", "BG_Sidewalk"];

function tris(dir, name) {
  const f = path.join(dir, name + ".tri");
  if (!fs.existsSync(f)) return new Float32Array(0);
  const b = fs.readFileSync(f);
  return new Float32Array(b.buffer.slice(b.byteOffset, b.byteOffset + b.length)).map(v => v * SCALE);
}
function build(dir) {
  const wall = new Uint8Array(N * N), ground = new Uint8Array(N * N);
  const put = (x, z) => { const ix = Math.floor((x - X0) / C), iz = Math.floor((z - Z0) / C); if (ix >= 0 && iz >= 0 && ix < N && iz < N) wall[iz * N + ix] = 1; };
  for (const name of WALLS) {
    const t = tris(dir, name);
    for (let i = 0; i < t.length; i += 9) for (const h of SLICES) {
      // 高さ h の面と三角形の交わり(線分)
      const p = [];
      for (let k = 0; k < 3; k++) {
        const a = i + k * 3, b = i + ((k + 1) % 3) * 3, ya = t[a + 1] - h, yb = t[b + 1] - h;
        if ((ya < 0) === (yb < 0)) continue;
        const s = ya / (ya - yb); p.push([t[a] + (t[b] - t[a]) * s, t[a + 2] + (t[b + 2] - t[a + 2]) * s]);
      }
      if (p.length < 2) continue;
      const L = Math.hypot(p[1][0] - p[0][0], p[1][1] - p[0][1]), n = Math.max(1, Math.ceil(L / (C * 0.4)));
      for (let k = 0; k <= n; k++) put(p[0][0] + (p[1][0] - p[0][0]) * k / n, p[0][1] + (p[1][1] - p[0][1]) * k / n);
    }
  }
  for (const name of GROUND) {
    const t = tris(dir, name);
    for (let i = 0; i < t.length; i += 9) {
      const x = [t[i], t[i + 3], t[i + 6]], z = [t[i + 2], t[i + 5], t[i + 8]];
      if (Math.max(t[i + 1], t[i + 4], t[i + 7]) > 1 || Math.min(t[i + 1], t[i + 4], t[i + 7]) < -2) continue;
      const area = (x[1] - x[0]) * (z[2] - z[0]) - (x[2] - x[0]) * (z[1] - z[0]); if (Math.abs(area) < 1e-9) continue;
      const ix0 = Math.max(0, Math.floor((Math.min(...x) - X0) / C)), ix1 = Math.min(N - 1, Math.floor((Math.max(...x) - X0) / C));
      const iz0 = Math.max(0, Math.floor((Math.min(...z) - Z0) / C)), iz1 = Math.min(N - 1, Math.floor((Math.max(...z) - Z0) / C));
      for (let iz = iz0; iz <= iz1; iz++) for (let ix = ix0; ix <= ix1; ix++) {
        const px = X0 + (ix + .5) * C, pz = Z0 + (iz + .5) * C, e = -1e-4;
        const u = ((x[1] - px) * (z[2] - pz) - (x[2] - px) * (z[1] - pz)) / area, v = ((x[2] - px) * (z[0] - pz) - (x[0] - px) * (z[2] - pz)) / area;
        if (u >= e && v >= e && 1 - u - v >= e) ground[iz * N + ix] = 1;
      }
    }
  }
  // 地面のモデルどうしの細いすき間(歩道の角など)は、壁ではないので埋める。場所は crack に残す(その上には立たせない)
  const crack = new Uint8Array(N * N), seen = new Uint8Array(N * N);
  for (let s = 0; s < N * N; s++) {
    if (ground[s] || wall[s] || seen[s]) continue;
    const st = [s], cells = []; seen[s] = 1;
    while (st.length) { const i = st.pop(); if (cells.length < 500) cells.push(i); const ix = i % N; for (let dz = -1; dz <= 1; dz++) for (let dx = -1; dx <= 1; dx++) { const x = ix + dx, j = i + dz * N + dx; if (x < 0 || x >= N || j < 0 || j >= N * N || seen[j] || ground[j] || wall[j]) continue; seen[j] = 1; st.push(j); } }
    if (cells.length < 480) for (const i of cells) { ground[i] = 1; crack[i] = 1; }   // 30m²より小さいすき間
  }
  // 一番広くつながっている所 = 外の地面(残りは建物の中)
  const largest = free => {
    const lab = new Int32Array(N * N), st = new Int32Array(N * N); let id = 0, best = 0, bestN = 0;
    for (let s = 0; s < N * N; s++) {
      if (!free(s) || lab[s]) continue;
      lab[s] = ++id; let sp = 0, n = 0; st[sp++] = s;
      while (sp) { const i = st[--sp], ix = i % N; n++; for (const [j, ok] of [[i + 1, ix < N - 1], [i - 1, ix > 0], [i + N, i + N < N * N], [i - N, i >= N]]) if (ok && !lab[j] && free(j)) { lab[j] = id; st[sp++] = j; } }
      if (n > bestN) { bestN = n; best = id; }
    }
    const r = new Uint8Array(N * N); for (let i = 0; i < N * N; i++) if (lab[i] === best) r[i] = 1; return r;
  };
  const outside = largest(i => ground[i] && !wall[i]);
  // 壁までの距離(m。縦→横の2回で正確に求める)。体の半径の分だけ狭くする
  const INF = 1e9, f = new Float64Array(N), d = new Float32Array(N * N), v = new Int32Array(N), zz = new Float64Array(N + 1);
  const pass = (get, set) => {
    let k = 0; for (let q = 0; q < N; q++) f[q] = get(q);
    v[0] = 0; zz[0] = -INF; zz[1] = INF;
    for (let q = 1; q < N; q++) { let s; do { s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2 * q - 2 * v[k]); } while (s <= zz[k] && --k >= 0); k++; v[k] = q; zz[k] = s; zz[k + 1] = INF; }
    k = 0; for (let q = 0; q < N; q++) { while (zz[k + 1] < q) k++; set(q, (q - v[k]) * (q - v[k]) + f[v[k]]); }
  };
  for (let i = 0; i < N * N; i++) d[i] = outside[i] ? 1e7 : 0;
  for (let x = 0; x < N; x++) pass(q => d[q * N + x], (q, val) => { d[q * N + x] = val; });
  for (let z = 0; z < N; z++) pass(q => d[z * N + q], (q, val) => { d[z * N + q] = val; });
  for (let i = 0; i < N * N; i++) d[i] = Math.max(0, Math.sqrt(d[i]) * C - C / 2);
  const reach = largest(i => outside[i] && d[i] >= AGENT_RADIUS);
  return { X0, Z0, C, N, outside, wallDist: d, reach, ground, wall, crack };
}
module.exports = { build, AGENT_RADIUS };

if (require.main === module) {
  const g = build(process.argv[2]);
  // 生活区域の周り(grid.js と同じ範囲)を切り出す。BOUNDS=x0,z0,x1,z1 で範囲を変えられる(エネルギー・インフラ区域など)
  const b = process.env.BOUNDS ? process.env.BOUNDS.split(",").map(Number) : [-20, -330, 330, 190];
  const L = { X0: b[0], X1: b[2], Z0: b[1], Z1: b[3], C: g.C }; L.NX = Math.round((L.X1 - L.X0) / L.C); L.NZ = Math.round((L.Z1 - L.Z0) / L.C);
  const reach = new Uint8Array(L.NX * L.NZ), walk = new Uint8Array(L.NX * L.NZ), hgt = new Float32Array(L.NX * L.NZ).fill(0.05), wd = new Float32Array(L.NX * L.NZ), crack = new Uint8Array(L.NX * L.NZ);
  const ox = Math.round((L.X0 - g.X0) / g.C), oz = Math.round((L.Z0 - g.Z0) / g.C);
  for (let iz = 0; iz < L.NZ; iz++) for (let ix = 0; ix < L.NX; ix++) {
    const i = (iz + oz) * g.N + ix + ox, j = iz * L.NX + ix;
    reach[j] = g.reach[i]; crack[j] = g.crack[i];
    wd[j] = g.reach[i] ? g.wallDist[i] - AGENT_RADIUS + g.C : 0;
    walk[j] = g.reach[i] || (g.ground[i] && !g.wall[i] && !g.outside[i]) ? 1 : 0;   // 建物の中の床も入れる(正面が建物かの判定用)
  }
  fs.writeFileSync(__dirname + "/walk.json", JSON.stringify(L));
  fs.writeFileSync(__dirname + "/walk.bin", Buffer.from(walk.buffer));
  fs.writeFileSync(__dirname + "/reach.bin", Buffer.from(reach.buffer));
  fs.writeFileSync(__dirname + "/wall.bin", Buffer.from(wd.buffer));
  fs.writeFileSync(__dirname + "/crack.bin", Buffer.from(crack.buffer));
  fs.writeFileSync(__dirname + "/hgt.bin", Buffer.from(hgt.buffer));
  console.log("格子", L.NX, L.NZ, "歩ける", (reach.reduce((a, b) => a + b, 0) * L.C * L.C).toFixed(0) + "m²");
}
