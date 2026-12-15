// Hướng dẫn chuẩn theo màn hình (240): nút "?" sáng khi phần mềm có sẵn hướng dẫn; hộp hiện tiêu đề / bước / lưu ý / liên kết sang màn khác;
// quản trị soạn bản riêng (thay bản chuẩn) rồi "Dùng lại hướng dẫn chuẩn". Màn thử: Phiếu thu tiền mặt. Tự dọn bản riêng bằng SQL.
// Chạy: node erp-281-shot.js
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const KEY = 'cash/receipts';

(async () => {
  const auditFrom = sql('select coalesce(max(id), 0) from change_log');
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    say(sql(`select count(*) from screen_guides where screen_key = '${KEY}'`) === '0', 'chưa có bản riêng cho màn thử');
    const pg = await browser.newPage({ viewport: { width: 1450, height: 950 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 500 || (r.status() >= 400 && !r.url().includes('/screen-guides/'))) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    await pg.goto(E + '/#/' + KEY); await pg.reload(); await pg.waitForTimeout(1500);
    say((await pg.locator('[data-testid=screen-guide]').getAttribute('class')).includes('is-on'), 'có hướng dẫn chuẩn: nút "?" sáng');
    await pg.click('[data-testid=screen-guide]'); await pg.waitForTimeout(800);
    const box = pg.locator('[data-testid=guide-text]');
    say(await box.locator('h4', { hasText: 'Màn này dùng để làm gì' }).count() === 1 && await box.locator('ol li').count() >= 5
      && await box.locator('.guide-note').count() >= 1, 'hiện tiêu đề, các bước đánh số, ô lưu ý');
    say(await pg.getByText('Hướng dẫn chuẩn của phần mềm.').isVisible(), 'ghi rõ là hướng dẫn chuẩn');
    await pg.screenshot({ path: 'erp/erp-281-guide.png' });

    // Bản riêng thay bản chuẩn.
    await pg.click('[data-testid=guide-edit]'); await pg.waitForTimeout(300);
    const pre = await pg.locator('[aria-label="Nội dung hướng dẫn"]').inputValue();
    say(pre.startsWith('# Màn này dùng để làm gì'), 'soạn bản riêng: điền sẵn nội dung chuẩn');
    await pg.fill('[aria-label="Nội dung hướng dẫn"]', pre.replace('# Màn này dùng để làm gì', '# Quy định riêng của công ty\n! Phiếu thu trên 20 triệu phải có kế toán trưởng ký.\n\n# Màn này dùng để làm gì'));
    await pg.click('[data-testid=guide-save]'); await pg.waitForTimeout(800);
    say(await box.locator('h4').first().innerText() === 'Quy định riêng của công ty' && await pg.getByText('Hướng dẫn riêng của đơn vị').isVisible(), 'lưu bản riêng → hiện bản riêng');
    say(sql(`select count(*) from screen_guides where screen_key = '${KEY}'`) === '1', 'bản riêng lưu ở máy chủ');
    await pg.click('[data-testid=guide-restore]'); await pg.waitForTimeout(400);
    await pg.getByRole('button', { name: 'Đồng ý', exact: true }).click();
    await pg.waitForTimeout(800);
    say(await box.locator('h4').first().innerText() === 'Màn này dùng để làm gì' && sql(`select count(*) from screen_guides where screen_key = '${KEY}'`) === '0',
      'dùng lại hướng dẫn chuẩn → xoá bản riêng');

    // Liên kết sang màn khác.
    await box.locator('[data-testid=guide-link]', { hasText: 'Tạo phiếu thu từ hoá đơn' }).first().click(); await pg.waitForTimeout(1200);
    say(pg.url().endsWith('#/cash/receipt-from-invoices') && await pg.locator('[data-testid=guide-text]').count() === 0, 'bấm liên kết → mở màn đó, đóng hộp hướng dẫn');
  } finally {
    sql(`delete from screen_guides where screen_key = '${KEY}'`);
    sql(`delete from change_log where id > ${auditFrom} and table_name = 'screen_guides'`);
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / máy chủ' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
