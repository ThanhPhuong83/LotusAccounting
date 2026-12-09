const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const p = await browser.newPage({ viewport: { width: 820, height: 560 } });
  for (const n of [1, 3]) {
    await p.goto('file:///C:/temp/uicheck/erp/w71-mail-' + n + '.html');
    await p.screenshot({ path: 'erp/w71-mail-' + n + '.png' });
  }
  await browser.close();
})();
