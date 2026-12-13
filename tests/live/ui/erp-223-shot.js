// Kiểm tra 178 (sau `python tests/live/t204.py run`, trước clean): hộp phát hành hoá đơn thay thế có "Căn cứ với người mua" (điểm b khoản 1 Điều 10
// TT 91/2026) — thiếu căn cứ bị chặn, nhập văn bản thoả thuận thì phát hành được; bảng kê chiết khấu cách trừ trên hoá đơn kỳ sau không có nút
// "Bảng kê kèm hoá đơn điều chỉnh". Script phát hành bản nháp hoá đơn HD ngày 02/04/2026 của t204 qua API (sandbox) để có hoá đơn thay thế.
// Tham số: <company_id>.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
(async () => {
  const cid = Number(process.argv[2]);
  const A = 'http://localhost:5190/api';
  const sql = (q) => execFileSync('C:/Program Files/PostgreSQL/17/bin/psql.exe', ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q],
    { encoding: 'utf8' }).trim();
  const token = (await (await fetch(A + '/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username: 'admin', password: 'Admin@123' }) })).json()).token;
  const api = async (method, path, body) => {
    const r = await fetch(A + path, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': String(cid), Authorization: 'Bearer ' + token },
      body: body === undefined ? undefined : JSON.stringify(body) });
    const t = await r.text();
    if (r.status >= 400) throw new Error(`${method} ${path} -> ${r.status} ${t}`);
    return t ? JSON.parse(t) : null;
  };
  const e5 = sql(`select e.id from einvoices e join vouchers v on v.id = e.voucher_id where e.company_id = ${cid} and v.voucher_type = 'HD'
                  and v.voucher_date = '2026-04-02' and e.status in ('draft', 'error', 'issued', 'sent', 'accepted') order by e.id desc limit 1`);
  const vno = sql(`select v.voucher_no from einvoices e join vouchers v on v.id = e.voucher_id where e.id = ${e5}`);
  if (sql(`select status from einvoices where id = ${e5}`) === 'draft') await api('POST', `/einvoices/${e5}/issue`, {});

  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/issue')) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  // 1) Thay thế hoá đơn lập sai: hộp phát hành có căn cứ với người mua.
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: vno }).first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Thay thế' }).first().click(); await p.waitForTimeout(700);
  await p.locator('[data-testid=replace-ok]').click(); await p.waitForTimeout(1200);
  await p.locator('.dg-table tbody tr', { hasText: vno }).first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Phát hành HĐ thay thế' }).first().click(); await p.waitForTimeout(900);
  let d = p.locator('.dlg').last();
  const kinds = await d.locator('[data-testid=issue-ack-kind] option').allInnerTexts();
  say(kinds.length === 4 && kinds[0].includes('Văn bản thoả thuận') && kinds[3].includes('sàn thương mại điện tử'), `căn cứ: 4 lựa chọn (${kinds.join(' | ')})`);
  say(flat(await d.innerText()).includes('điểm b khoản 1 Điều 10'), 'hộp phát hành nêu căn cứ pháp lý');
  await d.locator('button', { hasText: 'Phát hành' }).last().click(); await p.waitForTimeout(1200);
  say(flat(await d.locator('.form-error').innerText()).includes('phải có văn bản thoả thuận'), 'thiếu căn cứ → báo lỗi từ máy chủ');
  await p.screenshot({ path: 'erp/erp-223-issue.png' });
  await d.locator('[data-testid=issue-ack-kind]').selectOption('notice'); await p.waitForTimeout(200);
  say(flat(await d.innerText()).includes('Nội dung / cách thông báo') && flat(await d.innerText()).includes('Ngày thông báo'), 'chọn thông báo → nhãn đổi theo');
  await d.locator('[data-testid=issue-ack-kind]').selectOption('agreement');
  await d.locator('[data-testid=issue-ag-desc]').fill('Biên bản điều chỉnh số 01/BB');
  const today = new Date().toLocaleDateString('en-CA');
  await d.locator('.form-grid.two .fld').nth(1).locator('input.inp').fill(today.split('-').reverse().join('/')); await p.keyboard.press('Tab');
  await p.screenshot({ path: 'erp/erp-223-issue-filled.png' });
  await d.locator('button', { hasText: 'Phát hành' }).last().click(); await p.waitForTimeout(1800);
  say(sql(`select buyer_ack_kind || '|' || agreement_desc from einvoices where related_id = ${e5} and kind = 'replace' and status <> 'draft'`) === 'agreement|Biên bản điều chỉnh số 01/BB',
    'phát hành thay thế: lưu căn cứ văn bản thoả thuận');

  // 2) Bảng kê chiết khấu trừ trên hoá đơn kỳ sau: không có bảng kê kèm hoá đơn điều chỉnh.
  await p.goto(E + '/#/sales/rebates'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr', { hasText: 'CK1' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  await d.locator('[data-testid="rebate-periods"] button', { hasText: 'Bảng kê' }).first().click(); await p.waitForTimeout(1200);
  say(await p.locator('[data-testid=bangke-official]').count() === 0, 'trừ trên hoá đơn kỳ sau: không có nút bảng kê kèm hoá đơn điều chỉnh');

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
