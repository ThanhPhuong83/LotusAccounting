// Gia công ngoài: chọn serial, vị trí khi giao / nhận lại NVL, nhận thành phẩm (hạn dùng, serial NVL) và quyết toán — sau `python tests/live/t208.py run`, trước clean.
// Ghi dữ liệu vào đơn vị thử T208. Tham số: <company_id>. API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const ctx = await browser.newContext({ viewport: { width: 1500, height: 950 } });
    const pg = await ctx.newPage();
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/inventory/subcontract'); await pg.reload(); await pg.waitForTimeout(2500);
    const top = () => pg.locator('.dlg').last();
    const pick = async (n) => { // tích n serial đầu của hộp chọn serial
      await pg.waitForTimeout(900);
      const boxes = top().locator('input[type=checkbox]');
      for (let i = 0; i < n; i++) await boxes.nth(i).click();
      await top().getByRole('button', { name: 'Chọn', exact: true }).click(); await pg.waitForTimeout(300);
    };
    await pg.locator('.dg-table tbody tr').filter({ hasText: 'GC2603-0003' }).first().dblclick(); await pg.waitForTimeout(1500);

    await top().locator('[data-testid="sc-dispatch"]').click(); await pg.waitForTimeout(1000);
    say(await top().getByText('Lấy ở vị trí').count() === 1, 'giao NVL: kho có vị trí → cột Lấy ở vị trí');
    if (await top().locator('[data-testid="sc-tr-serial-0"]').count()) say(true, 'giao NVL: có nút Serial');
    else say((await top().locator('[data-testid="sc-tr-lines"]').innerText()).length > 0, 'giao NVL: NVL đã giao đủ');
    await pg.screenshot({ path: 'erp/erp-287-transfer.png' });
    await top().getByRole('button', { name: 'Huỷ', exact: true }).click(); await pg.waitForTimeout(400);

    await top().locator('[data-testid="sc-receive"]').click(); await pg.waitForTimeout(1200);
    const exp = top().locator('[data-testid="sc-rc-expiry-0"] input').first();
    say(await exp.count() === 1, 'nhận thành phẩm: ô hạn dùng');
    await exp.fill('31/12/2027'); await exp.press('Tab');
    await top().locator('[data-testid="sc-rc-serial-0-0"]').click(); await pick(2);
    say((await top().locator('[data-testid="sc-rc-serial-0-0"]').innerText()).includes('2/2'), 'serial NVL tiêu hao 2/2');
    await pg.screenshot({ path: 'erp/erp-287-receipt.png' });
    await top().locator('[data-testid="sc-rc-save"]').click(); await pg.waitForTimeout(2500);
    say(await pg.locator('[data-testid="sc-rc-err"]').count() === 0 && await pg.locator('[data-testid="sc-receipts"] tbody tr').count() === 2, 'ghi lần nhận 2');

    // Sửa lần nhận 2: serial cũ vẫn nằm trong danh sách chọn, giữ nguyên khi lưu.
    await pg.locator('[data-testid="sc-receipts"] tbody tr').nth(1).locator('.link').first().click(); await pg.waitForTimeout(1500);
    say((await top().locator('[data-testid="sc-rc-serial-0-0"]').innerText()).includes('2/2'), 'mở lại lần nhận: giữ serial');
    await top().locator('[data-testid="sc-rc-save"]').click(); await pg.waitForTimeout(2500);
    say(await pg.locator('[data-testid="sc-rc-err"]').count() === 0, 'lưu lại lần nhận');

    await top().locator('[data-testid="sc-settle"]').click(); await pg.waitForTimeout(1200);
    const sb = top().locator('[data-testid^="sc-st-serial-"]');
    say(await sb.count() === 1, 'quyết toán: nút Serial ở cột Nhận lại kho');
    await sb.first().click(); await pick(1);
    await pg.screenshot({ path: 'erp/erp-287-settle.png' });
    await top().locator('[data-testid="sc-st-save"]').click(); await pg.waitForTimeout(2500);
    say(await pg.locator('[data-testid="sc-st-err"]').count() === 0 && await pg.locator('[data-testid="sc-settlement"]').count() === 1, 'quyết toán xong');
    say(errs.length === 0, 'không lỗi trang' + (errs.length ? ': ' + errs.join(' | ') : ''));
  } catch (e) { say(false, String(e)); }
  await browser.close();
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
