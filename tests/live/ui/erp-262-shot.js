// Trợ lý AI — trả lại hàng theo hoá đơn gốc, sửa hoá đơn nháp, đơn hàng (221) trên trình duyệt; chạy sau `python -I tests/live/t262.py run`, trước clean:
// node erp-262-shot.js <id đơn vị T262>. Thẻ TL (hoá đơn bán gốc, giá theo gốc) → Duyệt; thẻ sửa hoá đơn nháp (dòng hàng cũ / mới) → Duyệt "Sửa nháp";
// thẻ đơn đặt hàng (ngày giao) → Duyệt, hiện số đơn. Tự chạy máy chủ AI giả (fake_ai.py cổng 9563). Dữ liệu thuộc T262 — `t262.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui262.jsonl';

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T262') { console.log('Cần id đơn vị T262 (chạy t262.py run trước).'); process.exit(1); }
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9563', 'sk-test-262-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((r) => srv.stdout.once('data', r));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const last = () => Number(sql(`select coalesce(max(id), 0) from ai_actions where company_id = ${cid}`));
  const hdNo = sql(`select voucher_no from vouchers where company_id = ${cid} and voucher_type = 'HD' and status = 'posted' limit 1`);
  const hd2No = sql(`select voucher_no from vouchers where company_id = ${cid} and voucher_type = 'HD' and status = 'draft' limit 1`);
  try {
    const ctx = await browser.newContext({ viewport: { width: 1400, height: 1000 } });
    const q = await ctx.newPage();
    q.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    q.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await q.goto(E);
    await q.fill('input[autocomplete=username]', 't262a'); await q.fill('input[type=password]', 'T262@pass1'); await q.keyboard.press('Enter');
    await q.waitForTimeout(1500);
    await q.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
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

    const tl = await ask('propose_trade_invoice', { voucher_type: 'TL', partner_code: 'KH01', source_voucher_no: hdNo, lines: [{ item_code: 'H1', quantity: 1 }] });
    const tc = flat(await q.locator(`[data-testid=ai-action-${tl}]`).innerText());
    say(tc.includes('Đề xuất lập hàng bán bị trả lại nháp') && tc.includes(`Hoá đơn bán gốc: ${hdNo}`) && tc.includes('210.000') && tc.includes('231.000'),
      'thẻ TL: hoá đơn gốc, giá theo gốc, tổng');
    await q.screenshot({ path: 'erp/erp-262-return.png' });
    say((await approve(tl, 'Lập nháp')).startsWith('done|TL'), 'duyệt → TL nháp');

    const up = await ask('propose_trade_update', { voucher_no: hd2No, voucher_type: 'HD', partner_code: 'KH02', lines: [{ item_code: 'H2', quantity: 7 }] });
    const uc = flat(await q.locator(`[data-testid=ai-action-${up}]`).innerText());
    say(uc.includes(`Đề xuất sửa hoá đơn nháp ${hd2No}`) && uc.includes(`Nội dung hiện tại của ${hd2No}`) && uc.includes('Sửa thành') && uc.includes('350.000'),
      'thẻ sửa hoá đơn: dòng hàng cũ / mới');
    await q.screenshot({ path: 'erp/erp-262-update.png' });
    say((await approve(up, 'Sửa nháp')) === `done|${hd2No}` && (await q.locator(`[data-testid=ai-action-status-${up}]`).innerText()) === 'Đã sửa', 'duyệt → sửa hoá đơn nháp');

    const so = await ask('propose_order', { order_type: 'SO', partner_code: 'KH02', delivery_date: '2026-12-28', lines: [{ item_code: 'H2', quantity: 4 }] });
    const sc = flat(await q.locator(`[data-testid=ai-action-${so}]`).innerText());
    say(sc.includes('Đề xuất lập đơn đặt hàng nháp') && sc.includes('Ngày giao: 28/12/2026') && sc.includes('220.000'), 'thẻ đơn đặt hàng');
    const r = await approve(so, 'Lập nháp');
    say(r.startsWith('done|') && (await q.locator(`[data-testid=ai-action-open-${so}]`).innerText()) === r.split('|')[1], 'duyệt → đơn nháp, hiện số đơn');
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
