// plan.json(悪人)と police.json(警察)を Field.prefab とパターンに書き込む(第2版)
// 悪人
// ・生活区域のスポーン位置を、グループの数だけ残して動かす(近い順に割り当てる)。残りのスポーン位置は消す(使っていたパターンのアセットも消す)
// ・パターン: 実行役・見張りは executors、巡回はルート(往復。外の端で止まる)
// 警察
// ・police.json の removed のスクワッドを消し、routes のスクワッドを足す(Field_Solo1 の警察のフォルダの子。最初の角がスクワッドの位置)
const fs = require("fs");
const crypto = require("crypto");
const M = require("./fieldmodel.js");
// SECTOR=エネルギー PLAN=plan_energy.json node apply2.js --villains   で、別の区域の悪人を書き込む
const SECTOR = process.env.SECTOR || "生活";
const plan = JSON.parse(fs.readFileSync(__dirname + "/" + (process.env.PLAN || "plan.json"), "utf8"));
// --villains を付けると、悪人だけを書き込む(警察は今のまま)
const police = process.argv.includes("--villains") ? { removed: [], routes: [] } : JSON.parse(fs.readFileSync(__dirname + "/police.json", "utf8"));
const PATROL_DIR = M.root + "Assets/Programmer/Database/Villain/Patrol/";
const SPAWN_GUID = "9f7d9a4cb1aaeba47bbf9df04089b09e", SPAWN_TF = "2090143545577697338";
const PATTERN_SCRIPT = "fa4b329add8b2ab489f636ec9ceceace";
const SOLO_GUID = "f8e5159f84c79584c9e9b8d15cc30fc5";
const SQUAD_GUID = "3a1525f6613b7f64687d2321f2092576", SQUAD_TF = "2837242250856817171", SQUAD_GO = "6829286654409897621", SQUAD_COMP = "1342235061073219890";
const POLICE_FOLDER_SRC = "317576957044504030", POLICE_FOLDER_TF = "3193197062312598387";
const STATUS_GUID = "047b3aaf3c777874096d259e0127665b";
const palette = ["{r: 0.8392157, g: 0.27058825, b: 0.23137255, a: 1}", "{r: 0.18431373, g: 0.43529412, b: 0.8392157, a: 1}"];

const { spawns, docs, routes: oldRoutes } = M.load();
let text = fs.readFileSync(M.F, "utf8");
const newId = () => BigInt.asUintN(63, BigInt("0x" + crypto.randomBytes(8).toString("hex"))).toString();
const fmt = v => { const r = Math.round(v * 1000) / 1000; return Object.is(r, -0) ? "0" : String(r); };
const vec = (x, y, z) => `{x: ${fmt(x)}, y: ${fmt(y)}, z: ${fmt(z)}}`;
const norm = a => Math.round((((a % 360) + 540) % 360 - 180) * 10) / 10;
const report = [];

// ---- ドキュメントの削除 ----
function removeDoc(id) {
  const re = new RegExp(`--- !u!\\d+ &${id}( stripped)?\\n[A-Za-z]+:\\n(?:  .*\\n)*`);
  if (!re.test(text)) throw new Error("ドキュメントが無い: " + id);
  text = text.replace(re, "");
}
// Field_Solo1 のインスタンスの m_AddedGameObjects から、addedObject の行を消す
function removeAddedEntry(addedId) {
  const re = new RegExp(`    - targetCorrespondingSourceObject: \\{fileID: -?\\d+, guid: ${SOLO_GUID}, type: 3\\}\\n      insertIndex: -?\\d+\\n      addedObject: \\{fileID: ${addedId}\\}\\n`);
  if (!re.test(text)) throw new Error("追加の登録が無い: " + addedId);
  text = text.replace(re, "");
}
const strippedOf = inst => Object.entries(docs).filter(([, d]) => d.stripped && d.body.includes(`m_PrefabInstance: {fileID: ${inst}}`)).map(([k, d]) => ({ id: k, type: d.type }));

// ================= 悪人 =================
const life = spawns.filter(s => M.sectorOf(s.pos.x, s.pos.z) === SECTOR);
// スポーン位置の高さ(区域の中で一番多い高さ)。駅の上など、高い所にあったスポーン位置は、この高さに下ろす(悪人は地面に置くため)
const heights = {}; for (const s of life) { const k = s.pos.y.toFixed(1); heights[k] = (heights[k] || 0) + 1; }
const baseY = +Object.entries(heights).sort((a, b) => b[1] - a[1])[0][0];
if (life.length < plan.groups.length) throw new Error(`スポーン位置が足りない: ${life.length} < ${plan.groups.length}`);
const pairs = [];
for (const s of life) for (const g of plan.groups) pairs.push([Math.hypot(s.pos.x - g.c[0], s.pos.z - g.c[1]), s, g]);
pairs.sort((a, b) => a[0] - b[0]);
const assign = new Map(), used = new Set();
for (const [, s, g] of pairs) { if (assign.has(s) || used.has(g)) continue; assign.set(s, g); used.add(g); }

