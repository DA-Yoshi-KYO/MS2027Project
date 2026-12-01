// plan.json の配置を、Field.prefab(生活区域のスポーン位置の位置)とパターンのアセット(実行役・見張り)に書き込む
// ・スポーン位置はグループの中心へ動かす(向きは0のまま)。パターンの位置はスポーン位置からの相対
// ・巡回(ルート)は無し。実行役(犯罪モーション: エリアに合わせる = 生活区域は蹴る)と見張り
// ・パターンが無いスポーン位置には、巡回のコンポーネントとパターンのアセットを足す
const fs = require("fs");
const crypto = require("crypto");
const M = require("./fieldmodel.js");
const plan = JSON.parse(fs.readFileSync(__dirname + "/plan.json", "utf8"));
const PATROL_DIR = M.root + "Assets/Programmer/Database/Villain/Patrol/";
const SPAWN_GUID = "9f7d9a4cb1aaeba47bbf9df04089b09e", SPAWN_TF = "2090143545577697338", SPAWN_GO = "1619673295367063154";
const ROUTE_SCRIPT = "c30bbf6e0786431c9d34697813b9fb78", PATTERN_SCRIPT = "fa4b329add8b2ab489f636ec9ceceace";

const { spawns, docs } = M.load();
let text = fs.readFileSync(M.F, "utf8");
const life = spawns.filter(s => M.sectorOf(s.pos.x, s.pos.z) === "生活");
if (life.length !== plan.groups.length) throw new Error(`数が合わない: スポーン位置${life.length} / グループ${plan.groups.length}`);

// ---- 近い順に割り当てる ----
const pairs = [];
for (const s of life) for (const g of plan.groups) pairs.push([Math.hypot(s.pos.x - g.c[0], s.pos.z - g.c[1]), s, g]);
pairs.sort((a, b) => a[0] - b[0]);
const used = new Set(), assign = new Map();
for (const [, s, g] of pairs) { if (assign.has(s) || used.has(g)) continue; assign.set(s, g); used.add(g); }

const fmt = v => { const r = Math.round(v * 1000) / 1000; return Object.is(r, -0) ? "0" : String(r); };
const vec = (x, y, z) => `{x: ${fmt(x)}, y: ${fmt(y)}, z: ${fmt(z)}}`;
const norm = a => { let d = ((a % 360) + 540) % 360 - 180; return Math.round(d * 10) / 10; };

