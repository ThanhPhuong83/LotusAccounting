// Kiểm tra kiểm soát ngân sách khi phát sinh (sau `python tests/live/t212.py run`, trước clean):
//   * Quản trị: màn Ngân sách — hộp "Kiểm soát khi phát sinh" (đang chặn, theo tháng), nhật ký vượt ngân sách, bảng lập có cột bộ phận;
//     so sánh ngân sách – thực hiện có cam kết còn mở / còn được chi, bấm đúp xem chi tiết cam kết; đơn mua có dải ngân sách, cột vụ việc /
//     khoản mục phí; lập đơn mua vượt → hỏi lý do vượt → lưu được, nhật ký thêm một dòng.
//   * MUA212 (không có quyền vượt): đề nghị chi vượt hiện dải "Không lưu được — cần người có quyền vượt ngân sách".
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-212';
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
  async function pick(p, scope, text) {
    await scope.click(); await p.keyboard.type(text); await p.waitForTimeout(400);
    await p.locator('.combo-opt', { hasText: text }).first().click(); await p.waitForTimeout(300);
  }

  // ---------------- Quản trị ----------------
  {
    const { p, errs, ctx } = await session('admin', 'Admin@123');
    await p.goto(E + '/#/gl/budgets'); await p.waitForTimeout(2000);
    await p.locator('[data-testid=budget-control]').click(); await p.waitForTimeout(800);
    say(await p.locator('[data-testid=budget-mode]').inputValue() === 'block', 'tuỳ chọn: đang chặn');
    say(flat(await p.locator('.dlg').last().innerText()).includes('Cam kết: đề nghị mua'), 'hộp tuỳ chọn giải thích cách tính');
    await p.screenshot({ path: `erp/${name}-settings.png` });
    await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);
    await p.locator('.toolbar button', { hasText: 'Nhật ký vượt ngân sách' }).click(); await p.waitForTimeout(1200);
    const logRows = await p.locator('.dlg .dg-table tbody tr').count();
    say(logRows === 4, `nhật ký vượt: ${logRows} dòng`);
    await p.screenshot({ path: `erp/${name}-overrides.png` });
    await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);
    await rows(p).first().dblclick(); await p.waitForTimeout(1500);
    const ed = flat(await p.locator('.dlg').last().innerText());
    say(ed.includes('Bộ phận') && ed.includes('Khoản mục phí'), 'bảng lập ngân sách có cột khoản mục phí, bộ phận');
    await p.screenshot({ path: `erp/${name}-budget-editor.png` });
    await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);

    await p.goto(E + '/#/gl/budget-compare'); await p.waitForTimeout(1500);
    await p.locator('.toolbar select').nth(1).selectOption('3'); await p.locator('.toolbar select').nth(2).selectOption('3'); await p.waitForTimeout(1500);
    const head = flat(await p.locator('.dg-table').first().locator('thead').innerText());
    say(head.includes('Cam kết còn mở') && head.includes('Còn được chi') && head.includes('Bộ phận'), 'so sánh có cột cam kết, còn được chi, bộ phận');
    const r6427 = rows(p).filter({ hasText: '6427' }).first();
    say(flat(await r6427.innerText()).includes('3.600.000') && flat(await r6427.innerText()).includes('-1.600.000'), `dòng 6427: cam kết 3.600.000, còn -1.600.000 (${flat(await r6427.innerText())})`);
    await p.screenshot({ path: `erp/${name}-compare.png` });
    await r6427.dblclick(); await p.waitForTimeout(1200);
    const cm = await p.locator('.dlg .dg-table tbody tr').count();
    say(cm === 3, `chi tiết cam kết 6427: ${cm} đơn mua`);
    await p.screenshot({ path: `erp/${name}-commitments.png` });
    await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);

    // Đơn mua đang có: dải ngân sách + cột vụ việc / khoản mục phí.
    await p.goto(E + '/#/purchase/orders'); await p.waitForTimeout(2000);
    await rows(p).filter({ hasText: '3.300.000' }).first().dblclick(); await p.waitForTimeout(2500);
    const strip = p.locator('[data-testid=budget-strip]');
    say(await strip.count() === 1 && flat(await strip.innerText()).includes('NS TK 6427, bộ phận BP'), `đơn mua có dải ngân sách: ${await strip.count() ? flat(await strip.innerText()) : ''}`);
    const th = flat(await p.locator('.dlg table.lines-table thead').innerText());
    say(th.includes('Vụ việc') && th.includes('Khoản mục phí'), 'dòng đơn mua có cột vụ việc, khoản mục phí');
    const vals = await p.locator('.dlg table.lines-table tbody tr').first().locator('input').evaluateAll((xs) => xs.map((x) => x.value));
    say(vals.includes('CP1'), `khoản mục phí CP1 nhận từ đề nghị (${vals.join(', ')})`);
    await p.screenshot({ path: `erp/${name}-po.png` });
    await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    // Lập đơn mua vượt → hỏi lý do vượt → lưu.
    await p.locator('.toolbar button', { hasText: /^\s*Mới\s*$/ }).first().click(); await p.waitForTimeout(1500);
    await pick(p, p.locator('.dlg .fld', { hasText: 'Nhà cung cấp' }).locator('input').first(), 'NCC212');
    const tr = p.locator('.dlg table.lines-table tbody tr').first();
    await pick(p, tr.locator('td').nth(1).locator('input').first(), 'DV212');
    await tr.locator('td').nth(2).locator('input').first().fill('1');
    await tr.locator('td').nth(3).locator('input').first().fill('15000000'); await p.keyboard.press('Tab');
    await pick(p, tr.locator('td').nth(8).locator('input').first(), 'BP1');
    await p.waitForTimeout(1800);
    const s2 = flat(await p.locator('[data-testid=budget-strip]').innerText());
    say(s2.includes('vượt') && s2.includes('Khi lưu sẽ hỏi lý do'), `đơn mới vượt: ${s2}`);
    await p.screenshot({ path: `erp/${name}-po-new.png` });
    await p.locator('.dlg .dlg-foot button', { hasText: 'Lưu' }).last().click(); await p.waitForTimeout(1500);
    say(await p.locator('[data-testid=prompt-text]').count() === 1 && (await p.locator('.dlg-title, .dlg-head').allInnerTexts()).some((t) => t.includes('Vượt ngân sách')),
      'hỏi lý do vượt ngân sách');
    say(await p.locator('[data-testid=prompt-ok]').isDisabled(), 'chưa ghi lý do: nút lưu tắt');
    await p.locator('[data-testid=prompt-text]').fill('Bao tri may chu gap theo chi dao giam doc');
    await p.screenshot({ path: `erp/${name}-reason.png` });
    await p.locator('[data-testid=prompt-ok]').click(); await p.waitForTimeout(2000);
    say(await p.locator('.dlg').count() === 0, 'đơn đã lưu, đóng hộp');
    const bad = errs.filter((e) => !e.includes('409 POST /api/orders'));
    say(bad.length === 0, `quản trị không lỗi khác: ${bad.join(' | ')}`);
    await ctx.close();
  }

  // ---------------- MUA212: đề nghị chi vượt, không có quyền vượt ----------------
  {
    const { p, errs, ctx } = await session('mua212', 'Thu@123456');
    await p.goto(E + '/#/cash/requests'); await p.waitForTimeout(1500);
    await p.locator('.toolbar button', { hasText: /^\s*Đề nghị chi\s*$/ }).first().click(); await p.waitForTimeout(1500);
    await pick(p, p.locator('.dlg .fld', { hasText: 'TK đối ứng' }).locator('input').first(), '6428');
    await p.locator('.dlg .fld', { hasText: 'Số tiền (VND)' }).locator('input').first().fill('9000000'); await p.keyboard.press('Tab');
    await pick(p, p.locator('.dlg .fld', { hasText: 'Bộ phận (mã thống kê)' }).locator('input').first(), 'BP2');
    await p.waitForTimeout(1800);
    const s = flat(await p.locator('[data-testid=budget-strip]').innerText());
    say(s.includes('TK 6428, bộ phận BP2') && s.includes('Tính khi gửi duyệt') && s.includes('Không lưu được'), `đề nghị chi vượt: ${s}`);
    say(flat(await p.locator('.dlg').last().innerText()).includes('Khoản mục phí'), 'đề nghị chi có ô khoản mục phí');
    await p.screenshot({ path: `erp/${name}-request.png` });
    say(errs.length === 0, `MUA212 không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
