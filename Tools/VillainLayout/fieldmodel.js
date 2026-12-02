// Field.prefab を読み、ソロの生活区域のスポーン位置(陣形の悪人の位置)と、ソロの警察の巡回路(巡回ポイントを直線で結んだもの)を作る
// 他のスクリプトから require して使う
const fs = require("fs");
const root = require("path").resolve(__dirname, "../..").split("\\").join("/") + "/";   // リポジトリのルート(Tools/VillainLayout から2つ上)
const F = root + "Assets/Programmer/Prefab/Field/Field.prefab";
const SOLO = root + "Assets/Programmer/Prefab/Field/FieldElement/Field_Solo1.prefab";
const guidOf = (p) => fs.readFileSync(root + p + ".meta", "utf8").match(/guid: (\w+)/)[1];
const G = {
  solo: guidOf("Assets/Programmer/Prefab/Field/FieldElement/Field_Solo1.prefab"),
  multi: guidOf("Assets/Programmer/Prefab/Field/FieldElement/Field_Multi.prefab"),
  spawn: guidOf("Assets/Programmer/Prefab/Field/FieldElement/Villain/VillainSpawnPoint.prefab"),
  squad: guidOf("Assets/Programmer/Prefab/Field/FieldElement/Police/PoliceSquad.prefab"),
};
const SPAWN_TF = 2090143545577697338n, SPAWN_GO = 1619673295367063154n, SQUAD_TF = 2837242250856817171n;
const ROUTE_SCRIPT = "c30bbf6e0786431c9d34697813b9fb78";
const mask = 0x7fffffffffffffffn;
const xor = (a, b) => ((BigInt(a) ^ b) & mask).toString();

function parseDocs(text) {
  const docs = {};
  for (const m of text.matchAll(/--- !u!(\d+) &(-?\d+)( stripped)?\n([A-Za-z]+):\n((?:  .*\n)*)/g)) docs[m[2]] = { type: m[1], stripped: !!m[3], kind: m[4], body: m[5] };
  return docs;
}
function mods(body) {
  const out = [];
  for (const r of body.matchAll(/- target: \{fileID: (-?\d+), guid: (\w+), type: 3\}\n\s+propertyPath: (.*)\n\s+value: (.*)\n\s+objectReference: (.*)/g)) out.push({ target: r[1], guid: r[2], path: r[3], value: r[4], ref: r[5] });
  return out;
}
const vec = (s) => { const o = {}; (s || "").replace(/(\w+): (-?[\d.eE+-]+)/g, (_, k, v) => o[k] = parseFloat(v)); return o; };
const yawOf = (q) => Math.atan2(2 * (q.w * q.y + q.x * q.z), 1 - 2 * (q.y * q.y + q.x * q.x)) * 180 / Math.PI;

