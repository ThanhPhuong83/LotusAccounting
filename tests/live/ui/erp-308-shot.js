// Hoá đơn mua chờ mã hàng (246): đọc tệp có mã chưa có → lưu chờ, thêm mã ngay trên dòng, chọn mã có sẵn, hoá đơn khác tự cập nhật, đủ mã thì lập và ghi sổ, bảng ghép mã.
// Chạy sau `python -I tests/live/t301.py run` (đơn vị T301), trước clean — có lập chứng từ thật, chụp lại thì clean + run. Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/308-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    const card = (no) => t('parked-card').filter({ hasText: `C26TAA-${no}` });
    await p.goto(E + '/#/purchase/xml-import'); await p.reload(); await p.waitForTimeout(2500);
    say(await t('parked-card').count() === 2, 'mở màn: đang có hoá đơn chờ → vào thẻ Chờ mã hàng, 2 hoá đơn'); await shot('cho');
    say(await card('502').getByTestId('ready').count() === 1 && await card('507').getByTestId('create').isDisabled(), '502 đủ mã lập được; 507 thiếu mã, nút lập bị khoá');

    await p.locator('input[type=file]').first().setInputFiles('C:/temp/uicheck/erp/308-a.xml'); await p.waitForTimeout(2000);
    const f = t('file-card');
    say(await f.count() === 1 && flat(await f.getByTestId('missing').innerText()).includes('1 mã hàng chưa có') && await f.getByTestId('create').count() === 0, 'đọc tệp 508: cảnh báo 1 mã chưa có, không có nút lập'); await shot('doc-tep');
    await f.getByTestId('park').click(); await p.waitForTimeout(2000);
    say(await t('parked-card').count() === 3, 'lưu chờ: sang thẻ Chờ mã hàng, 3 hoá đơn');

    await card('507').getByTestId('add-item').first().click(); await p.waitForTimeout(1200); await shot('them-ma');
    const dlg = p.locator('.dialog, [role=dialog]').last();
    say(await dlg.locator('input').nth(0).inputValue() === 'U1' && await dlg.locator('input').nth(1).inputValue() === 'Hang U1', 'thêm mã: điền sẵn mã, tên theo hoá đơn');
    await dlg.getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(2500);
    say(await card('508').getByTestId('ready').count() === 1 && flat(await card('507').getByTestId('missing').innerText()).includes('1 mã hàng chưa có'), 'thêm U1 ở 507 → 508 cũng đủ mã, 507 còn 1'); await shot('sau-them');

    const cb = card('507').locator('tbody tr').nth(1).locator('input').first();
    await cb.click(); await cb.fill('B1'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(2000);
    say(await card('507').getByTestId('ready').count() === 1, 'chọn mã có sẵn B1 cho dòng 2 → 507 đủ mã');
    await p.getByRole('button', { name: /Lập các hoá đơn đủ mã \(3\)/ }).click(); await p.waitForTimeout(5000);
    say(await p.getByText(/Đã lập MH/).count() >= 3, 'lập 3 hoá đơn đủ mã'); await shot('da-lap');

    await t('tab-maps').click(); await p.waitForTimeout(1200);
    const row = p.locator('.dg-table tbody tr', { hasText: 'Hang U2' }).first();
    say(flat(await row.innerText()).includes('B1'), 'bảng ghép mã: Hang U2 → B1');
    await row.click(); await p.waitForTimeout(400); await shot('bang-ghep');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
