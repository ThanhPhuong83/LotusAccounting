// Kiểm tra màn Trợ lý AI › Quản trị AI (183) + hỏi đáp qua nhà cung cấp đã cấu hình. Tự chạy máy chủ AI giả (tests/live/fake_ai.py, cổng 9556),
// cấu hình mặc định hệ thống = Claude qua máy chủ giả, cuối kịch bản xoá cấu hình, nhật ký và hội thoại đã tạo.
const { chromium } = require('playwright');
const { spawn, execFileSync } = require('child_process');
const path = require('path');
const API = 'http://localhost:5190/api';
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const KEY = 'sk-ui-227-keyABCD';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function api(method, p, body, token) {
  const r = await fetch(API + p, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': '1', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${p} -> ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

(async () => {
  const log = path.join(require('os').tmpdir(), 'fake_ai_ui227.jsonl');
  const fake = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9556', KEY, log], { stdio: 'ignore' });
  await sleep(1500);
  const usageFrom = Number(sql('select coalesce(max(id), 0) from ai_usage'));
  const convFrom = Number(sql('select coalesce(max(id), 0) from ai_conversations'));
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

    // 1. Cấu hình nhà cung cấp qua giao diện.
    await p.goto(E + '/#/ai/admin'); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-providers]').click(); await p.waitForTimeout(1000);
    await p.locator('[data-testid=ai-edit-0]').click(); await p.waitForTimeout(600);
    await p.selectOption('[data-testid=ai-prov-preset]', 'claude');
    await p.fill('[data-testid=ai-prov-endpoint]', 'http://localhost:9556');
    await p.fill('[data-testid=ai-prov-key]', KEY);
    await p.screenshot({ path: 'erp/erp-227-provider-dialog.png' });
    await p.locator('[data-testid=ai-prov-save]').click(); await p.waitForTimeout(1200);
    const sys = flat(await p.locator('[data-testid=ai-provider-system]').innerText());
    say(sys.includes('claude-opus-5-5') && sys.includes('••••ABCD') && !sys.includes(KEY), 'mặc định hệ thống: Claude, khoá che 4 ký tự cuối');
    await p.locator('[data-testid=ai-test-0]').click(); await p.waitForTimeout(2500);
    const toastText = flat(await p.locator('body').innerText());
    say(toastText.includes('Kết nối được'), 'kiểm tra kết nối: kết nối được');
    await p.screenshot({ path: 'erp/erp-227-providers.png' });

    // 2. Hỏi đáp qua giao diện trợ lý.
    await p.goto(E + '/#/ai/assistant'); await p.waitForTimeout(1500);
    await p.fill('.ai-input textarea', 'Tìm tài khoản phải thu');
    await p.keyboard.press('Enter');
    const t0 = Date.now();
    await p.waitForSelector('.ai-md', { timeout: 60000 });
    await p.waitForFunction(() => !document.querySelector('.ai-typing'), null, { timeout: 60000 });
    await p.waitForTimeout(800);
    console.log('   trả lời sau', Date.now() - t0, 'ms');
    const th = flat(await p.locator('.ai-main').innerText());
    say(th.includes('Tìm được') && th.includes('Claude (Anthropic)') && th.includes('Tháng này đã dùng'), 'trợ lý trả lời qua nhà cung cấp, hiện token đã dùng');
    await p.screenshot({ path: 'erp/erp-227-assistant.png' });

    // 3. Hạn mức + thống kê + quyền + nhật ký.
    await api('PUT', '/admin/ai/settings', { enabled: true, default_monthly_tokens: 100000 }, A);
    await p.goto(E + '/#/ai/admin'); await p.waitForTimeout(1500);
    const k = flat(await p.locator('[data-testid=ai-usage]').innerText());
    say(k.includes('Lượt hỏi') && k.includes('Hỏi đáp số liệu') && k.includes('Kiểm tra kết nối') && k.includes('claude-opus-5-5'), 'thống kê: KPI, theo chức năng, theo mô hình');
    await p.screenshot({ path: 'erp/erp-227-usage.png', fullPage: true });
    await p.locator('[data-testid=ai-tab-quotas]').click(); await p.waitForTimeout(1200);
    await p.selectOption('.toolbar select', 'all');
    await p.waitForTimeout(400);
    const q = flat(await p.locator('[data-testid=ai-quotas]').innerText());
    say(q.includes('admin') && q.includes('100.000 (mặc định)'), 'hạn mức: mặc định 100.000');
    await p.screenshot({ path: 'erp/erp-227-quotas.png' });
    await p.locator('[data-testid=ai-tab-roles]').click(); await p.waitForTimeout(1000);
    say(await p.locator('[data-testid=ai-role-ADMIN] input').nth(2).isChecked(), 'quyền: ADMIN có quản trị AI');
    await p.screenshot({ path: 'erp/erp-227-roles.png' });
    await p.locator('[data-testid=ai-tab-log]').click(); await p.waitForTimeout(1200);
    const lg = flat(await p.locator('.dg-table').first().innerText());
    say(lg.includes('Hỏi đáp số liệu') && lg.includes('Kiểm tra kết nối') && lg.includes('Thành công'), 'nhật ký: hỏi đáp + kiểm tra kết nối');
    await p.screenshot({ path: 'erp/erp-227-log.png' });
  } finally {
    const A2 = (await api('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
    await api('PUT', '/admin/ai/settings', { enabled: true, default_monthly_tokens: 0 }, A2).catch((e) => console.log('restore', e.message));
    sql(`delete from ai_providers; delete from ai_usage where id > ${usageFrom}; delete from ai_conversations where id > ${convFrom}; delete from audit_log where entity in ('ai_provider', 'ai_settings') and at > now() - interval '1 hour'`);
    console.log('dọn:', sql('select count(*) from ai_providers'), sql('select enabled || \'/\' || default_monthly_tokens from ai_settings'));
    fake.kill();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
