// Trợ lý AI đề xuất thao tác CRM (234) trên trình duyệt — chạy sau `python -I tests/live/t275.py run`, trước clean: node erp-275-shot.js <id đơn vị T275>.
// Quản trị: vai trò chỉ có quyền CRM không bị cảnh báo thiếu quyền, hai thao tác CRM trong cấu hình đơn vị; nhân viên: thẻ đề xuất việc chăm sóc → Duyệt "Tạo việc"
// → mở Lịch chăm sóc; thẻ phiếu yêu cầu (SLA) → Duyệt "Tạo phiếu" → bấm mã phiếu mở thẳng phiếu ở màn Phiếu yêu cầu.
// Kịch bản bật lại trợ lý cho T275 (t275 tắt ở cuối) bằng SQL; tự chạy máy chủ AI giả (fake_ai.py cổng 9567). Dữ liệu thuộc T275 — clean xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui275.jsonl';

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T275') { console.log('Cần id đơn vị T275 (chạy t275.py run trước).'); process.exit(1); }
  sql(`update ai_agent_settings set enabled = true, actions = '{crm_activity_create,crm_case_create}' where company_id = ${cid}`);
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9567', 'sk-test-275-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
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
  try {
    // 1. Quản trị.
    const p = await page();
    await enter(p, 'admin', 'Admin@123');
    await p.goto(E + '/#/ai/admin'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-roles]').click(); await p.waitForTimeout(800);
    say(await p.locator('[data-testid=ai-role-ai_agent-T275S]').isChecked() && !flat(await p.locator('[data-testid=ai-role-T275S]').innerText()).includes('thiếu quyền'),
      'vai trò chỉ có quyền CRM + ai.agent: không cảnh báo thiếu quyền');
    await p.locator('[data-testid=ai-tab-agent]').click(); await p.waitForTimeout(1000);
    await p.selectOption('[data-testid=aga-company]', String(cid)); await p.waitForTimeout(300);
    say(await p.locator('[data-testid=aga-kind-crm_activity_create]').isChecked() && await p.locator('[data-testid=aga-kind-crm_case_create]').isChecked()
      && !(await p.locator('[data-testid=aga-kind-voucher_draft]').isChecked()), 'cấu hình đơn vị: hai thao tác CRM');
    say(flat(await p.locator('[data-testid=aga-roles]').innerText()).includes('T275S (chỉ CRM)'), 'vai trò được dùng ghi rõ "chỉ CRM"');
    await p.screenshot({ path: 'erp/erp-275-admin.png', fullPage: true });
    await p.close();

    // 2. Nhân viên.
    const q = await page();
    await enter(q, 't275s1', 'T275@pass1');
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
    // 3. Phiếu yêu cầu.
    await q.fill('.ai-input textarea', 'GỌI propose_crm_case: ' + JSON.stringify({ subject: 'Khách báo hàng móp méo', partner_code: 'KH01', priority: 'urgent', category: 'Khiếu nại', description: 'Lô giao sáng nay' }));
    await q.keyboard.press('Enter');
    await q.waitForFunction((k) => [...document.querySelectorAll('.ai-action')].some((e) => e.innerText.includes(k)), 'Khách báo hàng móp méo', { timeout: 20000 });
    const a2 = last();
    const c2 = flat(await q.locator(`[data-testid=ai-action-${a2}]`).innerText());
    say(c2.includes('Đề xuất tạo phiếu yêu cầu / khiếu nại') && c2.includes('Khẩn cấp') && c2.includes('Hạn xử lý (SLA)') && c2.includes('Duyệt — tạo phiếu'),
      'thẻ phiếu yêu cầu: mức ưu tiên, hạn SLA');
    await q.locator(`[data-testid=ai-action-${a2}]`).screenshot({ path: 'erp/erp-275-case-card.png' });
    await q.locator(`[data-testid=ai-action-approve-${a2}]`).click();
    await q.getByRole('button', { name: 'Tạo phiếu', exact: true }).click(); await q.waitForTimeout(1500);
    const code = sql(`select c.code from crm_cases c join ai_actions a on a.result_id = c.id where a.id = ${a2} and a.status = 'done'`);
    say(code !== '' && (await q.locator(`[data-testid=ai-action-open-${a2}]`).innerText()) === code, 'duyệt → tạo phiếu, thẻ hiện mã phiếu');
    await q.screenshot({ path: 'erp/erp-275-assistant.png' });
    await q.locator(`[data-testid=ai-action-open-${a2}]`).click(); await q.waitForTimeout(1800);
    say(q.url().endsWith('#/crm/cases') && (await q.getByText(`${code} — Khách báo hàng móp méo`).count()) > 0, 'bấm mã phiếu → màn Phiếu yêu cầu mở thẳng phiếu');
    await q.screenshot({ path: 'erp/erp-275-case-open.png' });
    await q.keyboard.press('Escape'); await q.waitForTimeout(400);
    // 4. Việc chăm sóc (hội thoại mới).
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
    const opp = sql(`select code from crm_opportunities where company_id = ${cid} and name = 'Co hoi s1'`);
    const d = new Date(Date.now() + 2 * 86400000).toISOString().slice(0, 10);
    await q.fill('.ai-input textarea', 'GỌI propose_crm_activity: ' + JSON.stringify({ activity_type: 'call', subject: 'Gọi xác nhận lịch giao hàng', due_date: d, due_time: '10:15', opportunity_code: opp }));
    await q.keyboard.press('Enter');
    await q.waitForFunction((k) => [...document.querySelectorAll('.ai-action')].some((e) => e.innerText.includes(k)), 'Gọi xác nhận lịch giao hàng', { timeout: 20000 });
    const a1 = last();
    const c1 = flat(await q.locator(`[data-testid=ai-action-${a1}]`).innerText());
    say(c1.includes('Đề xuất tạo việc chăm sóc khách hàng') && c1.includes('Gọi điện') && c1.includes('10:15') && c1.includes(opp) && c1.includes('Duyệt — tạo việc'),
      'thẻ việc chăm sóc: loại, hạn, cơ hội, nút Duyệt — tạo việc');
    await q.locator(`[data-testid=ai-action-${a1}]`).screenshot({ path: 'erp/erp-275-activity-card.png' });
    await q.locator(`[data-testid=ai-action-approve-${a1}]`).click();
    await q.getByRole('button', { name: 'Tạo việc', exact: true }).click(); await q.waitForTimeout(1500);
    say((await q.locator(`[data-testid=ai-action-status-${a1}]`).innerText()) === 'Đã tạo'
      && sql(`select count(*) from crm_activities x join ai_actions a on a.result_id = x.id where a.id = ${a1} and a.status = 'done' and x.company_id = ${cid}`) === '1', 'duyệt → tạo việc, thẻ "Đã tạo"');

    await q.locator(`[data-testid=ai-action-open-${a1}]`).click(); await q.waitForTimeout(1500);
    say(q.url().endsWith('#/crm/activities'), 'liên kết việc chăm sóc → Lịch chăm sóc khách hàng');
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