function load() {
  const text = fs.readFileSync(F, "utf8");
  const docs = parseDocs(text);
  const soloText = fs.readFileSync(SOLO, "utf8");
  const soloDocs = parseDocs(soloText);
  // Field_Solo1 のインスタンスと、その上書き(Solo1の中の物の位置)
  const soloInst = Object.entries(docs).find(([, d]) => d.type === "1001" && d.body.includes(`guid: ${G.solo}, type: 3}\n`) && d.body.match(new RegExp(`m_SourcePrefab: \\{fileID: 100100000, guid: ${G.solo}`)))[0];
  const soloMods = mods(docs[soloInst].body).filter(m => m.guid === G.solo);
  const soloOverride = {};
  for (const m of soloMods) (soloOverride[m.target] = soloOverride[m.target] || {})[m.path] = m.value;
  // Solo1 の中のTransformのワールド位置(回転は無い前提。ただし親の回転は yaw だけ考える)
  function soloWorld(tfId) {
    const d = soloDocs[tfId];
    if (!d) return null;
    const o = soloOverride[tfId] || {};
    const p = vec((d.body.match(/m_LocalPosition: (\{.*\})/) || [])[1]);
    const x = o["m_LocalPosition.x"] !== undefined ? +o["m_LocalPosition.x"] : p.x;
    const y = o["m_LocalPosition.y"] !== undefined ? +o["m_LocalPosition.y"] : p.y;
    const z = o["m_LocalPosition.z"] !== undefined ? +o["m_LocalPosition.z"] : p.z;
    const father = (d.body.match(/m_Father: \{fileID: (-?\d+)\}/) || [])[1];
    if (!father || father === "0") return { x, y, z };
    const pw = soloWorld(father);
    return pw ? { x: pw.x + x, y: pw.y + y, z: pw.z + z } : { x, y, z };
  }
  // Field の中の stripped Transform が、Solo1の中のどれか(無ければnull)
  function soloSourceOf(fieldTf) {
    const d = docs[fieldTf];
    if (!d || !d.stripped) return null;
    if (!d.body.includes(`guid: ${G.solo}`)) return null;
    return (d.body.match(/m_CorrespondingSourceObject: \{fileID: (-?\d+)/) || [])[1];
  }
  function instanceMods(instId, guid) {
    const r = {};
    for (const m of mods(docs[instId].body)) if (m.guid === guid) (r[m.target] = r[m.target] || {})[m.path] = m;
    return r;
  }

  // ---- スポーン位置 ----
  const metas = {};
  (function w(d) { for (const e of fs.readdirSync(d, { withFileTypes: true })) { const p = d + "/" + e.name; if (e.isDirectory()) w(p); else if (p.endsWith(".asset.meta")) metas[fs.readFileSync(p, "utf8").match(/guid: (\w+)/)[1]] = { name: e.name.replace(".asset.meta", ""), path: p.replace(".meta", "") }; } })(root + "Assets/Programmer/Database/Villain/Patrol");
  const spawns = [];
  for (const [id, d] of Object.entries(docs)) {
    if (d.type !== "1001" || !d.body.includes(`m_SourcePrefab: {fileID: 100100000, guid: ${G.spawn}`)) continue;
    const parentTf = (d.body.match(/m_TransformParent: \{fileID: (-?\d+)\}/) || [])[1];
    const src = soloSourceOf(parentTf);
    if (!src) continue;   // ソロ以外
    const pw = soloWorld(src) || { x: 0, y: 0, z: 0 };
    const m = instanceMods(id, G.spawn)[SPAWN_TF.toString()] || {};
    const get = (k, def) => m[k] ? +m[k].value : def;
    const local = { x: get("m_LocalPosition.x", 0), y: get("m_LocalPosition.y", 0), z: get("m_LocalPosition.z", 0) };
    const q = { x: get("m_LocalRotation.x", 0), y: get("m_LocalRotation.y", 0), z: get("m_LocalRotation.z", 0), w: get("m_LocalRotation.w", 1) };
    const nameMod = mods(d.body).find(x => x.path === "m_Name");
    const goId = xor(id, SPAWN_GO);
    let pattern = null, compId = null;
    for (const [cid, cd] of Object.entries(docs)) {
      if (cd.type !== "114" || !cd.body.includes(`m_GameObject: {fileID: ${goId}}`) || !cd.body.includes(ROUTE_SCRIPT)) continue;
      compId = cid;
      const g = (cd.body.match(/_pattern: \{fileID: 11400000, guid: (\w+)/) || [])[1];
      pattern = g ? (metas[g] || { name: "(無い " + g + ")" }) : null;
    }
    spawns.push({ inst: id, name: nameMod ? nameMod.value : id, parentSrc: src, pos: { x: pw.x + local.x, y: pw.y + local.y, z: pw.z + local.z }, yaw: yawOf(q), pattern, compId, goId });
  }

  // ---- 警察(ソロ) ----
  const statusView = {};
  for (const f of fs.readdirSync(root + "Assets/Programmer/Database/Police")) {
    if (!f.endsWith(".asset")) continue;
    const t = fs.readFileSync(root + "Assets/Programmer/Database/Police/" + f, "utf8");
    const v = t.match(/_viewDistance: ([\d.]+)/);
    if (v) statusView[guidOf("Assets/Programmer/Database/Police/" + f)] = { name: f, view: +v[1] };
  }
  const defaultStatus = (fs.readFileSync(root + "Assets/Programmer/Prefab/Field/FieldElement/Police/PoliceSquad.prefab", "utf8").match(/_memberStatuses:\n((?:  - .*\n)*)/)[1].match(/guid: (\w+)/g) || []).map(s => s.slice(6));
  // Field の中の(追加された)Transformの子
  const childrenOf = {};
  for (const [id, d] of Object.entries(docs)) {
    if (d.type !== "4" || d.stripped) continue;
    const father = (d.body.match(/m_Father: \{fileID: (-?\d+)\}/) || [])[1];
    (childrenOf[father] = childrenOf[father] || []).push({ id, pos: vec((d.body.match(/m_LocalPosition: (\{.*\})/) || [])[1]), go: (d.body.match(/m_GameObject: \{fileID: (-?\d+)\}/) || [])[1] });
  }
  const routes = [];
  for (const [id, d] of Object.entries(docs)) {
    if (d.type !== "1001" || !d.body.includes(`m_SourcePrefab: {fileID: 100100000, guid: ${G.squad}`)) continue;
    const parentTf = (d.body.match(/m_TransformParent: \{fileID: (-?\d+)\}/) || [])[1];
    const src = soloSourceOf(parentTf);
    if (!src) continue;   // ソロ以外
    const pw = soloWorld(src) || { x: 0, y: 0, z: 0 };
    const all = mods(d.body).filter(m => m.guid === G.squad);
    const tfm = {}; for (const m of all) if (m.target === SQUAD_TF.toString()) tfm[m.path] = +m.value;
    const sq = { x: pw.x + (tfm["m_LocalPosition.x"] || 0), y: pw.y + (tfm["m_LocalPosition.y"] || 0), z: pw.z + (tfm["m_LocalPosition.z"] || 0) };
    const yaw = yawOf({ x: tfm["m_LocalRotation.x"] || 0, y: tfm["m_LocalRotation.y"] || 0, z: tfm["m_LocalRotation.z"] || 0, w: tfm["m_LocalRotation.w"] !== undefined ? tfm["m_LocalRotation.w"] : 1 }) * Math.PI / 180;
    const name = (all.find(m => m.path === "m_Name") || {}).value || id;
    // 視界: メンバーのステータス(上書きがあればそれ)
    const statuses = [...defaultStatus];
    for (const m of all) { const r = m.path.match(/_memberStatuses\.Array\.data\[(\d+)\]/); if (r) { const g = (m.ref.match(/guid: (\w+)/) || [])[1]; if (g) statuses[+r[1]] = g; } }
    const size = all.find(m => m.path === "_memberStatuses.Array.size");
    if (size) statuses.length = +size.value;
    const view = Math.max(...statuses.map(g => (statusView[g] || { view: 10 }).view));
    // 巡回ポイント = Field で追加された子(並び順は Transform の m_Children の順)
    const squadTf = xor(id, SQUAD_TF);
    const strippedTf = Object.keys(docs).find(k => docs[k].stripped && docs[k].type === "4" && docs[k].body.includes(`m_PrefabInstance: {fileID: ${id}}`));
    const kids = childrenOf[strippedTf || squadTf] || [];
    // 追加順(m_AddedGameObjects の並び)に並べる
    const order = [...d.body.matchAll(/addedObject: \{fileID: (-?\d+)\}/g)].map(x => x[1]);
    kids.sort((a, b) => order.indexOf(a.id) - order.indexOf(b.id));
    const pts = kids.map(k => ({ x: sq.x + Math.cos(yaw) * k.pos.x + Math.sin(yaw) * k.pos.z, y: sq.y + k.pos.y, z: sq.z - Math.sin(yaw) * k.pos.x + Math.cos(yaw) * k.pos.z }));
    if (pts.length === 0) continue;
    routes.push({ name, points: pts, view, statuses: statuses.map(g => (statusView[g] || {}).name) });
  }
  return { text, docs, spawns, routes, metas };
}

// 陣形の悪人の位置(スポーン位置の向きで回す)
function memberPositions(spawn, patternText) {
  const out = [];
  const yaw = spawn.yaw * Math.PI / 180;
  const add = (lx, lz, label, ly = 0) => out.push({ x: spawn.pos.x + Math.cos(yaw) * lx + Math.sin(yaw) * lz, y: spawn.pos.y + ly, z: spawn.pos.z - Math.sin(yaw) * lx + Math.cos(yaw) * lz, label });
  if (!patternText) { add(0, 0, "スポーン位置", -6.2); return out; }
  const ex = patternText.split("_executors:")[1] || "";
  for (const m of ex.matchAll(/- _localPosition: \{x: (-?[\d.eE+-]+), y: (-?[\d.eE+-]+), z: (-?[\d.eE+-]+)\}\n\s+_angle: (-?[\d.]+)\n\s+_motion: (\d)/g)) add(+m[1], +m[3], m[5] === "4" ? "見張り" : "実行役", +m[2]);
  const rt = (patternText.split("_executors:")[0].split("_routes:")[1]) || "";
  for (const m of rt.matchAll(/- _localPosition: \{x: (-?[\d.eE+-]+), y: (-?[\d.eE+-]+), z: (-?[\d.eE+-]+)\}/g)) add(+m[1], +m[3], "巡回", +m[2]);
  return out;
}

// 点から巡回路(折れ線、最後は最初へ戻る)までの水平距離
function distToRoute(p, route, heightLimit = 4) {
  let best = Infinity, at = null;
  const pts = route.points;
  for (let i = 0; i < pts.length; i++) {
    const a = pts[i], b = pts[(i + 1) % pts.length];
    if (pts.length === 1 && i > 0) break;
    const abx = b.x - a.x, abz = b.z - a.z, len2 = abx * abx + abz * abz;
    const t = len2 > 0 ? Math.max(0, Math.min(1, ((p.x - a.x) * abx + (p.z - a.z) * abz) / len2)) : 0;
    const cx = a.x + abx * t, cz = a.z + abz * t, cy = a.y + (b.y - a.y) * t;
    if (Math.abs(cy - p.y) > heightLimit) continue;
    const d = Math.hypot(p.x - cx, p.z - cz);
    if (d < best) { best = d; at = { x: cx, z: cz }; }
  }
  return { d: best, at };
}

function sectorOf(x, z) {
  const sectors = [[60.942596, "生活"], [179.41002, "エネルギー"], [300.12466, "インフラ"]];
  const a = (Math.atan2(x, z) * 180 / Math.PI + 360) % 360;
  let f = null; for (const s of sectors) if (s[0] <= a) f = s; return (f || sectors[2])[1];
}

module.exports = { load, memberPositions, distToRoute, sectorOf, root, F };
