// Kiểm tra đối chiếu hoá đơn mua với đơn mua (sau `python tests/live/t201.py run`, trước clean): Tuỳ chọn đơn vị có mục dung sai; Hoá đơn mua hàng có cột
// "Thanh toán: Bị chặn", dải các dòng lệch, nút Trả tiền khoá, gỡ chặn có lý do rồi chặn lại; Đề xuất thanh toán đánh dấu hoá đơn bị chặn, không chọn được.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-201';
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
  const cb = p.locator('[data-testid="invoice-match"]');
  say(await cb.count() === 1 && await cb.isChecked(), 'tuỳ chọn: đã bật đối chiếu hoá đơn mua');
  await cb.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-settings.png` });

  // 2) Hoá đơn mua hàng: hoá đơn bị chặn.
  await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(1500);
  const from = p.locator('.toolbar .tb-field', { hasText: 'Từ' }).locator('input').first();
  await from.fill('01/01/2026'); await from.press('Enter'); await p.waitForTimeout(1200);
  say((await p.locator('.split-top .dg-table thead').first().innerText()).includes('Thanh toán'), 'danh sách có cột Thanh toán');
  const row = p.locator('.split-top .dg-table tbody tr', { hasText: 'Bị chặn' });
  say(await row.count() === 1, `1 hoá đơn bị chặn (${await row.count()})`);
  await row.first().click(); await p.waitForTimeout(800);
  const mi = p.locator('[data-testid="match-issues"]');
  say((await mi.innerText()).includes('vượt số đặt 2'), 'dải các dòng lệch');
  say(await p.locator('.toolbar button', { hasText: 'Trả tiền' }).isDisabled(), 'nút Trả tiền khoá');
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  await mi.locator('button', { hasText: 'Gỡ chặn thanh toán' }).click(); await p.waitForTimeout(400);
  const dlg = p.locator('.dlg', { hasText: 'Gỡ chặn thanh toán' });
  const okBtn = dlg.locator('button', { hasText: /^\s*Gỡ chặn$/ });
  say(await okBtn.isDisabled(), 'chưa ghi lý do: nút Gỡ chặn khoá');
  await dlg.locator('textarea').fill('NCC giao du da nhan');
  await p.screenshot({ path: `erp/${name}-release.png` });
  await okBtn.click(); await p.waitForTimeout(1200);
  await p.locator('.split-top .dg-table tbody tr').first().click(); await p.waitForTimeout(300);
  const rel = p.locator('.split-top .dg-table tbody tr', { hasText: 'MH26030005' });
  await rel.click(); await p.waitForTimeout(800);
  say((await mi.innerText()).includes('đã gỡ chặn thanh toán') && !(await p.locator('.toolbar button', { hasText: 'Trả tiền' }).isDisabled()), 'gỡ chặn: dải ghi người / lý do, Trả tiền mở');
  await p.screenshot({ path: `erp/${name}-released.png` });
  await mi.locator('button', { hasText: 'Chặn lại' }).click(); await p.waitForTimeout(300);
  await p.locator('.dlg button', { hasText: 'Chặn lại' }).last().click(); await p.waitForTimeout(1200);
  await rel.click(); await p.waitForTimeout(800);
  say((await mi.innerText()).includes('Chặn thanh toán'), 'chặn lại');

  // 3) Đề xuất thanh toán.
  await p.goto(E + '/#/ap/payment-proposal'); await p.waitForTimeout(1200);
  const due = p.locator('.toolbar .tb-field', { hasText: 'Đến hạn' }).locator('input').first();
  await due.fill('31/12/2027'); await due.press('Enter');
  await p.locator('.toolbar button', { hasText: 'Xem' }).click(); await p.waitForTimeout(1500);
  const br = p.locator('table.plain-table tbody tr', { hasText: 'Chặn thanh toán' });
  say(await br.count() === 1 && await br.locator('input[type=checkbox]').isDisabled(), 'đề xuất thanh toán: hoá đơn bị chặn không chọn được');
  await p.locator('table.plain-table thead input[type=checkbox]').check(); await p.waitForTimeout(300);
  say(!(await br.locator('input[type=checkbox]').isChecked()), 'chọn tất cả bỏ qua hoá đơn bị chặn');
  await p.screenshot({ path: `erp/${name}-proposal.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
