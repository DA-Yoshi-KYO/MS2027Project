// マップ全体を真上から見た図(map.png)を、焼いたNavMeshから作る(路地プランナー用。mapimage.js の地図だけを作る版)
// 使い方: node mapnav.js <NavMeshのアセット> [<背景モデルを書き出したフォルダ>]
//   NavMeshのアセット: Assets/Programmer/Prefab/Field/FieldElement/Field_Common/NavMesh-NavMesh.asset
//   背景モデルのフォルダ(なくてもよい): export_mesh.py で BG_Area・BG_Road・BG_Sidewalk・BG_Highway・BG_Railway を書き出した所
//     地面のある範囲(マップの端に接した建物を外の色にしない)と、高速道路・線路の影に使う
// ・建物がプレハブ(モジュール)で組まれていて、背景モデルのFBXだけでは形が出ない時に使う。NavMeshを焼き直せば今のマップになる
// ・歩ける所(地面の高さのポリゴンのうち、一番広くつながっている所)= 道。歩けない所のうち、マップの外とつながっていない所 = 建物
//   (NavMeshは建物の中の床にも焼かれることがあるので、道とつながっていない所は外す)
// ・道の色: 壁(NavMeshの縁 + 体の半径0.5m)から3.5m以上離れた所は車道、それより壁に近い所は歩道(mapimage.js と同じ)
// ・1ピクセル = 0.25m、範囲は x・z とも -350〜350(2800×2800)。上が+z(mapimage.js・overlay.json と同じ)
// ・overlay.json(悪人・警察)は変えない
const fs = require("fs"), zlib = require("zlib"), path = require("path");
const NM = require(path.join(__dirname, "..", "VillainLayout", "navmesh.js"));
const [file, triDir] = process.argv.slice(2);
if (!file) throw new Error("NavMeshのアセットを指定してください");

const N = 2800, C = 0.25, X0 = -350, Z0 = -350, MAX_Y = 4, RADIUS = 0.5, n = N * N;
const COL = { void: [20, 23, 28], building: [70, 74, 86], edge: [44, 47, 56], street: [205, 201, 188], walk: [236, 232, 220] };

// 歩ける所(地面の高さのポリゴン。駅・高架の上は入れない)
const walk = new Uint8Array(n);
const { polys } = NM.load(file);
let used = 0;
for (const p of polys) {
  if (Math.max(...p.v.map(v => v[1])) >= MAX_Y) continue;
  used++;
  const xs = p.v.map(v => v[0]), zs = p.v.map(v => v[2]);
  const ix0 = Math.max(0, Math.floor((Math.min(...xs) - X0) / C)), ix1 = Math.min(N - 1, Math.floor((Math.max(...xs) - X0) / C));
  const iz0 = Math.max(0, Math.floor((Math.min(...zs) - Z0) / C)), iz1 = Math.min(N - 1, Math.floor((Math.max(...zs) - Z0) / C));
  for (let iz = iz0; iz <= iz1; iz++) for (let ix = ix0; ix <= ix1; ix++) {
    const x = X0 + (ix + 0.5) * C, z = Z0 + (iz + 0.5) * C;
    let inside = false;
    for (let i = 0, j = p.v.length - 1; i < p.v.length; j = i++) {
      const a = p.v[i], c = p.v[j];
      if ((a[2] > z) !== (c[2] > z) && x < (c[0] - a[0]) * (z - a[2]) / (c[2] - a[2]) + a[0]) inside = !inside;
    }
    if (inside) walk[iz * N + ix] = 1;
  }
}

// 道とつながっていない歩ける所(建物の中・屋上の切れ端など)は外す。一番広くつながっている所だけ残す
{
  const comp = new Int32Array(n).fill(-1), stk = new Int32Array(n); let best = -1, bestN = 0, id = 0;
  for (let s0 = 0; s0 < n; s0++) {
    if (!walk[s0] || comp[s0] >= 0) continue;
    let top = 0, cnt = 0; stk[top++] = s0; comp[s0] = id;
    while (top) { const i = stk[--top], ix = i % N; cnt++; for (const [j, ok] of [[i + 1, ix < N - 1], [i - 1, ix > 0], [i + N, i + N < n], [i - N, i >= N]]) if (ok && walk[j] && comp[j] < 0) { comp[j] = id; stk[top++] = j; } }
    if (cnt > bestN) { bestN = cnt; best = id; } id++;
  }
  for (let i = 0; i < n; i++) if (comp[i] !== best) walk[i] = 0;
}

// 歩ける所の、NavMeshの縁までの距離(マス。縦→横の2回で正確に求める)
const INF = 1e9, d = new Float64Array(n);
for (let i = 0; i < n; i++) d[i] = walk[i] ? 1e7 : 0;
const pass = (len, get, set) => {
  const f = new Float64Array(len), v = new Int32Array(len), zz = new Float64Array(len + 1);
  let k = 0; for (let q = 0; q < len; q++) f[q] = get(q);
  v[0] = 0; zz[0] = -INF; zz[1] = INF;
  for (let q = 1; q < len; q++) { let s; do { s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2 * q - 2 * v[k]); } while (s <= zz[k] && --k >= 0); k++; v[k] = q; zz[k] = s; zz[k + 1] = INF; }
  k = 0; for (let q = 0; q < len; q++) { while (zz[k + 1] < q) k++; set(q, (q - v[k]) * (q - v[k]) + f[v[k]]); }
};
for (let x = 0; x < N; x++) pass(N, q => d[q * N + x], (q, val) => { d[q * N + x] = val; });
for (let z = 0; z < N; z++) pass(N, q => d[z * N + q], (q, val) => { d[z * N + q] = val; });

