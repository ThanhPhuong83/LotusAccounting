// Trợ lý AI đề xuất chuyển giai đoạn cơ hội / cập nhật phiếu yêu cầu / tạo khách tiềm năng (235) trên trình duyệt —
// chạy sau `python -I tests/live/t276.py run`, trước clean: node erp-276-shot.js <id đơn vị T276>.
// Kịch bản tạo thêm một cơ hội và một phiếu cho t276s1 qua API, bật lại ba thao tác bằng SQL (t276 tắt ở cuối), tự chạy máy chủ AI giả (fake_ai.py cổng 9568).
// Quản trị: ba thao tác trong cấu hình đơn vị; nhân viên: thẻ chuyển giai đoạn → Duyệt → mở Cơ hội bán hàng; thẻ cập nhật phiếu → Duyệt → mở thẳng phiếu;
// thẻ khách tiềm năng → Duyệt → mở Khách tiềm năng. Dữ liệu thuộc T276 — clean xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const API = 'http://localhost:5190/api';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui276.jsonl';

async function call(method, url, body, token) {
  const r = await fetch(API + url, {
    method, body: body ? JSON.stringify(body) : undefined,
    headers: { 'Content-Type': 'application/json', 'X-Company-Id': String(cid), ...(token ? { Authorization: 'Bearer ' + token } : {}) },
  });
  if (!r.ok) throw new Error(`${method} ${url} -> ${r.status} ${await r.text()}`);
  return r.json();
}

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T276') { console.log('Cần id đơn vị T276 (chạy t276.py run trước).'); process.exit(1); }
  sql(`update ai_agent_settings set enabled = true, actions = '{crm_opp_stage,crm_case_update,crm_lead_create}' where company_id = ${cid}`);
  const tok = (await call('POST', '/auth/login', { username: 't276s1', password: 'T276@pass1' })).token;
  const kh = Number(sql(`select id from partners where company_id = ${cid} and code = 'KH01'`));
  const oid = (await call('POST', '/crm/opportunities', { code: null, name: 'Co hoi UI 276', partner_id: kh, contact_name: null, company_name: null, phone: null, email: null,
    source: null, stage: 'new', expected_value: 5000000, probability: 10, expected_close: null, owner_id: null, note: null }, tok)).id;
  const kid = (await call('POST', '/crm/cases', { code: null, subject: 'Phieu UI 276', partner_id: kh, contact_id: null, requester_name: null, requester_phone: null,
    requester_email: null, description: null, category: null, channel: 'phone', owner_id: null, priority: 'normal' }, tok)).id;
  const opp = sql(`select code from crm_opportunities where id = ${oid}`);
  const cas = sql(`select code from crm_cases where id = ${kid}`);

  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9568', 'sk-test-276-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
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
    // 1. Quản trị.
    const p = await page();
    await enter(p, 'admin', 'Admin@123');
    await p.goto(E + '/#/ai/admin'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-agent]').click(); await p.waitForTimeout(1000);
    await p.selectOption('[data-testid=aga-company]', String(cid)); await p.waitForTimeout(300);
    say(await p.locator('[data-testid=aga-kind-crm_opp_stage]').isChecked() && await p.locator('[data-testid=aga-kind-crm_case_update]').isChecked()
      && await p.locator('[data-testid=aga-kind-crm_lead_create]').isChecked() && !(await p.locator('[data-testid=aga-kind-crm_case_create]').isChecked()),
      'cấu hình đơn vị: ba thao tác CRM mới');
    await p.screenshot({ path: 'erp/erp-276-admin.png', fullPage: true });
    await p.close();

    const q = await page();
    await enter(q, 't276s1', 'T276@pass1');
    // 2. Chuyển giai đoạn.
    const a1 = await ask(q, 'propose_crm_opportunity_stage', { opportunity_code: opp, stage: 'proposal' }, opp);
    const foot = flat(await q.locator('[data-testid=ai-agent-on]').innerText());
    say(foot.includes('thao tác CRM') && !foot.includes('()') && !foot.includes('chứng từ'), `chân màn hình nêu đúng phạm vi đề xuất: ${foot}`);
    const c1 = flat(await q.locator(`[data-testid=ai-action-${a1}]`).innerText());
    say(c1.includes('Giai đoạn hiện tại') && c1.includes('Đã báo giá (xác suất 50%)') && c1.includes('Duyệt — chuyển giai đoạn'), 'thẻ chuyển giai đoạn: hiện tại → mới, xác suất');
    await q.locator(`[data-testid=ai-action-${a1}]`).screenshot({ path: 'erp/erp-276-stage-card.png' });
    await q.locator(`[data-testid=ai-action-approve-${a1}]`).click();
    await q.getByRole('button', { name: 'Chuyển giai đoạn', exact: true }).click(); await q.waitForTimeout(1500);
    say((await q.locator(`[data-testid=ai-action-status-${a1}]`).innerText()) === 'Đã chuyển' && sql(`select stage from crm_opportunities where id = ${oid}`) === 'proposal',
      'duyệt → cơ hội sang "Đã báo giá", thẻ "Đã chuyển"');
    await q.locator(`[data-testid=ai-action-open-${a1}]`).click(); await q.waitForTimeout(1500);
    say(q.url().endsWith('#/crm/pipeline'), 'mã cơ hội → màn Cơ hội bán hàng');

    // 3. Cập nhật phiếu.
    const a2 = await ask(q, 'propose_crm_case_update', { case_code: cas, message: 'Chào anh, bên em đã nhận và đang kiểm tra.' }, 'đã nhận và đang kiểm tra');
    const c2 = flat(await q.locator(`[data-testid=ai-action-${a2}]`).innerText());
    say(c2.includes('Trao đổi với khách (chỉ ghi vào phiếu)') && c2.includes('Đang xử lý') && c2.includes('Duyệt — cập nhật phiếu'), 'thẻ cập nhật phiếu: chỉ ghi vào phiếu, trạng thái sau duyệt');
    await q.locator(`[data-testid=ai-action-${a2}]`).screenshot({ path: 'erp/erp-276-case-card.png' });
    await q.locator(`[data-testid=ai-action-approve-${a2}]`).click();
    say(flat(await q.locator('.confirm-text').last().innerText()).includes('Phần mềm không gửi gì cho khách'), 'hộp xác nhận nói rõ không gửi cho khách');
    await q.getByRole('button', { name: 'Cập nhật phiếu', exact: true }).click(); await q.waitForTimeout(1500);
    say((await q.locator(`[data-testid=ai-action-status-${a2}]`).innerText()) === 'Đã cập nhật' && sql(`select status from crm_cases where id = ${kid}`) === 'in_progress',
      'duyệt → phiếu "Đang xử lý", thẻ "Đã cập nhật"');
    await q.locator(`[data-testid=ai-action-open-${a2}]`).click(); await q.waitForTimeout(1800);
    say(q.url().endsWith('#/crm/cases') && (await q.getByText('đã nhận và đang kiểm tra').count()) > 0, 'mã phiếu → mở thẳng phiếu, thấy trao đổi vừa ghi');
    await q.screenshot({ path: 'erp/erp-276-case-open.png' });
    await q.keyboard.press('Escape'); await q.waitForTimeout(400);

    // 4. Khách tiềm năng.
    const a3 = await ask(q, 'propose_crm_lead', { company_name: 'Cty Sen Vang', full_name: 'Chi Lan', source: 'Website', interest: 'Hỏi giá quà Tết', expected_value: 20000000 }, 'Cty Sen Vang');
    const c3 = flat(await q.locator(`[data-testid=ai-action-${a3}]`).innerText());
    say(c3.includes('20.000.000 đ') && c3.includes('T276S1') && c3.includes('Duyệt — tạo khách tiềm năng'), 'thẻ khách tiềm năng: giá trị, người phụ trách');
    await q.locator(`[data-testid=ai-action-${a3}]`).screenshot({ path: 'erp/erp-276-lead-card.png' });
    await q.locator(`[data-testid=ai-action-approve-${a3}]`).click();
    await q.getByRole('button', { name: 'Tạo', exact: true }).click(); await q.waitForTimeout(1500);
    const lead = sql(`select l.code from crm_leads l join ai_actions a on a.result_id = l.id where a.id = ${a3} and a.status = 'done'`);
    say(lead !== '' && (await q.locator(`[data-testid=ai-action-open-${a3}]`).innerText()) === lead, 'duyệt → tạo khách tiềm năng, thẻ hiện mã');
    await q.screenshot({ path: 'erp/erp-276-assistant.png' });
    await q.locator(`[data-testid=ai-action-open-${a3}]`).click(); await q.waitForTimeout(1500);
    say(q.url().endsWith('#/crm/leads') && (await q.getByText('Cty Sen Vang').count()) > 0, 'mã → màn Khách tiềm năng có dòng mới');
    await q.screenshot({ path: 'erp/erp-276-leads.png' });
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
