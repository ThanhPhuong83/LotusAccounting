// Kiểm tra khả năng đáp ứng đơn bán (sau `python tests/live/t203.py run`, trước clean): Tuỳ chọn đơn vị có mục kiểm tra đủ hàng; màn Khả năng đáp ứng đơn bán
// (trạng thái từng dòng, lọc chỉ dòng thiếu, diễn biến tồn của mặt hàng khi bấm đúp); sửa đơn bán thiếu hàng: dải báo không đủ, ngày đủ hàng, dời ngày giao.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-203';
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

  // 1) Tuỳ chọn đơn vị.
  await p.goto(E + '/#/sys/settings'); await p.waitForTimeout(1500);
  const cb = p.locator('[data-testid="atp-check"]');
  say(await cb.count() === 1 && await cb.isChecked(), 'tuỳ chọn: kiểm tra đủ hàng khi lập đơn bán đang bật');
  await cb.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-settings.png` });

  // 2) Màn khả năng đáp ứng.
  await p.goto(E + '/#/sales/availability'); await p.waitForTimeout(1800);
  const rows = p.locator('.dg-table tbody tr');
  const txt = (await rows.allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(txt.length === 2 && txt.some((t) => t.includes('Trễ 5 ngày') && t.includes('KH02')) && txt.some((t) => t.includes('Chưa có nguồn') && t.includes('HB')),
    `chỉ dòng thiếu: 2 dòng (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-list.png` });
  await p.locator('.toolbar label', { hasText: 'Chỉ dòng không đủ hàng' }).locator('input').uncheck(); await p.waitForTimeout(1200);
  say(await rows.count() === 3 && (await rows.first().innerText()).includes('Đủ hàng') || (await rows.allInnerTexts()).some((t) => t.includes('Đủ hàng')), 'bỏ lọc: 3 dòng, có dòng đủ hàng');
  await rows.filter({ hasText: 'KH02' }).dblclick(); await p.waitForTimeout(1200);
  const d = p.locator('.dlg').last();
  const tl = d.locator('[data-testid="atp-timeline"] tbody tr');
  say(await tl.count() === 5 && (await d.locator('[data-testid="atp-summary"]').innerText()).includes('Tồn hôm nay 8'), `diễn biến A: tồn 8, 4 luồng hàng (${await tl.count()})`);
  say((await tl.nth(2).innerText()).includes('thiếu 4'), 'dòng đơn SO2 tô đỏ: thiếu 4');
  await p.screenshot({ path: `erp/${name}-timeline.png` });
  await d.locator('button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(300);

  // 3) Sửa đơn bán SO2: dải không đủ hàng, dời ngày giao.
  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(1500);
  const from = p.locator('.toolbar .tb-field', { hasText: 'Từ' }).locator('input').first();
  if (await from.count()) { await from.fill('01/01/2026'); await from.press('Enter'); await p.waitForTimeout(800); }
  const t5 = new Date(); t5.setDate(t5.getDate() + 5);
  const d5 = `${String(t5.getDate()).padStart(2, '0')}/${String(t5.getMonth() + 1).padStart(2, '0')}/${t5.getFullYear()}`;
  await p.locator('.split-top .dg-table tbody tr', { hasText: 'KH02' }).filter({ hasText: d5 }).first().click(); await p.waitForTimeout(400);
  await p.locator('.toolbar button', { hasText: 'Sửa' }).click(); await p.waitForTimeout(2000);
  const strip = p.locator('[data-testid="atp-notice"]');
  const st = (await strip.innerText()).replace(/\s+/g, ' ');
  say(st.includes('Không đủ hàng giao ngày') && st.includes('A cần 8, đáp ứng được 4'), `dải: ${st}`);
  await p.screenshot({ path: `erp/${name}-order.png` });
  await strip.locator('button', { hasText: 'Dời ngày giao đến' }).click(); await p.waitForTimeout(1500);
  say((await strip.innerText()).includes('Đủ hàng giao ngày'), `dời ngày giao: ${(await strip.innerText()).replace(/\s+/g, ' ')}`);
  await p.screenshot({ path: `erp/${name}-moved.png` });
  await p.locator('.dlg-foot button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(300);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
