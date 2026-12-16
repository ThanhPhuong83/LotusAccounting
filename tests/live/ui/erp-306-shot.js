// Phân bổ, điều chỉnh tờ khai 01/GTGT (244): đánh dấu hoá đơn ở bảng kê mua vào, hộp Phân bổ, điều chỉnh, lập bút toán, thêm chỉ tiêu.
// Chạy sau `python tests/live/t299.py run` (đơn vị T299), trước clean — có lập bút toán thật, chụp lại thì clean + run. Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/306-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    const open = async (k) => {
      await p.goto(E + '/#/' + k); await p.reload(); await p.waitForTimeout(1800);
      const d = p.locator('input.date-native');
      await d.nth(0).fill('2026-07-01'); await p.waitForTimeout(200); await d.nth(1).fill('2026-07-31'); await p.waitForTimeout(200);
      await p.getByRole('button', { name: 'Xem', exact: true }).click(); await p.waitForTimeout(1500);
    };
    await open('tax/vat-in');
    await p.locator('.dg-table tbody tr', { hasText: 'M4' }).first().click({ button: 'right' }); await p.waitForTimeout(400); await shot('menu');
    await p.getByText('Dùng chung, phân bổ', { exact: true }).last().click(); await p.waitForTimeout(1500);
    say(flat(await p.locator('.dg-table tbody tr', { hasText: 'M4' }).first().innerText()).includes('Dùng chung, phân bổ'), 'bảng kê: đánh dấu M4 dùng chung'); await shot('bang-ke');

    await open('tax/vat-return'); await shot('to-khai');
    await t('vat-alloc-open').click(); await p.waitForTimeout(800);
    const a = flat(await t('vat-alloc').innerText());
    say(a.includes('30.000.000') && a.includes('doanh thu ='), `hộp phân bổ: dùng chung 30 tr (${a})`); await shot('phan-bo');
    const book = t('vat-book');
    await book.locator('input').first().click(); await book.locator('input').first().fill('6427'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
    await t('vat-book-save').click(); await p.waitForTimeout(2000);
    say(await t('vat-book').count() === 0, 'lập bút toán xong: hết phần phải chuyển');
    await t('vat-adj-code').selectOption('38');
    const n = t('vat-adjust').locator('tbody tr').last().locator('input').first(); await n.fill('1500000'); await n.blur();
    await t('vat-adj-reason').fill('Kết luận kiểm tra thuế'); await t('vat-adj-add').click(); await p.waitForTimeout(1800);
    say(flat(await t('vat-adjust').innerText()).includes('Kết luận kiểm tra thuế'), 'thêm chỉ tiêu [38]'); await shot('dieu-chinh');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
