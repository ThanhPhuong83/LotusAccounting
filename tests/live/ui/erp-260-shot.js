// Trợ lý AI — thao tác mở rộng (219) trên trình duyệt; chạy sau `python -I tests/live/t260.py run`, trước clean: node erp-260-shot.js <id đơn vị T260>.
// Quản trị AI › Trợ lý lập chứng từ: ô chọn thao tác; người dùng t260a: thẻ thêm đối tượng (bảng trường) → Duyệt "Thêm"; thẻ hoá đơn bán (dòng hàng, thuế)
// → Duyệt "Lập nháp"; thẻ ngoại tệ (USD, tỷ giá, quy đổi); lập phiếu chi rồi thẻ sửa nháp (dòng cũ / dòng mới) → Duyệt "Sửa nháp".
// Tự chạy máy chủ AI giả (fake_ai.py cổng 9561, cùng khoá với t260). Dữ liệu thuộc đơn vị T260 — `t260.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui260.jsonl';

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T260') { console.log('Cần id đơn vị T260 (chạy t260.py run trước).'); process.exit(1); }
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9561', 'sk-test-260-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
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
  const last = () => Number(sql(`select coalesce(max(id), 0) from ai_actions where company_id = ${cid}`));
  try {
    // 1. Quản trị: ô chọn thao tác.
    const p = await browser.newPage({ viewport: { width: 1500, height: 1050 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await enter(p, 'admin', 'Admin@123');
    await p.goto(E + '/#/ai/admin'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ai-tab-agent]').click(); await p.waitForTimeout(1000);
    await p.selectOption('[data-testid=aga-company]', String(cid)); await p.waitForTimeout(300);
    const kinds = ['voucher_draft', 'voucher_update', 'trade_draft', 'partner_create', 'item_create'];
    let all = true;
    for (const k of kinds) all = all && await p.locator(`[data-testid=aga-kind-${k}]`).isChecked();
    say(all && await p.locator('[data-testid=aga-type-HD]').isChecked(), 'đủ 5 thao tác, loại HD đang bật');
    say(flat(await p.locator('[data-testid=aga-roles]').innerText()).includes('T260N (chỉ chứng từ)'), 'vai trò không có quyền danh mục → "chỉ chứng từ"');
    await p.locator('[data-testid=aga-kind-item_create]').uncheck();
    await p.locator('[data-testid=aga-save]').click(); await p.waitForTimeout(900);
    say(!sql(`select array_to_string(actions, ',') from ai_agent_settings where company_id = ${cid}`).includes('item_create'), 'bỏ thao tác thêm mặt hàng → lưu');
    await p.screenshot({ path: 'erp/erp-260-agent-admin.png', fullPage: true });
    await p.locator('[data-testid=aga-kind-item_create]').check();
    await p.locator('[data-testid=aga-save]').click(); await p.waitForTimeout(800);

    // 2. Người dùng.
    const ctx = await browser.newContext({ viewport: { width: 1400, height: 1000 } });
    const q = await ctx.newPage();
    q.on('pageerror', (e) => errs.push('pageerror2: ' + e.message));
    q.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await enter(q, 't260a', 'T260@pass1');
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
    say(flat(await q.locator('[data-testid=ai-agent-on]').innerText()).includes('thêm danh mục'), 'màn trợ lý: có thêm danh mục');
    const ask = async (tool, args) => {
      const before = last();
      const n = await q.locator('.ai-action').count();
      await q.fill('.ai-input textarea', `GỌI ${tool}: ` + JSON.stringify(args)); await q.keyboard.press('Enter');
      await q.waitForFunction((k) => document.querySelectorAll('.ai-action').length > k, n, { timeout: 20000 });
      const id = last();
      say(id > before, `đề xuất ${tool} #${id}`);
      return id;
    };
    const approve = async (id, okText) => {
      await q.locator(`[data-testid=ai-action-approve-${id}]`).click();
      await q.getByRole('button', { name: okText, exact: true }).click();
      await q.waitForTimeout(1500);
      return sql(`select status || '|' || coalesce(result_no, '') from ai_actions where id = ${id}`);
    };

    const ap = await ask('propose_partner', { code: 'KH10', name: 'Cong ty Muoi', is_customer: true, is_supplier: true, phone: '0281234' });
    const pf = flat(await q.locator(`[data-testid=ai-action-fields-${ap}]`).innerText());
    say(pf.includes('Thêm đối tượng') === false && pf.includes('KH10') && pf.includes('khách hàng, nhà cung cấp'), 'thẻ đối tượng: bảng trường, vai trò');
    say(flat(await q.locator(`[data-testid=ai-action-${ap}]`).innerText()).includes('Đề xuất thêm đối tượng'), 'tiêu đề thẻ theo loại');
    say(await approve(ap, 'Thêm') === 'done|KH10' && (await q.locator(`[data-testid=ai-action-open-${ap}]`).innerText()) === 'KH10', 'duyệt → thêm KH10');

    const ah = await ask('propose_trade_invoice', { voucher_type: 'HD', partner_code: 'KH10', lines: [{ item_code: 'H1', quantity: 2, discount_rate: 5 }] });
    const hc = flat(await q.locator(`[data-testid=ai-action-${ah}]`).innerText());
    say(hc.includes('Hoá đơn bán hàng (HD)') && hc.includes('Hang mot (Cai)') && hc.includes('K1') && hc.includes('10%') && hc.includes('418.000'),
      'thẻ hoá đơn: dòng hàng, kho, thuế suất, tổng thanh toán (400.000 − 20.000 CK + 38.000 thuế)');
    await q.screenshot({ path: 'erp/erp-260-agent-trade.png' });
    say((await approve(ah, 'Lập nháp')).startsWith('done|HD'), 'duyệt → hoá đơn bán nháp');

    const af = await ask('propose_voucher', { voucher_type: 'BN', description: 'Tra NCC USD', currency: 'USD', exchange_rate: 25000, bank_account: 'NH02',
      partner_code: 'NCC01', lines: [{ debit_account: '331', amount: 40.25 }] });
    const fc = flat(await q.locator(`[data-testid=ai-action-${af}]`).innerText());
    say(fc.includes('USD') && fc.includes('tỷ giá 25.000') && fc.includes('1.006.250 đ') && fc.includes('40,25'), 'thẻ ngoại tệ: USD, tỷ giá, quy đổi');
    await q.locator(`[data-testid=ai-action-reject-${af}]`).click(); await q.waitForTimeout(800);

    const apc = await ask('propose_voucher', { voucher_type: 'PC', description: 'Chi van phong pham', lines: [{ debit_account: '6427', amount: 300000 }] });
    const no = (await approve(apc, 'Lập nháp')).split('|')[1];
    const au = await ask('propose_voucher_update', { voucher_no: no, voucher_type: 'PC', description: 'Chi van phong pham (sua)', lines: [{ debit_account: '6427', amount: 350000 }] });
    const uc = flat(await q.locator(`[data-testid=ai-action-${au}]`).innerText());
    say(uc.includes(`Đề xuất sửa chứng từ nháp ${no}`) && uc.includes(`Nội dung hiện tại của ${no}`) && uc.includes('300.000') && uc.includes('Sửa thành') && uc.includes('350.000'),
      'thẻ sửa nháp: dòng cũ / dòng mới');
    await q.screenshot({ path: 'erp/erp-260-agent-update.png' });
    say((await approve(au, 'Sửa nháp')) === `done|${no}` && sql(`select total_amount::bigint from vouchers where company_id = ${cid} and voucher_no = '${no}'`) === '350000',
      'duyệt → sửa nháp ' + no);
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
