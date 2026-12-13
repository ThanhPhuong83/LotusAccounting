// Kiểm tra Trợ lý AI trả lời dạng luồng (187): chữ hiện dần (tên đối tượng hiện tên thật), nút Gửi đổi thành Dừng, bấm Dừng → giữ phần đã viết + "(Đã dừng.)",
// mở lại hội thoại thấy bản đã lưu; câu cần tra cứu hiện "Đang tra: …" rồi trả lời; nhật ký Quản trị AI lọc "Người dùng dừng".
// Tự chạy máy chủ AI giả (tests/live/fake_ai.py, cổng 9560); cuối kịch bản xoá nhà cung cấp, nhật ký, hội thoại đã tạo.
const { chromium } = require('playwright');
const { spawn, execFileSync } = require('child_process');
const path = require('path');
const API = 'http://localhost:5190/api';
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const KEY = 'sk-ui-231-keyABCD';
const PARTNER = 'Công ty TNHH Thương mại An Phát';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function api(method, p, body, token) {
  const r = await fetch(API + p, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': '1', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${p} -> ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

(async () => {
  const log = path.join(require('os').tmpdir(), 'fake_ai_ui231.jsonl');
  const fake = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9560', KEY, log], { stdio: 'ignore' });
  await sleep(1500);
  const usageFrom = Number(sql('select coalesce(max(id), 0) from ai_usage'));
  const convFrom = Number(sql('select coalesce(max(id), 0) from ai_conversations'));
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    const A = await p.evaluate(() => JSON.parse(localStorage.getItem('erp.session') || sessionStorage.getItem('erp.session') || 'null')?.token);
    await api('PUT', '/admin/ai/providers/0', { kind: 'anthropic', model: 'claude-opus-5-5', endpoint: 'http://localhost:9560', api_key: KEY, clear_key: false, effort: null,
      max_output_tokens: 4000, is_active: true, note: 'ui231' }, A);

    // 1. Chữ hiện dần; giữa chừng bấm Dừng.
    await p.goto(E + '/#/ai/assistant'); await p.waitForTimeout(1500);
    await p.fill('.ai-input textarea', `Trả lời chậm về ${PARTNER}`);
    await p.keyboard.press('Enter');
    await p.waitForSelector('[data-testid=ai-streaming]', { timeout: 20000 });
    await p.waitForFunction(() => (document.querySelector('[data-testid=ai-streaming]')?.textContent ?? '').includes('Đoạn 6.'), null, { timeout: 20000 });
    const t1 = await p.locator('[data-testid=ai-streaming]').innerText();
    await p.waitForTimeout(700);
    const t2 = await p.locator('[data-testid=ai-streaming]').innerText();
    say(t2.length > t1.length && !t2.includes('Đoạn 40.'), `chữ hiện dần (${t1.length} → ${t2.length} ký tự)`);
    say(t2.includes(`Khách ${PARTNER} đáng chú ý.`) && !t2.includes('ĐT:'), 'tên đối tượng hiện tên thật khi đang chảy');
    say(await p.locator('[data-testid=ai-stop]').isVisible(), 'đang trả lời: nút Gửi đổi thành Dừng');
    await p.screenshot({ path: 'erp/erp-231-streaming.png' });
    await p.locator('[data-testid=ai-stop]').click();
    await p.waitForSelector('.ai-md.stopped', { timeout: 10000 });
    await p.waitForTimeout(1200);
    const st = await p.locator('.ai-md.stopped').last().innerText();
    say(st.trim().endsWith('(Đã dừng.)') && st.includes('Đoạn 1.') && !st.includes('Đoạn 40.'), 'dừng: giữ phần đã viết + (Đã dừng.)');
    say(await p.locator('.ai-input button[aria-label="Gửi"]').isVisible(), 'dừng xong: nút Gửi trở lại');
    await p.screenshot({ path: 'erp/erp-231-stopped.png' });

    // 2. Mở lại hội thoại: bản đã lưu giống bản đang hiện.
    await p.locator('.ai-new').click(); await p.waitForTimeout(500);
    await p.locator('.ai-conv').first().click(); await p.waitForTimeout(1200);
    const saved = flat(await p.locator('.ai-thread').innerText());
    say(saved.includes('(Đã dừng.)') && saved.includes(`Khách ${PARTNER} đáng chú ý.`), 'mở lại hội thoại: phần đã viết đã lưu');

    // 3. Câu cần tra cứu: "Đang tra: …" rồi trả lời, có vết tra cứu.
    await p.locator('.ai-new').click(); await p.waitForTimeout(500);
    await p.fill('.ai-input textarea', 'Có những tài khoản nào?');
    await p.keyboard.press('Enter');
    await p.waitForFunction(() => !document.querySelector('[data-testid=ai-stop]') && document.querySelector('.ai-md'), null, { timeout: 30000 });
    await p.waitForTimeout(600);
    const th = flat(await p.locator('.ai-thread').innerText());
    say(th.includes('Tìm được') && th.includes('Đã tra 1 lần') && !th.includes('Để tra.'), 'tra cứu: chữ mở đầu bị thay bằng câu trả lời, có vết tra cứu');
    await p.screenshot({ path: 'erp/erp-231-tools.png' });

    // 4. Nhật ký: lọc "Người dùng dừng".
    await p.goto(E + '/#/ai/admin'); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-log]').click(); await p.waitForTimeout(1000);
    await p.selectOption('[data-testid=ai-log-status]', 'cancelled'); await p.waitForTimeout(1200);
    const lg = flat(await p.locator('.split').last().innerText());
    say(lg.includes('Người dùng dừng'), 'nhật ký lọc "Người dùng dừng"');
    await p.screenshot({ path: 'erp/erp-231-log.png' });
  } finally {
    sql(`delete from ai_providers where note = 'ui231'; delete from ai_usage where id > ${usageFrom}; delete from ai_conversations where id > ${convFrom}; delete from audit_log where id > ${auditFrom} and entity in ('ai_provider')`);
    console.log('dọn:', sql('select count(*) from ai_providers'), sql(`select count(*) from ai_conversations where id > ${convFrom}`));
    fake.kill();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
