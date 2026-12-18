// Đọc thước đo điện tử ở trạm: hộp đo có Nối thước (cổng nối tiếp qua Web Serial — trang thử giả lập cổng), Cài cổng (tốc độ, bit dữ liệu, chẵn lẻ, bit dừng),
// số thước gửi vào ô đang chọn / ô trống kế tiếp rồi sang ô sau, dòng không có số, đã đủ số; thước kiểu bàn phím: Enter sang ô kế; mở lại hộp đo tự nối lại cổng đã cho phép.
// Chạy trong lúc `python tests/live/t338.py run ui` còn đợi Enter (đơn vị T338). Tham số: "<company_id>|<mã trạm>|<số phiếu>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [, tok] = process.argv[2].split('|'); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 900 } });
    // Cổng nối tiếp giả: requestPort trả một cổng; window.__push(chuỗi) là thước gửi số; __granted = cổng đã cho phép.
    await ctx.addInitScript(() => {
      const port = {
        stream: null,
        get readable() { return this.stream; },
        async open(o) { window.__opened = o; this.stream = new ReadableStream({ start(c) { window.__push = (s) => c.enqueue(new TextEncoder().encode(s)); } }); window.__granted = true; },
        async close() { this.stream = null; window.__closed = (window.__closed || 0) + 1; },
      };
      Object.defineProperty(navigator, 'serial', { value: {
        requestPort: async () => port, getPorts: async () => (window.__granted || sessionStorage.getItem('granted') ? [port] : []), addEventListener() {},
      } });
    });
    const t = await ctx.newPage();
    t.on('pageerror', (e) => errs.push(e.message)); t.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    const tid = (x) => t.locator(`[data-testid="${x}"]`);
    const val = async (k) => tid(`xg-val-1-${k}`).inputValue();
    const active = () => t.evaluate(() => document.activeElement?.getAttribute('data-testid'));
    const push = async (s) => { await t.evaluate((x) => window.__push(x), s); await t.waitForTimeout(300); };
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2500);
    await tid('xg-sample').click(); await t.waitForTimeout(600);
    say(/Nối thước/.test(flat(await tid('xg-gauge').innerText())) && await active() === 'xg-val-1-0', 'hộp đo: dải thước (chưa nối), con trỏ ở ô đo đầu');
    await tid('xg-gauge-cfg').click();
    await tid('xg-gauge-baud').selectOption('2400'); await tid('xg-gauge-bits').selectOption('7'); await tid('xg-gauge-parity').selectOption('even');
    await tid('xg-gauge-on').click(); await t.waitForTimeout(500);
    const o = await t.evaluate(() => window.__opened);
    say(/Thước đã nối/.test(await tid('xg-gauge-state').innerText()) && o.baudRate === 2400 && o.dataBits === 7 && o.parity === 'even' && o.stopBits === 1, 'Nối thước: mở cổng 2400, 7 bit, chẵn, 1 bit dừng');
    await tid('xg-val-1-0').focus();
    await push('01A+00500.012\r');
    say(await val(0) === '500,012' && await active() === 'xg-val-1-1', 'thước gửi "01A+00500.012": ô 1 = 500,012, sang ô 2');
    await push('+500.1 mm\r\n');
    say(await val(1) === '500,1' && await active() === 'xg-val-1-2', 'thước gửi "+500.1 mm": ô 2 = 500,1, sang ô 3');
    await tid('xg-val-1-0').focus(); await push('499.95\r');
    say(await val(2) === '499,95' && await val(0) === '500,012', 'đang chọn ô đã có số: số vào ô trống kế tiếp, không ghi đè');
    await push('ERR\r');
    say(/Không đọc được số/.test(await tid('xg-gauge-msg').innerText()), 'dòng không có số: báo không đọc được');
    await push('500\r');
    say(/Đã đủ số đo/.test(await tid('xg-gauge-msg').innerText()), 'đã đủ số đo: báo, không ghi đè');
    await tid('xg-val-1-1').fill(''); await push('502.3\r');
    say(await val(1) === '502,3' && await t.locator('[data-testid="xg-val-1-1"].xg-out').count() === 1 && await tid('xg-gauge-msg').count() === 0, 'xoá ô 2, đo lại: 502,3 ngoài yêu cầu (ô đỏ)');
    if (dir) await t.screenshot({ path: `${dir}/367-tram-thuoc.png` });
    await tid('xg-gauge-off').click(); await t.waitForTimeout(400);
    say(/Nối thước/.test(await tid('xg-gauge').innerText()) && await t.evaluate(() => window.__closed) === 1, 'Ngắt thước: đóng cổng');

    // Thước kiểu bàn phím: gõ số rồi Enter
    for (const k of [0, 1, 2]) await tid(`xg-val-1-${k}`).fill('');
    await tid('xg-val-1-0').focus(); await t.keyboard.type('500.02'); await t.keyboard.press('Enter');
    await t.keyboard.type('500,01'); await t.keyboard.press('Enter');
    say(await val(0) === '500.02' && await val(1) === '500,01' && await active() === 'xg-val-1-2', 'thước kiểu bàn phím: Enter sang ô kế');
    await t.keyboard.type('499.99'); await t.keyboard.press('Enter');
    await t.locator('.xg-box .xg-btn', { hasText: 'Đóng' }).first().click(); await t.waitForTimeout(400);

    // Mở lại hộp đo: tự nối lại cổng đã cho phép
    await tid('xg-sample').click(); await t.waitForTimeout(800);
    say(/Thước đã nối/.test(await tid('xg-gauge-state').innerText()), 'mở lại hộp đo: tự nối lại cổng đã cho phép');
    await push('500.0\r'); await push('500.01\r'); await push('499.99\r');
    await tid('xg-ok-2').click(); await tid('xg-sample-ok').click(); await t.waitForTimeout(1500);
    say(/Phiếu đo DT\d{4}-\d+: đạt/.test(flat(await tid('xg-msg').innerText())), 'ghi phiếu đo từ số thước: đạt');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
