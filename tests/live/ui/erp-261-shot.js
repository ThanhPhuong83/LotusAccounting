// Lịch hỏi trợ lý AI (220) trên trình duyệt — chạy sau `python -I tests/live/t261.py run`, trước clean: node erp-261-shot.js <id đơn vị T261>.
// Quản trị AI › Trợ lý lập chứng từ: ô "lịch hỏi trợ lý" + số lịch đang chạy; người dùng t261a: nút Lịch hỏi định kỳ → danh sách, thêm lịch hằng tuần (kiểm lỗi
// thiếu câu hỏi), chạy thử → "1 đề xuất", Xem kết quả → mở hội thoại "[Lịch] …" có thẻ đề xuất chờ duyệt; tạm dừng; xoá.
// Tự chạy máy chủ AI giả (fake_ai.py cổng 9562, cùng khoá với t261). Dữ liệu thuộc đơn vị T261 — `t261.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui261.jsonl';

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T261') { console.log('Cần id đơn vị T261 (chạy t261.py run trước).'); process.exit(1); }
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9562', 'sk-test-261-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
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
    await p.locator('[data-testid=ai-tab-agent]').click(); await p.waitForTimeout(1000);
    await p.selectOption('[data-testid=aga-company]', String(cid)); await p.waitForTimeout(300);
    say(await p.locator('[data-testid=aga-schedules]').isChecked(), 'quản trị: lịch hỏi trợ lý đang bật cho T261');

    // 2. Người dùng.
    const ctx = await browser.newContext({ viewport: { width: 1400, height: 950 } });
    const q = await ctx.newPage();
    q.on('pageerror', (e) => errs.push('pageerror2: ' + e.message));
    q.on('response', (r) => { if (r.status() >= 400 && !r.url().endsWith('/assistant/schedules')) errs.push(r.status() + ' ' + r.url()); });
    await enter(q, 't261a', 'T261@pass1');
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
    await q.locator('[data-testid=ai-sched-open]').click(); await q.waitForTimeout(800);
    const s1 = Number(sql(`select min(id) from ai_schedules where company_id = ${cid}`));
    say(flat(await q.locator(`[data-testid=ai-sched-row-${s1}]`).innerText()).includes('Hằng tuần thứ Hai lúc 7:00'), 'danh sách: lịch có sẵn, mô tả tần suất');
    await q.locator('[data-testid=ai-sched-add]').click();
    await q.fill('[data-testid=ai-sched-name]', 'Chi dinh ky thu Sau');
    await q.selectOption('[data-testid=ai-sched-freq]', 'weekly');
    await q.selectOption('[data-testid=ai-sched-weekday]', '5');
    await q.fill('[data-testid=ai-sched-hour]', '17');
    await q.locator('[data-testid=ai-sched-save]').click(); await q.waitForTimeout(800);
    say(flat(await q.locator('body').innerText()).includes('Nhập câu hỏi cho trợ lý'), 'thiếu câu hỏi → báo lỗi');
    await q.fill('[data-testid=ai-sched-prompt]', 'LẬP: ' + JSON.stringify({ voucher_type: 'PC', description: 'Chi dinh ky', lines: [{ debit_account: '6427', amount: 200000 }] }));
    await q.locator('[data-testid=ai-sched-save]').click(); await q.waitForTimeout(1000);
    const s3 = Number(sql(`select id from ai_schedules where company_id = ${cid} and name = 'Chi dinh ky thu Sau'`));
    say(s3 > 0 && sql(`select to_char(next_run_at at time zone 'Asia/Ho_Chi_Minh', 'ID HH24') from ai_schedules where id = ${s3}`) === '5 17', 'thêm lịch thứ Sáu 17 giờ');
    await q.locator(`[data-testid=ai-sched-run-${s3}]`).click();
    await q.locator(`[data-testid=ai-sched-last-${s3}]`, { hasText: 'đề xuất' }).waitFor({ timeout: 20000 }).catch(() => undefined);
    say(flat(await q.locator(`[data-testid=ai-sched-last-${s3}]`).innerText()).includes('1 đề xuất'), 'chạy thử → 1 đề xuất');
    await q.screenshot({ path: 'erp/erp-261-schedules.png' });
    await q.locator(`[data-testid=ai-sched-open-${s3}]`).click(); await q.waitForTimeout(1500);
    const conv = flat(await q.locator('.ai-conv.on').innerText());
    const aid = Number(sql(`select max(id) from ai_actions where company_id = ${cid}`));
    say(conv.includes('[Lịch] Chi dinh ky thu Sau') && (await q.locator(`[data-testid=ai-action-status-${aid}]`).innerText()) === 'Chờ duyệt',
      'Xem kết quả → hội thoại "[Lịch] …" có thẻ đề xuất chờ duyệt');
    await q.screenshot({ path: 'erp/erp-261-result.png' });
    await q.locator('[data-testid=ai-sched-open]').click(); await q.waitForTimeout(800);
    await q.locator(`[data-testid=ai-sched-toggle-${s3}]`).click(); await q.waitForTimeout(800);
    say(sql(`select active from ai_schedules where id = ${s3}`) === 'f' && flat(await q.locator(`[data-testid=ai-sched-row-${s3}]`).innerText()).includes('Tạm dừng'), 'tạm dừng');
    await q.locator(`[data-testid=ai-sched-del-${s3}]`).click();
    await q.locator('button.btn-danger', { hasText: 'Xoá' }).click(); await q.waitForTimeout(800);
    say(sql(`select count(*) from ai_schedules where id = ${s3}`) === '0', 'xoá lịch');
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
