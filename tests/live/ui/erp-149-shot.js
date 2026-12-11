// Ảnh + kiểm tra thẻ tính giá thành S37-DN và sổ chi phí SXKD S36-DN (sau `python tests/live/t149.py run`, trước clean): tháng 02/2026 — bảng khoản
// mục (giá thành 621 = 5.600.000, dở dang cuối kỳ 1.520.000), TP1 126.000 / cái; tháng 03 (đã huỷ) báo chưa tính; sổ 154 từ 01/01 đến 28/02 —
// cột theo khoản mục, số dư cuối kỳ 1.520.000. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-149';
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

  await p.goto(E + '/#/costing/cost-card'); await p.waitForTimeout(1200);
  const view = async (m) => {
    await p.locator('.report-params select').selectOption(String(m));
    await p.locator('.report-params input[type=number]').fill('2026');
    await p.getByRole('button', { name: 'Xem', exact: true }).click(); await p.waitForTimeout(1500);
  };
  await view(2);
  const card = (await p.locator('.card').first().innerText().catch(() => '')).replace(/\s+/g, ' ');
  say(card.includes('Toàn bộ sản xuất') && card.includes('5.600.000') && card.includes('1.520.000') && card.includes('126.000'),
    `thẻ tháng 02: ${card.slice(0, 160)}`);
  say(!card.includes('Máy thi công'), 'ẩn cột 623 khi không có máy thi công');
  await p.screenshot({ path: `erp/${name}-card.png` });
  await view(3);
  say((await p.locator('.check-strip').innerText().catch(() => '')).includes('chưa tính giá thành'), 'tháng 03: báo chưa tính giá thành');

  await p.goto(E + '/#/costing/cost-ledger'); await p.waitForTimeout(1200);
  await p.fill('.report-params input:not(.date-native) >> nth=0', '01/01/2026'); await p.keyboard.press('Tab');
  await p.fill('.report-params input:not(.date-native) >> nth=1', '28/02/2026'); await p.keyboard.press('Tab');
  await p.getByRole('button', { name: 'Xem', exact: true }).click(); await p.waitForTimeout(1500);
  const rows = (await p.locator('.dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  const last = rows[rows.length - 1] ?? '';
  const head = (await p.locator('.dg-table thead').innerText()).replace(/\s+/g, ' ');
  say(rows.length === 12 && last.includes('Số dư cuối kỳ') && last.includes('1.520.000'), `sổ 154: ${rows.length} dòng, ${last}`);
  say(head.includes('621 - ') && head.includes('627 - ') && head.includes('TK khác'), 'cột theo khoản mục đối ứng');
  await p.screenshot({ path: `erp/${name}-ledger.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
