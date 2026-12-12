// 悪人の巡回パターン(CSO_VillainPatrolPattern のアセット)を読んで、路地プランナーの「悪人の陣形」で使う形にする
// 使い方: node patterns.js   → overlay.json の patterns だけを今のアセットで書き直す(地図を作り直さなくてよい)
//         mapimage.js からは read(spawns) で使う
// 位置はスポーン位置からの相対(x: 右 / z: 前。スポーン位置の向きで回す)。高さは持たない(ゲーム中にNavMeshの上に合わせる)
// 例外: 屋根の上など、地面より高い所に置いた悪人は y を残す(書き戻す時に高さを変えないため)
const fs = require("fs"), path = require("path");
const M = require(path.join(__dirname, "..", "VillainLayout", "fieldmodel.js"));

const num = s => { const o = {}; (s || "").replace(/(\w+): (-?[\d.eE+-]+)/g, (_, k, v) => { o[k] = +v; }); return o; };
const r2 = v => Math.round(v * 100) / 100;
const hex = c => "#" + [c.r, c.g, c.b].map(v => Math.round(Math.max(0, Math.min(1, v)) * 255).toString(16).padStart(2, "0")).join("");

// パターンのアセットの中身(YAML)を読む
function parse(text) {
  const lines = text.split(/\r?\n/);
  const out = { routes: [], executors: [] };
  let sect = null, route = null, point = null, action = null, exec = null, inFormation = false;
  for (const line of lines) {
    let m;
    if (/^  _routes:/.test(line)) { sect = "routes"; continue; }
    if (/^  _executors:/.test(line)) { sect = "executors"; continue; }
    if (/^  \w/.test(line)) { sect = null; continue; }
    if (sect === "routes") {
      if ((m = line.match(/^  - _color: (\{.*\})/))) { route = { color: hex(num(m[1])), loop: 0, speed: 1.5, startAngle: 0, points: [], followers: 0, shape: 1, spacing: 1.5 }; out.routes.push(route); inFormation = false; continue; }
      if (!route) continue;
      if ((m = line.match(/^    _loopMode: (\d+)/))) route.loop = +m[1];
      else if ((m = line.match(/^    _speed: (.*)/))) route.speed = +m[1];
      else if ((m = line.match(/^    _startAngle: (.*)/))) route.startAngle = +m[1];
      else if (/^    _formation:/.test(line)) inFormation = true;
      else if ((m = line.match(/^    - _localPosition: (\{.*\})/))) { const p = num(m[1]); point = { x: r2(p.x), z: r2(p.z), y: p.y, actions: [] }; route.points.push(point); }
      else if ((m = line.match(/^      - _type: (\d+)/)) && point) { action = { type: +m[1], seconds: 0, angle: 0 }; point.actions.push(action); }
      else if ((m = line.match(/^        _seconds: (.*)/)) && action) action.seconds = +m[1];
      else if ((m = line.match(/^        _angle: (.*)/)) && action) action.angle = +m[1];
      else if (inFormation && (m = line.match(/^      _followerCount: (\d+)/))) route.followers = +m[1];
      else if (inFormation && (m = line.match(/^      _shape: (\d+)/))) route.shape = +m[1];
      else if (inFormation && (m = line.match(/^      _spacing: (.*)/))) route.spacing = +m[1];
    } else if (sect === "executors") {
      if ((m = line.match(/^  - _localPosition: (\{.*\})/))) { const p = num(m[1]); exec = { x: r2(p.x), z: r2(p.z), y: p.y, angle: 0, motion: 0, carry: null }; out.executors.push(exec); continue; }
      if (!exec) continue;
      if ((m = line.match(/^    _angle: (.*)/))) exec.angle = +m[1];
      else if ((m = line.match(/^    _motion: (\d+)/))) exec.motion = +m[1];
      else if ((m = line.match(/^    _carryLocalPosition: (\{.*\})/))) { const p = num(m[1]); exec.carry = { x: r2(p.x), z: r2(p.z) }; }
    }
  }
  return out;
}

// スポーン位置ごとの陣形(planner用)。y はスポーン位置の高さからの相対なので、地面より高い所(ワールドで2m以上)だけ high: true にする
function read(spawns) {
  return spawns.map(s => {
    const name = s.name.replace("VillainSpawnPoint_", "");
    const base = { name, spawn: { x: r2(s.pos.x), z: r2(s.pos.z), yaw: r2(s.yaw), y: r2(s.pos.y) }, pattern: s.pattern ? s.pattern.name : null };
    if (!s.pattern || !s.pattern.path || !fs.existsSync(s.pattern.path)) return { ...base, routes: [], executors: [] };
    const p = parse(fs.readFileSync(s.pattern.path, "utf8"));
    const mark = o => { o.high = s.pos.y + (o.y || 0) > 2 ? r2(s.pos.y + o.y) : undefined; delete o.y; return o; };
    p.routes.forEach(r => r.points.forEach(mark)); p.executors.forEach(mark);
    return { ...base, ...p };
  });
}

if (require.main === module) {
  const f = path.join(__dirname, "overlay.json"), o = JSON.parse(fs.readFileSync(f, "utf8"));
  o.patterns = read(M.load().spawns);
  fs.writeFileSync(f, JSON.stringify(o));
  console.log("陣形", o.patterns.length, "か所 / 巡回", o.patterns.reduce((n, p) => n + p.routes.length, 0), "人 / 実行役", o.patterns.reduce((n, p) => n + p.executors.length, 0), "人");
}
module.exports = { parse, read };
