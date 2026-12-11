// Ảnh + kiểm tra khế ước cho vay (sau `python tests/live/t167.py run`, trước clean): danh mục, báo cáo tổng hợp, lịch thu nợ, hộp thu nợ.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-167';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/cash/lending-contracts'); await p.waitForTimeout(1500);
  say((await p.locator('.dg-table').first().innerText()).includes('CV1'), 'danh mục khế ước cho vay: CV1');
  await p.goto(E + '/#/cash/lendings'); await p.waitForTimeout(1200);
  const di = p.locator('.toolbar input:not(.date-native):not([type=checkbox])');
  await di.nth(0).fill('01/01/2026'); await di.nth(0).press('Tab'); await di.nth(1).fill('28/02/2026'); await di.nth(1).press('Tab');
  await p.getByRole('button', { name: /^Xem$/ }).first().click(); await p.waitForTimeout(1800);
  const t = await p.locator('.dg-table').first().innerText();
  say(t.includes('CV1') && t.includes('70.000.000') && t.includes('1.500.000'), 'tổng hợp khế ước cho vay: dư nợ 70tr, lãi 1,5tr');
  await p.screenshot({ path: `erp/${name}-report.png` });
  await p.locator('.dg-table tbody tr', { hasText: 'CV1' }).first().dblclick(); await p.waitForTimeout(2000);
  const sc = await p.locator('.split').first().innerText();
  say(sc.includes('LỊCH THU NỢ KHẾ ƯỚC CHO VAY CV1') && sc.includes('Thu nợ cho vay'), 'bấm đúp → lịch thu nợ cho vay, nút Thu nợ cho vay');
  await p.locator('.toolbar button', { hasText: 'Thu nợ cho vay' }).click(); await p.waitForTimeout(800);
  const dlg = await p.locator('.dlg').innerText();
  say(dlg.includes('Thu gốc (Có 1283)') && dlg.includes('Có 1388'), 'hộp thu nợ: Có 1283, lãi trừ vào 1388');
  await p.screenshot({ path: `erp/${name}-collect.png` });
  await p.keyboard.press('Escape');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
