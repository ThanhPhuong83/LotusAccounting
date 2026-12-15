// Giảm giá hàng mua không có nút Trả tiền / Lập phiếu chi (giảm giá làm giảm số phải trả); Chi phí mua hàng vẫn có.
// Kèm kiểm hướng dẫn chuẩn phân hệ Mua hàng hiện ở nút "?". Không ghi dữ liệu. Chạy: node erp-283-shot.js
const { chromium } = require('playwright');
const E = 'http://localhost:5180';

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1450, height: 950 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 500 || (r.status() >= 400 && !r.url().includes('/screen-guides/'))) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    const open = async (key) => { await pg.goto(E + '/#/' + key); await pg.reload(); await pg.waitForTimeout(1500); };

    await open('purchase/costs');
    say(await pg.locator('.toolbar button', { hasText: 'Trả tiền' }).count() === 1, 'Chi phí mua hàng: có nút Trả tiền');
    await open('purchase/allowances');
    say(await pg.locator('.toolbar button', { hasText: 'Trả tiền' }).count() === 0, 'Giảm giá hàng mua: không có nút Trả tiền');
    const row = pg.locator('.grid tbody tr, [role=row]').nth(1);
    if (await row.count()) {
      await row.click({ button: 'right' }); await pg.waitForTimeout(400);
      say(await pg.getByText('Lập phiếu chi tiền mặt').count() === 0, 'Giảm giá hàng mua: menu chuột phải không có Lập phiếu chi');
      await pg.keyboard.press('Escape');
    } else console.log('    (không có dòng giảm giá để thử menu chuột phải)');

    say((await pg.locator('[data-testid=screen-guide]').getAttribute('class')).includes('is-on'), 'Giảm giá hàng mua: có hướng dẫn chuẩn');
    await pg.click('[data-testid=screen-guide]'); await pg.waitForTimeout(800);
    say(await pg.locator('[data-testid=guide-text] h4', { hasText: 'Màn này dùng để làm gì' }).count() === 1, 'hộp hướng dẫn hiện nội dung');
    await pg.screenshot({ path: 'erp/erp-283-allowance-guide.png' });
    say(errs.length === 0, 'không lỗi trang / API' + (errs.length ? ': ' + errs.join(' | ') : ''));
  } catch (e) { console.log('BAD lỗi: ' + e.message); ok = false; }
  await browser.close();
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
