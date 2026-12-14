// CRM — khách tiềm năng (225) trên trình duyệt; chạy sau `python -I tests/live/t266.py run`, trước clean: node erp-266-shot.js <id đơn vị T266>.
// Màn Khách tiềm năng: nhập lead → cảnh báo trùng ngay khi rời ô điện thoại, lưu; Đã liên hệ, Đủ điều kiện; thêm hoạt động; chọn nhiều dòng → phân bổ;
// Chuyển thành khách hàng (khách mới + cơ hội) → trạng thái đã chuyển, khoá sửa. Dữ liệu thuộc đơn vị T266 — `t266.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T266') { console.log('Cần id đơn vị T266 (chạy t266.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 980 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    p.on('dialog', (d) => d.accept('Khong lien lac duoc'));
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 't266a'); await p.fill('input[type=password]', 'T266@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/crm/leads'); await p.reload(); await p.waitForTimeout(1500);

    // 1. Nhập lead — cảnh báo trùng khi rời ô điện thoại.
    await p.locator('[data-testid=lead-add]').click(); await p.waitForTimeout(600);
    await p.fill('[data-testid=lead-company]', 'Cong ty Giao Dien');
    await p.fill('[data-testid=lead-name]', 'Do Thi G');
    await p.fill('[data-testid=lead-phone]', '0903.111.222');
    await p.locator('[data-testid=lead-email]').click(); await p.waitForTimeout(800);
    say(flat(await p.locator('[data-testid=lead-dups]').innerText()).includes('Người liên hệ') , 'rời ô điện thoại → cảnh báo trùng người liên hệ');
    await p.fill('[data-testid=lead-email]', 'g@giaodien.vn');
    await p.fill('[data-testid=lead-source]', 'Hội chợ');
    await p.locator('[data-testid=lead-save]').click(); await p.waitForTimeout(1200);
    const lid = Number(sql(`select id from crm_leads where company_id = ${cid} and company_name = 'Cong ty Giao Dien'`));
    say(lid > 0 && (await p.locator('[data-testid=lead-status]').innerText()) === 'Mới', 'lưu lead — trạng thái Mới');
    await p.screenshot({ path: 'erp/erp-266-lead.png' });

    // 2. Trạng thái + hoạt động.
    await p.locator('[data-testid=lead-contacted]').click(); await p.waitForTimeout(800);
    await p.locator('[data-testid=lead-qualified]').click(); await p.waitForTimeout(800);
    say(sql(`select status from crm_leads where id = ${lid}`) === 'qualified', 'Đã liên hệ → Đủ điều kiện');
    await p.fill('[data-testid=lead-act-subject]', 'Hen gap tuan sau'); await p.locator('[data-testid=lead-act-add]').click(); await p.waitForTimeout(800);
    say(sql(`select count(*) from crm_activities where lead_id = ${lid}`) === '1', 'thêm hoạt động cho lead');

    // 3. Chuyển thành khách hàng (khách mới + cơ hội).
    await p.locator('[data-testid=lead-convert]').click(); await p.waitForTimeout(600);
    await p.locator('[data-testid=conv-new]').check();
    await p.fill('[data-testid=conv-opp-name]', 'Trang bi may tinh');
    await p.screenshot({ path: 'erp/erp-266-convert.png' });
    await p.locator('[data-testid=conv-go]').click(); await p.waitForTimeout(1500);
    const conv = sql(`select l.status || '|' || p.name || '|' || o.name from crm_leads l join partners p on p.id = l.converted_partner_id join crm_opportunities o on o.id = l.converted_opportunity_id where l.id = ${lid}`);
    say(conv === 'converted|Cong ty Giao Dien|Trang bi may tinh', 'chuyển → khách mới + cơ hội: ' + conv);
    say((await p.locator('[data-testid=lead-status]').innerText()).startsWith('Đã chuyển') && await p.locator('[data-testid=lead-save]').isDisabled(), 'đã chuyển → khoá sửa');
    await p.keyboard.press('Escape'); await p.waitForTimeout(600);

    // 4. Phân bổ hàng loạt (lead đang xử lý còn lại).
    sql(`insert into crm_leads(company_id, code, company_name, source) values (${cid}, 'LDUI1', 'Lead phan bo 1', 'Website'), (${cid}, 'LDUI2', 'Lead phan bo 2', 'Website')`);
    await p.selectOption('[data-testid=lead-status-filter]', ''); await p.waitForTimeout(500);
    await p.selectOption('[data-testid=lead-status-filter]', 'open'); await p.waitForTimeout(1200);
    const open = sql(`select id from crm_leads where company_id = ${cid} and status not in ('converted') order by id`).split('\n').filter(Boolean).map(Number);
    for (const id of open) await p.locator(`[data-testid=lead-sel-${id}]`).check();
    const inp = p.locator('[data-testid=lead-assign-to] input'); await inp.click(); await inp.fill('t266b'); await p.waitForTimeout(400); await p.keyboard.press('Enter');
    await p.locator('[data-testid=lead-assign]').click(); await p.waitForTimeout(1000);
    const ub = sql("select id from users where username = 't266b'");
    say(open.length > 0 && sql(`select count(*) from crm_leads where id in (${open.join(',')}) and owner_id = ${ub}`) === String(open.length), `phân bổ ${open.length} lead cho t266b`);
    await p.screenshot({ path: 'erp/erp-266-list.png' });
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
