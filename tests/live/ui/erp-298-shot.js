// Bán hàng (TODO đợt 5): màn Hàng bán trả lại không lẫn chứng từ giảm giá; mở chứng từ giảm giá từ màn khác (luôn tới màn trả lại) tự chuyển sang màn Giảm giá hàng bán.
// Chạy sau `KEEP=1 python tests/live/t291.py run` (đơn vị T291), trước clean. Tham số: <company_id> <thư mục ảnh>. API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = process.env.WEB || 'http://localhost:5180';
const sql = (q) => execFileSync('C:/Program Files/PostgreSQL/17/bin/psql.exe', ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const [tl, al] = sql(`select string_agg(id || ':' || voucher_no, ',' order by price_only) from vouchers where company_id = ${cid} and voucher_type = 'TL'`).split(',').map((x) => x.split(':'));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await (await browser.newContext({ viewport: { width: 1500, height: 900 } })).newPage();
    pg.on('pageerror', (e) => errs.push(e.message));
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/298-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await pg.goto(E + '/#/' + k); await pg.reload(); await pg.waitForTimeout(2500); };
    const grid = () => pg.locator('table').first().innerText();

    await go('sales/returns'); await shot('tra-lai');
    say((await grid()).includes(tl[1]) && !(await grid()).includes(al[1]), `Hàng bán bị trả lại: có ${tl[1]}, không có giảm giá ${al[1]}`);
    await go('sales/allowances'); await shot('giam-gia');
    say((await grid()).includes(al[1]) && !(await grid()).includes(tl[1]), `Giảm giá hàng bán: có ${al[1]}, không có ${tl[1]}`);

    await go('dashboard');
    await pg.evaluate((id) => { sessionStorage.setItem('erp.drill.sales/returns', JSON.stringify({ select: id })); window.location.hash = '#/sales/returns'; }, Number(al[0]));
    await pg.waitForTimeout(3500); await shot('mo-giam-gia');
    say(pg.url().endsWith('#/sales/allowances') && (await pg.locator('body').innerText()).includes(`— ${al[1]} · ghi sổ`),
      `mở chứng từ giảm giá ${al[1]} từ màn khác: chuyển sang Giảm giá hàng bán, chọn đúng chứng từ (${pg.url().split('#')[1]})`);

    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
