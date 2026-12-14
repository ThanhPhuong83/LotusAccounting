// CRM — quy trình bán hàng + giai đoạn (226) trên trình duyệt; chạy sau `python -I tests/live/t267.py run`, trước clean: node erp-267-shot.js <id đơn vị T267>.
// Màn Quy trình bán hàng: chọn quy trình, thêm giai đoạn, đổi tên / xác suất; bảng cơ hội: chọn quy trình, cột theo giai đoạn cấu hình (màu, tên), cảnh báo đứng yên;
// hồ sơ cơ hội: lịch sử giai đoạn. Dữ liệu thuộc đơn vị T267 — `t267.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T267') { console.log('Cần id đơn vị T267 (chạy t267.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const md = Number(sql(`select id from crm_pipelines where company_id = ${cid} and code = 'MD'`));
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 980 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // 1. Cấu hình.
    await p.goto(E + '/#/crm/pipelines'); await p.reload(); await p.waitForTimeout(1500);
    await p.selectOption('[data-testid=pipe-select]', String(md)); await p.waitForTimeout(600);
    say(await p.inputValue('[data-testid=stage-name-khao_sat]') === 'Khao sat' && await p.inputValue('[data-testid=stage-name-won]') === 'Chot don', 'bảng giai đoạn của quy trình Mặc định');
    say(await p.locator('[data-testid=stage-prob-won]').isDisabled(), 'giai đoạn kết thúc: xác suất khoá');
    await p.fill('[data-testid=stage-new-code]', 'demo_sp');
    await p.fill('[data-testid=stage-new-name]', 'Demo san pham');
    await p.locator('[data-testid=stage-add]').click(); await p.waitForTimeout(1000);
    say(sql(`select name || '|' || kind from crm_stages where pipeline_id = ${md} and code = 'demo_sp'`) === 'Demo san pham|open', 'thêm giai đoạn Demo san pham');
    await p.fill('[data-testid=stage-name-qualified]', 'Da xac minh');
    await p.fill('[data-testid=stage-prob-qualified]', '35');
    await p.fill('[data-testid=stage-stale-qualified]', '7');
    await p.locator('[data-testid=stage-save-qualified]').click(); await p.waitForTimeout(1000);
    say(sql(`select name || '|' || probability || '|' || stale_days from crm_stages where pipeline_id = ${md} and code = 'qualified'`) === 'Da xac minh|35|7', 'sửa tên / xác suất / số ngày đứng yên');
    await p.screenshot({ path: 'erp/erp-267-config.png', fullPage: true });

    // 2. Bảng cơ hội theo quy trình.
    await p.goto(E + '/#/crm/pipeline'); await p.waitForTimeout(1500);
    await p.selectOption('[data-testid=opp-pipeline-filter]', String(md)); await p.waitForTimeout(1200);
    const o3 = Number(sql(`select id from crm_opportunities where company_id = ${cid} and stage = 'khao_sat'`));
    say(await p.locator('[data-testid=kb-col-demo_sp]').isVisible() && flat(await p.locator('[data-testid=kb-col-qualified]').innerText()).includes('Da xac minh'),
      'cột theo giai đoạn cấu hình (tên mới, giai đoạn mới)');
    say(await p.locator('[data-testid=kb-col-khao_sat]').isVisible() && (await p.locator(`[data-testid=kb-stale-${o3}]`).innerText()).startsWith('Đứng yên'),
      'giai đoạn đã tắt vẫn hiện vì còn cơ hội; thẻ cảnh báo đứng yên');
    await p.screenshot({ path: 'erp/erp-267-board.png' });

    // 3. Hồ sơ cơ hội: lịch sử giai đoạn, chọn giai đoạn của quy trình.
    await p.locator(`[data-testid=kb-col-khao_sat] .kb-card`).first().click(); await p.waitForTimeout(1200);
    say(flat(await p.locator('[data-testid=opp-history]').innerText()).includes('Khao sat'), 'hồ sơ cơ hội: lịch sử giai đoạn');
    const opts = await p.locator('[data-testid=opp-stage] option').allInnerTexts();
    say(opts.includes('Demo san pham') && opts.includes('Khao sat') && !opts.includes('Thiet ke'), 'chọn giai đoạn theo quy trình của cơ hội: ' + opts.join(', '));
    await p.selectOption('[data-testid=opp-stage]', 'demo_sp');
    await p.getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(1200);
    say(sql(`select stage from crm_opportunities where id = ${o3}`) === 'demo_sp' && sql(`select count(*) from crm_stage_history where opportunity_id = ${o3} and to_stage = 'demo_sp'`) === '1',
      'đổi giai đoạn trong hồ sơ → ghi lịch sử');
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