function getMod(instId, prop) {
  const m = text.match(new RegExp(`--- !u!1001 &${instId}\\nPrefabInstance:\\n(?:  .*\\n)*?    - target: \\{fileID: ${SPAWN_TF}, guid: ${SPAWN_GUID}, type: 3\\}\\n      propertyPath: ${prop.replace(".", "\\.")}\\n      value: (.*)`));
  if (!m) throw new Error(`上書きが無い: ${instId} ${prop}`);
  return m[1];
}
function setMod(instId, prop, value) {
  const re = new RegExp(`(--- !u!1001 &${instId}\\nPrefabInstance:\\n(?:  .*\\n)*?    - target: \\{fileID: ${SPAWN_TF}, guid: ${SPAWN_GUID}, type: 3\\}\\n      propertyPath: ${prop.replace(".", "\\.")}\\n      value: )(.*)`);
  if (!re.test(text)) throw new Error(`上書きが無い: ${instId} ${prop}`);
  text = text.replace(re, (_, h) => h + value);
}
function patternYaml(name, g, spawnPos) {
  const ly = y => (isFinite(y) ? y : 0.05) - spawnPos.y;
  const lx = x => x - spawnPos.x, lz = z => z - spawnPos.z;
  const execs = g.m.filter(m => m.t !== "patrol"), patrols = g.m.filter(m => m.t === "patrol");
  let y = `%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_GameObject: {fileID: 0}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {fileID: 11500000, guid: ${PATTERN_SCRIPT}, type: 3}
  m_Name: ${name}
  m_EditorClassIdentifier: Assembly-CSharp::CSO_VillainPatrolPattern
`;
  if (!patrols.length) y += `  _routes: []\n`;
  else {
    y += `  _routes:\n`;
    patrols.forEach((m, i) => {
      const [S, Fp] = m.route;
      y += `  - _color: ${palette[i % palette.length]}
    _loopMode: 1
    _speed: ${fmt(m.speed)}
    _startAngle: ${norm(m.yaw)}
    _points:
    - _localPosition: ${vec(lx(S[0]), ly(S[2]), lz(S[1]))}
      _actions:
      - _type: 0
        _seconds: ${fmt(m.stopNear)}
        _angle: 0
    - _localPosition: ${vec(lx(Fp[0]), ly(Fp[2]), lz(Fp[1]))}
      _actions:
      - _type: 0
        _seconds: ${fmt(m.stopFar)}
        _angle: 0
    _formation:
      _followerCount: 0
      _shape: 1
      _spacing: 1.5
`;
    });
  }
  if (!execs.length) y += `  _executors: []\n`;
  else {
    y += `  _executors:\n`;
    for (const m of execs) y += `  - _localPosition: ${vec(lx(m.x), ly(m.y), lz(m.z))}
    _angle: ${norm(m.yaw)}
    _motion: ${m.t === "guard" ? 4 : 0}
    _carryLocalPosition: ${vec(lx(m.x), ly(m.y), lz(m.z) + 5)}
`;
  }
  return y;
}

const deletedPatterns = [];
for (const s of life) {
  const g = assign.get(s);
  if (!g) {
    // 使わないスポーン位置を消す(インスタンス・stripped・巡回のコンポーネント・Field_Solo1への追加の登録)
    const stripped = strippedOf(s.inst);
    const tf = stripped.find(x => x.type === "4");
    if (tf) removeAddedEntry(tf.id);
    for (const x of stripped) removeDoc(x.id);
    if (s.compId) removeDoc(s.compId);
    removeDoc(s.inst);
    if (s.pattern && s.pattern.path && fs.existsSync(s.pattern.path)) deletedPatterns.push(s.pattern.path);
    report.push(`${s.name}: 消した`);
    continue;
  }
  const parent = { x: s.pos.x - +getMod(s.inst, "m_LocalPosition.x"), z: s.pos.z - +getMod(s.inst, "m_LocalPosition.z") };
  setMod(s.inst, "m_LocalPosition.x", fmt(g.c[0] - parent.x));
  setMod(s.inst, "m_LocalPosition.z", fmt(g.c[1] - parent.z));
  let spawnY = s.pos.y;
  if (Math.abs(spawnY - baseY) > 3) {
    setMod(s.inst, "m_LocalPosition.y", fmt(baseY - (s.pos.y - +getMod(s.inst, "m_LocalPosition.y"))));
    spawnY = baseY;
  }
  if (!s.pattern || !s.pattern.path) throw new Error("パターンが無い: " + s.name);
  const name = (fs.readFileSync(s.pattern.path, "utf8").match(/m_Name: (.*)/) || [])[1] || s.pattern.name;
  fs.writeFileSync(s.pattern.path, patternYaml(name, g, { x: g.c[0], y: spawnY, z: g.c[1] }));
  const roles = { exec: 0, guard: 0, patrol: 0 }; for (const m of g.m) roles[m.t]++;
  report.push(`${s.name} → ${g.name} (${g.c.map(v => v.toFixed(1)).join(", ")}) 実行役${roles.exec} 見張り${roles.guard} 巡回${roles.patrol}`);
}

