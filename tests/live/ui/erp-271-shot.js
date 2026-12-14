// CRM — quy tắc chăm sóc tự động (230) trên trình duyệt; chạy sau `python -I tests/live/t271.py run`, trước clean: node erp-271-shot.js <id đơn vị T271>.
// Trưởng phòng (crm.all): lập quy tắc mới; mở quy tắc "Sau hoa don - nhom G1", bỏ lọc nhóm → xem trước có KH02 → chạy quy tắc này → nhật ký có việc mới;
// nhân viên t271s1: chỉ xem (không có nút lập / chạy). Dữ liệu thuộc đơn vị T271 — `t271.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T271') { console.log('Cần id đơn vị T271 (chạy t271.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const enter = async (user) => {
    const ctx = await browser.newContext({ viewport: { width: 1450, height: 950 } });
    const p = await ctx.newPage();
    p.on('dialog', (d) => d.accept(d.type() === 'prompt' ? 'Da thay linh kien' : undefined));
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', user === 'admin' ? 'Admin@123' : 'T271@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    return p;
  };
  const pick = async (p, testid, text) => {
    const inp = p.locator(`[data-testid=${testid}] input`).first();
    await inp.click(); await inp.fill(text); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  };
  try {
    const b = await enter('t271boss');
    await b.goto(E + '/#/crm/care-rules'); await b.reload(); await b.waitForTimeout(1800);
    // 1. Lập quy tắc mới.
    await b.locator('[data-testid=care-add]').click(); await b.waitForTimeout(600);
    await b.fill('[data-testid=care-name]', 'Nhac sinh nhat 3 ngay');
    await b.selectOption('[data-testid=care-trigger]', 'birthday');
    await b.fill('[data-testid=care-days]', '3');
    await b.fill('[data-testid=care-subject]', 'Tang qua {lien_he}');
    await b.selectOption('[data-testid=care-assign]', 'fixed');
    await pick(b, 'care-user', 't271s1');
    await b.locator('[data-testid=care-save]').click(); await b.waitForTimeout(1000);
    say(sql(`select r.trigger || '|' || r.days || '|' || r.subject || '|' || u.username || '|' || (r.start_date = current_date)::text from crm_care_rules r join users u on u.id = r.user_id
      where r.company_id = ${cid} and r.name = 'Nhac sinh nhat 3 ngay'`) === 'birthday|3|Tang qua {lien_he}|t271s1|true', 'lập quy tắc: áp dụng từ hôm nay');
    // 2. Sửa quy tắc, xem trước, chạy.
    await b.locator('text=Sau hoa don - nhom G1').first().dblclick(); await b.waitForTimeout(800);
    await b.selectOption('[data-testid=care-group]', '');
    await b.locator('[data-testid=care-save]').click(); await b.waitForTimeout(1000);
    await b.locator('text=Sau hoa don - nhom G1').first().dblclick(); await b.waitForTimeout(800);
    await b.locator('[data-testid=care-preview]').click(); await b.waitForTimeout(800);
    const pv = flat(await b.locator('[data-testid=care-preview-table]').innerText());
    say(pv.includes('Sẽ tạo 1 việc') && pv.includes('KH02'), 'bỏ lọc nhóm → xem trước có KH02');
    await b.screenshot({ path: 'erp/erp-271-rule.png', fullPage: true });
    await b.locator('[data-testid=care-run-one]').click(); await b.waitForTimeout(1000);
    say(sql(`select count(*) from crm_care_log l join crm_care_rules r on r.id = l.rule_id where r.company_id = ${cid} and r.name = 'Sau hoa don - nhom G1'`) === '1', 'chạy quy tắc này: tạo 1 việc');
    await b.getByRole('button', { name: 'Đóng', exact: true }).last().click(); await b.waitForTimeout(400);
    await b.locator('.toolbar button', { hasText: 'Tải lại' }).click(); await b.waitForTimeout(1200);
    say(flat(await b.locator('[data-testid=care-log]').innerText()).includes('Goi Khach 2'), 'nhật ký có việc mới tạo');
    await b.screenshot({ path: 'erp/erp-271-list.png', fullPage: true });

    // 3. Nhân viên chỉ xem.
    const s = await enter('t271s1');
    await s.goto(E + '/#/crm/care-rules'); await s.reload(); await s.waitForTimeout(1500);
    say(await s.locator('[data-testid=care-add]').isDisabled() && await s.locator('[data-testid=care-run]').isDisabled(), 'nhân viên: không lập / chạy được');
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