function patternYaml(name, members, spawnY) {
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
  _routes: []
  _executors:
`;
  for (const m of members) {
    const ly = (isFinite(m.y) ? m.y : 0.05) - spawnY;
    y += `  - _localPosition: ${vec(m.lx, ly, m.lz)}
    _angle: ${norm(m.yaw)}
    _motion: ${m.t === "guard" ? 4 : 0}
    _carryLocalPosition: ${vec(m.lx, ly, m.lz + 5)}
`;
  }
  return y;
}

function setMod(instId, prop, value) {
  const re = new RegExp(`(--- !u!1001 &${instId}\\nPrefabInstance:\\n(?:  .*\\n)*?    - target: \\{fileID: ${SPAWN_TF}, guid: ${SPAWN_GUID}, type: 3\\}\\n      propertyPath: ${prop.replace(".", "\\.")}\\n      value: )(.*)`);
  if (!re.test(text)) throw new Error(`上書きが無い: ${instId} ${prop}`);
  text = text.replace(re, (_, h) => h + value);
}

const report = [];
for (const s of life) {
  const g = assign.get(s);
  // 親(エリアのフォルダ)からの相対で、x・zだけ動かす
  const parent = { x: s.pos.x - +getMod(s.inst, "m_LocalPosition.x"), z: s.pos.z - +getMod(s.inst, "m_LocalPosition.z") };
  setMod(s.inst, "m_LocalPosition.x", fmt(g.c[0] - parent.x));
  setMod(s.inst, "m_LocalPosition.z", fmt(g.c[1] - parent.z));
  const members = g.m.map(m => ({ ...m, lx: m.x - g.c[0], lz: m.z - g.c[1] }));

  let patternPath, patternName;
  if (s.pattern && s.pattern.path) {
    patternPath = s.pattern.path;
    patternName = (fs.readFileSync(patternPath, "utf8").match(/m_Name: (.*)/) || [])[1] || s.pattern.name;
  } else {
    // パターンが無い: アセットと巡回のコンポーネントを足す
    // 同じ名前のアセットが既にあれば(別の物が使っている)、後ろに番号を付ける
    const base = "DB_VillainPatrol_" + s.name.replace(/ \d+$/, "");
    patternName = base;
    for (let n = 1; fs.existsSync(PATROL_DIR + patternName + ".asset"); n++) patternName = `${base} ${n}`;
    patternPath = PATROL_DIR + patternName + ".asset";
    const guid = crypto.randomBytes(16).toString("hex");
    fs.writeFileSync(patternPath + ".meta", `fileFormatVersion: 2\nguid: ${guid}\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 11400000\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`);
    addRouteComponent(s, guid);
  }
  fs.writeFileSync(patternPath, patternYaml(patternName, members, s.pos.y));
  report.push(`${s.name.replace("VillainSpawnPoint_", "")}\t→ ${g.name}\t(${g.c.map(v => v.toFixed(1)).join(", ")})\t${members.filter(m => m.t === "exec").length}人${members.some(m => m.t === "guard") ? "+見張り" : ""}\t移動${Math.hypot(s.pos.x - g.c[0], s.pos.z - g.c[1]).toFixed(1)}m`);
}

function getMod(instId, prop) {
  const m = text.match(new RegExp(`--- !u!1001 &${instId}\\nPrefabInstance:\\n(?:  .*\\n)*?    - target: \\{fileID: ${SPAWN_TF}, guid: ${SPAWN_GUID}, type: 3\\}\\n      propertyPath: ${prop.replace(".", "\\.")}\\n      value: (.*)`));
  if (!m) throw new Error(`上書きが無い: ${instId} ${prop}`);
  return m[1];
}

function addRouteComponent(s, guid) {
  const compId = BigInt.asUintN(63, BigInt("0x" + crypto.randomBytes(8).toString("hex"))).toString();
  // インスタンスの m_AddedComponents に足す
  const instRe = new RegExp(`(--- !u!1001 &${s.inst}\\nPrefabInstance:\\n(?:  .*\\n)*?    m_AddedComponents: )\\[\\]\\n`);
  if (!instRe.test(text)) throw new Error("m_AddedComponents が空でない: " + s.name);
  text = text.replace(instRe, (_, h) => `${h}\n    - targetCorrespondingSourceObject: {fileID: ${SPAWN_GO}, guid: ${SPAWN_GUID}, type: 3}\n      insertIndex: -1\n      addedObject: {fileID: ${compId}}\n`);
  // GameObject の stripped(無ければ)
  let add = "";
  if (!new RegExp(`--- !u!1 &${s.goId} stripped`).test(text)) {
    add += `--- !u!1 &${s.goId} stripped\nGameObject:\n  m_CorrespondingSourceObject: {fileID: ${SPAWN_GO}, guid: ${SPAWN_GUID}, type: 3}\n  m_PrefabInstance: {fileID: ${s.inst}}\n  m_PrefabAsset: {fileID: 0}\n`;
  }
  add += `--- !u!114 &${compId}\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  m_GameObject: {fileID: ${s.goId}}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n  m_Script: {fileID: 11500000, guid: ${ROUTE_SCRIPT}, type: 3}\n  m_Name: \n  m_EditorClassIdentifier: Assembly-CSharp::CS_VillainPatrolRoute\n  _pattern: {fileID: 11400000, guid: ${guid}, type: 2}\n`;
  // 次のドキュメントの前(インスタンスのドキュメントの直後)に入れる
  const at = text.indexOf(`--- !u!1001 &${s.inst}\n`);
  const next = text.indexOf("\n--- !u!", at + 10);
  text = text.slice(0, next + 1) + add + text.slice(next + 1);
  report.push(`${s.name}: 巡回のコンポーネント(${compId})とパターン(${guid})を追加`);
}

fs.writeFileSync(M.F, text);
console.log(report.join("\n"));