// ================= 警察 =================
// 警察のフォルダのワールドでの位置(今のスクワッドの位置から求める)
let folderOffset = null;
for (const [id, d] of Object.entries(docs)) {
  if (d.type !== "1001" || !d.body.includes(`m_TransformParent: {fileID: ${POLICE_FOLDER_TF}}`)) continue;
  const name = (d.body.match(/propertyPath: m_Name\n\s+value: (.*)/) || [])[1];
  const r = oldRoutes.find(o => o.name === name); if (!r) continue;
  const lx = +(d.body.match(new RegExp(`target: \\{fileID: ${SQUAD_TF}, guid: ${SQUAD_GUID}, type: 3\\}\\n      propertyPath: m_LocalPosition\\.x\\n      value: (.*)`)) || [])[1];
  const lz = +(d.body.match(new RegExp(`target: \\{fileID: ${SQUAD_TF}, guid: ${SQUAD_GUID}, type: 3\\}\\n      propertyPath: m_LocalPosition\\.z\\n      value: (.*)`)) || [])[1];
  const ly = +(d.body.match(new RegExp(`target: \\{fileID: ${SQUAD_TF}, guid: ${SQUAD_GUID}, type: 3\\}\\n      propertyPath: m_LocalPosition\\.y\\n      value: (.*)`)) || [])[1];
  if (!isFinite(lx) || !isFinite(lz)) continue;
  folderOffset = { x: r.points[0].x - lx, y: r.points[0].y - (isFinite(ly) ? ly : 0), z: r.points[0].z - lz };
  break;
}
if (!folderOffset) throw new Error("警察のフォルダの位置が分からない");

// 消す
for (const name of police.removed) {
  const inst = Object.entries(docs).find(([, d]) => d.type === "1001" && d.body.includes(`m_TransformParent: {fileID: ${POLICE_FOLDER_TF}}`) && new RegExp(`propertyPath: m_Name\\n\\s+value: ${name.replace(/[()]/g, "\\$&")}\\n`).test(d.body));
  if (!inst) throw new Error("スクワッドが無い: " + name);
  const [instId, d] = inst;
  const added = [...d.body.matchAll(/addedObject: \{fileID: (-?\d+)\}/g)].map(x => x[1]);   // 巡回ポイントのTransform
  for (const tfId of added) {
    const go = (docs[tfId].body.match(/m_GameObject: \{fileID: (-?\d+)\}/) || [])[1];
    removeDoc(tfId); if (go) removeDoc(go);
  }
  const stripped = strippedOf(instId);
  const tf = stripped.find(x => x.type === "4");
  if (tf) removeAddedEntry(tf.id);
  for (const x of stripped) removeDoc(x.id);
  removeDoc(instId);
  report.push(`${name}: 消した(巡回ポイント${added.length})`);
}

