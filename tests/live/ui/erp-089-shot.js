// Ảnh menu trái (ERP-UI-SIDEMENU): thanh cuộn mảnh có núm kéo, "Truy cập gần đây" thu / mở, nhóm con nhiều cấp.
// Tham số: tên tệp ảnh (mặc định side) — chạy khi web 5180 + API 5190 đang chạy.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'side';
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
  await p.evaluate(() => localStorage.setItem('erp.recent', JSON.stringify(['gl/vouchers', 'cash/receipts', 'reports/trial-balance', 'sales/invoices', 'cash/advances'])));
  await p.goto(E + '/#/cash/receipts'); await p.reload(); await p.waitForTimeout(1800);
  await p.screenshot({ path: `erp/${name}-1.png`, clip: { x: 0, y: 0, width: 520, height: 900 } });
  const knob = p.locator('.side-scroll .tscroll-knob');
  if (await knob.count()) {
    const b = await knob.boundingBox();
    await p.mouse.move(b.x + b.width / 2, b.y + b.height / 2); await p.mouse.down();
    await p.mouse.move(b.x + b.width / 2, b.y + 400, { steps: 8 }); await p.mouse.up(); await p.waitForTimeout(300);
    await p.screenshot({ path: `erp/${name}-2-dragged.png`, clip: { x: 0, y: 0, width: 520, height: 900 } });
    console.log('scrollTop after drag:', await p.locator('.side-body').evaluate((e) => e.scrollTop));
  }
  const rk = p.locator('.rail .tscroll-knob');
  if (await rk.count()) {
    const b = await rk.boundingBox();
    await p.mouse.move(b.x + b.width / 2, b.y + b.height / 2); await p.mouse.down();
    await p.mouse.move(b.x + b.width / 2, b.y + 300, { steps: 8 }); await p.mouse.up(); await p.waitForTimeout(300);
    await p.screenshot({ path: `erp/${name}-2b-rail-dragged.png`, clip: { x: 0, y: 0, width: 520, height: 900 } });
    console.log('rail scrollTop after drag:', await p.locator('.rail-view').evaluate((e) => e.scrollTop));
  } else console.log('rail: no knob (không tràn)');
  const tog = p.locator('.side-recent-toggle');
  if (await tog.count()) {
    await tog.click(); await p.waitForTimeout(300);
    await p.screenshot({ path: `erp/${name}-3-recent-closed.png`, clip: { x: 0, y: 0, width: 520, height: 900 } });
    await tog.click();
  }
  const sub = p.locator('.side-sub-toggle').first();
  if (await sub.count()) {
    await sub.click(); await p.waitForTimeout(300);
    await p.screenshot({ path: `erp/${name}-4-sub-toggled.png`, clip: { x: 0, y: 0, width: 520, height: 900 } });
    await sub.click();
  }
  await p.locator('.rail-btn', { hasText: 'Tổng hợp' }).first().click(); await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-5-gl.png`, clip: { x: 0, y: 0, width: 520, height: 900 } });
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark')); await p.reload(); await p.waitForTimeout(1500);
  await p.screenshot({ path: `erp/${name}-6-dark.png`, clip: { x: 0, y: 0, width: 520, height: 900 } });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
