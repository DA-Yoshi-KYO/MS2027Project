// MainSceneのNavMesh(Unityのバイナリ。中身はDetourのタイル)から、歩けるポリゴンを取り出す
const fs = require("fs");
function load(path) {
  const b = fs.readFileSync(path);
  const polys = [];
  let i = -1, tiles = 0;
  while ((i = b.indexOf("VAND", i + 1)) >= 0) {
    const o = i;
    if (b.readInt32LE(o + 4) !== 16) continue;
    const pc = b.readInt32LE(o + 20), vc = b.readInt32LE(o + 24);
    if (pc <= 0 || vc <= 0 || pc > 100000) continue;
    const V = o + 72, P = V + vc * 12;
    const vert = k => [b.readFloatLE(V + k * 12), b.readFloatLE(V + k * 12 + 4), b.readFloatLE(V + k * 12 + 8)];
    for (let p = 0; p < pc; p++) {
      const q = P + p * 32;
      const n = b[q + 28];
      if (n < 3 || n > 6) continue;
      const vs = []; for (let k = 0; k < n; k++) vs.push(vert(b.readUInt16LE(q + k * 2)));
      polys.push({ v: vs, area: b[q + 29] });
    }
    tiles++;
  }
  return { polys, tiles };
}
module.exports = { load };
if (require.main === module) {
  const { polys, tiles } = load(process.argv[2]);
  console.log("tiles", tiles, "polys", polys.length);
  const hs = {}; for (const p of polys) { const c = p.v.reduce((a, v) => [a[0] + v[0], a[1] + v[1], a[2] + v[2]], [0, 0, 0]).map(x => x / p.v.length); if (c[0] > 0 && c[2] < 0.556 * c[0]) { const k = Math.round(c[1]); hs[k] = (hs[k] || 0) + 1; } }
  console.log("生活区域の高さ別ポリゴン数", Object.entries(hs).sort((a, b) => a[0] - b[0]).map(([k, v]) => k + ":" + v).join(" "));
}
