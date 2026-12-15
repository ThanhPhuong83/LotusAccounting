// Hạn mức nợ: đổi trạng thái đơn bán từ danh sách, lập hoá đơn bán từ XML — vượt thì hỏi Duyệt vượt; bỏ qua thì không ghi gì.
// Chạy sau `python tests/live/t164.py run` (đơn vị T164, KH01 hạn mức 500.000 chế độ chặn), trước clean. Tham số: <company_id> [thư mục ảnh].
// API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
const xml = (no) => `<?xml version="1.0" encoding="UTF-8"?><HDon><DLHDon><TTChung><KHMSHDon>1</KHMSHDon><KHHDon>1C26TXX</KHHDon><SHDon>${no}</SHDon><NLap>2026-02-06</NLap>`
  + '<DVTTe>VND</DVTTe><TGia>1</TGia><HTTToan>TM/CK</HTTToan></TTChung><NDHDon><NBan><Ten>Don vi thu ban hang XML</Ten><MST>0101112223</MST><DChi>Ha Noi</DChi></NBan>'
  + '<NMua><Ten>Khach co MST</Ten><MST>0300000001</MST></NMua><DSHHDVu><HHDVu><TChat>1</TChat><STT>1</STT><MHHDVu>A164</MHHDVu><THHDVu>Hang A164</THHDVu><DVTinh>Cai</DVTinh>'
  + '<SLuong>1</SLuong><DGia>200000</DGia><STCKhau>0</STCKhau><ThTien>200000</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>200000</TgTCThue><TgTThue>20000</TgTThue>'
  + '<TgTTTBSo>220000</TgTTTBSo></TToan></NDHDon></DLHDon><MCCQT>00ABC</MCCQT></HDon>';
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
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    const api = (method, path, body) => pg.evaluate(async ([m, p, b, c]) => {
      const s = JSON.parse(localStorage.getItem('erp.session'));
      const r = await fetch('/api' + p, { method: m, headers: { Authorization: 'Bearer ' + s.token, 'X-Company-Id': String(c), 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined });
      return { status: r.status, body: await r.json().catch(() => null) };
    }, [method, path, body, cid]);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const list = async (p) => { const b = (await api('GET', p)).body; return Array.isArray(b) ? b : b.rows; };
    const kh = (await list('/partners')).find((x) => x.code === 'KH01').id; const it = (await list('/items')).find((x) => x.code === 'A164').id;
    const d = new Date(); const today = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    const so = await api('POST', '/orders', { kind: 'SO', order_no: null, order_date: today, delivery_date: null, partner_id: kh, description: null, status: 'draft', currency: 'VND', exchange_rate: 1,
      valid_until: null, salesperson_id: null, source_order_id: null,
      lines: [{ item_id: it, description: null, quantity: 1, unit_price: 300000, discount_rate: null, discount_amount: null, vat_rate: 10 }] });
    say(so.status === 200, 'lập đơn bán nháp ' + JSON.stringify(so.body).slice(0, 120));
    const status = async () => (await list(`/orders?kind=SO&from=${today}&to=${today}`)).find((x) => x.id === so.body.id)?.status;
    const ask = pg.getByRole('button', { name: 'Duyệt vượt' });

    // 1. Đơn đặt hàng: chọn "Đang thực hiện" ở thanh công cụ.
    await pg.goto(E + '/#/sales/orders'); await pg.reload(); await pg.waitForTimeout(2500);
    await pg.getByText('Khach co MST').first().click(); await pg.waitForTimeout(500);
    const sel = pg.locator('select[aria-label="Đổi trạng thái đơn"]');
    await sel.selectOption('open'); await pg.waitForTimeout(900);
    say(await ask.count() === 1, 'đổi trạng thái vượt hạn mức: hỏi duyệt vượt');
    if (dir) await pg.screenshot({ path: dir + '/290-order.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(900);
    say(await ask.count() === 0 && await status() === 'draft' && await sel.inputValue() === 'draft', 'bỏ qua: đơn vẫn nháp, ô trạng thái vẫn Nháp');
    await sel.selectOption('open'); await pg.waitForTimeout(900); await ask.click(); await pg.waitForTimeout(1500);
    say(await status() === 'open', 'duyệt vượt: đơn chuyển Đang thực hiện');

    // 2. Nhập hoá đơn bán XML, ghi sổ ngay.
    await pg.goto(E + '/#/sales/xml-import'); await pg.waitForTimeout(2000);
    await pg.locator('input[type=file][accept=".xml"]').setInputFiles({ name: 'hd57.xml', mimeType: 'text/xml', buffer: Buffer.from(xml('0000057')) });
    await pg.waitForTimeout(1800);
    const go = pg.getByRole('button', { name: 'Lập hoá đơn bán' });
    await go.click(); await pg.waitForTimeout(1200);
    say(await ask.count() === 1, 'XML vượt hạn mức: hỏi duyệt vượt');
    if (dir) await pg.screenshot({ path: dir + '/290-xml.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(900);
    say(await go.count() === 1 && (await pg.locator('.card .form-error').innerText()).includes('hạn mức'), 'bỏ qua: thẻ hoá đơn báo lý do, chưa lập');
    await go.click(); await pg.waitForTimeout(1200); await ask.click(); await pg.waitForTimeout(1500);
    say(await go.count() === 0 && await pg.locator('.card .form-error').count() === 0, 'duyệt vượt: đã lập hoá đơn');
    if (dir) await pg.screenshot({ path: dir + '/290-xml-done.png' });
    await api('PUT', `/orders/${so.body.id}/status`, { status: 'cancelled' });
    await api('DELETE', `/orders/${so.body.id}`);
  } catch (e) { say(false, e.message); }
  say(errs.length === 0, 'không lỗi trang ' + errs.join(' | '));
  await browser.close(); console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI'); process.exit(ok ? 0 : 1);
})();
