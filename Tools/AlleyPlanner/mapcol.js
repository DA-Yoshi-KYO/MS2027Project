// マップ全体を真上から見た図(map.png)を、当たり判定(colliders.js の colliders.json)から作る(路地プランナー用)
// 使い方: node colliders.js && node mapcol.js <colliders.json> <メッシュのフォルダ> [<地面のフォルダ>]
//   メッシュのフォルダ: 当たり判定に使われているFBX(Bld_Corner_* など)を export_mesh.py で書き出した所(.tri の名前 = FBXの名前)
//   地面のフォルダ: export_mesh.py で BG_Area・BG_Road・BG_Sidewalk を書き出した所(地面の当たり判定は箱に無いので、背景モデルの地面を使う)
// ・NavMeshは体の半径とボクセルの粗さで建物が太って見えるので、当たり判定そのままの形で描く
// ・体の高さ(地面から0.9〜1.9m)に当たり判定がある所 = 壁・建物。頭の上だけ(3m〜)にある所 = 高架の影
// ・地面: 上の面が -1.5〜0.8m にある当たり判定がある所。地面があって体に当たらない所のうち、一番広くつながっている所 = 道
// ・道の色: 壁から3.5m以上離れた所は車道、それより近い所は歩道(mapnav.js と同じ)
// ・1ピクセル = 0.25m、範囲は x・z とも -350〜350(2800×2800)。上が+z(mapnav.js・overlay.json と同じ)
const fs = require("fs"), zlib = require("zlib"), path = require("path");
const [file, meshDir, groundDir] = process.argv.slice(2);
// 区域の仕切り(高さ300mの見えない壁)は建物ではないので描かない
// SAの街灯(SAObject の StreetLight/Collider。細い柱と頭の板)は、道に点・枠が散らばって見にくいので描かない
const isStreetLight = e => e.name === "Collider" && ((e.kind === "capsule" && Math.abs(e.r - 0.2) < 1e-3 && Math.abs(e.h - 7.6) < 1e-3) || (e.kind === "box" && Math.abs(e.size.x - 1.25) < 1e-3 && Math.abs(e.size.y - 0.3) < 1e-3 && Math.abs(e.size.z - 1.25) < 1e-3));
const all = JSON.parse(fs.readFileSync(file, "utf8")).filter(e => !isStreetLight(e) && !/^Wall(Energy|Downtown|Infrastructure)Side$/.test(e.name || "")), boxes = all.filter(e => e.kind === "box"), meshes = all.filter(e => e.kind === "mesh");

const N = 2800, C = 0.25, X0 = -350, Z0 = -350, n = N * N;
const BODY0 = 0.9, BODY1 = 1.9, OVER = 3, GROUND0 = -1.5, GROUND1 = 0.8;
const COL = { void: [20, 23, 28], building: [70, 74, 86], edge: [44, 47, 56], street: [205, 201, 188], walk: [236, 232, 220] };

