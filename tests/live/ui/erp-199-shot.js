// Kiểm tra in giấy bảo hành (sau `python tests/live/t199.py run`, trước clean): Hoá đơn bán hàng có nút "Giấy bảo hành" → tải PDF; Tra cứu serial: nút
// "In giấy bảo hành" khoá với serial còn trong kho, in được serial đã bán.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-199';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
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
  const pdfFrom = async (button, re) => {
    const [, res] = await Promise.all([ctx.waitForEvent('page'), p.waitForResponse((r) => re.test(r.url())), button.click()]);
    await p.waitForTimeout(400);
    return res.status() === 200 && (res.headers()['content-type'] ?? '').includes('pdf');
  };

  // 1) Hoá đơn bán hàng.
  await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(1500);
  const from = p.locator('.toolbar .tb-field', { hasText: 'Từ' }).locator('input').first();
  await from.fill('01/01/2026'); await from.press('Enter'); await p.waitForTimeout(1200);
  await p.locator('.split-top .dg-table tbody tr', { hasText: 'HD26030001' }).first().click();
  const btn = p.locator('.toolbar button[aria-label="In giấy bảo hành"]');
  say(await btn.count() === 1, 'hoá đơn bán có nút In giấy bảo hành');
  const tb = await p.locator('.split > .toolbar').boundingBox();
  say(tb && tb.height < 60, `thanh công cụ một dòng (${tb && tb.height})`);
  await p.screenshot({ path: `erp/${name}-invoices.png` });
  say(await pdfFrom(btn, /\/trade-vouchers\/\d+\/warranty-pdf$/), 'Giấy bảo hành tải PDF');

  // 2) Tra cứu serial.
  await p.goto(E + '/#/sales/serials'); await p.waitForTimeout(1600);
  const pr = p.locator('.toolbar button', { hasText: 'In giấy bảo hành' });
  await p.locator('.split-top .dg-table tbody tr', { hasText: 'S4' }).first().click(); await p.waitForTimeout(300);
  say(await pr.isDisabled(), 'S4 còn trong kho: nút khoá');
  await p.locator('.split-top .dg-table tbody tr', { hasText: 'S1' }).first().click(); await p.waitForTimeout(300);
  say(await pdfFrom(pr, /\/serials\/\d+\/warranty-pdf$/), 'S1 đã bán: in giấy bảo hành');
  await p.screenshot({ path: `erp/${name}-serials.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
