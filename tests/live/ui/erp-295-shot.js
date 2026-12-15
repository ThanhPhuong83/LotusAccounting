// Thu tiền từ hoá đơn (số còn nợ, ngoại tệ), bù trừ khi có hoá đơn mua bị chặn, đổi tài khoản ngân hàng USD ↔ VND, lãi lỗ bộ phận bỏ hết nhóm phân bổ.
// Chạy sau `python tests/live/t288.py run` (đơn vị T288), trước clean. Tham số: <company_id> [thư mục ảnh]. API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await (await browser.newContext({ viewport: { width: 1500, height: 900 } })).newPage();
    pg.on('pageerror', (e) => errs.push(e.message));
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/295-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const values = () => pg.locator('input, select').evaluateAll((l) => l.filter((x) => x.offsetParent).map((x) => x.value).join(' | '));

    // 1. Thu tiền từ hoá đơn: hoá đơn 4.000.000 đã thu 1.500.000; hoá đơn USD chưa thu
    for (const [find, want, name] of [['4.000.000', ['2.500.000', '1111'], 'con-no'], ['5.000.000', ['200', '1112', 'USD'], 'usd']]) {
      await pg.goto(E + '/#/sales/invoices'); await pg.reload(); await pg.waitForTimeout(2500);
      await pg.locator('tr', { hasText: find }).first().click(); await pg.waitForTimeout(400);
      await pg.getByRole('button', { name: 'Thu tiền', exact: true }).click(); await pg.waitForTimeout(2500);
      const v = await values(); await shot(name);
      say(want.every((w) => v.includes(w)), `thu tiền ${name}: ${v}`);
    }
    // Giấy báo có: chọn tài khoản USD → USD, đổi sang tài khoản VND → trở lại VND
    await pg.goto(E + '/#/cash/bank-credit'); await pg.reload(); await pg.waitForTimeout(2500);
    await pg.getByRole('button', { name: 'Mới', exact: true }).first().click(); await pg.waitForTimeout(1500);
    const bank = pg.locator('label.fld', { hasText: 'Tài khoản ngân hàng' }).locator('input, button, [role=combobox]').first();
    const cur = async () => (await values()).match(/\| (USD|VND) \|/)?.[1];
    const seen = [];
    for (const c of ['001', '002']) {
      await bank.click(); await pg.waitForTimeout(300); await bank.fill(c); await pg.waitForTimeout(500); await pg.keyboard.press('Enter'); await pg.waitForTimeout(1200);
      seen.push(await cur()); await shot('ngan-hang-' + c);
    }
    say(seen.join() === 'USD,VND', `giấy báo có: đổi tài khoản → loại tiền ${seen.join(' → ')}`);
    // 2. Bù trừ
    await pg.goto(E + '/#/ar/offset'); await pg.reload(); await pg.waitForTimeout(2500); await shot('bu-tru');
    const row = await pg.locator('tr', { hasText: 'Vang lai' }).first().innerText();
    say(row.includes('6.000.000') && row.includes('1.000.000'), `bù trừ: ${row.replace(/\s+/g, ' ')}`);
    await pg.locator('tr', { hasText: 'Vang lai' }).first().dblclick(); await pg.waitForTimeout(1000); await shot('bu-tru-hop');
    say((await pg.locator('body').innerText()).includes('đang bị chặn thanh toán'), 'bù trừ: hộp ghi rõ phần bị chặn');
    // 3. Lãi lỗ bộ phận: bỏ hết nhóm phân bổ
    let last = '';
    pg.on('request', (r) => { if (r.url().includes('segment-profit')) last = r.url(); });
    await pg.goto(E + '/#/gl/segment-profit'); await pg.reload(); await pg.waitForTimeout(2500);
    for (const g of ['641', '642']) { await pg.locator('label', { hasText: g }).locator('input[type=checkbox]').first().click(); await pg.waitForTimeout(700); }
    await shot('bo-phan');
    say(last.includes('common=none'), `lãi lỗ bộ phận: ${last.split('?')[1]}`);
  } catch (e) { say(false, e.message.slice(0, 400)); }
  if (errs.length) say(false, 'lỗi trang: ' + errs.join('; '));
  await browser.close(); process.exit(ok ? 0 : 1);
})();
