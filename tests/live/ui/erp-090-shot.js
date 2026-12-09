// Ảnh ERP-LOAD-TEST: cảnh báo "kết quả quá nhiều" khi máy chủ cắt bớt danh sách (header X-Truncated).
// Dữ liệu dev ít nên giả lập: chặn phản hồi /api/vouchers và gắn header. Chạy khi web 5180 + API 5190 đang chạy.
const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.route('**/api/vouchers?**', async (route) => {
    const res = await route.fetch();
    await route.fulfill({ response: res, headers: { ...res.headers(), 'x-truncated': '10000' } });
  });
  await p.goto(E + '/#/cash/receipts'); await p.reload(); await p.waitForTimeout(1500);
  const warn = p.locator('.toast-warn');
  console.log('toast-warn:', await warn.count(), JSON.stringify(await warn.allInnerTexts()));
  await p.screenshot({ path: 'erp/w90-truncated.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
