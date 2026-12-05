// マップ全体を真上から見た図(map.png)と、重ねる情報(overlay.json)を作る(路地プランナー用)
// 使い方: node mapimage.js <背景モデルを書き出したフォルダ>   (書き出し方は Tools/VillainLayout/export_mesh.py)
// ・背景モデルの形から作るので、NavMeshを焼き直していなくても今のマップになる
// ・1ピクセル = 0.25m、範囲は x・z とも -350〜350(2800×2800)。上が+z
const fs = require("fs"), zlib = require("zlib"), path = require("path");
const LAYOUT = path.join(__dirname, "..", "VillainLayout");
const M = require(path.join(LAYOUT, "fieldmodel.js"));
const dir = process.argv[2];
if (!dir) throw new Error("背景モデルを書き出したフォルダを指定してください");
const g = require(path.join(LAYOUT, "meshgrid.js")).build(dir);
const { N, C, X0, Z0 } = g;

// 頭の上を通る物(高速道路・線路)の影
const over = new Uint8Array(N * N);
for (const name of ["BG_Highway", "BG_Railway"]) {
  const f = path.join(dir, name + ".tri"); if (!fs.existsSync(f)) continue;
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
// 外の地面 / 建物(地面のある範囲の内側で、外の地面でない所) / マップの外
const COL = { void: [20, 23, 28], building: [70, 74, 86], edge: [44, 47, 56], street: [205, 201, 188], walk: [236, 232, 220] };
const rows = [];
for (let r = 0; r < N; r++) {
  const iz = N - 1 - r, row = Buffer.alloc(1 + N * 3);
  for (let ix = 0; ix < N; ix++) {
    const i = iz * N + ix;
    let c = COL.void;
    if (g.outside[i]) { c = g.wallDist[i] >= 3.5 ? COL.street : COL.walk; if (over[i]) c = c.map(v => Math.round(v * .86)); }
    else if (g.wall[i]) c = COL.edge;
    else if (g.ground[i]) c = COL.building;
    row.set(c, 1 + ix * 3);
  }
  rows.push(row);
}
const crcT = []; for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crcT[n] = c >>> 0; }
const crc = buf => { let x = 0xffffffff; for (const v of buf) x = crcT[(x ^ v) & 255] ^ (x >>> 8); return (x ^ 0xffffffff) >>> 0; };
const chunk = (t, d) => { const len = Buffer.alloc(4); len.writeUInt32BE(d.length); const td = Buffer.concat([Buffer.from(t), d]); const cc = Buffer.alloc(4); cc.writeUInt32BE(crc(td)); return Buffer.concat([len, td, cc]); };
const ih = Buffer.alloc(13); ih.writeUInt32BE(N, 0); ih.writeUInt32BE(N, 4); ih[8] = 8; ih[9] = 2;
fs.writeFileSync(path.join(__dirname, "map.png"), Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk("IHDR", ih), chunk("IDAT", zlib.deflateSync(Buffer.concat(rows), { level: 9 })), chunk("IEND", Buffer.alloc(0))]));

// 重ねる情報(悪人・警察の巡回・エリアの境目)
const { spawns, routes } = M.load();
const overlay = {
  bounds: { x0: X0, z0: Z0, size: N * C, px: N },
  sectors: [{ name: "生活区域", start: 60.94 }, { name: "エネルギー区域", start: 179.41 }, { name: "インフラ区域", start: 300.12 }],
  villains: spawns.map(s => {
    const text = s.pattern && s.pattern.path && fs.existsSync(s.pattern.path) ? fs.readFileSync(s.pattern.path, "utf8") : null;
    return { name: s.name.replace("VillainSpawnPoint_", ""), members: M.memberPositions(s, text).map(m => [+m.x.toFixed(1), +m.z.toFixed(1), m.label]) };
  }),
  police: routes.map(r => ({ name: r.name.replace("PoliceSquad_", ""), view: r.view, pts: r.points.map(p => [+p.x.toFixed(1), +p.z.toFixed(1)]) })),
};
fs.writeFileSync(path.join(__dirname, "overlay.json"), JSON.stringify(overlay));
console.log("map.png", (fs.statSync(path.join(__dirname, "map.png")).size / 1024).toFixed(0) + "KB / 悪人", overlay.villains.length, "か所 / 警察", overlay.police.length, "本");
