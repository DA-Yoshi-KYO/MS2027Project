// インフラ区域の建物(area01_fetch_pointcloud)の当たり判定の箱を、背景モデルと同じ形式(.tri)で書き出す
// (この区域だけ、建物が背景モデルではなく、箱の当たり判定を持つプレハブで作られているため)
// 使い方: node export_boxes.js <export_mesh.py の出力フォルダ>
const fs = require("fs"), path = require("path");
const ROOT = path.resolve(__dirname, "../..").split("\\").join("/") + "/";
const DIR = ROOT + "Assets/Designer/Prefab/Background/area01_fetch_pointcloud/";
const num = s => { const o = {}; (s || "").replace(/(\w+): (-?[\d.eE+-]+)/g, (_, k, v) => { o[k] = +v; }); return o; };
const rot = (q, v) => { const tx = 2 * (q.y * v.z - q.z * v.y), ty = 2 * (q.z * v.x - q.x * v.z), tz = 2 * (q.x * v.y - q.y * v.x); return { x: v.x + q.w * tx + q.y * tz - q.z * ty, y: v.y + q.w * ty + q.z * tx - q.x * tz, z: v.z + q.w * tz + q.x * ty - q.y * tx }; };
const apply = (t, v) => { const r = rot(t.q, { x: v.x * t.s.x, y: v.y * t.s.y, z: v.z * t.s.z }); return { x: r.x + t.p.x, y: r.y + t.p.y, z: r.z + t.p.z }; };

const byGuid = {};
for (const f of fs.readdirSync(DIR + "Area_01")) if (f.endsWith(".prefab.meta")) byGuid[fs.readFileSync(DIR + "Area_01/" + f, "utf8").match(/guid: (\w+)/)[1]] = DIR + "Area_01/" + f.replace(".meta", "");
const out = []; let buildings = 0, boxes = 0;
const top = fs.readFileSync(DIR + "area01_fetch_pointcloud.prefab", "utf8");
for (const inst of top.matchAll(/--- !u!1001 &-?\d+\nPrefabInstance:\n((?:  .*\n)*)/g)) {
  const file = byGuid[(inst[1].match(/m_SourcePrefab: \{fileID: -?\d+, guid: (\w+)/) || [])[1]]; if (!file) continue;
  const over = {};
  for (const m of inst[1].matchAll(/target: \{fileID: (-?\d+).*\n\s+propertyPath: (m_LocalPosition|m_LocalRotation|m_LocalScale|m_IsActive)\.?(\w?)\n\s+value: (.*)\n/g)) ((over[m[1]] = over[m[1]] || {})[m[2]] = over[m[1]][m[2]] || {})[m[3] || "v"] = +m[4];
  const docs = {};
  for (const m of fs.readFileSync(file, "utf8").matchAll(/--- !u!(\d+) &(-?\d+)\n[A-Za-z]+:\n((?:  .*\n)*)/g)) if (["1", "4", "65"].includes(m[1])) docs[m[2]] = { type: m[1], body: m[3] };
  const tfOf = {};
  for (const [id, d] of Object.entries(docs)) if (d.type === "4") tfOf[(d.body.match(/m_GameObject: \{fileID: (-?\d+)/) || [])[1]] = id;
  const tf = id => {
    const b = docs[id].body, o = over[id] || {}, f = k => num((b.match(new RegExp(k + ": (\\{.*\\})")) || [])[1]);
    return { p: { ...f("m_LocalPosition"), ...o.m_LocalPosition }, q: { ...f("m_LocalRotation"), ...o.m_LocalRotation }, s: { ...f("m_LocalScale"), ...o.m_LocalScale }, father: (b.match(/m_Father: \{fileID: (-?\d+)/) || [])[1] };
  };
  buildings++;
  for (const d of Object.values(docs)) {
    if (d.type !== "65" || /m_IsTrigger: 1|m_Enabled: 0/.test(d.body)) continue;
    const size = num((d.body.match(/m_Size: (\{.*\})/) || [])[1]), c = num((d.body.match(/m_Center: (\{.*\})/) || [])[1]);
    const chain = []; for (let id = tfOf[(d.body.match(/m_GameObject: \{fileID: (-?\d+)/) || [])[1]]; id && id !== "0" && docs[id];) { const t = tf(id); chain.push(t); id = t.father; }
    const v = []; for (const y of [-.5, .5]) for (const [x, z] of [[-.5, -.5], [.5, -.5], [.5, .5], [-.5, .5]]) v.push(chain.reduce((p, t) => apply(t, p), { x: c.x + size.x * x, y: c.y + size.y * y, z: c.z + size.z * z }));
    for (let k = 0; k < 4; k++) { const a = v[k], b = v[(k + 1) % 4], e = v[k + 4], f = v[(k + 1) % 4 + 4]; for (const t of [[a, b, f], [a, f, e]]) for (const p of t) out.push(p.x / 100, p.y / 100, p.z / 100); }
    boxes++;
  }
}
fs.writeFileSync(path.join(process.argv[2], "Area_01_Boxes.tri"), Buffer.from(new Float32Array(out).buffer));
console.log("建物", buildings, "/ 箱", boxes);
