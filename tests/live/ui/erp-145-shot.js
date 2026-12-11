// Ảnh + kiểm tra bảng tổng hợp chi tiết vật tư theo TK (S11-DN) (sau `python tests/live/t145.py run`, trước clean): tháng 2/2026 — dòng TK 152,
// 1561, dải đối chiếu báo lệch TK 1561 (−50.000); bấm đúp mặt hàng mở thẻ kho có cột Đơn giá. Không lỗi trang / API. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-145';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const p = await ctx.newPage();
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

  await p.goto(E + '/#/inventory/stock-by-account'); await p.waitForTimeout(1200);
  await p.fill('.report-params input:not(.date-native) >> nth=0', '01/02/2026'); await p.keyboard.press('Tab');
  await p.fill('.report-params input:not(.date-native) >> nth=1', '28/02/2026'); await p.keyboard.press('Tab');
  await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500);
  const body = (await p.locator('.dg-table tbody').innerText()).replace(/\s+/g, ' ');
  say(body.includes('TK 152') && body.includes('TK 1561') && body.includes('M145') && body.includes('1.200.000'), 'dòng TK 152, 1561, mặt hàng, tồn cuối 1.200.000');
  const strip = (await p.locator('.stock-recon').innerText()).replace(/\s+/g, ' ');
  say(strip.includes('Lệch sổ cái ở 1 TK') && strip.includes('-50.000'), `đối chiếu báo lệch TK 1561 (${strip.slice(0, 160)})`);
  await p.screenshot({ path: `erp/${name}-s11.png` });
  await p.locator('.dg-table tbody tr', { hasText: 'G145' }).first().dblclick(); await p.waitForTimeout(1800);
  const th = (await p.locator('.dg-table thead').innerText()).replace(/\s+/g, ' ');
  const tb = (await p.locator('.dg-table tbody').innerText()).replace(/\s+/g, ' ');
  say(p.url().includes('item-ledger') && th.includes('Đơn giá') && tb.includes('120.000'), 'mở thẻ kho G145, cột Đơn giá (120.000)');
  await p.screenshot({ path: `erp/${name}-ledger.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
