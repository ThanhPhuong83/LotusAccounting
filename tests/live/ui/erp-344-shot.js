// Điều hành xưởng đợt 3 (277): thẻ Kết nối máy (bộ thu, máy của trạm, số đếm theo giờ, hộp gắn máy Modbus / MQTT), trạng thái máy ở Tình hình xưởng, trạm và TV;
// trạm điền sẵn số máy đếm khi kết thúc.
// Chạy trong lúc `python tests/live/t334.py run ui` còn đợi Enter (đơn vị T334, bộ thu và máy giả còn chạy). Tham số: "<company_id>|<mã trạm cắt>|<mã TV>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, tok, tvTok] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const watch = (p) => { p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); }); };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage(); watch(p);
    const shot = (n) => dir && p.screenshot({ path: `${dir}/344-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const dlg = () => p.locator('.dlg').last();
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await go('costing/shopfloor');
    say(/đang chạy · đếm hôm nay 180/.test(flat(await id('sf-m-TCAT').innerText())), 'tình hình xưởng: máy cắt đang chạy, đếm hôm nay 180'); await shot('tinh-hinh');
    say(/Ca C1: đạt 178 \/ chỉ tiêu/.test(flat(await id('sf-target-TCAT').innerText())), 'tình hình xưởng: ca C1 đạt 178 so với chỉ tiêu');
    await id('sf-grp-mon').click(); await id('sf-tab-down').click(); await p.waitForTimeout(1500);
    let bd = await body(); say(/Máy/.test(bd) && /BT/.test(bd) || /Ghi bởi/.test(bd), 'dừng máy: cột Ghi bởi (máy / trạm), số lệnh bảo trì'); await shot('dung-may');
    await id('sf-grp-conn').click(); await id('sf-tab-machines').click(); await p.waitForTimeout(2000);
    let b = await body();
    say(/GW1/.test(b) && /Máy tính chuyền 1/.test(b) && /Modbus TCP/.test(b) && /MQTT/.test(b) && /127\.0\.0\.1:15020/.test(b), 'kết nối máy: bộ thu, hai máy Modbus và MQTT');
    say(/Đang chạy/.test(b) && /dừng > 3 giây/.test(b), 'trạng thái máy, ngưỡng tự ghi dừng');
    await p.locator('.dg-row, tbody tr', { hasText: 'Máy tính chuyền 1' }).first().click(); await p.waitForTimeout(800);
    say(/Chứng thư của bộ thu: .*dấu vân tay/.test(flat(await id('sf-gw-certs').innerText())), 'bộ thu: chứng thư của bộ thu (dấu vân tay) để máy OPC UA tin cậy'); await shot('chung-thu');
    say(/OPC UA/.test(await body()) && (await id('sf-ml-keep').inputValue()) === '30', 'máy OPC UA trong danh sách; giữ số liệu máy 30 ngày');
    await p.locator('.dg-row, tbody tr', { hasText: '127.0.0.1:15020' }).first().click(); await p.waitForTimeout(1500);
    say(/180/.test(flat(await id('sf-ml-hours').innerText())), 'số đếm theo giờ hôm nay của máy cắt'); await shot('ket-noi-may');
    await id('sf-ml-new').click(); await p.waitForTimeout(800); await id('sf-ml-save').click(); await p.waitForTimeout(600);
    say((await id('sf-ml-err').innerText()).length > 0, 'gắn máy chưa nhập trạm, địa chỉ: báo lỗi'); await shot('gan-may-modbus');
    await id('sf-ml-protocol').selectOption('mqtt'); await p.waitForTimeout(300);
    say(await id('sf-ml-ctopic').count() === 1 && /Biến môi trường chứa mật khẩu/.test(flat(await dlg().innerText())), 'MQTT: ô chủ đề, tên biến môi trường chứa mật khẩu (không có ô mật khẩu)'); await shot('gan-may-mqtt');
    await dlg().getByRole('button', { name: 'Huỷ', exact: true }).last().click();
    await id('sf-gw-new').click(); await id('sf-gw-code').fill('GW9'); await id('sf-gw-name').fill('Bộ thu thử'); await id('sf-gw-save').click(); await p.waitForTimeout(1200);
    say((await id('sf-gw-token').inputValue()).length >= 30 && /Gateway__Token/.test(flat(await dlg().innerText())), 'thêm bộ thu: hiện mã một lần, hướng dẫn đặt biến môi trường'); await shot('ma-bo-thu');
    await dlg().getByRole('button', { name: 'Đã ghi lại' }).click(); await p.waitForTimeout(500);
    await p.locator('.dg-row, tbody tr', { hasText: 'GW9' }).first().click(); p.once('dialog', () => {}); await p.getByRole('button', { name: 'Xoá', exact: true }).first().click(); await p.waitForTimeout(400);
    await dlg().locator('.btn-danger, .btn-primary').last().click(); await p.waitForTimeout(1000); say(!/GW9/.test(await body()), 'xoá bộ thu chưa gắn máy');

    // ---------------- Trạm, TV
    const t = await (await browser.newContext({ viewport: { width: 1280, height: 800 } })).newPage(); watch(t);
    const tid = (x) => t.locator(`[data-testid="${x}"]`);
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2000);
    say(/Máy: đang chạy/.test(await tid('xg-machine').innerText()), 'trạm: máy đang chạy');
    await t.locator('.xg-job').first().click(); await t.waitForTimeout(2500);
    await tid('xg-finish').click(); await t.waitForTimeout(500);
    say(/Máy đếm được/.test(await tid('xg-counted').innerText()), 'kết thúc: hiện số máy đếm, số đạt điền sẵn');
    if (dir) await t.screenshot({ path: `${dir}/344-tram-ket-thuc.png` });
    const v = await (await browser.newContext()).newPage(); watch(v);
    await v.setViewportSize({ width: 1920, height: 1080 });
    await v.goto(E + '/#/xuong?t=' + encodeURIComponent(tvTok)); await v.reload(); await v.waitForTimeout(2500);
    say(/Máy: đang chạy · đếm hôm nay 180/.test(flat(await v.locator('[data-testid="xg-board"]').innerText())), 'TV: trạng thái máy, số đếm hôm nay');
    say(/Ca C1: đạt 178 \/ chỉ tiêu/.test(flat(await v.locator('[data-testid="xg-target-TCAT"]').innerText())), 'TV: chỉ tiêu và thực tế theo ca');
    if (dir) await v.screenshot({ path: `${dir}/344-tv.png` });
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
