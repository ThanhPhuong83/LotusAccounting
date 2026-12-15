// Bấm đúp mở đúng chứng từ (tổng hợp theo vụ việc / mã thống kê, tiền vay, số dư tiền theo ngày, sổ chữ T), TK con 131 / 331, lãi suất có số lẻ, gợi ý ô nhập, tạm ứng khi 141 có TK con.
// Chạy sau `python tests/live/t289.py run` (đơn vị T289), trước clean. Tham số: <company_id> [thư mục ảnh]. API=http://localhost:5191 để chạy với API khác cổng của web.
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
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/296-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await pg.goto(E + '/#/' + k); await pg.reload(); await pg.waitForTimeout(2500); };
    const setYear = async () => { await pg.getByRole('button', { name: 'Xem', exact: true }).first().click(); await pg.waitForTimeout(1500); };
    const text = () => pg.locator('body').innerText();
    const hash = () => new URL(pg.url()).hash;
    const account = async (v) => { const i = pg.locator('label.tb-field', { hasText: 'Tài khoản' }).locator('input').first(); await i.fill(v); await setYear(); };
    const open = async (t) => { await pg.locator('tr', { hasText: t }).last().dblclick(); await pg.waitForTimeout(2500); };

    for (const [key, row, want, not] of [['gl/summary-job', '(không vụ việc)', '4.000.000', null], ['gl/summary-stat', 'Bo phan 1', '2.000.000', '4.000.000']]) {
      await go(key); await account('6427'); await shot(key.replace('/', '-'));
      await open(row); await shot(key.replace('/', '-') + '-mo');
      const t = await text();
      say(hash().includes('gl/register') && t.includes(want) && (!not || !t.includes(not)), `${key}: bấm đúp "${row}" → bảng kê có ${want}`);
    }
    await go('cash/loans'); await shot('tien-vay'); await open('KU1'); await shot('tien-vay-mo');
    let t = await text();
    say(t.includes('50.000.000') && !t.includes('5.000.000\n') && t.includes('bỏ lọc'), 'tiền vay: mở chứng từ của đúng khế ước');
    await pg.getByRole('button', { name: 'bỏ lọc' }).click(); await setYear();
    say(await pg.getByRole('button', { name: 'bỏ lọc' }).count() === 0, 'bảng kê: bỏ lọc khế ước được');

    await go('cash/daily-balances');
    const year = pg.locator('.toolbar select, .report-bar select').first();
    const opts = await year.locator('option').evaluateAll((l) => l.map((o) => [o.value, o.textContent]));
    const y = opts.find((o) => /năm nay/i.test(o[1])); if (y) { await year.selectOption(y[0]); await setYear(); }
    await shot('so-du-ngay'); await open('01/03/2026'); await shot('so-du-ngay-mo');
    say(hash().includes('gl/register') && (await text()).includes('50.000.000'), 'số dư tiền theo ngày: bấm đúp → chứng từ tiền ngày đó');

    await go('gl/general-journal'); if (await pg.locator('.toolbar select').count()) { const s = pg.locator('.toolbar select').first(); await s.selectOption({ label: 'Năm nay' }).catch(() => {}); await setYear(); }
    await shot('nhat-ky');

    await go('gl/t-account'); await pg.locator('td .link').first().click(); await pg.waitForTimeout(2500); await shot('chu-t-mo');
    say(hash().includes('gl/register') && (await pg.locator('label.tb-field', { hasText: 'TK đ.ứng' }).locator('input').inputValue()) !== '', 'sổ chữ T: mở chứng từ theo TK đối ứng');

    await go('ar/offset');
    const sel = (l) => pg.getByLabel(l, { exact: true });
    say(await sel('TK phải thu').count() === 1 && await sel('TK phải trả').count() === 1, 'bù trừ: có ô chọn TK con');
    await sel('TK phải thu').selectOption('1312'); await sel('TK phải trả').selectOption('3312'); await pg.waitForTimeout(1500); await shot('bu-tru');
    say((await pg.locator('tr', { hasText: 'Vang lai' }).first().innerText()).includes('2.000.000'), 'bù trừ: 1312 / 3312 còn bù trừ được 2tr');
    await go('ap/payment-proposal'); await sel('TK phải trả').selectOption('3312'); await pg.waitForTimeout(1500); await shot('de-xuat');
    say((await text()).includes('Nợ 3312'), 'đề xuất thanh toán: theo TK 3312');

    await go('cash/loan-contracts'); await shot('khe-uoc');
    if (await pg.locator('tr', { hasText: 'KU1' }).count()) {
      await pg.locator('tr', { hasText: 'KU1' }).last().dblclick(); await pg.waitForTimeout(1500); await shot('khe-uoc-sua');
      const v = await pg.locator('label.fld', { hasText: 'Lãi suất (%/năm)' }).locator('input').first().inputValue();
      t = await text();
      say(v === '8,5' && t.includes('để trống = 150%') && t.includes('Để trống = trùng ngày vay'), `khế ước: lãi suất ${v}, có gợi ý ô số`);
    } else say(false, 'không thấy khế ước KU1');

    await go('cash/advances'); await pg.getByRole('button', { name: /tạm ứng/i }).first().click(); await pg.waitForTimeout(2500); await shot('tam-ung');
    say((await text()).includes('Thêm phiếu chi') && !(await pg.locator('input').evaluateAll((l) => l.map((x) => x.value))).includes('141'), 'tạm ứng: 141 có TK con → để trống TK Nợ');
  } catch (e) { say(false, e.message.slice(0, 400)); }
  if (errs.length) say(false, 'lỗi trang: ' + errs.join('; '));
  await browser.close(); process.exit(ok ? 0 : 1);
})();
