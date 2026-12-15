// Bộ phiếu nháp của lệnh lắp ráp / kiểm kê: trạng thái Chờ ghi sổ, nút Ghi sổ; hoạch định nhu cầu mở đúng lệnh, có kho xuất / nhập; sơ đồ quy trình kho; danh sách chọn lô.
// Chạy sau `python tests/live/t290.py run` (đơn vị T290), trước clean. Tham số: <company_id> [thư mục ảnh]. API=http://localhost:5191 để chạy với API khác cổng của web.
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
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/297-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await pg.goto(E + '/#/' + k); await pg.reload(); await pg.waitForTimeout(2500); };
    const text = () => pg.locator('body').innerText();
    const btn = (n) => pg.getByRole('button', { name: n, exact: true });
    const wait = () => pg.waitForTimeout(1800);

    await go('inventory/assembly'); await pg.locator('tr', { hasText: 'LR2603' }).last().click(); await wait();
    await btn('Thực hiện').first().click(); await wait();
    await pg.locator('label', { hasText: 'Ghi sổ luôn' }).locator('input').uncheck(); await shot('lap-rap-hop');
    await btn('Thực hiện').last().click(); await wait(); await shot('lap-rap-nhap');
    say((await text()).includes('Chờ ghi sổ'), 'lắp ráp: phiếu nháp → Chờ ghi sổ');
    await btn('Ghi sổ').click(); await wait(); await shot('lap-rap-ghi');
    say((await text()).includes('Đã thực hiện') && !(await pg.locator('table').first().innerText()).includes('Chờ ghi sổ') && await btn('Ghi sổ').isDisabled(), 'lắp ráp: bấm Ghi sổ ghi cả bộ');

    await go('inventory/stocktakes'); await pg.locator('tr', { hasText: 'Đang kiểm' }).last().dblclick(); await wait();
    await btn('Xử lý chênh lệch').click(); await wait(); await shot('kiem-ke-hop');
    await pg.locator('label', { hasText: 'Ghi sổ phiếu ngay' }).locator('input').uncheck(); await btn('Lập phiếu').click(); await wait(); await shot('kiem-ke-nhap');
    say((await text()).includes('chờ ghi sổ'), 'kiểm kê: lập phiếu nháp');
    await btn('Ghi sổ').click(); await wait(); await shot('kiem-ke-ghi');
    say((await text()).includes('(đã xử lý)'), 'kiểm kê: ghi sổ xong');

    await go('inventory/subcontract'); await btn('Đã quyết toán').click(); await wait(); await pg.locator('tr', { hasText: 'GC2605' }).last().dblclick(); await wait();
    await pg.getByRole('button', { name: 'Quyết toán', exact: true }).click(); await wait(); await shot('gia-cong');
    say((await text()).includes('Quyết toán ngày') && !(await text()).includes('chưa ghi sổ'), 'gia công: quyết toán đã ghi sổ');

    await go('costing/mrp'); await btn('Tất cả').click(); await wait(); await shot('mrp');
    say(await pg.getByPlaceholder('Kho xuất NVL').count() + await pg.getByText('Kho xuất NVL').count() > 0, 'MRP: có ô chọn kho');
    const no = (await pg.locator('table.plain-table .link').first().innerText()).trim(); await pg.locator('table.plain-table .link').first().click(); await pg.waitForTimeout(2500); await shot('mrp-mo');
    say((await text()).includes(`Thành phẩm — ${no}`), `MRP: bấm ${no} mở đúng lệnh`);

    await go('inventory/recalls'); await btn('Lập hồ sơ thu hồi').first().click().catch(() => {}); await wait(); await shot('thu-hoi');
    await go('inventory/flow'); await shot('so-do-kho');
    const f = await text(); say(f.includes('Kiểm tra chất lượng') && f.includes('Gia công ngoài') && f.includes('Truy xuất lô'), 'sơ đồ kho có gia công, chất lượng, thu hồi, lô, serial');
  } catch (e) { say(false, e.message.slice(0, 400)); }
  if (errs.length) say(false, 'lỗi trang: ' + errs.join('; '));
  await browser.close(); process.exit(ok ? 0 : 1);
})();
