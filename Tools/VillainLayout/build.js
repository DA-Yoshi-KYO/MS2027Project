const fs = require("fs");
let h = fs.readFileSync(__dirname + "/index.html", "utf8");
const data = fs.readFileSync(__dirname + "/data.json", "utf8");
const police = fs.existsSync(__dirname + "/police.json") ? fs.readFileSync(__dirname + "/police.json", "utf8") : "null";
const plan = fs.existsSync(__dirname + "/plan.json") ? fs.readFileSync(__dirname + "/plan.json", "utf8") : "null";
const img = "data:image/png;base64," + fs.readFileSync(require("./fieldmodel.js").root + "Assets/Programmer/RenderingTexture/MiniMap.png").toString("base64"); const walk = "data:image/png;base64," + fs.readFileSync(__dirname + "/walk.png").toString("base64");
h = h.replace('const data = await (await fetch("data.json")).json();', "const data = " + data + ";")
  .replace('let plan = null; try { plan = await (await fetch("plan.json")).json(); } catch (e) {}', "let plan = " + plan + ";")
  .replace('let police = null; try { police = await (await fetch("police.json")).json(); } catch (e) {}', "let police = " + police + ";")
  .replace('href="MiniMap.png"', 'href="' + img + '"');
h = h.replace('href="walk.png"', 'href="' + walk + '"');
fs.writeFileSync(__dirname + "/view.html", h);
console.log("ok");