// 足す
let addDocs = "", soloEntries = "";
for (const r of police.routes) {
  const inst = newId(), strippedTf = newId();
  const root = r.pts[0];
  const local = { x: root[0] - folderOffset.x, y: root[2] - folderOffset.y, z: root[1] - folderOffset.z };
  const mod = (target, prop, value, ref = "{fileID: 0}") => `    - target: {fileID: ${target}, guid: ${SQUAD_GUID}, type: 3}\n      propertyPath: ${prop}\n      value: ${value}\n      objectReference: ${ref}\n`;
  let added = "", pointDocs = "";
  r.pts.forEach((p, i) => {
    const go = newId(), tf = newId();
    added += `    - targetCorrespondingSourceObject: {fileID: ${SQUAD_TF}, guid: ${SQUAD_GUID}, type: 3}\n      insertIndex: -1\n      addedObject: {fileID: ${tf}}\n`;
    pointDocs += `--- !u!1 &${go}\nGameObject:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  serializedVersion: 6\n  m_Component:\n  - component: {fileID: ${tf}}\n  m_Layer: 0\n  m_Name: RoadPatrolPoint_${String(i).padStart(3, "0")}\n  m_TagString: Untagged\n  m_Icon: {fileID: 0}\n  m_NavMeshLayer: 0\n  m_StaticEditorFlags: 0\n  m_IsActive: 1\n`;
    pointDocs += `--- !u!4 &${tf}\nTransform:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  m_GameObject: {fileID: ${go}}\n  serializedVersion: 2\n  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}\n  m_LocalPosition: ${vec(p[0] - root[0], p[2] - root[2], p[1] - root[1])}\n  m_LocalScale: {x: 1, y: 1, z: 1}\n  m_ConstrainProportionsScale: 0\n  m_Children: []\n  m_Father: {fileID: ${strippedTf}}\n  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}\n`;
  });
  addDocs += `--- !u!1001 &${inst}\nPrefabInstance:\n  m_ObjectHideFlags: 0\n  serializedVersion: 2\n  m_Modification:\n    serializedVersion: 3\n    m_TransformParent: {fileID: ${POLICE_FOLDER_TF}}\n    m_Modifications:\n`
    + mod(SQUAD_COMP, "_spreadPatrol", "1")
    + mod(SQUAD_COMP, "_memberStatuses.Array.size", "2")
    + mod(SQUAD_COMP, "'_memberStatuses.Array.data[1]'", "", `{fileID: 11400000, guid: ${STATUS_GUID}, type: 2}`)
    + mod(SQUAD_TF, "m_LocalPosition.x", fmt(local.x)) + mod(SQUAD_TF, "m_LocalPosition.y", fmt(local.y)) + mod(SQUAD_TF, "m_LocalPosition.z", fmt(local.z))
    + mod(SQUAD_TF, "m_LocalRotation.w", "1") + mod(SQUAD_TF, "m_LocalRotation.x", "-0") + mod(SQUAD_TF, "m_LocalRotation.y", "-0") + mod(SQUAD_TF, "m_LocalRotation.z", "-0")
    + mod(SQUAD_TF, "m_LocalEulerAnglesHint.x", "0") + mod(SQUAD_TF, "m_LocalEulerAnglesHint.y", "0") + mod(SQUAD_TF, "m_LocalEulerAnglesHint.z", "0")
    + mod(SQUAD_GO, "m_Name", r.name)
    + `    m_RemovedComponents: []\n    m_RemovedGameObjects: []\n    m_AddedGameObjects:\n${added}    m_AddedComponents: []\n  m_SourcePrefab: {fileID: 100100000, guid: ${SQUAD_GUID}, type: 3}\n`;
  addDocs += `--- !u!4 &${strippedTf} stripped\nTransform:\n  m_CorrespondingSourceObject: {fileID: ${SQUAD_TF}, guid: ${SQUAD_GUID}, type: 3}\n  m_PrefabInstance: {fileID: ${inst}}\n  m_PrefabAsset: {fileID: 0}\n`;
  addDocs += pointDocs;
  soloEntries += `    - targetCorrespondingSourceObject: {fileID: ${POLICE_FOLDER_SRC}, guid: ${SOLO_GUID}, type: 3}\n      insertIndex: -1\n      addedObject: {fileID: ${strippedTf}}\n`;
  report.push(`${r.name}: 足した(角${r.pts.length}・周${r.perimeter}m)`);
}
// Field_Solo1 のインスタンスの m_AddedGameObjects の最後に登録する
const soloInstId = Object.entries(docs).find(([, d]) => d.type === "1001" && new RegExp(`m_SourcePrefab: \\{fileID: 100100000, guid: ${SOLO_GUID}`).test(d.body))[0];
{
  const docRe = new RegExp(`(--- !u!1001 &${soloInstId}\\nPrefabInstance:\\n(?:  .*\\n)*?)(    m_AddedComponents:)`);
  if (!docRe.test(text)) throw new Error("Field_Solo1 のインスタンスが無い");
  text = text.replace(docRe, (_, a, b) => a + soloEntries + b);
}
text = text.replace(/\n$/, "\n") + addDocs;
fs.writeFileSync(M.F, text);
for (const p of deletedPatterns) { fs.unlinkSync(p); if (fs.existsSync(p + ".meta")) fs.unlinkSync(p + ".meta"); }
console.log(report.join("\n"));
console.log(`パターンを消した: ${deletedPatterns.length}`);
