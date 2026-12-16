// Hoạch định riêng một kho: cảnh báo khoản chưa ghi kho, kho của lệnh sản xuất điền sẵn kho đang chạy, chạy mọi kho thì để trống;
// đề nghị mua có Kho nhận, đơn mua lập từ báo giá NCC lấy kho đó.
// Chạy sau `python tests/live/t317.py run mrp` (đơn vị T317), trước clean. Tham số: <company_id> <thư mục ảnh>.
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
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/costing/mrp'); await p.reload(); await p.waitForTimeout(2200);
    const run = async (label) => { await p.locator('select[aria-label="Kho hoạch định"]').selectOption(label); await p.getByRole('button', { name: 'Chạy MRP' }).click(); await p.waitForTimeout(1800); return flat(await p.locator('.from-inv-wrap').innerText()); };
    const wh = () => p.locator('.from-inv-wrap .tb-field input').evaluateAll((xs) => xs.map((x) => x.value).filter((v) => /Cua hang/.test(v)).length);
    const one = await p.locator('select[aria-label="Kho hoạch định"] option', { hasText: 'CH1' }).getAttribute('value');
    let t = await run(one);
    say(/riêng kho CH1/.test(t) && /Chưa ghi kho nên không tính vào kho đang chọn.*1 đơn bán.*1 đơn mua/.test(t), 'chạy riêng kho: nêu khoản chưa ghi kho');
    say(await wh() === 2, 'kho xuất NVL, kho nhập TP điền sẵn kho đang chạy'); if (dir) await p.screenshot({ path: `${dir}/324-mot-kho.png` });
    t = await run('');
    say(/mọi kho/.test(t) && !/Chưa ghi kho/.test(t) && await wh() === 0, 'chạy mọi kho: không cảnh báo, kho để trống');
    // Đề nghị mua: ghi kho nhận → báo giá NCC → đơn mua điền sẵn kho.
    await p.goto(E + '/#/purchase/requests'); await p.reload(); await p.waitForTimeout(2200);
    await p.locator('tr', { hasText: 'Nhan vien' }).first().dblclick(); await p.waitForTimeout(1800);
    const dl = p.locator('.dlg').last(); const fld = dl.locator('.fld', { hasText: 'Kho nhận' });
    say(await fld.count() === 1 && flat(await dl.locator('thead').innerText()).includes('Kho nhận'), 'đề nghị mua: ô và cột Kho nhận');
    await fld.locator('input').click(); await fld.locator('input').fill('CH1'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(500); if (dir) await p.screenshot({ path: `${dir}/324-de-nghi.png` });
    await dl.getByRole('button', { name: 'Lưu' }).click(); await p.waitForTimeout(1800);
    const api = (method, url, body) => p.evaluate(async ([m, u, b]) => { const s = JSON.parse(localStorage.getItem('erp.session')); const r = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + s.token, 'X-Company-Id': String(s.companyId) }, body: b ? JSON.stringify(b) : undefined }); return r.json(); }, [method, url, body]);
    const pr = (await api('GET', '/orders?kind=PR')); const prId = (pr.rows ?? pr)[0].id; const det = await api('GET', `/orders/${prId}`);
    const sup = (await api('GET', '/partners')).find((x) => x.code === 'N1').id;
    await api('POST', '/orders', { kind: 'RQ', order_date: det.header.order_date, partner_id: sup, status: 'open', request_id: prId, lines: [{ item_id: det.lines[0].item_id, quantity: 9, unit_price: 900, vat_rate: 10, request_line_id: det.lines[0].id }] });
    await p.goto(E + '/#/purchase/supplier-quotes'); await p.reload(); await p.waitForTimeout(2200);
    await p.locator('tr', { hasText: 'NCC mot' }).first().click(); await p.waitForTimeout(800);
    await p.getByRole('button', { name: /Lập đơn mua/ }).first().click(); await p.waitForTimeout(2500); if (dir) await p.screenshot({ path: `${dir}/324-don-mua.png` });
    say((await p.locator('.dlg').last().locator('input').evaluateAll((xs) => xs.map((x) => x.value))).filter((v) => /CH1|Cua hang 1/.test(v)).length === 2, 'đơn mua từ báo giá NCC: kho nhận theo đề nghị');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
