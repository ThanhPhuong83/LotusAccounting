// Nhập XML hoá đơn mua / bán: ô Vị trí kho — gợi ý, bắt buộc, báo thiếu hàng / hết chỗ, đổi kho.
// Chạy sau `python tests/live/t286.py run` (đơn vị T286), trước clean. Tham số: <company_id> [thư mục ảnh]. API=http://localhost:5191 để chạy với API khác cổng của web.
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
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/294-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    const bin = (n) => pg.getByRole('group', { name: `Vị trí dòng ${n}`, exact: true });
    const val = (n) => bin(n).locator('input').inputValue();
    const pick = async (n, code) => {
      await bin(n).locator('input').click(); await pg.waitForTimeout(300);
      await bin(n).locator('input').fill(code); await pg.waitForTimeout(300);
      await pg.keyboard.press('Enter'); await pg.waitForTimeout(300);
    };
    const whSel = (label) => pg.locator('label.tb-field', { hasText: label }).locator('select');

    // 1. Hoá đơn mua
    await pg.goto(E + '/#/purchase/xml-import'); await pg.reload(); await pg.waitForTimeout(2500);
    await pg.locator('input[type=file][accept*=".xml"]').setInputFiles({ name: 'mua.xml', mimeType: 'text/xml', buffer: Buffer.from(xml('131', 'C26TNB', '0109999999', '0101112223', [['HH', 6, 10000], ['MOI2', 2, 20000]])) });
    await pg.waitForTimeout(2500);
    await pg.getByLabel('Cách xử lý dòng 2').selectOption('goods'); await pg.waitForTimeout(300);   // 246: mã chưa có thì chọn tạo mới
    say((await val(1)).includes('A1') && await val(2) === '' && (await bin(2).locator('input').getAttribute('placeholder')).includes('bắt buộc'), `mua: điền sẵn A1, hàng mới để trống (bắt buộc) (${await val(1)})`);
    const buy = pg.getByRole('button', { name: 'Lập hoá đơn mua' });
    await buy.click(); await pg.waitForTimeout(1500);
    say((await pg.locator('.check-strip.err').innerText()).includes('Dòng 2'), 'mua: thiếu vị trí → báo dòng 2 trên thẻ'); await shot('mua-thieu');
    await pick(1, 'A3');
    say((await bin(1).innerText()).includes('còn trống 5'), 'mua: A3 không đủ chỗ → báo còn trống 5'); await shot('mua-day');
    const opt = await whSel('Kho nhập').locator('option').evaluateAll((l) => l.map((o) => o.value));
    await whSel('Kho nhập').selectOption(opt[1]); await pg.waitForTimeout(500);
    say(await val(1) === '' && !(await bin(1).locator('input').getAttribute('placeholder')).includes('bắt buộc'), 'mua: đổi kho → bỏ vị trí cũ, KHO2 không bắt buộc');
    await whSel('Kho nhập').selectOption(opt[0]); await pg.waitForTimeout(500);
    await pick(2, 'A2');
    say((await val(1)).includes('A1') && (await val(2)).includes('A2'), 'mua: quay lại kho cũ → gợi ý A1, chọn A2 cho dòng 2'); await shot('mua');
    await buy.click(); await pg.waitForTimeout(2000);
    say(await pg.getByText(/Đã lập MH/).count() >= 1 && await pg.locator('.check-strip.err').count() === 0, 'mua: lập được, ghi sổ');

    // 2. Hoá đơn bán
    await pg.goto(E + '/#/sales/xml-import'); await pg.waitForTimeout(2000);
    await pg.locator('input[type=file][accept=".xml"]').setInputFiles({ name: 'ban.xml', mimeType: 'text/xml', buffer: Buffer.from(xml('231', 'C26TXB', '0101112223', '0300000001', [['HH', 4, 20000], ['LO', 2, 200000]])) });
    await pg.waitForTimeout(2500);
    say((await val(1)).includes('A1') && (await val(2)).includes('A1'), 'bán: điền sẵn vị trí đang chứa hàng');
    await pick(1, 'A2');
    say((await bin(1).innerText()).includes('cần 4'), `bán: A2 không đủ → báo (${(await bin(1).innerText()).trim()})`); await shot('ban-thieu');
    const sell = pg.getByRole('button', { name: 'Lập hoá đơn bán' });
    await sell.click(); await pg.waitForTimeout(1500);
    say((await pg.locator('.card .form-error').innerText()).includes('không đủ hàng'), 'bán: máy chủ chặn vị trí không đủ hàng');
    await pick(1, 'A1'); await shot('ban');
    await sell.click(); await pg.waitForTimeout(2000);
    say(await pg.getByRole('button', { name: /^HD26/ }).count() === 1 && await pg.locator('.card .form-error').count() === 0, 'bán: lập được, ghi sổ');
    const q = await pg.evaluate(async (c) => {
      const s = JSON.parse(localStorage.getItem('erp.session')); const h = { Authorization: 'Bearer ' + s.token, 'X-Company-Id': String(c) };
      const it = (await (await fetch('/api/items', { headers: h })).json()).find((x) => x.code === 'HH').id;
      const bins = await (await fetch('/api/warehouse-bins', { headers: h })).json();
      return (await (await fetch('/api/warehouse-bins/on-hand?date=2026-02-20', { headers: h })).json()).filter((x) => x.item_id === it)
        .map((x) => `${bins.find((b) => b.id === x.bin_id)?.code}:${Number(x.quantity)}`).sort().join(' ');
    }, cid);
    say(q === 'A1:13 A2:2', `tồn vị trí HH sau nhập 6, bán 4 ở A1 (${q})`);
  } catch (e) { say(false, e.message); }
  say(errs.length === 0, 'không lỗi trang ' + errs.join(' | '));
  await browser.close(); console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI'); process.exit(ok ? 0 : 1);
})();
