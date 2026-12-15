// Nhập hoá đơn bán từ Excel: chứng từ cần duyệt báo ở bước Kiểm tra, nhập xong lưu nháp chờ duyệt. Chạy sau `python tests/live/t284.py run`, trước clean.
// Tham số: <company_id> [thư mục ảnh]. API=http://localhost:5191 để chạy với API khác cổng của web. Tệp Excel: C:/temp/uicheck/erp/t284.xlsx (t284 tạo).
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await (await browser.newContext({ viewport: { width: 1500, height: 900 } })).newPage();
    pg.on('pageerror', (e) => errs.push(e.message));
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    pg.on('response', async (r) => { if (r.url().includes('/trade-import') && r.status() >= 400) console.log(r.status(), await r.text().catch(() => '')); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/sales/excel-import'); await pg.reload(); await pg.waitForTimeout(2500);
    await pg.setInputFiles('input[type=file]', { name: 't284.xlsx', mimeType: 'application/octet-stream', buffer: require('fs').readFileSync('C:/temp/uicheck/erp/t284.xlsx') }); await pg.waitForTimeout(300);
    const strip = pg.locator('.check-strip');
    await pg.getByRole('button', { name: 'Kiểm tra' }).click(); await pg.waitForTimeout(2500);
    say((await strip.innerText()).includes('1 chứng từ cần duyệt — sẽ lưu nháp và gửi duyệt'), 'Kiểm tra: ' + await strip.innerText());
    say(await pg.getByText('khi nhập sẽ lưu nháp và gửi duyệt').count() > 0, 'lưu ý ở đúng chứng từ');
    if (dir) await pg.screenshot({ path: dir + '/293-check.png' });
    await pg.getByRole('button', { name: 'Nhập vào phần mềm' }).click(); await pg.waitForTimeout(2500);
    const t = await strip.innerText();
    say(t.includes('đã lưu nháp và gửi duyệt') && t.includes('1 chứng từ đã ghi sổ'), 'Nhập: ' + t);
    if (dir) await pg.screenshot({ path: dir + '/293-done.png' });
  } catch (e) { ok = false; console.log('BAD ' + e.message); if (dir) await browser.contexts()[0]?.pages()[0]?.screenshot({ path: dir + '/293-error.png' }); } finally { await browser.close(); }
  if (errs.length) { ok = false; console.log('BAD lỗi trang: ' + errs.join(' | ')); }
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI'); process.exit(ok ? 0 : 1);
})();
