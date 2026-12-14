// Báo kết quả lịch hỏi trợ lý (222) trên trình duyệt — chạy sau `python -I tests/live/t263.py run`, trước clean: node erp-263-shot.js <id đơn vị T263>.
// Màn trợ lý của t263a: nút "N đề xuất chờ bạn duyệt" → hộp danh sách thẻ → Duyệt → nút biến mất; Lịch hỏi định kỳ: cách gửi thư + kết quả gửi thư lần trước,
// form có ô "Gửi email kết quả cho bạn". Không gọi AI (dữ liệu do t263 tạo) — dữ liệu thuộc đơn vị T263, `t263.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T263') { console.log('Cần id đơn vị T263 (chạy t263.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const q = await browser.newPage({ viewport: { width: 1400, height: 950 } });
    q.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    q.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await q.goto(E);
    await q.fill('input[autocomplete=username]', 't263a'); await q.fill('input[type=password]', 'T263@pass1'); await q.keyboard.press('Enter');
    await q.waitForTimeout(1500);
    await q.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);

    const uid = sql("select id from users where username = 't263a'");
    const pend = sql(`select count(*) from ai_actions where company_id = ${cid} and user_id = ${uid} and status = 'pending'`);
    say((await q.locator('[data-testid=ai-pending]').innerText()).trim() === `${pend} đề xuất chờ bạn duyệt`, `nút: ${pend} đề xuất chờ bạn duyệt`);
    await q.locator('[data-testid=ai-pending]').click(); await q.waitForTimeout(1000);
    const aid = Number(sql(`select max(id) from ai_actions where company_id = ${cid} and user_id = ${uid} and status = 'pending'`));
    say(flat(await q.locator('[data-testid=ai-pending-list]').innerText()).includes('Chi dinh ky'), 'hộp danh sách: thẻ đề xuất');
    await q.screenshot({ path: 'erp/erp-263-pending.png' });
    await q.locator(`[data-testid=ai-action-approve-${aid}]`).click();
    await q.getByRole('button', { name: 'Lập nháp', exact: true }).click(); await q.waitForTimeout(1500);
    say(sql(`select status from ai_actions where id = ${aid}`) === 'done' && (await q.locator(`[data-testid=ai-action-status-${aid}]`).innerText()) === 'Đã lập', 'duyệt ngay trong hộp');
    await q.keyboard.press('Escape'); await q.waitForTimeout(1200);
    say(await q.locator('[data-testid=ai-pending]').count() === 0, 'hết đề xuất chờ → nút biến mất');

    await q.locator('[data-testid=ai-sched-open]').click(); await q.waitForTimeout(800);
    const s1 = sql(`select id from ai_schedules where company_id = ${cid} and name = 'Hoi tai khoan'`);
    const row = flat(await q.locator(`[data-testid=ai-sched-row-${s1}]`).innerText());
    say(row.includes('Gửi email mỗi lần chạy') && (await q.locator(`[data-testid=ai-sched-mail-${s1}]`).innerText()).startsWith('Không gửi thư: Chưa bật gửi thư'),
      'lịch: cách gửi thư + lý do chưa gửi được');
    await q.locator(`[data-testid=ai-sched-edit-${s1}]`).click(); await q.waitForTimeout(400);
    say(await q.inputValue('[data-testid=ai-sched-notify]') === 'always', 'form: ô gửi email kết quả');
    await q.selectOption('[data-testid=ai-sched-notify]', 'none');
    await q.locator('[data-testid=ai-sched-save]').click(); await q.waitForTimeout(800);
    say(sql(`select notify from ai_schedules where id = ${s1}`) === 'none', 'đổi sang không gửi email');
    await q.screenshot({ path: 'erp/erp-263-schedules.png' });
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
