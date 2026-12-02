// 道(広い通り)と路地を分ける
// ・道の中心: 壁から STREET_WALL m 以上離れた所(広い通り・広場)
// ・道からの距離: 道の中心から、歩ける所を通って何m離れているか(street.bin)
//   → 道からの距離が大きい所 = 道から奥まった所(路地裏・建物同士の間)
// 地図用に walk.png を塗り分ける(青: 道の中心 / 緑: 道沿い / 黄: 路地(道から ALLEY_MIN m 以上))
const fs = require("fs"), zlib = require("zlib");
const STREET_WALL = 3, ALLEY_MIN = 6;
const g = JSON.parse(fs.readFileSync(__dirname + "/walk.json", "utf8"));
const { NX, NZ, C, X0, Z0 } = g;
const F = require("./field.js");
const reach = new Uint8Array(fs.readFileSync(__dirname + "/reach.bin"));
const dist = new Float32Array(NX * NZ).fill(Infinity);
const q = [];
for (let iz = 0; iz < NZ; iz++) for (let ix = 0; ix < NX; ix++) {
  const i = iz * NX + ix; if (!reach[i]) continue;
  const x = X0 + (ix + 0.5) * C, z = Z0 + (iz + 0.5) * C;
  if (F.wallDist(x, z) >= STREET_WALL) { dist[i] = 0; q.push(i); }
}
// 4近傍の幅優先(1マス = C m)
for (let h = 0; h < q.length; h++) {
  const i = q[h], ix = i % NX, iz = (i / NX) | 0;
  for (const [dx, dz] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
    const x = ix + dx, z = iz + dz; if (x < 0 || z < 0 || x >= NX || z >= NZ) continue;
    const j = z * NX + x; if (!reach[j] || dist[j] <= dist[i] + C) continue;
    dist[j] = dist[i] + C; q.push(j);
  }
}
fs.writeFileSync(__dirname + "/street.bin", Buffer.from(dist.buffer));
const rows = [];
for (let r = 0; r < NZ; r++) {
  const iz = NZ - 1 - r, row = Buffer.alloc(1 + NX * 4);
  for (let ix = 0; ix < NX; ix++) {
    const i = iz * NX + ix;
    if (!reach[i]) continue;
    const d = dist[i];
    row.set(d === 0 ? [60, 140, 255, 90] : d >= ALLEY_MIN ? [255, 220, 40, 150] : [60, 220, 90, 90], 1 + ix * 4);
  }
  rows.push(row);
}
const crcT = []; for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crcT[n] = c >>> 0; }
const crc = buf => { let x = 0xffffffff; for (const v of buf) x = crcT[(x ^ v) & 255] ^ (x >>> 8); return (x ^ 0xffffffff) >>> 0; };
const chunk = (t, d) => { const len = Buffer.alloc(4); len.writeUInt32BE(d.length); const td = Buffer.concat([Buffer.from(t), d]); const c = Buffer.alloc(4); c.writeUInt32BE(crc(td)); return Buffer.concat([len, td, c]); };
const ih = Buffer.alloc(13); ih.writeUInt32BE(NX, 0); ih.writeUInt32BE(NZ, 4); ih[8] = 8; ih[9] = 6;
fs.writeFileSync(__dirname + "/walk.png", Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk("IHDR", ih), chunk("IDAT", zlib.deflateSync(Buffer.concat(rows))), chunk("IEND", Buffer.alloc(0))]));
let alley = 0; for (let i = 0; i < NX * NZ; i++) if (reach[i] && dist[i] >= ALLEY_MIN && dist[i] < Infinity) alley++;
console.log("路地のマス", alley, "(", (alley * C * C).toFixed(0), "m²)");
