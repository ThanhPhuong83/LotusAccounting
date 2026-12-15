// Mua hàng (TODO đợt 6): gợi ý đặt hàng hiện giá lần trước theo nhà cung cấp, đổi NCC thì đổi giá; chứng từ chi phí mua không hiện ô TK Nợ trên dòng;
// bảng kê hàng hoá mua vào có cột Thuế GTGT hàng NK.
// Chạy sau `KEEP=1 python tests/live/t292.py run` (đơn vị T292), trước clean. Tham số: <company_id> <thư mục ảnh>. API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = process.env.WEB || 'http://localhost:5180';
const sql = (q) => execFileSync('C:/Program Files/PostgreSQL/17/bin/psql.exe', ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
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
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/299-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await pg.goto(E + '/#/' + k); await pg.reload(); await pg.waitForTimeout(2500); };
    const grid = () => pg.locator('table').first().innerText();

    await go('purchase/reorder'); await pg.getByRole('button', { name: 'Xem', exact: true }).click().catch(() => {}); await pg.waitForTimeout(2000);
    const row = pg.locator('tr', { hasText: 'Hang A' }).first();
    await shot('goi-y');
    say((await row.innerText()).includes('Lần trước 1.000'), 'gợi ý đặt hàng: NCC N1, giá lần trước của N1 1.000');
    await row.locator('[role=combobox]').first().click(); await row.locator('[role=combobox]').first().fill('N2'); await pg.waitForTimeout(400);
    await pg.locator('.combo-opt', { hasText: 'N2' }).first().click(); await pg.waitForTimeout(600); await shot('doi-ncc');
    const price = await row.locator('input').nth(3).inputValue().catch(() => '');
    say((await row.innerText()).includes('Lần trước 1.500') && price.replace(/\D/g, '') === '1500', `đổi sang N2: giá 1.500, ghi chú lần trước của N2 (ô giá ${price})`);

    await go('purchase/costs'); await pg.locator('tr', { hasText: 'CP' }).nth(1).dblclick().catch(() => {}); await pg.waitForTimeout(2000);
    await pg.getByRole('button', { name: 'Sửa', exact: true }).first().click().catch(() => {}); await pg.waitForTimeout(2000); await shot('chi-phi');
    const dlg = pg.locator('.dialog, [role=dialog]').last();
    const heads = await dlg.locator('th').allInnerTexts().catch(() => []);
    say(heads.length > 0 && !heads.some((h) => h.trim() === 'TK Nợ'), `chứng từ chi phí mua: dòng không có cột TK Nợ (${heads.length} cột)`);
    await pg.keyboard.press('Escape');

    await go('purchase/register'); await shot('bang-ke');
    say((await pg.locator('table').first().innerText()).includes('Thuế GTGT hàng NK'), 'bảng kê hàng mua vào: có cột Thuế GTGT hàng NK');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
