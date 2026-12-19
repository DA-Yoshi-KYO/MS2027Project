// develop のプレハブ(入れ子・上書きも含めて)を読み、当たり判定をワールド座標で取り出す(Unityを開かずに)
// 使い方: node colliders.js [<ルートのプレハブ>] [<ref>]   → colliders.json(箱・球・カプセル・メッシュの当たり判定)
//   ルートの既定: Assets/Programmer/Prefab/Field/FieldElement/Field_Common.prefab、ref の既定: develop
// 街の地区(Area01〜03)は 2026-12-14 から別のシーン(CityArea01 など)に入っていて、ゲーム中に CS_CityAreaSlot の子に付く
//   → CS_CityAreaSlot があれば、その _sceneName のシーンを読み、シーンの根の物をスロットの子として扱う(ゲーム中と同じ位置)
const fs = require("fs"), path = require("path"), cp = require("child_process");
const ROOT = path.resolve(__dirname, "../..");
const [rootPrefab = "Assets/Programmer/Prefab/Field/FieldElement/Field_Common.prefab", REF = "develop"] = process.argv.slice(2);
const git = (args, input) => cp.execFileSync("git", args, { cwd: ROOT, input, maxBuffer: 1 << 30 });

// guid → パス(ref の .meta から)
const metas = git(["ls-tree", "-r", "--name-only", REF, "--", "Assets"]).toString().split("\n").filter(f => f.endsWith(".meta"));
const batch = git(["cat-file", "--batch"], metas.map(f => REF + ":" + f).join("\n") + "\n");
const byGuid = {};
{
  let o = 0, k = 0;
  while (o < batch.length && k < metas.length) {
    const nl = batch.indexOf(10, o), head = batch.slice(o, nl).toString().split(" "), size = +head[2];
    const body = batch.slice(nl + 1, nl + 1 + size).toString();
    const g = body.match(/^guid: (\w+)/m); if (g) byGuid[g[1]] = metas[k].slice(0, -5);
    o = nl + 1 + size + 1; k++;
  }
}
const cache = {};
const readFile = p => cache[p] ??= git(["show", REF + ":" + p]).toString();

const MASK = (1n << 63n) - 1n;
const vec = s => { const o = {}; (s || "").replace(/(\w+): (-?[\d.eE+-]+)/g, (_, k, v) => { o[k] = +v; }); return o; };
const ref = s => { const m = (s || "").match(/fileID: (-?\d+)(?:, guid: (\w+))?/); return m ? { fileID: m[1], guid: m[2] } : null; };
const field = (b, k) => (b.match(new RegExp("^  " + k + ": (.*)$", "m")) || [])[1];
const TYPES = { 1: "go", 4: "tf", 224: "tf", 65: "box", 135: "sphere", 136: "capsule", 64: "mesh", 1001: "inst", 114: "mono" };
const SLOT_SCRIPT = "Assets/Programmer/Script/GameController/CityArea/CS_CityAreaSlot.cs";
const SCENE_DIR = "Assets/Programmer/Scene/InGame/CityArea/";

