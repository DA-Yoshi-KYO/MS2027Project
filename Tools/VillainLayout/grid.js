// 地面の歩けるポリゴンを0.5mの格子にする(生活区域の周り)。walk.bin と walk.png(地図に重ねる用)を作る
const fs = require("fs"), zlib = require("zlib");
const { load } = require("./navmesh.js");
const X0 = -20, X1 = 330, Z0 = -330, Z1 = 190, C = 0.5;
const NX = Math.round((X1 - X0) / C), NZ = Math.round((Z1 - Z0) / C);
const grid = new Uint8Array(NX * NZ);           // 0: 歩けない / 1: 地面
const hgt = new Float32Array(NX * NZ).fill(NaN);
const { polys } = load(process.argv[2] || require("./fieldmodel.js").root + "Assets/Programmer/Scene/InGame/MainScene/NavMesh-NavMesh.asset");
for (const p of polys) {
  if (p.v.some(v => v[1] > 2.5)) continue;   // 地面だけ
  const xs = p.v.map(v => v[0]), zs = p.v.map(v => v[2]);
  const ix0 = Math.max(0, Math.floor((Math.min(...xs) - X0) / C)), ix1 = Math.min(NX - 1, Math.ceil((Math.max(...xs) - X0) / C));
  const iz0 = Math.max(0, Math.floor((Math.min(...zs) - Z0) / C)), iz1 = Math.min(NZ - 1, Math.ceil((Math.max(...zs) - Z0) / C));
  for (let iz = iz0; iz <= iz1; iz++) for (let ix = ix0; ix <= ix1; ix++) {
    const x = X0 + (ix + 0.5) * C, z = Z0 + (iz + 0.5) * C;
    // 凸ポリゴンの内外判定
    let inside = true, sign = 0;
    for (let k = 0; k < p.v.length; k++) {
      const a = p.v[k], b = p.v[(k + 1) % p.v.length];
      const cr = (b[0] - a[0]) * (z - a[2]) - (b[2] - a[2]) * (x - a[0]);
      if (Math.abs(cr) < 1e-9) continue;
      const s = Math.sign(cr); if (sign === 0) sign = s; else if (s !== sign) { inside = false; break; }
    }
    if (inside) { grid[iz * NX + ix] = 1; hgt[iz * NX + ix] = p.v.reduce((a, v) => a + v[1], 0) / p.v.length; }
  }
}
fs.writeFileSync(__dirname + "/walk.bin", Buffer.from(grid.buffer)); fs.writeFileSync(__dirname + "/hgt.bin", Buffer.from(hgt.buffer));
fs.writeFileSync(__dirname + "/walk.json", JSON.stringify({ X0, X1, Z0, Z1, C, NX, NZ }));
// PNG(RGBA): 歩ける所を緑で半透明に。上がz大
const rows = [];
for (let r = 0; r < NZ; r++) { const iz = NZ - 1 - r; const row = Buffer.alloc(1 + NX * 4); for (let ix = 0; ix < NX; ix++) if (grid[iz * NX + ix]) row.set([60, 220, 90, 110], 1 + ix * 4); rows.push(row); }
const crc = (buf) => { let c, crcT = []; for (let n = 0; n < 256; n++) { c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crcT[n] = c >>> 0; } let x = 0xffffffff; for (const v of buf) x = crcT[(x ^ v) & 255] ^ (x >>> 8); return (x ^ 0xffffffff) >>> 0; };
const chunk = (t, d) => { const len = Buffer.alloc(4); len.writeUInt32BE(d.length); const td = Buffer.concat([Buffer.from(t), d]); const c = Buffer.alloc(4); c.writeUInt32BE(crc(td)); return Buffer.concat([len, td, c]); };
const ih = Buffer.alloc(13); ih.writeUInt32BE(NX, 0); ih.writeUInt32BE(NZ, 4); ih[8] = 8; ih[9] = 6;
fs.writeFileSync(__dirname + "/walk.png", Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk("IHDR", ih), chunk("IDAT", zlib.deflateSync(Buffer.concat(rows))), chunk("IEND", Buffer.alloc(0))]));
console.log(NX, NZ, "walkable cells", grid.reduce((a, v) => a + v, 0));
