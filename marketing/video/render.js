// Chụp 12 khung hình 1280×720 từ slides.html (cần Playwright + Chromium).
const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch();
  const p = await b.newPage({ viewport: { width: 1280, height: 720 } });
  for (let i = 0; i < 12; i++) {
    await p.goto('file://' + __dirname + '/slides.html?' + i);
    await p.waitForLoadState('load'); await p.waitForTimeout(300);
    await p.screenshot({ path: __dirname + `/build/f${String(i).padStart(2, '0')}.png` });
  }
  await b.close();
})();