// プレハブを平らにする: fileID → { kind, ... }(入れ子のプレハブの物は (instance ^ id) & MASK の番号)
const flatCache = {};
function flat(file) {
  if (flatCache[file]) return flatCache[file];
  const text = readFile(file), objs = {};
  const docs = [...text.matchAll(/--- !u!(\d+) &(-?\d+)( stripped)?\n[A-Za-z]+:\n((?:  .*\n|  \n)*)/g)];
  for (const [, t, id, stripped, b] of docs) {
    const kind = TYPES[t]; if (!kind || stripped) continue;
    if (kind === "mono") {
      const sc = ref(field(b, "m_Script"));
      if (sc && byGuid[sc.guid] === SLOT_SCRIPT) objs[id] = { kind: "slot", go: ref(field(b, "m_GameObject")).fileID, scene: (field(b, "_sceneName") || "").trim() };
    }
    else if (kind === "go") objs[id] = { kind, name: field(b, "m_Name"), active: field(b, "m_IsActive") !== "0", layer: +field(b, "m_Layer") };
    else if (kind === "tf") objs[id] = { kind, go: ref(field(b, "m_GameObject")).fileID, p: vec(field(b, "m_LocalPosition")), q: vec(field(b, "m_LocalRotation")), s: vec(field(b, "m_LocalScale")), father: ref(field(b, "m_Father")).fileID };
    else if (kind !== "inst") objs[id] = { kind, go: ref(field(b, "m_GameObject")).fileID, enabled: field(b, "m_Enabled") !== "0", trigger: field(b, "m_IsTrigger") === "1",
      c: vec(field(b, "m_Center")), size: vec(field(b, "m_Size")), r: +field(b, "m_Radius") || 0, h: +field(b, "m_Height") || 0, dir: +(field(b, "m_Direction") ?? 1), mesh: ref(field(b, "m_Mesh")), convex: field(b, "m_Convex") === "1" };
  }
  // FBXモデルを置いた所: 根の変換だけ作り、モデルの中の物(後から付けた当たり判定の持ち主)はその根にあるとみなす
  const fbxRoot = {};
  for (const [, t, id, stripped, b] of docs) {
    if (TYPES[t] !== "inst" || stripped) continue;
    const src = ref(field(b, "m_SourcePrefab")), srcFile = src && byGuid[src.guid];
    if (!srcFile || !/\.fbx$/i.test(srcFile)) continue;
    const tf = { kind: "tf", go: null, p: {}, q: {}, s: { x: 1, y: 1, z: 1 }, father: (ref((b.match(/m_TransformParent: (.*)/) || [])[1]) || { fileID: "0" }).fileID, fbx: srcFile };
    let rootId = null;
    for (const m of b.matchAll(/- target: \{fileID: (-?\d+)[^}]*\}\n\s+propertyPath: (m_LocalPosition|m_LocalRotation|m_LocalScale)\.(\w)\n\s+value: ?(.*)\n/g)) {
      if (rootId && m[1] !== rootId) continue; rootId = m[1];
      tf[{ m_LocalPosition: "p", m_LocalRotation: "q", m_LocalScale: "s" }[m[2]]][m[3]] = +m[4];
    }
    const tid = String((BigInt(id) ^ BigInt(rootId || 0)) & MASK); objs[tid] = tf; fbxRoot[id] = tid;
  }
  for (const m of text.matchAll(/--- !u!1 &(-?\d+) stripped\nGameObject:\n  m_CorrespondingSourceObject: .*\n  m_PrefabInstance: \{fileID: (-?\d+)\}/g))
    if (fbxRoot[m[2]]) objs[m[1]] = { kind: "go", name: "(fbx)", active: true, fbxTf: fbxRoot[m[2]] };
  for (const [, t, id, stripped, b] of docs) {
    if (TYPES[t] !== "inst" || stripped) continue;
    const src = ref(field(b, "m_SourcePrefab")), srcFile = src && byGuid[src.guid];
    if (!srcFile || !srcFile.endsWith(".prefab")) continue;
    const inner = flat(srcFile), P = BigInt(id), map = {};
    for (const [k, o] of Object.entries(inner)) map[k] = structuredClone(o);
    // 上書き
    const mods = b.slice(b.indexOf("m_Modifications:"));
    for (const m of mods.matchAll(/- target: \{fileID: (-?\d+)[^}]*\}\n\s+propertyPath: (.*)\n\s+value: ?(.*)\n\s+objectReference: (.*)\n/g)) {
      const o = map[m[1]]; if (!o) continue;
      const [prop, sub] = m[2].split("."), v = m[3];
      const set = (key, obj) => { if (sub) (o[key] = o[key] || {})[sub] = +v; else o[key] = obj; };
      switch (prop) {
        case "m_LocalPosition": set("p"); break; case "m_LocalRotation": set("q"); break; case "m_LocalScale": set("s"); break;
        case "m_Center": set("c"); break; case "m_Size": set("size"); break;
        case "m_Radius": o.r = +v; break; case "m_Height": o.h = +v; break; case "m_Direction": o.dir = +v; break;
        case "m_IsActive": o.active = v !== "0"; break; case "m_Enabled": o.enabled = v !== "0"; break; case "m_IsTrigger": o.trigger = v === "1"; break;
        case "m_Name": o.name = v; break; case "_sceneName": o.scene = v.trim(); break; case "m_Layer": o.layer = +v; break;
        case "m_Mesh": o.mesh = ref(m[4]); break; case "m_Convex": o.convex = v === "1"; break;
      }
    }
    const removed = new Set([...(b.match(/m_RemovedComponents:\n((?:\s+- .*\n)*)/) || ["", ""])[1].matchAll(/fileID: (-?\d+)/g)].map(x => x[1]));
    const removedGo = new Set([...(b.match(/m_RemovedGameObjects:\n((?:\s+- .*\n)*)/) || ["", ""])[1].matchAll(/fileID: (-?\d+)/g)].map(x => x[1]));
    const parent = ref(field(b, "m_TransformParent") || (b.match(/m_TransformParent: (.*)/) || [])[1]);
    const nid = k => String((P ^ BigInt(k)) & MASK);
    for (const [k, o] of Object.entries(map)) {
      if (removed.has(k) || removedGo.has(k) || removedGo.has(o.go)) continue;
      const c = { ...o };
      if (c.go) c.go = nid(c.go);
      if (c.fbxTf) c.fbxTf = nid(c.fbxTf);
      if (c.kind === "tf") c.father = c.father === "0" ? (parent ? parent.fileID : "0") : nid(c.father);
      objs[nid(k)] = c;
    }
  }
  return flatCache[file] = objs;
}

