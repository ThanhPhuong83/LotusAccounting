// Nhập XML hoá đơn mua (số lô, hạn dùng, serial) và hoá đơn bán (chọn lô xuất, serial).
// Chạy sau `python tests/live/t282.py run` (đơn vị T282), trước clean. Tham số: <company_id> [thư mục ảnh]. API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
const xml = (no, series, seller, buyer, rows) => {
  const net = rows.reduce((s, r) => s + r[1] * r[2], 0);
  return `<?xml version="1.0" encoding="UTF-8"?><HDon><DLHDon><TTChung><KHMSHDon>1</KHMSHDon><KHHDon>${series}</KHHDon><SHDon>${no}</SHDon><NLap>2026-02-20</NLap><DVTTe>VND</DVTTe><TGia>1</TGia>`
    + `<HTTToan>TM/CK</HTTToan></TTChung><NDHDon><NBan><Ten>Nguoi ban</Ten><MST>${seller}</MST><DChi>Ha Noi</DChi></NBan><NMua><Ten>Nguoi mua</Ten><MST>${buyer}</MST></NMua><DSHHDVu>`
    + rows.map((r, i) => `<HHDVu><TChat>1</TChat><STT>${i + 1}</STT><MHHDVu>${r[0]}</MHHDVu><THHDVu>Hang ${r[0]}</THHDVu><DVTinh>Cai</DVTinh><SLuong>${r[1]}</SLuong><DGia>${r[2]}</DGia>`
      + `<STCKhau>0</STCKhau><ThTien>${r[1] * r[2]}</ThTien><TSuat>10%</TSuat></HHDVu>`).join('')
    + `</DSHHDVu><TToan><TgTCThue>${net}</TgTCThue><TgTThue>${net / 10}</TgTThue><TgTTTBSo>${net * 1.1}</TgTTTBSo></TToan></NDHDon></DLHDon><MCCQT>00ABC</MCCQT></HDon>`;
};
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
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/291-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // 1. Hoá đơn mua
    await pg.goto(E + '/#/purchase/xml-import'); await pg.reload(); await pg.waitForTimeout(2500);
    await pg.locator('input[type=file][accept*=".xml"]').setInputFiles({ name: 'mua.xml', mimeType: 'text/xml', buffer: Buffer.from(xml('131', 'C26TNB', '0109999999', '0101112223', [['LO', 4, 100000], ['SE', 2, 50000]])) });
    await pg.waitForTimeout(2000);
    const serial = pg.locator('.serial-btn');
    say(await pg.getByLabel('Số lô dòng 1').count() === 1 && await serial.innerText() === 'Serial 0/2', 'mua: hiện ô số lô / hạn dùng và nút Serial 0/2');
    const buy = pg.getByRole('button', { name: 'Lập hoá đơn mua' });
    await buy.click(); await pg.waitForTimeout(1500);
    say((await pg.locator('.check-strip.err').innerText()).includes('hạn dùng'), 'mua: thiếu hạn dùng → báo trên thẻ');
    await pg.getByLabel('Số lô dòng 1').fill('UI1');
    const exp = pg.locator('.lot-pick input').nth(1); await exp.fill('31/12/2026'); await exp.press('Tab');
    await serial.click(); await pg.waitForTimeout(500);
    await pg.locator('[data-testid="serial-in"] textarea').fill('UI-S1\nUI-S2'); await shot('mua-serial');
    await pg.getByRole('button', { name: 'Chọn', exact: true }).click(); await pg.waitForTimeout(300);
    say(await serial.innerText() === 'Serial 2/2', 'mua: đủ serial'); await shot('mua');
    await buy.click(); await pg.waitForTimeout(2000);
    say(await pg.getByText(/Đã lập MH/).count() >= 1 && await pg.locator('.check-strip.err').count() === 0, 'mua: lập được, ghi sổ');

    // 2. Hoá đơn bán
    await pg.goto(E + '/#/sales/xml-import'); await pg.waitForTimeout(2000);
    await pg.locator('input[type=file][accept=".xml"]').setInputFiles({ name: 'ban.xml', mimeType: 'text/xml', buffer: Buffer.from(xml('231', 'C26TXB', '0101112223', '0300000001', [['LO', 2, 200000], ['SE', 1, 90000]])) });
    await pg.waitForTimeout(2500);
    const lot = pg.locator('.lot-pick input').first();
    say(await serial.innerText() === 'Serial 0/1' && (await lot.getAttribute('placeholder') ?? '').includes('tự chọn'), 'bán: ô lô xuất (tự chọn) và nút Serial 0/1');
    await lot.click(); await pg.waitForTimeout(500); await shot('ban-lo');
    await pg.getByText('UI1 (', { exact: false }).first().click(); await pg.waitForTimeout(300);
    await serial.click(); await pg.waitForTimeout(1200); await shot('ban-serial');
    await pg.locator('[data-testid="serial-out"] label', { hasText: 'UI-S2' }).click();
    await pg.getByRole('button', { name: 'Chọn', exact: true }).click(); await pg.waitForTimeout(300); await shot('ban');
    await pg.getByRole('button', { name: 'Lập hoá đơn bán' }).click(); await pg.waitForTimeout(2000);
    say(await pg.getByRole('button', { name: /^HD26/ }).count() === 1 && await pg.locator('.card .form-error').count() === 0, 'bán: lập được, ghi sổ'); await shot('ban-xong');
    const r = await pg.evaluate(async (c) => {
      const s = JSON.parse(localStorage.getItem('erp.session')); const h = { Authorization: 'Bearer ' + s.token, 'X-Company-Id': String(c) };
      const it = (await (await fetch('/api/items', { headers: h })).json()).find((x) => x.code === 'LO').id;
      return (await (await fetch(`/api/inventory/lots?itemId=${it}&date=2026-02-20`, { headers: h })).json()).find((x) => x.lot_no === 'UI1')?.remaining;
    }, cid);
    say(Number(r) === 2, `bán đúng lô đã chọn: UI1 còn 2 (${r})`);
  } catch (e) { say(false, e.message); }
  say(errs.length === 0, 'không lỗi trang ' + errs.join(' | '));
  await browser.close(); console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI'); process.exit(ok ? 0 : 1);
})();
