// Trợ lý AI (223) trên trình duyệt — chạy sau `python -I tests/live/t264.py run`, trước clean: node erp-264-shot.js <id đơn vị T264>.
// Thẻ phiếu xuất kho (TK đối ứng); nhắc "N đề xuất AI chờ duyệt" trên thanh trên cùng (hiện ở màn khác, bấm → màn trợ lý mở danh sách, duyệt → nhắc biến mất);
// thẻ sửa đơn đặt hàng nháp (dòng cũ / mới) → Duyệt "Sửa nháp", số đơn không đổi. Tự chạy máy chủ AI giả (fake_ai.py cổng 9565). Dữ liệu thuộc T264 — clean xoá.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);
const LOG = 'C:/temp/uicheck/fake_ai_ui264.jsonl';

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T264') { console.log('Cần id đơn vị T264 (chạy t264.py run trước).'); process.exit(1); }
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9565', 'sk-test-264-abcdWXYZ', LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((r) => srv.stdout.once('data', r));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const last = () => Number(sql(`select coalesce(max(id), 0) from ai_actions where company_id = ${cid}`));
  try {
    const q = await browser.newPage({ viewport: { width: 1450, height: 950 } });
    q.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    q.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await q.goto(E);
    await q.fill('input[autocomplete=username]', 't264a'); await q.fill('input[type=password]', 'T264@pass1'); await q.keyboard.press('Enter');
    await q.waitForTimeout(1500);
    await q.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await q.goto(E + '/#/ai/assistant'); await q.reload(); await q.waitForTimeout(1500);
    say(await q.locator('[data-testid=ai-pending-chip]').count() === 0, 'chưa có đề xuất chờ → không có nhắc');

    // 1. Phiếu xuất kho → nhắc xuất hiện ngay.
    await q.fill('.ai-input textarea', 'GỌI propose_trade_invoice: ' + JSON.stringify({ voucher_type: 'XK', contra_account: '6422', lines: [{ item_code: 'H1', quantity: 1 }] }));
    await q.keyboard.press('Enter');
    await q.waitForSelector('.ai-action', { timeout: 20000 });
    const xk = last();
    say(flat(await q.locator(`[data-testid=ai-action-${xk}]`).innerText()).includes('TK đối ứng: 6422'), 'thẻ phiếu xuất kho: TK đối ứng');
    await q.locator('[data-testid=ai-pending-chip]').waitFor({ timeout: 5000 }).catch(() => undefined);
    say((await q.locator('[data-testid=ai-pending-chip]').innerText()).trim() === '1 đề xuất AI chờ duyệt', 'nhắc trên thanh trên cùng ngay khi có đề xuất');

    // 2. Ở màn khác: bấm nhắc → màn trợ lý mở danh sách → duyệt → nhắc biến mất.
    await q.goto(E + '/#/cash/receipts'); await q.waitForTimeout(1500);
    say(await q.locator('[data-testid=ai-pending-chip]').isVisible(), 'nhắc vẫn hiện ở màn khác');
    await q.screenshot({ path: 'erp/erp-264-chip.png' });
    await q.locator('[data-testid=ai-pending-chip]').click(); await q.waitForTimeout(1500);
    say(q.url().endsWith('#/ai/assistant') && await q.locator('[data-testid=ai-pending-list]').isVisible(), 'bấm nhắc → màn trợ lý, mở danh sách đề xuất chờ');
    await q.locator(`[data-testid=ai-action-approve-${xk}]`).click();
    await q.getByRole('button', { name: 'Lập nháp', exact: true }).click(); await q.waitForTimeout(1500);
    say(sql(`select status from ai_actions where id = ${xk}`) === 'done' && await q.locator('[data-testid=ai-pending-chip]').count() === 0, 'duyệt → nhắc biến mất');
    await q.keyboard.press('Escape'); await q.waitForTimeout(500);

    // 3. Sửa đơn đặt hàng nháp.
    const ono = sql(`select order_no from orders where company_id = ${cid} and kind = 'SO' and status = 'draft' limit 1`);
    let oid = 0;
    if (!ono) {
      // t264 đặt đơn sang "open" ở cuối — lập đơn nháp mới bằng trợ lý.
      await q.fill('.ai-input textarea', 'GỌI propose_order: ' + JSON.stringify({ order_type: 'SO', partner_code: 'KH01', lines: [{ item_code: 'H1', quantity: 2 }] }));
      await q.keyboard.press('Enter'); await q.waitForTimeout(2500);
      const so = last();
      await q.locator(`[data-testid=ai-action-approve-${so}]`).click();
      await q.getByRole('button', { name: 'Lập nháp', exact: true }).click(); await q.waitForTimeout(1500);
    }
    const no = ono || sql(`select order_no from orders where company_id = ${cid} and kind = 'SO' and status = 'draft' order by id desc limit 1`);
    oid = Number(sql(`select id from orders where company_id = ${cid} and order_no = '${no}'`));
    const n = await q.locator('.ai-action').count();
    await q.fill('.ai-input textarea', 'GỌI propose_order_update: ' + JSON.stringify({ order_no: no, order_type: 'SO', partner_code: 'KH01', lines: [{ item_code: 'H1', quantity: 9 }] }));
    await q.keyboard.press('Enter');
    await q.waitForFunction((k) => document.querySelectorAll('.ai-action').length > k, n, { timeout: 20000 });
    const ou = last();
    const oc = flat(await q.locator(`[data-testid=ai-action-${ou}]`).innerText());
    say(oc.includes(`Đề xuất sửa đơn đặt hàng nháp ${no}`) && oc.includes(`Nội dung hiện tại của ${no}`) && oc.includes('Sửa thành'), 'thẻ sửa đơn: dòng cũ / mới');
    await q.screenshot({ path: 'erp/erp-264-order-update.png' });
    await q.locator(`[data-testid=ai-action-approve-${ou}]`).click();
    await q.getByRole('button', { name: 'Sửa nháp', exact: true }).click(); await q.waitForTimeout(1500);
    say(sql(`select order_no || '|' || (select sum(quantity)::int from order_lines where order_id = ${oid}) from orders where id = ${oid}`) === `${no}|9`
      && (await q.locator(`[data-testid=ai-action-status-${ou}]`).innerText()) === 'Đã sửa', 'duyệt → sửa đơn nháp, giữ số đơn');
  } finally {
    srv.kill();
    if (fs.existsSync(LOG)) fs.unlinkSync(LOG);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
