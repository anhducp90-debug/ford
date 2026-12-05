// Chụp khung hình từ slides.html theo narration.json (cần Playwright + Chromium).
//   build/fNN.png    ngang 2560×1440 (ra video 1920×1080)
//   build/v/fNN.png  dọc   1080×1920 (TikTok, Reels, Zalo)
const fs = require('fs');
const { chromium } = require('playwright');
const scenes = JSON.parse(fs.readFileSync(__dirname + '/narration.json', 'utf8'));
(async () => {
  const b = await chromium.launch();
  for (const [v, w, h, dir] of [[0, 1280, 720, 'build'], [1, 540, 960, 'build/v']]) {
    fs.mkdirSync(__dirname + '/' + dir, { recursive: true });
    for (const f of fs.readdirSync(__dirname + '/' + dir)) if (/^[fb][\d_]+\.png$/.test(f)) fs.unlinkSync(__dirname + `/${dir}/${f}`);
    const p = await b.newPage({ viewport: { width: w, height: h }, deviceScaleFactor: 2 });
    await p.addInitScript(s => { window.SCENES = s; }, scenes);
    for (let i = 0; i < scenes.length; i++) {
      await p.goto('file://' + __dirname + `/slides.html?i=${i}&v=${v}`);
      await p.waitForLoadState('load'); await p.waitForTimeout(250);
      const nn = String(i).padStart(2, '0');
      if (scenes[i].bubbles) {   // cảnh có bóng mây: chụp thêm từng bước b{cảnh}_{số bóng}.png
        for (let k = 1; k <= scenes[i].bubbles.length; k++) {
          await p.goto('file://' + __dirname + `/slides.html?i=${i}&v=${v}&b=${k}`);
          await p.waitForLoadState('load'); await p.waitForTimeout(250);
          await p.screenshot({ path: __dirname + `/${dir}/b${nn}_${k}.png` });
        }
        await p.goto('file://' + __dirname + `/slides.html?i=${i}&v=${v}`);
        await p.waitForLoadState('load'); await p.waitForTimeout(250);
      }
      await p.screenshot({ path: __dirname + `/${dir}/f${nn}.png` });
    }
    await p.close();
  }
  await b.close();
  console.log(`Đã chụp ${scenes.length} cảnh × 2 khổ`);
})();
