// Kiểm tra nhật ký thay đổi theo trường (191) trên trình duyệt: Khách hàng › Lịch sử (thêm + sửa, cũ → mới), Nhật ký thay đổi dữ liệu (lọc chứng từ: đầu phiếu
// + dòng sửa / thêm, dòng không đổi không hiện), cài số năm giữ. Dữ liệu thử tạo qua API trước khi mở trình duyệt; cuối kịch bản xoá bằng SQL.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const API = 'http://localhost:5190/api';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();

async function api(method, path, body, token) {
  const r = await fetch(API + path, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': '1', ...(token ? { Authorization: 'Bearer ' + token } : {}) },
    body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${path} ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

(async () => {
  const clFrom = Number(sql('select coalesce(max(id), 0) from change_log'));
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  let pid = null, vid = null;
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const T = (await api('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
    pid = (await api('POST', '/partners', { code: 'UI235', name: 'Khách thử nhật ký', phone: '0241', is_customer: true, is_supplier: false, is_employee: false, is_active: true }, T)).id;
    const p = (await api('GET', '/partners', null, T)).find((x) => x.id === pid);
    await api('PUT', `/partners/${pid}`, { ...p, phone: '0249', address: 'Số 1 Tràng Tiền' }, T);
    const lines = [{ debit_account: '6427', credit_account: '1111', amount: 100000, description: 'Văn phòng phẩm' }, { debit_account: '6428', credit_account: '1111', amount: 200000, description: 'Tiếp khách' }];
    vid = (await api('POST', '/vouchers', { voucher_type: 'PK', voucher_date: '2026-02-12', description: 'Phiếu thử UI235', currency: 'VND', exchange_rate: 1, post: false, lines }, T)).id;
    await api('PUT', `/vouchers/${vid}`, { voucher_type: 'PK', voucher_date: '2026-02-12', description: 'Phiếu thử UI235', currency: 'VND', exchange_rate: 1, post: false,
      lines: [{ ...lines[0], amount: 120000 }, lines[1], { debit_account: '6421', credit_account: '1111', amount: 30000, description: 'Gửi xe' }] }, T);

    const pg = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.goto(E + '/#/ar/customers'); await pg.waitForTimeout(1200);
    say(await pg.locator('[data-testid=cat-history]').isDisabled(), 'chưa chọn dòng: nút Lịch sử tắt');
    await pg.locator('.dg-table tbody tr', { hasText: 'UI235' }).first().click(); await pg.waitForTimeout(300);
    await pg.locator('[data-testid=cat-history]').click(); await pg.waitForTimeout(1000);
    const d = flat(await pg.locator('[data-testid=cl-dialog]').innerText());
    say((await pg.locator('[data-testid=cl-dialog] [data-testid=cl-group]').count()) === 2, 'lịch sử khách hàng: 2 lần (thêm, sửa)');
    say(d.includes('Điện thoại 0241 0249') && d.includes('Địa chỉ (trống) Số 1 Tràng Tiền') && d.includes('admin'), `sửa: cũ → mới, người sửa: ${d.slice(0, 160)}`);
    say(d.includes('Thêm mới') && d.includes('Mã UI235'), 'thêm: giá trị ban đầu');
    await pg.screenshot({ path: 'erp/erp-235-partner.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(300);

    await pg.goto(E + '/#/sys/change-log'); await pg.waitForTimeout(1500);
    await pg.selectOption('[data-testid=cl-table]', 'vouchers');
    await pg.fill('[data-testid=cl-q]', 'UI235');
    await pg.locator('[data-testid=cl-search]').click(); await pg.waitForTimeout(1200);
    const c = flat(await pg.locator('[data-testid=cl-groups]').innerText());
    say((await pg.locator('[data-testid=cl-group]').count()) === 1, 'lọc chứng từ + chữ: 1 lần lưu khớp (tạo)');
    await pg.fill('[data-testid=cl-q]', String(vid));
    await pg.locator('[data-testid=cl-search]').click(); await pg.waitForTimeout(1200);
    const c2 = flat(await pg.locator('[data-testid=cl-group]').first().innerText());   // lần sửa (mới nhất)
    say((await pg.locator('[data-testid=cl-group]').count()) === 2, 'lọc theo mã chứng từ: tạo + sửa');
    say(c2.includes('Dòng hạch toán — dòng 1') && c2.includes('Số tiền 100000 120000') && c2.includes('Dòng hạch toán — dòng 3') && !c2.includes('dòng 2') && !c2.includes('voucher_id') && !c2.includes('Mã số'),
      'sửa chứng từ: dòng 1 sửa số tiền, thêm dòng 3, dòng 2 không đổi không hiện');
    await pg.screenshot({ path: 'erp/erp-235-changelog.png', fullPage: true });

    await pg.fill('[data-testid=cl-years]', '7');
    await pg.locator('[data-testid=cl-years-save]').click(); await pg.waitForTimeout(800);
    say(sql('select retention_years from change_log_settings') === '7', 'lưu số năm giữ');
    void c;
  } finally {
    if (vid) sql(`delete from voucher_lines where voucher_id = ${vid}; delete from vouchers where id = ${vid}`);
    if (pid) sql(`delete from partners where id = ${pid}`);
    sql(`update change_log_settings set retention_years = 0, updated_at = null, updated_by = null where id = 1; delete from change_log where id > ${clFrom}; `
      + `delete from audit_log where id > ${auditFrom} and entity in ('partners', 'voucher', 'change_log_settings')`);
    console.log('dọn:', sql('select count(*) from partners'), sql('select retention_years from change_log_settings'));
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
