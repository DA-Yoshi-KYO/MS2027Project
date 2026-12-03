const fs = require("fs");
const M = require("./fieldmodel.js");
const { spawns, routes } = M.load();
const out = { routes: routes.map(r => ({ name: r.name, view: r.view, pts: r.points.map(p => [+p.x.toFixed(1), +p.z.toFixed(1), +p.y.toFixed(1)]) })), spawns: [] };
for (const s of spawns) {
  const text = s.pattern && s.pattern.path && fs.existsSync(s.pattern.path) ? fs.readFileSync(s.pattern.path, "utf8") : null;
  out.spawns.push({ name: s.name, area: M.sectorOf(s.pos.x, s.pos.z), pos: [+s.pos.x.toFixed(1), +s.pos.z.toFixed(1), +s.pos.y.toFixed(1)], yaw: s.yaw, pattern: s.pattern ? s.pattern.name : null, members: M.memberPositions(s, text).map(m => [+m.x.toFixed(1), +m.z.toFixed(1), m.label]) });
}
fs.writeFileSync(__dirname + "/data.json", JSON.stringify(out));
console.log(out.routes.length, out.spawns.length, out.spawns.filter(s => s.area === "生活").length);
