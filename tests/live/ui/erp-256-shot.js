// Khôi phục giá trị cũ từ nhật ký thay đổi trên đơn vị thử T240 (chạy sau `t240.py run` — bước 28 để lại đối tượng KH28B, mã cũ KH28 đã trống, trước clean):
// Khách hàng › chọn KH28B › Lịch sử → lần sửa có nút "Khôi phục giá trị cũ", lần thêm không có; mở → trường Mã "Khôi phục được" (đã chọn);
// khôi phục → báo đã khôi phục, lịch sử thêm lần khôi phục, danh sách hiện lại mã KH28.
// Chạy: node erp-256-shot.js <id đơn vị T240>
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const cid = Number(process.argv[2]);

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/ar/customers'); await pg.reload(); await pg.waitForTimeout(1500);
    await pg.locator('.dg-table tbody tr', { hasText: 'KH28B' }).first().click(); await pg.waitForTimeout(300);
    await pg.locator('[data-testid=cat-history]').click(); await pg.waitForTimeout(1200);
    const groups = pg.locator('[data-testid=cl-dialog] [data-testid=cl-group]');
    const n = await groups.count();
    say(n >= 6 && await groups.first().locator('[data-testid=cl-restore]').count() === 1 && await groups.last().locator('[data-testid=cl-restore]').count() === 0,
      `lịch sử ${n} lần: lần sửa có nút khôi phục, lần thêm không`);
    say(flat(await groups.first().innerText()).includes('KH28B'), 'lần sửa mới nhất: đổi mã thành KH28B');
    await groups.first().locator('[data-testid=cl-restore]').click(); await pg.waitForTimeout(1000);
    const row = pg.locator('[data-testid=clr-row][data-field=code]');
    say(flat(await row.innerText()).includes('Khôi phục được') && await row.locator('input[type=checkbox]').isChecked(), 'phương án: Mã khôi phục được, đã chọn');
    await pg.screenshot({ path: 'erp/256-restore.png' });
    await pg.click('[data-testid=clr-save]'); await pg.waitForTimeout(1500);
    say(await pg.getByText('Đã khôi phục 1 trường.').first().isVisible(), 'báo đã khôi phục 1 trường');
    say(await groups.count() === n + 1 && flat(await groups.first().innerText()).includes('/change-log/restore'), 'lịch sử thêm lần khôi phục');
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(400);
    const grid = flat(await pg.locator('.dg-table').first().innerText());
    say(grid.includes('KH28') && !grid.includes('KH28B'), 'danh sách làm tươi: mã KH28');
    say(errs.filter((e) => !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
