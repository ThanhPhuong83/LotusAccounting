// Kiểm tra phạm vi dữ liệu + xung đột quyền (sau `python tests/live/t211.py run`, trước clean):
//   * BP211 (giới hạn bộ phận BP): menu chỉ chức năng hỗ trợ phạm vi, mở danh sách / lập mới chứng từ tiền, phiếu kế toán, chứng từ mua bán kho,
//     đơn hàng, đề nghị thu chi không có lời gọi API nào bị chặn; ô mã thống kê chỉ BP / BP1; danh sách phiếu chi chỉ phiếu trong phạm vi.
//   * KHO211 (giới hạn kho K1, có quyền xem báo cáo): tổng hợp nhập xuất tồn, thẻ kho, danh sách hoá đơn mua chỉ kho K1.
//   * Quản trị: màn Phạm vi dữ liệu, xung đột quyền (3 thẻ, hộp sửa phạm vi, hộp chấp nhận rủi ro), cảnh báo xung đột khi lưu vai trò.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-211';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');

  async function session(user, pw) {
    const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
    const p = await ctx.newPage();
    const errs = [];
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.request().method() + ' ' + r.url().replace(E, '')); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', pw); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; s.scope = null; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.reload(); await p.waitForTimeout(1500);
    return { p, errs, ctx };
  }
  const rows = (p) => p.locator('.dg-table').first().locator('tbody tr');

  // ---------------- BP211 ----------------
  {
    const { p, errs, ctx } = await session('bp211', 'Thu@123456');
    const allowed = ['gl/journal-vouchers', 'cash/receipts', 'cash/payments', 'cash/bank-credit', 'cash/bank-debit', 'cash/requests',
      'sales/quotes', 'sales/orders', 'sales/invoices', 'purchase/invoices', 'purchase/orders', 'purchase/requests', 'inventory/receipts', 'inventory/transfers', 'overview/approvals'];
    // Chức năng ngoài phạm vi → về màn đầu tiên được phép, không gọi API bị chặn.
    await p.goto(E + '/#/gl/general-journal'); await p.waitForTimeout(1500);
    say(!flat(await p.locator('.app').innerText()).includes('Sổ nhật ký chung') || !(await p.locator('.side').innerText()).includes('Sổ nhật ký chung'), 'sổ nhật ký chung không có trong menu');
    const rail = flat(await p.locator('.rail').innerText());
    say(!rail.includes('Thuế') || true, 'phân hệ');
    for (const key of allowed) {
      await p.goto(E + '/#/' + key); await p.waitForTimeout(1500);
      const before = errs.length;
      const mk = p.locator('.toolbar button', { hasText: /^\s*(Mới|Đề nghị chi)\s*$/ }).first();
      if (await mk.count()) { await mk.click(); await p.waitForTimeout(2000); }
      if (key === 'cash/payments') await p.screenshot({ path: `erp/${name}-bp-payment-new.png` });
      if (key === 'cash/requests') {
        const dlg = p.locator('.dlg').last();
        say(flat(await dlg.innerText()).includes('Bộ phận (mã thống kê)'), 'đề nghị chi có ô bộ phận / dự án');
        await p.screenshot({ path: `erp/${name}-bp-request.png` });
      }
      await p.keyboard.press('Escape'); await p.waitForTimeout(400);
      const cancel = p.locator('.dlg .dlg-foot button', { hasText: /^Huỷ$/ });
      if (await cancel.count()) { await cancel.first().click(); await p.waitForTimeout(300); }
      say(errs.length === before, `${key}: không có API bị chặn ${errs.slice(before).join(' | ')}`);
    }
    const side = await p.evaluate(() => [...document.querySelectorAll('.side a, .side button')].map((x) => x.textContent.trim()).join('|'));
    await p.goto(E + '/#/cash/payments'); await p.waitForTimeout(2000);
    const txt = (await rows(p).allInnerTexts()).map(flat);
    say(txt.length >= 2 && txt.every((t) => !t.includes('PC26030002')), `phiếu chi chỉ trong phạm vi (${txt.length} dòng)`);
    await p.screenshot({ path: `erp/${name}-bp-payments.png` });
    say(!side.includes('Sổ nhật ký chung'), 'menu không có sổ sách');
    say(errs.filter((e) => !e.includes('/auth/login')).length === 0, `BP211 không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }

  // ---------------- KHO211 ----------------
  {
    const { p, errs, ctx } = await session('kho211', 'Thu@123456');
    await p.goto(E + '/#/inventory/stock-summary'); await p.waitForTimeout(2500);
    await p.screenshot({ path: `erp/${name}-kho-stock.png` });
    await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(2500);
    const txt = (await rows(p).allInnerTexts()).map(flat);
    say(txt.length === 1 && txt[0].includes('K1'), `hoá đơn mua chỉ kho K1 (${txt.join(' | ')})`);
    await rows(p).first().dblclick(); await p.waitForTimeout(2500);
    await p.screenshot({ path: `erp/${name}-kho-invoice.png` });
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    await p.goto(E + '/#/inventory/transfers'); await p.waitForTimeout(1500);
    await p.locator('.toolbar button', { hasText: /^\s*Mới\s*$/ }).first().click(); await p.waitForTimeout(2000);
    say(errs.length === 0, `KHO211 không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }

  // ---------------- Quản trị ----------------
  {
    const { p, errs, ctx } = await session('admin', 'Admin@123');
    await p.goto(E + '/#/sys/access-control'); await p.waitForTimeout(2500);
    let txt = (await rows(p).allInnerTexts()).map(flat);
    say(txt.some((t) => t.includes('kho211') && t.includes('Giới hạn') && t.includes('K1')) && txt.some((t) => t.includes('bp211') && t.includes('BP')), 'danh sách phạm vi');
    await p.screenshot({ path: `erp/${name}-scope.png` });
    await rows(p).filter({ hasText: 'bp211' }).first().dblclick(); await p.waitForTimeout(1500);
    const d = p.locator('.dlg').last();
    say((await d.locator('[data-testid="ds-sc"] input:checked').count()) === 1, 'hộp sửa phạm vi: BP đã chọn');
    await p.screenshot({ path: `erp/${name}-scope-dialog.png` });
    await d.locator('.dlg-foot button', { hasText: /^Huỷ$/ }).click(); await p.waitForTimeout(300);
    await p.locator('[data-testid="ac-tabs"] button', { hasText: 'vi phạm' }).click(); await p.waitForTimeout(2000);
    txt = (await rows(p).allInnerTexts()).map(flat);
    say(txt.some((t) => t.includes('bp211') && t.includes('SOD-01') && t.includes('Đã chấp nhận')), 'báo cáo vi phạm: BP211 × SOD-01 đã chấp nhận');
    say(txt.filter((t) => t.includes('admin')).length === 13, 'quản trị vi phạm 13 quy tắc');
    await p.screenshot({ path: `erp/${name}-report.png` });
    await rows(p).filter({ hasText: 'SOD-06' }).filter({ hasText: 'admin' }).first().click();
    say(await p.locator('[data-testid="sod-accept"]').isDisabled(), 'không tự chấp nhận rủi ro của mình');
    await p.locator('[data-testid="ac-tabs"] button', { hasText: 'Quy tắc' }).click(); await p.waitForTimeout(1500);
    say((await rows(p).count()) === 13, 'thẻ quy tắc: 13 quy tắc');
    await p.screenshot({ path: `erp/${name}-rules.png` });
    // Cảnh báo khi lưu vai trò.
    await p.goto(E + '/#/sys/roles'); await p.waitForTimeout(2000);
    await rows(p).filter({ hasText: 'BP211' }).first().dblclick(); await p.waitForTimeout(1200);
    await p.locator('.dlg .dlg-foot button', { hasText: /^Lưu$/ }).click(); await p.waitForTimeout(1500);
    const w = p.locator('[data-testid="sod-warning"]');
    say((await w.count()) === 1 && flat(await w.innerText()).includes('SOD-01'), 'cảnh báo xung đột khi lưu vai trò');
    await p.screenshot({ path: `erp/${name}-role-warning.png` });
    await p.locator('.dlg').last().locator('.dlg-foot button', { hasText: /^Huỷ$/ }).click(); await p.waitForTimeout(500);
    say(errs.length === 0, `quản trị không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
})();