const blocked = new Uint8Array(n), ground = new Uint8Array(n), over = new Uint8Array(n);
for (const b of boxes) {
  const m = b.m, h = { x: b.size.x / 2, y: b.size.y / 2, z: b.size.z / 2 };
  // 箱の軸(ワールド)と中心
  const ax = [[m[0], m[4], m[8]], [m[1], m[5], m[9]], [m[2], m[6], m[10]]];
  const ctr = [m[0] * b.c.x + m[1] * b.c.y + m[2] * b.c.z + m[3], m[4] * b.c.x + m[5] * b.c.y + m[6] * b.c.z + m[7], m[8] * b.c.x + m[9] * b.c.y + m[10] * b.c.z + m[11]];
  const half = [h.x, h.y, h.z];
  // 各軸の単位ベクトルと長さ(スケール込み)
  const len = ax.map(a => Math.hypot(...a)), u = ax.map((a, i) => a.map(v => v / (len[i] || 1))), e = half.map((v, i) => Math.abs(v * len[i]));
  if (e.some(v => !(v > 0))) continue;
  let lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9];
  for (const sx of [-1, 1]) for (const sy of [-1, 1]) for (const sz of [-1, 1]) for (let k = 0; k < 3; k++) {
    const v = ctr[k] + sx * u[0][k] * e[0] + sy * u[1][k] * e[1] + sz * u[2][k] * e[2];
    lo[k] = Math.min(lo[k], v); hi[k] = Math.max(hi[k], v);
  }
  if (hi[1] < GROUND0 || lo[1] > 60) continue;
  const ix0 = Math.max(0, Math.floor((lo[0] - X0) / C)), ix1 = Math.min(N - 1, Math.floor((hi[0] - X0) / C));
  const iz0 = Math.max(0, Math.floor((lo[2] - Z0) / C)), iz1 = Math.min(N - 1, Math.floor((hi[2] - Z0) / C));
  for (let iz = iz0; iz <= iz1; iz++) for (let ix = ix0; ix <= ix1; ix++) {
    const x = X0 + (ix + .5) * C, z = Z0 + (iz + .5) * C;
    // 縦の線 (x, t, z) が箱の中にある t の範囲
    let t0 = -1e9, t1 = 1e9, ok = true;
    for (let k = 0; k < 3 && ok; k++) {
      const d = u[k][1], o = (x - ctr[0]) * u[k][0] + (z - ctr[2]) * u[k][2] - ctr[1] * d; // 線上の点の軸方向の位置 = o + t*d
      if (Math.abs(d) < 1e-9) { if (Math.abs(o) > e[k]) ok = false; continue; }
      let a = (-e[k] - o) / d, c = (e[k] - o) / d; if (a > c) [a, c] = [c, a];
      t0 = Math.max(t0, a); t1 = Math.min(t1, c); if (t0 > t1) ok = false;
    }
    if (!ok) continue;
    const i = iz * N + ix;
    if (t1 >= GROUND0 && t1 <= GROUND1) ground[i] = 1;
    if (t0 < BODY1 && t1 > BODY0) blocked[i] = 1;
    else if (t0 >= OVER && t0 < 30) over[i] = 1;
  }
}

// メッシュの当たり判定(モデルの座標 ×100 = 置いた物の中の座標)。体の高さにかかる三角形の、真上から見た形を塗る
const triCache = {};
const loadTri = f => { if (triCache[f] !== undefined) return triCache[f]; const p = meshDir && path.join(meshDir, path.basename(f, path.extname(f)) + ".tri"); if (!p || !fs.existsSync(p)) return triCache[f] = null; const b = fs.readFileSync(p); return triCache[f] = new Float32Array(b.buffer.slice(b.byteOffset, b.byteOffset + b.length)); };
let meshUsed = 0; const missing = new Set();
const mark = (x, z) => { const ix = Math.floor((x - X0) / C), iz = Math.floor((z - Z0) / C); if (ix >= 0 && iz >= 0 && ix < N && iz < N) blocked[iz * N + ix] = 1; };
const seenMesh = new Set();
for (const e of meshes) {
  // 1つのFBXの別々の物に付いた当たり判定は、FBX全体の三角形で1回だけ塗る(どの物のメッシュかはファイルから分からないため)
  const key = e.mesh && e.mesh.file + "|" + e.m.join(); if (seenMesh.has(key)) continue; seenMesh.add(key);
  const t = e.mesh && e.mesh.file && loadTri(e.mesh.file); if (!t) { missing.add(e.mesh && e.mesh.file); continue; }
  meshUsed++;
  const m = e.m, W = [];
  for (let i = 0; i < t.length; i += 3) { const x = t[i] * 100, y = t[i + 1] * 100, z = t[i + 2] * 100; W.push([m[0] * x + m[1] * y + m[2] * z + m[3], m[4] * x + m[5] * y + m[6] * z + m[7], m[8] * x + m[9] * y + m[10] * z + m[11]]); }
  for (let i = 0; i < W.length; i += 3) {
    // 三角形を体の高さ(BODY0〜BODY1)で切り取って、残った形の縁を塗る
    let poly = [W[i], W[i + 1], W[i + 2]];
    for (const [lim, keep] of [[BODY0, (y) => y >= BODY0], [BODY1, (y) => y <= BODY1]]) {
      const res = [];
      for (let k = 0; k < poly.length; k++) {
        const a = poly[k], b = poly[(k + 1) % poly.length], ia = keep(a[1]), ib = keep(b[1]);
        if (ia) res.push(a);
        if (ia !== ib) { const t = (lim - a[1]) / (b[1] - a[1]); res.push([a[0] + (b[0] - a[0]) * t, lim, a[2] + (b[2] - a[2]) * t]); }
      }
      poly = res; if (!poly.length) break;
    }
    for (let k = 0; k < poly.length; k++) { const a = poly[k], b = poly[(k + 1) % poly.length], L = Math.hypot(b[0] - a[0], b[2] - a[2]), s = Math.max(1, Math.ceil(L / (C / 2))); for (let j = 0; j <= s; j++) mark(a[0] + (b[0] - a[0]) * j / s, a[2] + (b[2] - a[2]) * j / s); }
  }
}
if (missing.size) console.log("メッシュが無い:", [...missing].join(", "));

