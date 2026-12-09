// Ảnh giao diện ERP-ADVANCE-141 (theo dõi tạm ứng) — chạy sau `python tests/live/t083.py run`, tham số: id đơn vị T083.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/cash/advances'); await p.reload(); await p.waitForTimeout(2200);
  await p.screenshot({ path: 'erp/w84-advances.png' });
  await p.locator('table tbody tr').filter({ hasText: 'NV01' }).first().click(); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w84-advances-docs.png' });
  await p.locator('button:has-text("Thanh toán tạm ứng")').first().click(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w84-settle.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);
  await p.locator('.tab, button').filter({ hasText: 'Giấy thanh toán' }).first().click(); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w84-settlements.png' });
  await p.goto(E + '/#/sys/mail'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w84-mail.png', fullPage: true });
  await p.goto(E + '/#/overview/todo'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w84-todo.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
