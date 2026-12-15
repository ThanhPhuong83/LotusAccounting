// Biên bản đối chiếu công nợ: gửi / in theo điều kiện của lần Xem đang hiện; "Chọn tất cả" theo ô lọc của lưới; đối tượng không còn trong
// kết quả thì bỏ chọn. Mọi lời gọi gửi thư, danh sách công nợ được giả lập trong trình duyệt — KHÔNG gửi thư thật, không ghi dữ liệu.
// Chạy: node erp-284-shot.js
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const row = (id, code, name) => ({ partner_id: id, partner_code: code, partner_name: name, group_name: null, opening_debit: 0, opening_credit: 0,
  period_debit: 100, period_credit: 0, closing_debit: 100, closing_credit: 0 });

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [], sent = [];
  let ok = true, list = [row(1, 'AAA', 'Khach A'), row(2, 'BBB', 'Khach B'), row(3, 'ABC', 'Khach C')];
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1450, height: 900 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    await pg.route('**/reports/partner-balances*', (r) => r.fulfill({ json: list }));
    await pg.route('**/ar/confirmations/send', (r) => { sent.push(r.request().postDataJSON()); return r.fulfill({ json: [] }); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    await pg.goto(E + '/#/ar/confirmations'); await pg.reload(); await pg.waitForTimeout(2000);
    const boxes = pg.locator('tbody input[type=checkbox]');
    const send = async () => { await pg.getByRole('button', { name: 'Gửi email' }).click(); await pg.waitForTimeout(400);
      const text = await pg.locator('[role=dialog]').last().innerText(); await pg.locator('[role=dialog]').last().getByRole('button', { name: 'Gửi', exact: true }).click(); await pg.waitForTimeout(600);
      await pg.keyboard.press('Escape'); await pg.waitForTimeout(300); return text; };
    say(await boxes.count() === 3, 'lưới hiện 3 đối tượng');

    await pg.getByRole('button', { name: 'Chọn tất cả' }).click(); await pg.waitForTimeout(300);
    await pg.locator('.tb-field', { hasText: 'Tài khoản' }).locator('input').fill('136');
    const text = await send();
    say(sent[0]?.account === '131' && sent[0].partner_ids.length === 3, 'sửa ô Tài khoản chưa bấm Xem: vẫn gửi theo TK 131 đang hiện');
    say(text.includes('131') && text.includes('3'), 'hộp xác nhận ghi rõ TK, kỳ, số đối tượng');

    list = [row(1, 'AAA', 'Khach A'), row(3, 'ABC', 'Khach C')];
    await pg.getByRole('button', { name: 'Xem', exact: true }).click(); await pg.waitForTimeout(800);
    await send();
    say(sent[1]?.account === '136' && JSON.stringify([...sent[1].partner_ids].sort()) === '[1,3]', 'xem lại: đối tượng không còn trên lưới tự bỏ chọn');

    await pg.getByRole('button', { name: 'Bỏ chọn' }).click();
    const filters = pg.locator('thead input:not([type=checkbox])');
    await filters.nth(await filters.count() >= 8 ? 1 : 0).fill('AAA'); await pg.waitForTimeout(700);
    say(await boxes.count() === 1, 'lọc cột còn 1 dòng');
    await pg.getByRole('button', { name: 'Chọn tất cả' }).click(); await pg.waitForTimeout(300);
    await send();
    say(JSON.stringify(sent[2]?.partner_ids) === '[1]', '"Chọn tất cả" chỉ chọn dòng đang hiện');
    await pg.screenshot({ path: 'erp/erp-284-confirm.png' });
    say(errs.length === 0, 'không lỗi trang' + (errs.length ? ': ' + errs.join(' | ') : ''));
  } catch (e) { console.log('BAD lỗi: ' + e.message); ok = false; }
  await browser.close();
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
