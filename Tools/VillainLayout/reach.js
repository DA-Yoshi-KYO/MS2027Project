// 歩ける格子のうち、道路の1点からつながっている所だけを残す(建物の中の離れ小島を除く)
const fs = require("fs"), zlib = require("zlib");
const g = JSON.parse(fs.readFileSync(__dirname + "/walk.json", "utf8"));
const grid = new Uint8Array(fs.readFileSync(__dirname + "/walk.bin"));
const { X0, Z0, C, NX, NZ } = g;
const idx = (x, z) => Math.floor((z - Z0) / C) * NX + Math.floor((x - X0) / C);
const seed = idx(200, -205);
if (!grid[seed]) throw new Error("seed not walkable");
const reach = new Uint8Array(NX * NZ); const q = [seed]; reach[seed] = 1;
while (q.length) { const i = q.pop(); const ix = i % NX, iz = (i / NX) | 0; for (const [dx, dz] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) { const x = ix + dx, z = iz + dz; if (x < 0 || z < 0 || x >= NX || z >= NZ) continue; const j = z * NX + x; if (grid[j] && !reach[j]) { reach[j] = 1; q.push(j); } } }
fs.writeFileSync(__dirname + "/reach.bin", Buffer.from(reach.buffer));
// 地図用PNG
const rows = [];
for (let r = 0; r < NZ; r++) { const iz = NZ - 1 - r; const row = Buffer.alloc(1 + NX * 4); for (let ix = 0; ix < NX; ix++) { const i = iz * NX + ix; if (reach[i]) row.set([60, 220, 90, 120], 1 + ix * 4); else if (grid[i]) row.set([220, 60, 60, 60], 1 + ix * 4); } rows.push(row); }
const crcT = []; for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crcT[n] = c >>> 0; }
const crc = buf => { let x = 0xffffffff; for (const v of buf) x = crcT[(x ^ v) & 255] ^ (x >>> 8); return (x ^ 0xffffffff) >>> 0; };
const chunk = (t, d) => { const len = Buffer.alloc(4); len.writeUInt32BE(d.length); const td = Buffer.concat([Buffer.from(t), d]); const c = Buffer.alloc(4); c.writeUInt32BE(crc(td)); return Buffer.concat([len, td, c]); };
const ih = Buffer.alloc(13); ih.writeUInt32BE(NX, 0); ih.writeUInt32BE(NZ, 4); ih[8] = 8; ih[9] = 6;
fs.writeFileSync(__dirname + "/walk.png", Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk("IHDR", ih), chunk("IDAT", zlib.deflateSync(Buffer.concat(rows))), chunk("IEND", Buffer.alloc(0))]));
console.log("reachable", reach.reduce((a, v) => a + v, 0), "of", grid.reduce((a, v) => a + v, 0));
