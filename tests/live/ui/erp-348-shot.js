// Đo kiểm tại trạm (285): cột Đo tại trạm của quy trình công nghệ, màn trạm (dải đo kiểm, hộp đo, chặn kết thúc khi chưa đo), thẻ Đo tại trạm ở Điều hành xưởng,
// điểm đo tại trạm trên Biểu đồ kiểm soát mở phiếu đo.
// Chạy trong lúc `python tests/live/t338.py run ui` còn đợi Enter (đơn vị T338). Tham số: "<company_id>|<mã trạm>|<số phiếu đo bất thường>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, tok, sigNo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const watch = (p) => { p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); }); };
  try {
    // ---------------- Trạm trên máy tính bảng
    const t = await (await browser.newContext({ viewport: { width: 1280, height: 800 } })).newPage(); watch(t);
    const tid = (x) => t.locator(`[data-testid="${x}"]`);
    const tshot = (n) => dir && t.screenshot({ path: `${dir}/348-tram-${n}.png` });
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2500);
    const strip = flat(await tid('xg-sampling').innerText());
    say(/Đo kiểm \(KCD\)/.test(strip) && /Sản phẩm đầu: đạt/.test(strip) && /Đo khi kết thúc: chưa đo/.test(strip) && /Đo định kỳ lúc/.test(strip), 'dải đo kiểm: SP đầu đạt, hạn đo định kỳ, chưa đo khi kết thúc (' + strip + ')');
    await tshot('dai-do');
    await tid('xg-finish').click(); await t.waitForTimeout(800);
    say(/phải đo khi kết thúc/.test(flat(await tid('xg-msg').innerText())) && await tid('xg-sample-kind').count() === 1, 'bấm Kết thúc khi chưa đo: báo và mở hộp đo');
    say(/Khi kết thúc/.test(await tid('xg-sample-kind').locator('.xg-primary').innerText()), 'hộp đo chọn sẵn Khi kết thúc');
    say(await tid('xg-sample-ok').isDisabled(), 'chưa nhập đủ: chưa ghi được');
    await tid('xg-val-1-0').fill('500,1'); await tid('xg-val-1-1').fill('502'); await tid('xg-val-1-2').fill('499,9');
    say(await t.locator('[data-testid="xg-val-1-1"].xg-out').count() === 1, 'giá trị 502 ngoài yêu cầu: ô đỏ');
    await tid('xg-ok-2').click();
    await tshot('hop-do');
    await tid('xg-sample-ok').click(); await t.waitForTimeout(1500);
    say(/KHÔNG ĐẠT \(Chiều dài\)/.test(flat(await tid('xg-msg').innerText())), 'trạm báo phiếu đo không đạt');
    await t.waitForTimeout(1500);
    say(/Đo khi kết thúc: đã đo/.test(flat(await tid('xg-sampling').innerText())), 'đã đo khi kết thúc');
    await tid('xg-finish').click(); await t.waitForTimeout(800);
    say(await tid('xg-finish-ok').count() === 1, 'đo đủ: mở hộp kết thúc, báo số');
    await tshot('ket-thuc');
    await t.locator('.xg-box .xg-btn', { hasText: 'Đóng' }).first().click(); await t.waitForTimeout(300);

    // ---------------- Văn phòng
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage(); watch(p);
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const shot = (n) => dir && p.screenshot({ path: `${dir}/348-${n}.png`, fullPage: true });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await p.getByRole('button', { name: 'Quy trình công nghệ' }).first().click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: 'GHE' }).first().dblclick(); await p.waitForTimeout(1500);
    say(/KCD · SP đầu · 30' · cuối/.test(flat(await id('rt-smp-10').innerText())), 'quy trình: cột Đo tại trạm "KCD · SP đầu · 30\' · cuối"');
    await id('rt-smp-10').click(); await p.waitForTimeout(600);
    say(await id('rt-smp-first').isChecked() && await id('rt-smp-min').inputValue() === '30' && await id('rt-smp-finish').isChecked(), 'hộp đo tại trạm: sản phẩm đầu, 30 phút, khi kết thúc');
    await shot('quy-trinh');
    await p.keyboard.press('Escape'); await p.waitForTimeout(300); await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    await p.goto(E + '/#/costing/shopfloor'); await p.waitForTimeout(2000);
    await id('sf-grp-mon').click(); await id('sf-tab-samples').click(); await p.waitForTimeout(1500);
    const rows = p.locator('[data-testid="ss-list"] .dg-row, [data-testid="ss-list"] tbody tr');
    say(await rows.count() === 9, 'thẻ Đo tại trạm: 9 phiếu đo hôm nay (' + await rows.count() + ')');
    await id('ss-failed').check(); await p.waitForTimeout(1000);
    say(await rows.count() === 3, 'chỉ phiếu không đạt: 3');
    await rows.first().dblclick(); await p.waitForTimeout(1200);
    const dt = flat(await id('ss-detail').innerText());
    say(/Khi kết thúc/.test(dt) && /502/.test(dt) && /trung bình/.test(dt) && /Công nhân Một/.test(dt), 'chi tiết phiếu đo: lúc đo, từng giá trị, trung bình, người đo');
    await shot('phieu-do');
    await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    await p.goto(E + '/#/inventory/spc'); await p.waitForTimeout(2000);
    await p.locator('#spc-plan').click(); await p.keyboard.type('KCD'); await p.waitForTimeout(500);
    await p.locator('.combo-opt', { hasText: 'KCD' }).first().click(); await p.waitForTimeout(2500);
    await id('spc-source').selectOption('station'); await p.waitForTimeout(1500);
    const sig = flat(await id('spc-signal-list').innerText());
    say(/Đã xử lý|Không có/.test(sig) || sig.includes(sigNo), 'bảng điểm bất thường có phiếu đo tại trạm');
    await p.locator('[data-testid="spc-chart-loc"] rect').first().click(); await p.waitForTimeout(1500);
    say(await id('ss-detail').count() === 1, 'bấm điểm đo tại trạm: mở phiếu đo ngay trên màn biểu đồ');
    await shot('spc');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
