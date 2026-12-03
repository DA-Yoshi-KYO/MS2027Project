// 生活区域のスポーン位置ごとに、陣形の悪人と警察(ソロ)の巡回路の距離を調べる
const fs = require("fs");
const M = require("./fieldmodel.js");
const { spawns, routes } = M.load();
console.log("ソロの警察の巡回路:", routes.length, "本", routes.map(r => `${r.name}(${r.points.length}点 視界${r.view})`).join(", "));
const life = spawns.filter(s => M.sectorOf(s.pos.x, s.pos.z) === "生活").sort((a, b) => a.name.localeCompare(b.name, "en", { numeric: true }));
console.log("生活区域のスポーン位置:", life.length);
let danger = 0;
for (const s of life) {
  const text = s.pattern && s.pattern.path && fs.existsSync(s.pattern.path) ? fs.readFileSync(s.pattern.path, "utf8") : null;
  const members = M.memberPositions(s, text);
  let worst = null;
  for (const m of members) for (const r of routes) {
    const { d } = M.distToRoute(m, r);
    const margin = d - (r.view + 2);
    if (!worst || margin < worst.margin) worst = { margin, d, route: r, member: m };
  }
  const flag = worst && worst.margin < 0;
  if (flag) danger++;
  console.log(`${flag ? "×" : "○"} ${s.name.replace("VillainSpawnPoint_", "")}\t${s.pattern ? s.pattern.name.replace("DB_VillainPatrol_", "") : "-"}\t向き${s.yaw.toFixed(0)}\t(${s.pos.x.toFixed(1)}, ${s.pos.z.toFixed(1)})\t最寄り ${worst ? worst.route.name + " " + worst.d.toFixed(1) + "m(視界" + worst.route.view + ") " + worst.member.label : "-"}`);
}
console.log("かぶり:", danger, "/", life.length);