// 背景モデルの地面
if (groundDir && fs.existsSync(path.join(groundDir, "BG_Area.tri"))) {
  const g = require(path.join(__dirname, "..", "VillainLayout", "meshgrid.js")).build(groundDir);
  if (g.N === N && g.C === C && g.X0 === X0 && g.Z0 === Z0) for (let i = 0; i < n; i++) if (g.ground[i]) ground[i] = 1;
}

// 距離の計算(マス。値は距離の2乗。縦→横の2回で正確に求める)
const INF = 1e9;
const pass = (len, get, set) => {
  const f = new Float64Array(len), v = new Int32Array(len), zz = new Float64Array(len + 1);
  let k = 0; for (let q = 0; q < len; q++) f[q] = get(q);
  v[0] = 0; zz[0] = -INF; zz[1] = INF;
  for (let q = 1; q < len; q++) { let s; do { s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2 * q - 2 * v[k]); } while (s <= zz[k] && --k >= 0); k++; v[k] = q; zz[k] = s; zz[k + 1] = INF; }
  k = 0; for (let q = 0; q < len; q++) { while (zz[k + 1] < q) k++; set(q, (q - v[k]) * (q - v[k]) + f[v[k]]); }
};
const dist = src => { // src[i] が 0 の所までの距離の2乗
  const d = new Float64Array(n); for (let i = 0; i < n; i++) d[i] = src[i] ? 1e7 : 0;
  for (let x = 0; x < N; x++) pass(N, q => d[q * N + x], (q, val) => { d[q * N + x] = val; });
  for (let z = 0; z < N; z++) pass(N, q => d[z * N + q], (q, val) => { d[z * N + q] = val; });
  return d;
};

// 歩ける所: 地面があって体に当たらない所のうち、体(半径0.5m)が通って一番広くつながっている所に、体が届く所
// (体の幅より細いすき間は通れないので、壁のすき間から建物の中へはつながらない)
const free = new Uint8Array(n);
for (let i = 0; i < n; i++) free[i] = ground[i] && !blocked[i] ? 1 : 0;
const RADIUS = 0.5, R2 = (RADIUS / C) ** 2;
const dFree = dist(free), core = new Uint8Array(n);
for (let i = 0; i < n; i++) core[i] = dFree[i] >= R2 ? 1 : 0;
{
  const comp = new Int32Array(n).fill(-1), stk = new Int32Array(n); let best = -1, bestN = 0, id = 0;
  for (let s0 = 0; s0 < n; s0++) {
    if (!core[s0] || comp[s0] >= 0) continue;
    let top = 0, cnt = 0; stk[top++] = s0; comp[s0] = id;
    while (top) { const i = stk[--top], ix = i % N; cnt++; for (const [j, ok] of [[i + 1, ix < N - 1], [i - 1, ix > 0], [i + N, i + N < n], [i - N, i >= N]]) if (ok && core[j] && comp[j] < 0) { comp[j] = id; stk[top++] = j; } }
    if (cnt > bestN) { bestN = cnt; best = id; } id++;
  }
  for (let i = 0; i < n; i++) core[i] = comp[i] === best ? 0 : 1;   // ここでは 0 = 体の中心が行ける所
}
const dCore = dist(core), walk = new Uint8Array(n);
for (let i = 0; i < n; i++) walk[i] = free[i] && dCore[i] <= R2 ? 1 : 0;

