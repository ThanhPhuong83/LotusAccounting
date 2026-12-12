// Kiểm tra màn Giao dịch liên kết (sau `python tests/live/t213.py run`, trước clean):
//   * Quản trị: Kê khai năm 2026 đã chốt (B4 / B6, Mục III có giá trị theo hồ sơ, khống chế lãi vay, Mục IV, chi tiết chứng từ có dòng chỉnh tay);
//     năm 2027 bản nháp có nút chốt, Mục II gợi ý miễn trừ; tab Bên liên kết (sửa: hình thức, đối tượng gắn); tab Thiết lập (ánh xạ, TK lãi tiền gửi,
//     số đầu kỳ); khế ước vay có ô "Không áp dụng khống chế lãi vay".
//   * XEM213 (chỉ xem): đọc được kê khai, không có nút chốt / bỏ chốt / lưu.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-213';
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

  // ---------------- Quản trị ----------------
  {
    const { p, errs, ctx } = await session('admin', 'Admin@123');
    await p.goto(E + '/#/tax/related-party'); await p.waitForTimeout(2500);
    await p.locator('[data-testid=rpt-year]').selectOption('2026'); await p.waitForTimeout(2000);
    const status = flat(await p.locator('[data-testid=rpt-status]').innerText());
    say(status.includes('Đã chốt'), `2026 đã chốt: ${status}`);
    const body = flat(await p.locator('.split').first().innerText());
    say(body.includes('80.000.000') && body.includes('20.000.000'), 'thẻ B4 80.000.000, B6 20.000.000');
    say(await p.locator('[data-testid=rpt-unconfirm]').count() === 1 && await p.locator('[data-testid=rpt-confirm]').count() === 0, 'đã chốt: có Bỏ chốt, không có Chốt');
    const con = rows(p).filter({ hasText: 'Cong ty con' }).filter({ hasText: '220.000.000' });
    say(await con.count() === 1 && flat(await con.innerText()).includes('PP1'), 'Mục III: dòng công ty con 1.2 có (4) 220.000.000, PP1');
    await p.screenshot({ path: `erp/${name}-s3.png`, fullPage: true });

    await p.locator('[data-testid=rpt-view-interest]').click(); await p.waitForTimeout(500);
    const it = flat(await p.locator('[data-testid=rpt-interest]').innerText());
    say(it.includes('450.000.000') && it.includes('135.000.000') && it.includes('215.000.000') && it.includes('2024'), 'khống chế lãi vay: (13) 450tr, trần 135tr, chịu khống chế 215tr, chuyển kỳ 2024');
    await p.screenshot({ path: `erp/${name}-interest.png`, fullPage: true });

    await p.locator('[data-testid=rpt-view-s4]').click(); await p.waitForTimeout(500);
    const s4 = flat(await p.locator('[data-testid=rpt-s4]').innerText());
    say(s4.includes('203.000.000') && s4.includes('438.000.000'), 'Mục IV: dòng 11 203tr, dòng 12 438tr');
    await p.screenshot({ path: `erp/${name}-s4.png`, fullPage: true });

    await p.locator('.toolbar button', { hasText: 'Giao dịch theo sổ' }).click(); await p.waitForTimeout(1500);
    const tx = flat(await p.locator('.dlg').last().innerText());
    say(tx.includes('(chỉnh tay)') && tx.includes('Phi quan ly tap doan theo hop dong'), 'chi tiết chứng từ có dòng chỉnh tay + lý do');
    say(!tx.includes('Gia von ban cho cong ty con'), 'giá vốn bán cho công ty con không nằm trong giao dịch');
    await p.screenshot({ path: `erp/${name}-tx.png` });
    await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);

    await p.locator('[data-testid=rpt-year]').selectOption('2027'); await p.waitForTimeout(2000);
    say(flat(await p.locator('[data-testid=rpt-status]').innerText()).includes('Bản nháp'), '2027 bản nháp');
    say(await p.locator('[data-testid=rpt-confirm]').count() === 1, '2027 có nút Chốt');
    const exm = flat(await p.locator('[data-testid=rpt-exempt]').innerText());
    say(exm.includes('khoản 1 Điều 20') && exm.includes('điểm a khoản 2 Điều 20') && exm.includes('đủ điều kiện'), 'Mục II: gợi ý miễn trừ');
    await p.screenshot({ path: `erp/${name}-2027.png`, fullPage: true });

    await p.locator('[data-testid=rpt-tabs] button', { hasText: 'Bên liên kết' }).click(); await p.waitForTimeout(1200);
    say(await rows(p).count() === 3, `3 bên liên kết (${await rows(p).count()})`);
    await rows(p).filter({ hasText: 'Cong ty con' }).first().dblclick(); await p.waitForTimeout(1200);
    const checkedForms = await p.locator('[data-testid=rpt-party-forms] input:checked').count();
    const checkedPartners = await p.locator('[data-testid=rpt-party-partners] input:checked').count();
    say(checkedForms === 2 && checkedPartners === 2, `công ty con: 2 hình thức, 2 đối tượng (${checkedForms}, ${checkedPartners})`);
    await p.screenshot({ path: `erp/${name}-party.png` });
    await p.locator('.dlg button', { hasText: 'Huỷ' }).last().click(); await p.waitForTimeout(300);

    await p.locator('[data-testid=rpt-tabs] button', { hasText: 'Thiết lập' }).click(); await p.waitForTimeout(1200);
    say(await p.locator('[data-testid=rpt-set-interest_income_accounts]').inputValue() === '515', 'TK lãi tiền gửi: 515');
    const map = flat(await p.locator('[data-testid=rpt-map]').innerText());
    say(map.length > 0 && (await p.locator('[data-testid=rpt-map] tbody tr').count()) === 17, 'bảng ánh xạ TK: 16 dòng mặc định + 6428');
    await p.screenshot({ path: `erp/${name}-settings.png`, fullPage: true });

    await p.goto(E + '/#/cash/loan-contracts'); await p.waitForTimeout(2000);
    await rows(p).filter({ hasText: 'KV-ODA' }).first().dblclick(); await p.waitForTimeout(1500);
    const dlg = flat(await p.locator('.dlg').last().innerText());
    const capVal = await p.locator('.dlg .fld', { hasText: 'Không áp dụng khống chế lãi vay' }).locator('input').first().inputValue();
    say(dlg.includes('Không áp dụng khống chế lãi vay 30%') && capVal.startsWith('Vay ODA'), `khế ước vay ODA: ô điểm c đã chọn (${capVal})`);
    await p.screenshot({ path: `erp/${name}-loan.png` });
    await p.keyboard.press('Escape'); await p.waitForTimeout(300);
    say(errs.length === 0, `quản trị không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }

  // ---------------- XEM213: chỉ xem ----------------
  {
    const { p, errs, ctx } = await session('xem213', 'Thu@123456');
    await p.goto(E + '/#/tax/related-party'); await p.waitForTimeout(2500);
    await p.locator('[data-testid=rpt-year]').selectOption('2026'); await p.waitForTimeout(2000);
    say(flat(await p.locator('[data-testid=rpt-status]').innerText()).includes('Đã chốt'), 'người chỉ xem thấy kê khai đã chốt');
    const n = await p.locator('[data-testid=rpt-unconfirm], [data-testid=rpt-confirm], [data-testid=rpt-save]').count();
    say(n === 0, 'không có nút chốt / bỏ chốt / lưu');
    await p.screenshot({ path: `erp/${name}-viewer.png` });
    say(errs.length === 0, `XEM213 không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
