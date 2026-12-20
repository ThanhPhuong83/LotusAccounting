// Điều hành xưởng đợt 1 (274): màn hình tại trạm /#/xuong (đăng nhập PIN, bắt đầu, tạm dừng, dừng máy, kết thúc, gọi hỗ trợ khi mất mạng), màn hình tổng xưởng,
// màn Điều hành xưởng, OEE, nút in phiếu công đoạn, ô bật ở Phân hệ sử dụng.
// Chạy trong lúc `python tests/live/t332.py run ui` còn đợi Enter (đơn vị T332). Tham số: "<company_id>|<mã trạm may>|<mã màn hình TV>" <thư mục ảnh>.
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
    // ---------------- Trạm may trên máy tính bảng
    const tctx = await browser.newContext({ viewport: { width: 1280, height: 800 } });
    const t = await tctx.newPage(); watch(t);
    const tid = (x) => t.locator(`[data-testid="${x}"]`);
    const tbody = async () => flat(await t.locator('body').innerText());
    const tshot = (n) => dir && t.screenshot({ path: `${dir}/342-tram-${n}.png` });
    await t.goto(E + '/#/xuong'); await t.waitForTimeout(1200);
    say(await tid('xg-token').count() === 1, 'chưa gắn: hỏi mã trạm'); await tshot('gan');
    await tid('xg-token').fill('sai-ma'); await tid('xg-token-save').click(); await t.waitForTimeout(800); say(/Mã trạm không đúng/.test(await tbody()), 'mã sai: báo không đúng');
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2000);
    say(/Trạm TMAY/.test(await tbody()) && /Công nhân Hai/.test(await tid('xg-workers').innerText()) && !t.url().includes('t='), 'gắn bằng đường dẫn: tên trạm, người đang có mặt, bỏ mã khỏi địa chỉ');
    say(await tid('xg-job-20').count() === 1 && /sẵn sàng 45/.test(await tid('xg-job-20').innerText()), 'việc của trạm: công đoạn may, sẵn sàng 45'); await tshot('viec');

    await tid('xg-login').click(); await tid('xg-code').fill('NV1');
    for (const k of ['9', '9', '9', '9']) await t.locator('.xg-key', { hasText: new RegExp(`^${k}$`) }).click();
    await tid('xg-login-ok').click(); await t.waitForTimeout(800); say(/không đúng/.test(await tid('xg-login-err').innerText()), 'PIN sai: báo lỗi'); await tshot('pin-sai');
    for (const k of ['1', '2', '3', '4']) await t.locator('.xg-key', { hasText: new RegExp(`^${k}$`) }).click();
    await tid('xg-login-ok').click(); await t.waitForTimeout(1500); say(/Công nhân Một/.test(await tid('xg-workers').innerText()), 'PIN đúng: thêm người vào trạm');

    await tid('xg-job-20').click(); await t.waitForTimeout(1500); say(await tid('xg-run').count() === 1 && /Công đoạn 20: May/.test(await tid('xg-run').innerText()), 'bấm việc: bắt đầu tính giờ'); await tshot('dang-lam');
    await tid('xg-pause').click(); await t.waitForTimeout(1200); say(await tid('xg-resume').count() === 1, 'tạm dừng'); await tid('xg-resume').click(); await t.waitForTimeout(1200);
    await tid('xg-stop').click(); await t.locator('[data-testid="xg-pick"] button', { hasText: 'Chưa rõ, chọn sau' }).click(); await t.waitForTimeout(1500);
    say(await tid('xg-down').count() === 1 && /Chọn lý do/.test(await tid('xg-down').innerText()), 'dừng máy chưa rõ lý do: khung đỏ'); await tshot('dung-may');
    say(await tid('xg-up').isDisabled(), 'chưa chọn lý do: chưa chạy lại được');
    await tid('xg-down').locator('button', { hasText: 'Chờ vật tư' }).click(); await tid('xg-up').click(); await t.waitForTimeout(1500);
    say(await tid('xg-down').count() === 0 && await tid('xg-resume').count() === 1, 'chạy lại: việc đang tạm dừng chờ tiếp tục'); await tid('xg-resume').click(); await t.waitForTimeout(1200);

    await tid('xg-finish').click(); await t.waitForTimeout(400);
    const good = tid('xg-good').locator('input'); await good.fill(''); await good.pressSequentially('1,5'); say(await good.inputValue() === '1,5', 'gõ số lẻ 1,5 không thành 15');
    await tid('xg-good').locator('input').fill('5'); await tid('xg-scrap').locator('button', { hasText: '+' }).click(); await t.waitForTimeout(300); await tshot('ket-thuc');
    await tid('xg-finish-ok').click(); await t.waitForTimeout(2500);
    say(await tid('xg-jobs').count() === 1 && /sẵn sàng 39/.test(await tid('xg-job-20').innerText()), 'kết thúc báo 5 đạt, 1 hỏng: còn sẵn sàng 39');

    await tctx.setOffline(true); await t.waitForTimeout(300);
    await tid('xg-andon').click(); await t.locator('[data-testid="xg-pick"] button', { hasText: 'Tổ trưởng' }).click(); await t.waitForTimeout(1500);
    say(/Mất mạng/.test(await tid('xg-online').innerText()) && /chờ gửi 1/.test(await tbody()) && /Gọi hỗ trợ \(2\)/.test(await tid('xg-andon').innerText()), "mất mạng: vẫn gọi được (thêm vào lời gọi bảo trì đang chờ), hiện số chờ gửi"); await tshot('mat-mang');
    await tctx.setOffline(false); await t.waitForTimeout(17000);
    say(/Đã kết nối/.test(await tid('xg-online').innerText()) && !/chờ gửi/.test(await tbody()), 'có mạng lại: tự gửi bù');
    await t.setViewportSize({ width: 800, height: 1280 }); await t.waitForTimeout(500); await tshot('doc');
    say(await t.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'máy tính bảng dựng đứng không tràn ngang');

    // ---------------- Màn hình tổng xưởng
    const bctx = await browser.newContext({ viewport: { width: 1920, height: 1080 } });
    const b = await bctx.newPage(); watch(b);
    await b.goto(E + '/#/xuong?t=' + encodeURIComponent(tvTok)); await b.reload(); await b.waitForTimeout(2500);
    const board = flat(await b.locator('[data-testid="xg-board"]').innerText());
    say(/TCAT/.test(board) && /TMAY/.test(board) && /Đạt hôm nay: 95/.test(board), 'TV: mọi trạm, sản lượng đạt trong ngày');
    say(/TMAY: Tổ trưởng/.test(flat(await b.locator('[data-testid="xg-board-andon"]').innerText())), 'TV: lời gọi tổ trưởng đang chờ');
    if (dir) await b.screenshot({ path: `${dir}/342-tv.png` });

    // ---------------- Văn phòng
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage(); watch(p);
    const shot = (n) => dir && p.screenshot({ path: `${dir}/342-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const dlg = () => p.locator('.dlg').last();
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await go('costing/shopfloor');
    const fl = flat(await id('sf-floor').innerText());
    say(/TMAY/.test(fl) && /Công nhân Hai, Công nhân Một/.test(fl) && /gọi hỗ trợ 2/.test(fl), 'tình hình xưởng: người có mặt, lời gọi ở trạm may'); await shot('tinh-hinh');
    await id('sf-grp-mon').click(); await id('sf-tab-andon').click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: 'Tổ trưởng' }).first().click(); await id('sf-andon-accept').click(); await p.waitForTimeout(1200);
    await p.locator('.dg-row, tbody tr', { hasText: 'Tổ trưởng' }).first().click(); await id('sf-andon-done').click(); await p.waitForTimeout(1200);
    say(!/Tổ trưởng/.test(await body()), 'nhận rồi xử lý xong lời gọi'); await shot('goi-ho-tro');
    await id('sf-grp-mon').click(); await id('sf-tab-down').click(); await p.waitForTimeout(1500);
    say(/Chờ vật tư/.test(await body()) && /Hỏng máy/.test(await body()), 'dừng máy hôm nay: lý do chờ vật tư, hỏng máy');
    await p.locator('.dg-row, tbody tr', { hasText: 'Hỏng máy' }).first().click(); await id('sf-down-edit').click(); await p.waitForTimeout(500);
    await id('sf-down-note').fill(''); await id('sf-down-save').click(); await p.waitForTimeout(500); say(/Ghi lý do sửa/.test(flat(await dlg().innerText())), 'sửa lý do dừng: bắt buộc ghi lý do sửa');
    await id('sf-down-note').fill('Thợ xác nhận hỏng dao'); await id('sf-down-save').click(); await p.waitForTimeout(1200); say(/Thợ xác nhận hỏng dao/.test(await body()), 'lưu sửa lý do'); await shot('dung-may');
    await id('sf-grp-cat').click(); await id('sf-tab-stations').click(); await p.waitForTimeout(1500); await p.locator('.dg-row, tbody tr', { hasText: 'Trạm TCAT' }).first().click();
    await id('sf-st-token').click(); await p.waitForTimeout(400); await dlg().locator('.btn-primary').last().click(); await p.waitForTimeout(1200);
    say((await id('sf-token').inputValue()).length >= 30, 'cấp lại mã trạm: hiện mã một lần'); await shot('ma-tram'); await dlg().locator('.btn-primary').last().click(); await p.waitForTimeout(400);
    await id('sf-st-new').click(); await p.waitForTimeout(400); await id('sf-st-code').fill('T2'); await id('sf-st-name').fill('Trạm thử'); await id('sf-st-save').click(); await p.waitForTimeout(800);
    say(/trung tâm/.test(await id('sf-st-err').innerText()), 'trạm tại máy chưa chọn trung tâm: báo lỗi'); await dlg().locator('.btn', { hasText: 'Huỷ' }).click();
    await id('sf-grp-cat').click(); await id('sf-tab-workers').click(); await p.waitForTimeout(1500); say(/NV1/.test(await body()) && /TMAY/.test(await body()), 'công nhân: đang ở trạm nào'); await shot('cong-nhan');
    await id('sf-wk-new').click(); await id('sf-wk-code').fill('NV9'); await id('sf-wk-name').fill('Thử'); await id('sf-wk-pin').fill('12'); await id('sf-wk-save').click(); await p.waitForTimeout(800);
    say(/4 đến 6/.test(await id('sf-wk-err').innerText()), 'PIN 2 số: báo lỗi'); await dlg().locator('.btn', { hasText: 'Huỷ' }).click();
    await id('sf-grp-cat').click(); await id('sf-tab-reasons').click(); await p.waitForTimeout(1200); say(/Đổi khuôn/.test(await body()), 'lý do dừng');
    await id('sf-grp-cat').click(); await id('sf-tab-shifts').click(); await p.waitForTimeout(1200); say(await id('sf-shifts').locator('tbody tr').count() === 2, 'ca làm việc: hai ca'); await shot('ca');

    await go('costing/oee');
    say(await id('oee-kpis').count() === 1 && /MAY/.test(await id('oee-noshift').innerText()) && /Chờ vật tư/.test(await id('oee-pareto').innerText()), 'OEE: chỉ số, trung tâm chưa có ca, dừng máy theo lý do');
    say(/Tổ trưởng/.test(await id('oee-andon').innerText()), 'OEE: thống kê gọi hỗ trợ'); await shot('oee');
    await id('oee-by').selectOption('shift'); await p.waitForTimeout(2000); say(/Ca C1/.test(await body()), 'OEE gộp theo ca');

    await go('costing/production-orders'); say(await id('po-tickets').count() === 1, 'lệnh sản xuất: nút In phiếu công đoạn');
    await go('sys/modules'); say(await id('mod-shopfloor').isChecked(), 'phân hệ sử dụng: ô Điều hành xưởng đang bật'); await id('mod-shopfloor').scrollIntoViewIfNeeded(); await shot('phan-he');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('costing/shopfloor'); await shot('hep'); say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