// ワールド行列
const rot = (q, v) => { const tx = 2 * (q.y * v.z - q.z * v.y), ty = 2 * (q.z * v.x - q.x * v.z), tz = 2 * (q.x * v.y - q.y * v.x); return { x: v.x + q.w * tx + q.y * tz - q.z * ty, y: v.y + q.w * ty + q.z * tx - q.x * tz, z: v.z + q.w * tz + q.x * ty - q.y * tx }; };
const objs = { ...flat(rootPrefab) };
// 街の地区のシーンを、スロットの子として足す(シーンの根はゲーム中に有効になるので、有効とみなす)
{
  const slots = Object.entries(objs).filter(([, o]) => o.kind === "slot" && o.scene);
  let n = 0;
  for (const [sid, slot] of slots) {
    const file = SCENE_DIR + slot.scene + ".unity";
    let inner; try { inner = flat(file); } catch (e) { console.warn("地区のシーンが読めません: " + file); continue; }
    const slotTf = Object.keys(objs).find(k => objs[k].kind === "tf" && objs[k].go === slot.go);
    if (!slotTf) continue;
    const P = (BigInt(sid) * 1000003n + BigInt(++n)) & MASK, nid = k => String((P ^ BigInt(k)) & MASK);
    for (const [k, o] of Object.entries(inner)) {
      const c = { ...o };
      if (c.go) c.go = nid(c.go);
      if (c.fbxTf) c.fbxTf = nid(c.fbxTf);
      if (c.kind === "tf") { if (c.father === "0") { c.father = slotTf; c.root = true; } else c.father = nid(c.father); }
      objs[nid(k)] = c;
    }
    for (const o of Object.values(objs)) if (o.kind === "tf" && o.root && o.father === slotTf && objs[o.go]) objs[o.go] = { ...objs[o.go], active: true };
    console.log("地区のシーン", slot.scene, "を足しました");
  }
}
const tfOfGo = {}; for (const [id, o] of Object.entries(objs)) { if (o.kind === "tf" && o.go) tfOfGo[o.go] = id; if (o.kind === "go" && o.fbxTf) tfOfGo[id] = o.fbxTf; }
const mat = {}, act = {};
function world(tfId) {
  if (mat[tfId]) return mat[tfId];
  const t = objs[tfId]; if (!t) return null;
  const q = { x: 0, y: 0, z: 0, w: 1, ...t.q }, s = { x: 1, y: 1, z: 1, ...t.s }, p = { x: 0, y: 0, z: 0, ...t.p };
  // 3x4 行列(列 = 各軸)
  const ax = rot(q, { x: s.x, y: 0, z: 0 }), ay = rot(q, { x: 0, y: s.y, z: 0 }), az = rot(q, { x: 0, y: 0, z: s.z });
  let m = [ax.x, ay.x, az.x, p.x, ax.y, ay.y, az.y, p.y, ax.z, ay.z, az.z, p.z];
  const go = objs[t.go]; let a = go ? go.active : true;
  const f = t.father !== "0" && world(t.father);
  if (f) { const [M, A] = f; m = mul(M, m); a = a && A; }
  return mat[tfId] = [m, a];
}
const mul = (A, B) => { const r = []; for (let i = 0; i < 3; i++) for (let j = 0; j < 4; j++) r.push(A[i * 4] * B[j] + A[i * 4 + 1] * B[4 + j] + A[i * 4 + 2] * B[8 + j] + (j === 3 ? A[i * 4 + 3] : 0)); return r; };

const out = [], census = {}, fbxTfs = Object.entries(objs).filter(([, t]) => t.kind === "tf" && t.fbx);
for (const [id, o] of Object.entries(objs)) {
  if (!["box", "sphere", "capsule", "mesh"].includes(o.kind)) continue;
  let tf = tfOfGo[o.go];
  // 入れ子のプレハブの中のFBXの物に、外のプレハブで付けた当たり判定は持ち主が分からないので、同じFBXを置いた所(1つだけの時)にあるとみなす
  if (!tf && o.kind === "mesh" && o.mesh) { const f = byGuid[o.mesh.guid], c = fbxTfs.filter(([, t]) => t.fbx === f); if (c.length === 1) tf = c[0][0]; }
  const w = tf && world(tf), go = objs[o.go];
  const key = o.kind + (o.trigger ? "(trigger)" : "") + (!o.enabled || !w || !w[1] ? "(off)" : "");
  census[key] = (census[key] || 0) + 1;
  if (!w || !w[1] || !o.enabled || o.trigger) continue;
  const e = { kind: o.kind, name: go && go.name, layer: go && go.layer, m: w[0].map(v => +v.toFixed(5)) };
  if (o.kind === "box") Object.assign(e, { c: { x: 0, y: 0, z: 0, ...o.c }, size: { x: 1, y: 1, z: 1, ...o.size } });
  else if (o.kind === "mesh") Object.assign(e, { mesh: o.mesh && { fileID: o.mesh.fileID, guid: o.mesh.guid, file: byGuid[o.mesh.guid] }, convex: o.convex });
  else Object.assign(e, { c: { x: 0, y: 0, z: 0, ...o.c }, r: o.r, h: o.h, dir: o.dir });
  out.push(e);
}
fs.writeFileSync(path.join(process.env.OUT_DIR || __dirname, "colliders.json"), JSON.stringify(out));
console.log(census);
const meshFiles = {}; for (const e of out) if (e.kind === "mesh") { const k = (e.mesh && e.mesh.file) || "(none)"; meshFiles[k] = (meshFiles[k] || 0) + 1; }
console.log(meshFiles);
