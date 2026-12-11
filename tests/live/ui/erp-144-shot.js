// Ảnh + kiểm tra sổ nhật ký mua hàng / bán hàng (sau `python tests/live/t144.py run`, trước clean): tháng 2/2026 — nhật ký mua tổng 2.700.000
// (cột Hàng hoá, Nguyên liệu, TK khác), nhật ký bán tổng 3.520.000 (doanh thu hàng hoá / dịch vụ). Không lỗi trang / API. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-144';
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

  const feb = async () => {
    await p.fill('.report-params input:not(.date-native) >> nth=0', '01/02/2026'); await p.keyboard.press('Tab');
    await p.fill('.report-params input:not(.date-native) >> nth=1', '28/02/2026'); await p.keyboard.press('Tab');
    await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500);
  };
  await p.goto(E + '/#/purchase/journal'); await p.waitForTimeout(1200); await feb();
  let head = (await p.locator('.report-head').innerText()).replace(/\s+/g, ' ');
  let th = (await p.locator('.dg-table thead').innerText()).replace(/\s+/g, ' ');
  say(head.includes('SỔ NHẬT KÝ MUA HÀNG') && head.includes('2.700.000'), 'nhật ký mua: tổng 2.700.000');
  say(th.includes('Hàng hoá (Nợ 156)') && th.includes('Nguyên liệu'), 'nhật ký mua: cột Hàng hoá, Nguyên liệu vật liệu');
  say((await p.locator('.dg-table tbody tr', { hasText: 'MH26020001' }).count()) === 2, 'MH26020001: 2 dòng (1561, 1331)');
  await p.screenshot({ path: `erp/${name}-purchase.png` });
  await p.goto(E + '/#/sales/journal'); await p.waitForTimeout(1200); await feb();
  head = (await p.locator('.report-head').innerText()).replace(/\s+/g, ' ');
  th = (await p.locator('.dg-table thead').innerText()).replace(/\s+/g, ' ');
  say(head.includes('SỔ NHẬT KÝ BÁN HÀNG') && head.includes('3.520.000'), 'nhật ký bán: tổng 3.520.000');
  say(th.includes('Phải thu người mua') && th.includes('Doanh thu dịch vụ'), 'nhật ký bán: cột phải thu, doanh thu');
  const strip = await p.locator('.journal-contra').innerText();
  say(strip.includes('5111') && strip.includes('5113') && strip.includes('33311'), 'dải theo TK: 5111, 5113, 33311');
  await p.screenshot({ path: `erp/${name}-sale.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
