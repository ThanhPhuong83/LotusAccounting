// Kiểm tra đánh giá nhà cung cấp (sau `python tests/live/t202.py run`, trước clean): màn Đánh giá nhà cung cấp (hạng, điểm từng tiêu chí, cột đã lưu gần nhất),
// trọng số / ngày trễ cho phép, chi tiết bấm đúp (đơn mua đến hạn, giá so bình quân, trả lại, kết quả đã lưu), lưu kết quả kỳ, hạng NCC ở so sánh báo giá.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-202';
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

  // 1) Màn đánh giá kỳ 03/2026.
  await p.goto(E + '/#/purchase/supplier-evaluation'); await p.waitForTimeout(1500);
  const field = (t) => p.locator('.toolbar .tb-field', { hasText: t }).locator('input').first();
  await field('Từ ngày').fill('01/03/2026'); await field('Từ ngày').press('Enter');
  await field('Đến ngày').fill('31/03/2026'); await field('Đến ngày').press('Enter');
  const xem = p.locator('.toolbar button', { hasText: 'Xem' });
  await xem.click(); await p.waitForTimeout(1500);
  const head = await p.locator('.dg-table thead').first().innerText();
  say(['Hạng', 'Tổng điểm', 'Chênh giá BQ', 'Đúng hạn', 'Đủ SL', 'Chất lượng', 'Đã lưu gần nhất'].every((t) => head.includes(t)), 'đủ các cột');
  const row = (code) => p.locator('.dg-table tbody tr', { hasText: code });
  const ra = await row('NCC01').innerText(), rb = await row('NCC02').innerText(), rc = await row('NCC03').innerText();
  say(ra.includes('Hạng A') && ra.includes('95,5'), `NCC01 hạng A 95,5: ${ra.replace(/\s+/g, ' ')}`);
  say(rb.includes('Hạng D') && rb.includes('+11,6%') && rb.includes('Hạng C'), `NCC02 hạng D, đắt hơn 11,6%, đã lưu hạng C: ${rb.replace(/\s+/g, ' ')}`);
  say(rc.includes('Hạng D') && rc.includes('—'), `NCC03 hạng D, không có số liệu giá / chất lượng: ${rc.replace(/\s+/g, ' ')}`);
  await p.screenshot({ path: `erp/${name}-list.png` });

  // 2) Trễ cho phép 7 ngày → NCC02 hạng C.
  await field('Trễ cho phép').fill('7'); await xem.click(); await p.waitForTimeout(1500);
  say((await row('NCC02').locator('td').first().innerText()).includes('Hạng C'), 'trễ cho phép 7 ngày: NCC02 lên hạng C');

  // 3) Chi tiết NCC02.
  await row('NCC02').dblclick(); await p.waitForTimeout(1200);
  const d = p.locator('.dlg').last();
  say((await d.innerText()).includes('Đơn mua đến hạn (1)'), 'chi tiết: 1 dòng đơn mua đến hạn');
  await p.screenshot({ path: `erp/${name}-detail.png` });
  await d.locator('button.tab', { hasText: 'Giá so bình quân' }).click(); await p.waitForTimeout(300);
  say((await d.innerText()).includes('120.000'), 'tab giá so bình quân');
  await d.locator('button.tab', { hasText: 'Trả lại, giảm giá' }).click(); await p.waitForTimeout(300);
  say((await d.innerText()).includes('TM'), 'tab trả lại');
  await d.locator('button.tab', { hasText: 'Kết quả đã lưu' }).click(); await p.waitForTimeout(300);
  say((await d.innerText()).includes('Nhac nho giao dung han'), 'tab kết quả đã lưu có ghi chú');
  await p.screenshot({ path: `erp/${name}-history.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  // 4) Lưu kết quả kỳ (xác nhận).
  await p.locator('button', { hasText: 'Lưu kết quả kỳ' }).click(); await p.waitForTimeout(400);
  say((await p.locator('.dlg').last().innerText()).includes('cho 3 nhà cung cấp'), 'hộp xác nhận lưu 3 nhà cung cấp');
  await p.locator('.dlg').last().locator('button.btn-primary', { hasText: 'Lưu kết quả' }).click(); await p.waitForTimeout(1500);
  say((await row('NCC03').innerText()).match(/Hạng D/g)?.length === 2, 'sau khi lưu: NCC03 có hạng đã lưu');

  // 5) So sánh báo giá có hạng NCC.
  await p.goto(E + '/#/purchase/requests'); await p.waitForTimeout(1500);
  const from = p.locator('.toolbar .tb-field', { hasText: 'Từ' }).locator('input').first();
  if (await from.count()) { await from.fill('01/01/2026'); await from.press('Enter'); await p.waitForTimeout(1000); }
  await p.locator('.split-top .dg-table tbody tr').first().click(); await p.waitForTimeout(400);
  await p.locator('.toolbar button', { hasText: 'So sánh báo giá' }).click(); await p.waitForTimeout(1200);
  const c = p.locator('.dlg').last();
  const di = c.locator('.date-input input.inp').first();
  await di.fill('03/04/2026'); await di.press('Enter'); await p.waitForTimeout(1200);
  const th = await c.locator('[data-testid=quote-compare] thead').innerText();
  say(th.includes('Hạng A') && th.includes('Hạng C'), `so sánh báo giá: hạng NCC (${th.replace(/\s+/g, ' ').slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-compare.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
