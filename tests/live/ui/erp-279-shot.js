// Trợ lý AI CRM: người liên hệ theo tên + chuyển khách tiềm năng thành khách hàng (238) trên trình duyệt —
// chạy sau `python -I tests/live/t279.py run`, trước clean: node erp-279-shot.js <id đơn vị T279>. Tự chạy máy chủ AI giả (fake_ai.py cổng 9569).
// Quản trị: thao tác "Chuyển khách tiềm năng" trong cấu hình đơn vị; nhân viên: thẻ việc chăm sóc có người liên hệ; thẻ chuyển lead (khách mới + cơ hội)
// → Duyệt → "Đã chuyển" → mở Hồ sơ khách hàng. Dữ liệu thuộc T279 — clean xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const API = 'http://localhost:5190/api';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui279.jsonl';

async function call(method, url, body, token) {
  const r = await fetch(API + url, {
    method, body: body ? JSON.stringify(body) : undefined,
    headers: { 'Content-Type': 'application/json', 'X-Company-Id': String(cid), ...(token ? { Authorization: 'Bearer ' + token } : {}) },
  });
  if (!r.ok) throw new Error(`${method} ${url} -> ${r.status} ${await r.text()}`);
  return r.json();
}

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T279') { console.log('Cần id đơn vị T279 (chạy t279.py run trước).'); process.exit(1); }
  const tok = (await call('POST', '/auth/login', { username: 't279s1', password: 'T279@pass1' })).token;
  const lid = (await call('POST', '/crm/leads', { code: null, full_name: 'Anh Khoa', title: 'Giám đốc', company_name: 'Cty Sen Hong UI', tax_code: null, phone: null,
    email: null, address: null, source: 'Hội chợ', interest: null, expected_value: 15000000, owner_id: null, note: null }, tok)).id;
  const lead = sql(`select code from crm_leads where id = ${lid}`);

  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9569', 'sk-test-279-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((r) => srv.stdout.once('data', r));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const last = () => Number(sql(`select coalesce(max(id), 0) from ai_actions where company_id = ${cid}`));
  const enter = async (pg, user, pass) => {
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', user); await pg.fill('input[type=password]', pass); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  };
  const page = async () => {
    const pg = await browser.newPage({ viewport: { width: 1450, height: 950 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    return pg;
  };
  const ask = async (q, tool, args, key) => {
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
    await q.fill('.ai-input textarea', `GỌI ${tool}: ` + JSON.stringify(args));
    await q.keyboard.press('Enter');
    await q.waitForFunction((k) => [...document.querySelectorAll('.ai-action')].some((e) => e.innerText.includes(k)), key, { timeout: 20000 });
    return last();
  };
  try {
    const p = await page();
    await enter(p, 'admin', 'Admin@123');
    await p.goto(E + '/#/ai/admin'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-agent]').click(); await p.waitForTimeout(1000);
    await p.selectOption('[data-testid=aga-company]', String(cid)); await p.waitForTimeout(300);
    const kind = p.locator('[data-testid=aga-kind-crm_lead_convert]');
    say(await kind.isChecked() && flat(await kind.locator('xpath=..').innerText()).includes('Chuyển khách tiềm năng thành khách hàng / cơ hội'),
      'cấu hình đơn vị: thao tác chuyển khách tiềm năng');
    await p.screenshot({ path: 'erp/erp-279-admin.png', fullPage: true });
    await p.close();

    const q = await page();
    await enter(q, 't279s1', 'T279@pass1');
    const a1 = await ask(q, 'propose_crm_activity', { subject: 'Gọi hẹn lịch giao quà', partner_code: 'KH01', contact_name: 'anh Minh' }, 'Gọi hẹn lịch giao quà');
    const c1 = flat(await q.locator(`[data-testid=ai-action-${a1}]`).innerText());
    say(c1.includes('Người liên hệ') && c1.includes('Trần Văn Minh'), 'thẻ việc chăm sóc có người liên hệ tìm theo tên');
    await q.locator(`[data-testid=ai-action-${a1}]`).screenshot({ path: 'erp/erp-279-activity-card.png' });
    await q.locator(`[data-testid=ai-action-reject-${a1}]`).click(); await q.waitForTimeout(800);

    const a2 = await ask(q, 'propose_crm_lead_convert', { lead_code: lead, create_opportunity: true, opportunity_name: 'Quà Tết Sen Hồng', expected_value: 18000000 }, lead);
    const c2 = flat(await q.locator(`[data-testid=ai-action-${a2}]`).innerText());
    say(c2.includes('Tạo khách hàng mới') && c2.includes('tạo Anh Khoa') && c2.includes('Quà Tết Sen Hồng') && c2.includes('18.000.000 đ')
      && c2.includes('Duyệt — chuyển thành khách hàng'), 'thẻ chuyển khách tiềm năng: khách mới, người liên hệ, cơ hội');
    await q.locator(`[data-testid=ai-action-${a2}]`).screenshot({ path: 'erp/erp-279-convert-card.png' });
    await q.locator(`[data-testid=ai-action-approve-${a2}]`).click();
    say(flat(await q.locator('.confirm-text').last().innerText()).includes('Lịch sử chăm sóc đi theo'), 'hộp xác nhận nêu lịch sử chăm sóc đi theo');
    await q.getByRole('button', { name: 'Chuyển', exact: true }).click(); await q.waitForTimeout(1500);
    const pcode = sql(`select p.code from crm_leads l join partners p on p.id = l.converted_partner_id where l.id = ${lid}`);
    say((await q.locator(`[data-testid=ai-action-status-${a2}]`).innerText()) === 'Đã chuyển' && pcode !== ''
      && (await q.locator(`[data-testid=ai-action-open-${a2}]`).innerText()).startsWith(pcode), `duyệt → "Đã chuyển", thẻ hiện mã khách ${pcode}`);
    await q.screenshot({ path: 'erp/erp-279-assistant.png' });
    await q.locator(`[data-testid=ai-action-open-${a2}]`).click(); await q.waitForTimeout(2000);
    say(q.url().endsWith('#/crm/customer360') && (await q.getByText('Cty Sen Hong UI').count()) > 0, 'mã khách → Hồ sơ khách hàng');
    await q.screenshot({ path: 'erp/erp-279-customer360.png' });
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
