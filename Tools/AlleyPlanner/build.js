// app.html に地図(map.png)と重ねる情報(overlay.json)を埋め込んで、1つのファイル「路地プランナー.html」にする
// 使い方: node mapimage.js && node build.js
// (ファイルを直接開いても画像で書き出せるよう、地図はファイルの中に入れる)
// 公開版: https://claude.ai/artifact/VEQHaqLZPBn5kQeuH36mSE (claude.aiのアーティファクト。slug e49ee6e6-0820-43db-8f0a-0a9000bfb54f)
//   作り直したら、同じアーティファクトに「路地プランナー.html」を index.html として公開し直す(URLは変わらない)
const fs = require("fs"), path = require("path");
const dir = __dirname;
let html = fs.readFileSync(path.join(dir, "app.html"), "utf8");
const map = "data:image/png;base64," + fs.readFileSync(path.join(dir, "map.png")).toString("base64");
const overlay = fs.readFileSync(path.join(dir, "overlay.json"), "utf8").replace(/</g, "\\u003c");
if (!html.includes('"__MAP__"') || !html.includes("__OVERLAY__")) throw new Error("app.html に埋め込む場所が無い");
html = html.replace('"__MAP__"', JSON.stringify(map)).replace("__OVERLAY__", overlay);
const out = path.join(dir, "路地プランナー.html");
fs.writeFileSync(out, html);
console.log(out, (fs.statSync(out).size / 1024).toFixed(0) + "KB");