// 歩けない所のうち、地図の端からつながっている所 = マップの外
const outer = new Uint8Array(n), st = new Int32Array(n); let sp = 0;
const seed = i => { if (!walk[i] && !outer[i]) { outer[i] = 1; st[sp++] = i; } };
for (let i = 0; i < N; i++) { seed(i); seed((N - 1) * N + i); seed(i * N); seed(i * N + N - 1); }
while (sp) { const i = st[--sp], ix = i % N; if (ix < N - 1) seed(i + 1); if (ix > 0) seed(i - 1); if (i + N < n) seed(i + N); if (i >= N) seed(i - N); }

// 地面のモデル(BG_Area・BG_Road・BG_Sidewalk)があれば、地面のある所はマップの中とする(マップの端に接した建物を、外の色にしない)
if (triDir && fs.existsSync(path.join(triDir, "BG_Area.tri"))) {
  const g = require(path.join(__dirname, "..", "VillainLayout", "meshgrid.js")).build(triDir);
  if (g.N === N && g.C === C && g.X0 === X0 && g.Z0 === Z0) for (let i = 0; i < n; i++) if (g.ground[i]) outer[i] = 0;
}

// 建物の縁(歩ける所から体の半径以内) = 壁
const R = Math.ceil(RADIUS / C), edge = new Uint8Array(n);
for (let i = 0; i < n; i++) if (walk[i] && d[i] <= 1) { const ix = i % N, iz = (i / N) | 0; for (let dz = -R; dz <= R; dz++) for (let dx = -R; dx <= R; dx++) { const x = ix + dx, z = iz + dz; if (x >= 0 && z >= 0 && x < N && z < N && !walk[z * N + x]) edge[z * N + x] = 1; } }

// 頭の上を通る物(高速道路・線路)の影
const over = new Uint8Array(n);
for (const name of ["BG_Highway", "BG_Railway"]) {
  const f = triDir && path.join(triDir, name + ".tri"); if (!f || !fs.existsSync(f)) continue;
  const b = fs.readFileSync(f), t = new Float32Array(b.buffer.slice(b.byteOffset, b.byteOffset + b.length)).map(v => v * 100);
  for (let i = 0; i < t.length; i += 9) {
    if (Math.max(t[i + 1], t[i + 4], t[i + 7]) < 3) continue;
    const x = [t[i], t[i + 3], t[i + 6]], z = [t[i + 2], t[i + 5], t[i + 8]], area = (x[1] - x[0]) * (z[2] - z[0]) - (x[2] - x[0]) * (z[1] - z[0]);
    if (Math.abs(area) < 1e-6) continue;
    for (let iz = Math.max(0, Math.floor((Math.min(...z) - Z0) / C)); iz <= Math.min(N - 1, Math.floor((Math.max(...z) - Z0) / C)); iz++) for (let ix = Math.max(0, Math.floor((Math.min(...x) - X0) / C)); ix <= Math.min(N - 1, Math.floor((Math.max(...x) - X0) / C)); ix++) {
      const px = X0 + (ix + .5) * C, pz = Z0 + (iz + .5) * C;
      const u = ((x[1] - px) * (z[2] - pz) - (x[2] - px) * (z[1] - pz)) / area, v = ((x[2] - px) * (z[0] - pz) - (x[0] - px) * (z[2] - pz)) / area;
      if (u >= 0 && v >= 0 && u + v <= 1) over[iz * N + ix] = 1;
    }
  }
}

const rows = [];
for (let r = 0; r < N; r++) {
  const iz = N - 1 - r, row = Buffer.alloc(1 + N * 3);
  for (let ix = 0; ix < N; ix++) {
    const i = iz * N + ix;
    let c;
    if (walk[i]) { c = Math.sqrt(d[i]) * C + RADIUS >= 3.5 ? COL.street : COL.walk; if (over[i]) c = c.map(v => Math.round(v * .86)); }
    else if (edge[i]) c = COL.edge;
    else c = outer[i] ? COL.void : COL.building;
    row.set(c, 1 + ix * 3);
  }
  rows.push(row);
}
const crcT = []; for (let k = 0; k < 256; k++) { let c = k; for (let j = 0; j < 8; j++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crcT[k] = c >>> 0; }
const crc = buf => { let x = 0xffffffff; for (const v of buf) x = crcT[(x ^ v) & 255] ^ (x >>> 8); return (x ^ 0xffffffff) >>> 0; };
const chunk = (t, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(t), data]); const cc = Buffer.alloc(4); cc.writeUInt32BE(crc(td)); return Buffer.concat([len, td, cc]); };
const ih = Buffer.alloc(13); ih.writeUInt32BE(N, 0); ih.writeUInt32BE(N, 4); ih[8] = 8; ih[9] = 2;
const out = path.join(process.env.OUT_DIR || __dirname, "map.png");
fs.writeFileSync(out, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk("IHDR", ih), chunk("IDAT", zlib.deflateSync(Buffer.concat(rows), { level: 9 })), chunk("IEND", Buffer.alloc(0))]));
console.log(out, (fs.statSync(out).size / 1024).toFixed(0) + "KB / ポリゴン", used, "/", polys.length, "/ 歩ける", (walk.reduce((a, v) => a + v, 0) * C * C).toFixed(0) + "m²");