// 壁(歩けない所)までの距離(マス)
const d = dist(walk);

// 頭の上を通る物(高速道路・線路の背景モデル)の影
for (const name of ["BG_Highway", "BG_Railway"]) {
  const f = groundDir && path.join(groundDir, name + ".tri"); if (!f || !fs.existsSync(f)) continue;
  const b = fs.readFileSync(f), t = new Float32Array(b.buffer.slice(b.byteOffset, b.byteOffset + b.length)).map(v => v * 100);
  for (let i = 0; i < t.length; i += 9) {
    if (Math.max(t[i + 1], t[i + 4], t[i + 7]) < OVER) continue;
    const x = [t[i], t[i + 3], t[i + 6]], z = [t[i + 2], t[i + 5], t[i + 8]], area = (x[1] - x[0]) * (z[2] - z[0]) - (x[2] - x[0]) * (z[1] - z[0]);
    if (Math.abs(area) < 1e-6) continue;
    for (let iz = Math.max(0, Math.floor((Math.min(...z) - Z0) / C)); iz <= Math.min(N - 1, Math.floor((Math.max(...z) - Z0) / C)); iz++) for (let ix = Math.max(0, Math.floor((Math.min(...x) - X0) / C)); ix <= Math.min(N - 1, Math.floor((Math.max(...x) - X0) / C)); ix++) {
      const px = X0 + (ix + .5) * C, pz = Z0 + (iz + .5) * C;
      const u = ((x[1] - px) * (z[2] - pz) - (x[2] - px) * (z[1] - pz)) / area, v = ((x[2] - px) * (z[0] - pz) - (x[0] - px) * (z[2] - pz)) / area;
      if (u >= 0 && v >= 0 && u + v <= 1) over[iz * N + ix] = 1;
    }
  }
}

// 歩けない所のうち、当たり判定も地面も無く、地図の端からつながっている所 = マップの外
const outer = new Uint8Array(n), st = new Int32Array(n); let sp = 0;
const seed = i => { if (!walk[i] && !blocked[i] && !ground[i] && !outer[i]) { outer[i] = 1; st[sp++] = i; } };
for (let i = 0; i < N; i++) { seed(i); seed((N - 1) * N + i); seed(i * N); seed(i * N + N - 1); }
while (sp) { const i = st[--sp], ix = i % N; if (ix < N - 1) seed(i + 1); if (ix > 0) seed(i - 1); if (i + N < n) seed(i + N); if (i >= N) seed(i - N); }

// 建物の縁(歩ける所に接した、幅0.5mの帯)
const R = 2, edge = new Uint8Array(n);
for (let i = 0; i < n; i++) if (walk[i] && d[i] <= 1) { const ix = i % N, iz = (i / N) | 0; for (let dz = -R; dz <= R; dz++) for (let dx = -R; dx <= R; dx++) { const x = ix + dx, z = iz + dz; if (x >= 0 && z >= 0 && x < N && z < N && !walk[z * N + x] && dx * dx + dz * dz <= R * R) edge[z * N + x] = 1; } }

const rows = [];
for (let r = 0; r < N; r++) {
  const iz = N - 1 - r, row = Buffer.alloc(1 + N * 3);
  for (let ix = 0; ix < N; ix++) {
    const i = iz * N + ix;
    let c;
    if (walk[i]) { c = Math.sqrt(d[i]) * C >= 3.5 ? COL.street : COL.walk; if (over[i]) c = c.map(v => Math.round(v * .86)); }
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
const cnt = a => (a.reduce((s, v) => s + v, 0) * C * C).toFixed(0) + "m²";
console.log(out, (fs.statSync(out).size / 1024).toFixed(0) + "KB / 箱", boxes.length, "/ メッシュ", meshUsed, "/ 地面", cnt(ground), "/ 当たり", cnt(blocked), "/ 歩ける", cnt(walk));
