// Văn bản pháp luật + soát tham số (205), đơn vị 1: thêm văn bản (số hiệu trống → lỗi), tìm; màn soát tham số: đếm tham số cần xem, gắn văn bản căn cứ + chu kỳ,
// Đã soát → hạn soát tiếp; mục tự theo dõi. Chỉ chạy khi CSDL chưa có văn bản / soát tham số; cuối kịch bản xoá sạch (psql).
// Chạy: node erp-247-shot.js
const { chromium } = require('playwright');
const { execSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = '"C:/Program Files/PostgreSQL/17/bin/psql.exe" -h localhost -p 55700 -U postgres -d erp_dev -Atc ';
const sql = (q) => execSync(PSQL + JSON.stringify(q)).toString().trim();

(async () => {
  if (sql('select count(*) from legal_documents') !== '0' || sql('select count(*) from legal_param_reviews') !== '0') {
    console.log('CSDL đã có văn bản / soát tham số — bỏ qua.'); process.exit(1);
  }
  const clFrom = sql('select coalesce(max(id), 0) from change_log');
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
    await pg.goto(E + '/#/sys/legal-documents'); await pg.waitForTimeout(1200);
    say(flat(await pg.locator('[data-testid=lg-docs]').innerText()).includes('Chưa có văn bản'), 'danh mục văn bản trống');
    await pg.click('[data-testid=lg-new]'); await pg.waitForTimeout(400);
    await pg.fill('[aria-label="Trích yếu"]', 'Thong tu thu UI');
    await pg.click('[data-testid=lg-save]'); await pg.waitForTimeout(700);
    say(await pg.getByText('Nhập số hiệu văn bản.').first().isVisible(), 'thiếu số hiệu → báo lỗi');
    await pg.fill('[aria-label="Số hiệu"]', 'UI247/2026/TT-BTC');
    await pg.fill('[aria-label="Cơ quan ban hành"]', 'Bo Tai chinh');
    await pg.fill('[aria-label="Đường dẫn"]', 'https://vanban.example/ui247');
    await pg.locator('.dlg label').filter({ hasText: 'Thuế GTGT' }).locator('input').check();
    await pg.click('[data-testid=lg-save]'); await pg.waitForTimeout(1000);
    const row = flat(await pg.locator('[data-testid=lg-docs] tbody').innerText());
    say(row.includes('UI247/2026/TT-BTC') && row.includes('Thông tư') && row.includes('Còn hiệu lực') && row.includes('Thuế GTGT'), 'văn bản mới: ' + row.slice(0, 120));
    await pg.screenshot({ path: 'erp/247-documents.png' });

    await pg.goto(E + '/#/sys/legal-params'); await pg.waitForTimeout(1500);
    const cnt = await pg.locator('[data-testid=lp-count]').innerText();
    say(/\d+ tham số cần xem/.test(cnt), 'đếm tham số cần xem: ' + cnt);
    const vat = pg.locator('[data-testid=lp-row]').filter({ hasText: 'vat.rates' });
    say(flat(await vat.innerText()).includes('Chưa soát lần nào'), 'thuế suất GTGT: chưa soát');
    await vat.getByRole('button', { name: 'Sửa vat.rates' }).click(); await pg.waitForTimeout(400);
    await pg.selectOption('[aria-label="Văn bản căn cứ"]', { label: 'UI247/2026/TT-BTC — Thong tu thu UI' });
    await pg.fill('[aria-label="Chu kỳ soát"]', '6');
    await pg.click('[data-testid=lp-save]'); await pg.waitForTimeout(900);
    await vat.getByRole('button', { name: 'Đã soát' }).click(); await pg.waitForTimeout(900);
    const v = flat(await vat.innerText());
    say(v.includes('UI247/2026/TT-BTC') && v.includes('mỗi 6 tháng') && !v.includes('Chưa soát lần nào') && /\d\d\/\d\d\/\d{4}/.test(v), 'gắn căn cứ + đã soát: ' + v.slice(0, 200));
    await pg.click('[data-testid=lp-new]'); await pg.waitForTimeout(400);
    await pg.fill('[aria-label="Mã tham số"]', 'user.muc_luong_vung');
    await pg.fill('[aria-label="Tên tham số"]', 'Muc luong toi thieu vung');
    await pg.fill('[aria-label="Giá trị"]', 'theo HRM');
    await pg.click('[data-testid=lp-save]'); await pg.waitForTimeout(900);
    say(flat(await pg.locator('[data-testid=lp-table]').innerText()).includes('Muc luong toi thieu vung'), 'mục tự theo dõi');
    await pg.screenshot({ path: 'erp/247-params.png', fullPage: true });
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo') && !(e.startsWith('400') && e.includes('/api/legal/documents'))).length === 0,
      'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
    sql(`delete from legal_param_reviews; delete from legal_documents; delete from change_log where id > ${clFrom} and table_name in ('legal_documents', 'legal_param_reviews')`);
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
