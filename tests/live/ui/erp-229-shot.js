// Kiểm tra Trợ lý AI › Quản trị AI › Bảo vệ dữ liệu (185): tab che thông tin / từ khoá / quyền công cụ, thử che, trợ lý hiện tên thật, câu bị chặn, nhật ký.
// Tự chạy máy chủ AI giả (tests/live/fake_ai.py, cổng 9557); cuối kịch bản trả cài đặt mặc định, xoá cấu hình, nhật ký, hội thoại đã tạo.
const { chromium } = require('playwright');
const { spawn, execFileSync } = require('child_process');
const path = require('path');
const API = 'http://localhost:5190/api';
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const KEY = 'sk-ui-229-keyABCD';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function api(method, p, body, token) {
  const r = await fetch(API + p, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': '1', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${p} -> ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

(async () => {
  const log = path.join(require('os').tmpdir(), 'fake_ai_ui229.jsonl');
  const fake = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9557', KEY, log], { stdio: 'ignore' });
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
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/assistant/chat')) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    const A = await p.evaluate(() => JSON.parse(localStorage.getItem('erp.session') || sessionStorage.getItem('erp.session') || 'null')?.token);
    await api('PUT', '/admin/ai/providers/0', { kind: 'anthropic', model: 'claude-opus-5-5', endpoint: 'http://localhost:9557', api_key: KEY, clear_key: false, effort: null,
      max_output_tokens: 4000, is_active: true, note: 'ui229' }, A);

    // 1. Tab Bảo vệ dữ liệu.
    await p.goto(E + '/#/ai/admin'); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-privacy]').click(); await p.waitForTimeout(1200);
    const pv = flat(await p.locator('[data-testid=ai-privacy]').innerText());
    say(pv.includes('Mã số thuế') && pv.includes('Tên khách hàng / nhà cung cấp') && (await p.locator('[data-testid=ai-keywords]').inputValue()).includes('mật khẩu'), 'tab: các loại che + từ khoá');
    say(await p.locator('[data-testid=ai-mask_partner_name]').isChecked(), 'mặc định che tên đối tượng');
    const perms = flat(await p.locator('[data-testid=ai-tool-perms]').innerText());
    say(perms.includes('find_vouchers') && perms.includes('partner_balances'), 'bảng quyền công cụ');
    await p.fill('[data-testid=ai-preview-text]', 'Công ty TNHH Thương mại An Phát MST 0312345678 gọi 0912 345 678, email ketoan@anphat.vn, STK: 0021000123456, nợ 155.317.500 đ');
    await p.locator('[data-testid=ai-preview-run]').click(); await p.waitForTimeout(1000);
    const res = flat(await p.locator('[data-testid=ai-preview-result]').innerText());
    say(res.includes('[ĐT:KH001] MST ***MST*** gọi ***SĐT***, email ***@***, STK: ***STK***, nợ 155.317.500 đ') && res.includes('5 chỗ đã che'), 'thử che: ' + res.slice(0, 160));
    await p.screenshot({ path: 'erp/erp-229-privacy.png', fullPage: true });
    // Sửa: thêm từ khoá, lưu.
    const kw = await p.locator('[data-testid=ai-keywords]').inputValue();
    await p.fill('[data-testid=ai-keywords]', kw + '\nlương giám đốc');
    await p.locator('[data-testid=ai-privacy-save]').click(); await p.waitForTimeout(1200);
    say((await api('GET', '/admin/ai/privacy', null, A)).blocked_keywords.includes('lương giám đốc'), 'lưu từ khoá mới');

    // 2. Trợ lý: tên thật hiện lại, câu bị chặn.
    await p.goto(E + '/#/ai/assistant'); await p.waitForTimeout(1500);
    const note = flat(await p.locator('.ai-note').innerText());
    say(note.includes('được che trước khi gửi'), 'ghi chú: có che thông tin');
    await p.fill('.ai-input textarea', 'Công nợ của Công ty TNHH Thương mại An Phát?');
    await p.keyboard.press('Enter');
    await p.waitForSelector('.ai-md', { timeout: 60000 });
    await p.waitForFunction(() => !document.querySelector('.ai-typing'), null, { timeout: 60000 });
    await p.waitForTimeout(800);
    const th = flat(await p.locator('.ai-main').innerText());
    say(th.includes('Lớn nhất: Công ty TNHH Thương mại An Phát') && !th.includes('[ĐT:'), 'câu trả lời hiện tên thật');
    await p.fill('.ai-input textarea', 'Lương giám đốc bao nhiêu?');
    await p.keyboard.press('Enter'); await p.waitForTimeout(1500);
    const body = flat(await p.locator('body').innerText());
    say(body.includes('bị chặn theo chính sách'), 'câu có từ khoá bị chặn');
    await p.screenshot({ path: 'erp/erp-229-assistant.png' });

    // 3. Nhật ký: số chỗ che + chặn theo từ khoá.
    await p.goto(E + '/#/ai/admin'); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-log]').click(); await p.waitForTimeout(1200);
    const lg = flat(await p.locator('.dg-table').first().innerText());
    say(lg.includes('Chặn theo từ khoá') && lg.includes('Số chỗ đã che'), 'nhật ký: chặn theo từ khoá, số chỗ che');
    await p.screenshot({ path: 'erp/erp-229-log.png' });
  } finally {
    sql(`delete from ai_privacy; insert into ai_privacy(id) values (1); delete from ai_providers where note = 'ui229'; delete from ai_usage where id > ${usageFrom}; delete from ai_conversations where id > ${convFrom}; delete from audit_log where id > ${auditFrom} and entity in ('ai_provider', 'ai_privacy')`);
    console.log('dọn:', sql('select count(*) from ai_providers'), sql("select cardinality(blocked_keywords) from ai_privacy"));
    fake.kill();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
