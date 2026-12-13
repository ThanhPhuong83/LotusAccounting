// Kiểm tra Trợ lý AI › Quản trị AI › Cấu hình trợ lý + Kho kiến thức (186): cấu hình chung, xem đơn vị, tải tệp .md, ghim, thử tìm; trợ lý hiện tên / lời chào / gợi ý,
// bấm gợi ý → tra kho, trích nguồn. Tự chạy máy chủ AI giả (tests/live/fake_ai.py, cổng 9559); cuối kịch bản xoá cấu hình, tài liệu, nhật ký, hội thoại đã tạo.
const { chromium } = require('playwright');
const { spawn, execFileSync } = require('child_process');
const path = require('path');
const API = 'http://localhost:5190/api';
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const KEY = 'sk-ui-230-keyABCD';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function api(method, p, body, token) {
  const r = await fetch(API + p, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': '1', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${p} -> ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

(async () => {
  const log = path.join(require('os').tmpdir(), 'fake_ai_ui230.jsonl');
  const fake = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9559', KEY, log], { stdio: 'ignore' });
  await sleep(1500);
  const usageFrom = Number(sql('select coalesce(max(id), 0) from ai_usage'));
  const convFrom = Number(sql('select coalesce(max(id), 0) from ai_conversations'));
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const mdPath = path.join(require('os').tmpdir(), 'quy-che-cong-tac-ui230.md');
  require('fs').writeFileSync(mdPath, '# UI230 Quy chế công tác phí\n\nĐiều 3. Định mức tiền phòng nghỉ tối đa 1.000.000 đ/đêm, phải có hoá đơn.\n\nĐiều 4. Phụ cấp lưu trú 200.000 đ/ngày.\n', 'utf8');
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
    await api('PUT', '/admin/ai/providers/0', { kind: 'anthropic', model: 'claude-opus-5-5', endpoint: 'http://localhost:9559', api_key: KEY, clear_key: false, effort: null,
      max_output_tokens: 4000, is_active: true, note: 'ui230' }, A);

    // 1. Cấu hình trợ lý chung.
    await p.goto(E + '/#/ai/admin'); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-config]').click(); await p.waitForTimeout(1200);
    await p.fill('[data-testid=ai-config-name]', 'Lotus AI');
    await p.fill('[data-testid=ai-config-greeting]', 'Chào anh / chị — em tra sổ sách và quy chế nội bộ giúp.');
    await p.fill('[data-testid=ai-config-sugg-0]', 'Định mức tiền phòng nghỉ khi công tác?');
    await p.fill('[data-testid=ai-config-sugg-1]', 'Lãi lỗ tháng này?');
    await p.fill('[data-testid=ai-config-instructions]', 'Gọi người dùng là anh / chị. Khi nói công nợ, nêu số ngày quá hạn.');
    await p.locator('[data-testid=ai-config-tool-payroll_summary]').check();
    await p.locator('[data-testid=ai-config-save]').click(); await p.waitForTimeout(1200);
    const cfg = await api('GET', '/admin/ai/assistant-config', null, A);
    say(cfg.system && cfg.system.assistant_name === 'Lotus AI' && cfg.system.suggestions.length === 2 && cfg.system.disabled_tools[0] === 'payroll_summary', 'lưu cấu hình chung');
    await p.screenshot({ path: 'erp/erp-230-config.png', fullPage: true });
    await p.locator('[data-testid=ai-config-scope-01]').click(); await p.waitForTimeout(600);
    const f1 = flat(await p.locator('[data-testid=ai-config-form]').innerText());
    say(f1.includes('Cấu hình riêng') && f1.includes('tắt ở cấu hình chung'), 'đơn vị: công cụ tắt ở chung hiện khoá');
    say((await p.locator('[data-testid=ai-config-name]').getAttribute('placeholder')) === 'Lotus AI', 'đơn vị: ô trống gợi ý theo chung');

    // 2. Kho kiến thức: tải .md, ghim; thử tìm.
    await p.locator('[data-testid=ai-tab-knowledge]').click(); await p.waitForTimeout(1000);
    await p.setInputFiles('[data-testid=kb-file]', mdPath); await p.waitForTimeout(1200);
    say((await p.locator('[data-testid=kb-content]').inputValue()).includes('Định mức tiền phòng nghỉ'), 'đọc tệp .md vào hộp sửa');
    await p.fill('[data-testid=kb-title]', 'UI230 Quy chế công tác phí');
    await p.screenshot({ path: 'erp/erp-230-doc-dialog.png' });
    await p.locator('[data-testid=kb-save]').click(); await p.waitForTimeout(1000);
    await p.locator('[data-testid=kb-add]').click(); await p.waitForTimeout(500);
    await p.fill('[data-testid=kb-title]', 'UI230 Quy chế chi tiêu');
    await p.fill('[data-testid=kb-content]', 'Mọi khoản chi trên 5 triệu phải được giám đốc duyệt.');
    await p.locator('[data-testid=kb-pinned]').check();
    await p.locator('[data-testid=kb-save]').click(); await p.waitForTimeout(1000);
    const grid = flat(await p.locator('[data-testid=ai-knowledge]').innerText());
    say(grid.includes('UI230 Quy chế công tác phí') && grid.includes('Tệp .md') && grid.includes('Ghim'), 'danh sách tài liệu');
    await p.fill('[data-testid=kb-query]', 'tien phong cong tac');
    await p.locator('[data-testid=kb-search-run]').click(); await p.waitForTimeout(800);
    const sr = flat(await p.locator('[data-testid=kb-search-result]').innerText());
    say(sr.includes('UI230 Quy chế công tác phí') && sr.includes('1/1'), 'thử tìm không dấu + tài liệu ghim');
    await p.screenshot({ path: 'erp/erp-230-knowledge.png', fullPage: true });

    // 3. Trợ lý: tên, lời chào, gợi ý; bấm gợi ý → tra kho, trích nguồn.
    await p.goto(E + '/#/ai/assistant'); await p.waitForTimeout(1500);
    say((await p.locator('[data-testid=ai-name]').innerText()) === 'Lotus AI' && (await p.locator('[data-testid=ai-greeting]').innerText()).includes('quy chế nội bộ'), 'trợ lý: tên + lời chào');
    const chips = flat(await p.locator('[data-testid=ai-suggest]').innerText());
    say(chips.includes('Định mức tiền phòng nghỉ khi công tác?') && chips.includes('Lãi lỗ tháng này?'), 'trợ lý: gợi ý đã cấu hình');
    await p.screenshot({ path: 'erp/erp-230-assistant-empty.png' });
    await p.locator('.ai-chip', { hasText: 'Định mức tiền phòng nghỉ' }).click();
    await p.waitForSelector('.ai-md', { timeout: 60000 });
    await p.waitForFunction(() => !document.querySelector('.ai-typing'), null, { timeout: 60000 });
    await p.waitForTimeout(800);
    const th = flat(await p.locator('.ai-main').innerText());
    say(th.includes('Theo [Nguồn: UI230 Quy chế công tác phí]') && th.includes('Đã tra 1 lần'), 'trả lời trích nguồn tài liệu');
    say(th.includes('Kho kiến thức: 2 tài liệu'), 'ghi chú số tài liệu');
    await p.screenshot({ path: 'erp/erp-230-assistant.png' });
  } finally {
    sql(`delete from ai_assistant_settings; delete from ai_knowledge where title like 'UI230%'; delete from ai_providers where note = 'ui230'; delete from ai_usage where id > ${usageFrom}; delete from ai_conversations where id > ${convFrom}; delete from audit_log where id > ${auditFrom} and entity in ('ai_provider', 'ai_assistant_config', 'ai_knowledge')`);
    console.log('dọn:', sql('select count(*) from ai_providers'), sql('select count(*) from ai_assistant_settings'), sql('select count(*) from ai_knowledge'));
    fake.kill();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
