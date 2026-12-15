// Phải thu / phải trả (TODO đợt 8): xoá nhóm đối tượng có thành viên thì hộp xác nhận cảnh báo; sổ chi tiết công nợ phải thu chỉ chọn 131 / 136 / 138;
// chi tiết tuổi nợ 138 không có nút Đặt hạn, chữ "Đối tượng đã trả trước".
// Chạy sau `KEEP=1 python tests/live/t294.py run` (đơn vị T294), trước clean. Tham số: <company_id> <thư mục ảnh>. API=http://localhost:5191 để chạy với API khác cổng của web.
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
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/301-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await pg.goto(E + '/#/' + k); await pg.reload(); await pg.waitForTimeout(2500); };
    const grid = () => pg.locator('table').first().innerText();

    sql(`update partners set group_id = null where company_id = ${cid}`);
    await go('ar/partner-groups'); await pg.locator('tr', { hasText: 'NG1' }).first().click();
    await pg.getByRole('button', { name: 'Xoá' }).first().click().catch(() => {}); await pg.waitForTimeout(800); await shot('xoa-nhom');
    const cf = await pg.locator('.dialog, [role=dialog]').last().innerText().catch(() => '');
    say(!cf.includes('Nhóm đang có'), 'nhóm chưa có đối tượng: không cảnh báo thêm');
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(300);
    sql(`update partners set group_id = (select id from partner_groups where company_id = ${cid} and code = 'NG1') where company_id = ${cid}`);
    await go('ar/partner-groups'); await pg.locator('tr', { hasText: 'NG1' }).first().click();
    await pg.getByRole('button', { name: 'Xoá' }).first().click().catch(() => {}); await pg.waitForTimeout(800); await shot('xoa-nhom-co-kh');
    const cf2 = await pg.locator('.dialog, [role=dialog]').last().innerText().catch(() => '');
    say(cf2.includes('Nhóm đang có') && cf2.includes('hạn mức'), 'nhóm có khách: hộp xoá cảnh báo mất hạn mức nhóm');
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(300);

    await go('ar/ledger');
    const acc = pg.locator('[role=combobox]').first();
    await acc.click(); await acc.fill('13'); await pg.waitForTimeout(500); await shot('so-cong-no');
    const opts = await pg.locator('.combo-opt').allInnerTexts();
    say(opts.length > 0 && !opts.some((o) => o.startsWith('133')), `sổ công nợ phải thu: không có TK 133 (${opts.slice(0, 6).join(' | ')})`);
    await pg.keyboard.press('Escape');

    await go('ar/aging-other');
    const dates = pg.locator('input[type=date]'); if (await dates.count()) await dates.first().fill('2026-02-10');
    await pg.getByRole('button', { name: 'Xem', exact: true }).click().catch(() => {}); await pg.waitForTimeout(1500);
    await pg.locator('tr', { hasText: 'Khach K1' }).first().dblclick(); await pg.waitForTimeout(1500); await shot('tuoi-no-138');
    const dt = await pg.locator('.dialog, [role=dialog]').last().innerText().catch(() => '');
    say(dt.includes('Đối tượng đã trả trước') && !dt.includes('Đặt hạn'), 'tuổi nợ 138: chữ đối tượng trả trước, không có Đặt hạn');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
