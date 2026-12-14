// Trợ lý AI lập chứng từ nháp (218) trên trình duyệt — chạy sau `python -I tests/live/t259.py run`, trước clean: node erp-259-shot.js <id đơn vị T259>.
// Quản trị AI › Trợ lý lập chứng từ (cấu hình đơn vị, đề xuất gần đây) + cột quyền theo vai trò; người dùng t259a hỏi trợ lý → thẻ đề xuất (TK, số tiền) →
// Duyệt (hộp xác nhận) → "Đã lập" + số chứng từ nháp; đề xuất khác → Từ chối; mở lại hội thoại vẫn thấy thẻ đúng trạng thái.
// Tự chạy máy chủ AI giả (fake_ai.py cổng 9560, cùng khoá với t259). Chứng từ / đề xuất / nhật ký thuộc đơn vị T259 — `t259.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui259.jsonl';
const PC = { voucher_type: 'PC', date: '2026-12-11', description: 'Chi tien nuoc thang 11', lines: [{ debit_account: '6427', amount: 800000, description: 'Tien nuoc' }] };
const PT = { voucher_type: 'PT', description: 'Thu tien KH01', partner_code: 'KH01', lines: [{ credit_account: '131', amount: 2500000 }] };

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T259') { console.log('Cần id đơn vị T259 (chạy t259.py run trước).'); process.exit(1); }
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9560', 'sk-test-259-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((r) => srv.stdout.once('data', r));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const enter = async (pg, user, pass) => {
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', user); await pg.fill('input[type=password]', pass); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  };
  try {
    // 1. Quản trị.
    const p = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await enter(p, 'admin', 'Admin@123');
    await p.goto(E + '/#/ai/admin'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-roles]').click(); await p.waitForTimeout(800);
    say(await p.locator('[data-testid=ai-role-ai_agent-T259R]').isChecked() && await p.locator('[data-testid=ai-role-ai_agent-T259V]').isChecked(),
      'Quyền AI theo vai trò: cột Lập chứng từ nháp');
    say(flat(await p.locator('[data-testid=ai-role-T259V]').innerText()).includes('thiếu quyền lập chứng từ'), 'vai trò có ai.agent nhưng thiếu quyền lập chứng từ → cảnh báo');
    await p.locator('[data-testid=ai-tab-agent]').click(); await p.waitForTimeout(1000);
    await p.selectOption('[data-testid=aga-company]', String(cid)); await p.waitForTimeout(300);
    say(await p.locator('[data-testid=aga-enabled]').isChecked() && await p.locator('[data-testid=aga-type-PC]').isChecked() && !(await p.locator('[data-testid=aga-type-BN]').isChecked())
      && await p.inputValue('[data-testid=aga-max]') === '50000000', 'cấu hình đơn vị T259 đúng như đã lưu');
    say(flat(await p.locator('[data-testid=aga-roles]').innerText()).includes('T259R'), 'liệt kê vai trò được dùng');
    say(await p.locator('[data-testid=aga-row]').count() >= 3, 'đề xuất gần đây');
    await p.fill('[data-testid=aga-max]', '30000000');
    await p.locator('[data-testid=aga-type-BN]').check();
    await p.locator('[data-testid=aga-save]').click(); await p.waitForTimeout(1000);
    say(sql(`select max_amount::bigint || ' ' || array_to_string(voucher_types, ',') from ai_agent_settings where company_id = ${cid}`) === '30000000 PT,PC,BC,PK,BN', 'lưu cấu hình');
    await p.screenshot({ path: 'erp/erp-259-agent-admin.png', fullPage: true });
    await p.fill('[data-testid=aga-max]', '50000000');
    await p.locator('[data-testid=aga-type-BN]').uncheck();
    await p.locator('[data-testid=aga-save]').click(); await p.waitForTimeout(800);

    // 2. Người dùng: hỏi → thẻ đề xuất → Duyệt.
    const ctx = await browser.newContext({ viewport: { width: 1400, height: 950 } });
    const q = await ctx.newPage();
    q.on('pageerror', (e) => errs.push('pageerror2: ' + e.message));
    q.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await enter(q, 't259a', 'T259@pass1');
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
    say(flat(await q.locator('[data-testid=ai-agent-on]').innerText()).includes('PT, PC, BC, PK'), 'màn trợ lý báo được đề xuất chứng từ');
    const before = Number(sql(`select coalesce(max(id), 0) from ai_actions where company_id = ${cid}`));
    await q.fill('.ai-input textarea', 'LẬP: ' + JSON.stringify(PC)); await q.keyboard.press('Enter');
    await q.waitForSelector('.ai-action', { timeout: 20000 });
    const a1 = Number(sql(`select max(id) from ai_actions where company_id = ${cid}`));
    say(a1 > before, 'đề xuất được lưu');
    const card = flat(await q.locator(`[data-testid=ai-action-${a1}]`).innerText());
    say(card.includes('Chờ duyệt') && card.includes('6427') && card.includes('1111') && card.includes('800.000') && card.includes('Chi tien nuoc thang 11'),
      'thẻ: chờ duyệt, TK Nợ 6427 / Có 1111, số tiền, diễn giải');
    await q.screenshot({ path: 'erp/erp-259-agent-card.png' });
    await q.locator(`[data-testid=ai-action-approve-${a1}]`).click();
    await q.getByRole('button', { name: 'Lập nháp', exact: true }).click();
    await q.waitForTimeout(1500);
    const no = sql(`select result_no from ai_actions where id = ${a1}`);
    say(sql(`select status from ai_actions where id = ${a1}`) === 'done' && no.length > 0, 'duyệt → lập nháp ' + no);
    say(flat(await q.locator(`[data-testid=ai-action-${a1}]`).innerText()).includes('Đã lập') && (await q.locator(`[data-testid=ai-action-open-${a1}]`).innerText()) === no,
      'thẻ: Đã lập + số chứng từ');
    say(sql(`select v.status from ai_actions a join vouchers v on v.id = a.result_id where a.id = ${a1}`) === 'draft', 'chứng từ ở trạng thái nháp');
    await q.screenshot({ path: 'erp/erp-259-agent-done.png' });

    // 3. Đề xuất khác → Từ chối.
    await q.fill('.ai-input textarea', 'LẬP: ' + JSON.stringify(PT)); await q.keyboard.press('Enter');
    await q.waitForFunction((n) => document.querySelectorAll('.ai-action').length >= n, 2, { timeout: 20000 });
    const a2 = Number(sql(`select max(id) from ai_actions where company_id = ${cid}`));
    say(flat(await q.locator(`[data-testid=ai-action-${a2}]`).innerText()).includes('KH01 — Khach mot'), 'thẻ phiếu thu hiện đối tượng');
    await q.locator(`[data-testid=ai-action-reject-${a2}]`).click(); await q.waitForTimeout(1000);
    say(sql(`select status from ai_actions where id = ${a2}`) === 'rejected' && (await q.locator(`[data-testid=ai-action-status-${a2}]`).innerText()) === 'Đã từ chối', 'từ chối');

    // 4. Mở lại hội thoại.
    await q.reload(); await q.waitForTimeout(1200);
    await q.locator('.ai-conv').first().click(); await q.waitForTimeout(1500);
    say((await q.locator(`[data-testid=ai-action-status-${a1}]`).innerText()) === 'Đã lập' && (await q.locator(`[data-testid=ai-action-status-${a2}]`).innerText()) === 'Đã từ chối',
      'mở lại hội thoại: thẻ giữ trạng thái');
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
