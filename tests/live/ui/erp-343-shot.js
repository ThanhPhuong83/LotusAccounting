// Điều hành xưởng đợt 2 (275): màn Sản lượng công nhân (lưới, lỗi HRM, lịch sử, điều chỉnh sau chốt, kết nối HRM), thẻ Khuôn, chỉ số máy và Truy xuất tại máy,
// cột mã công đoạn lương và khuôn ở quy trình, trạm: lắp khuôn, bắt đầu, nạp lô vật tư.
// Chạy trong lúc `python tests/live/t333.py run ui` còn đợi Enter (đơn vị T333). Tham số: "<company_id>|<mã trạm>|<id ghế>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, tok] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const watch = (p) => { p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); }); };
  try {
    // ---------------- Văn phòng
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage(); watch(p);
    const shot = (n) => dir && p.screenshot({ path: `${dir}/343-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const dlg = () => p.locator('.dlg').last();
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await go('costing/worker-output');
    const prev = new Date(); prev.setDate(1); prev.setDate(0);
    const pickMonth = async (loc, v) => { const [y, m] = v.split('-'); await loc.locator('select').nth(1).selectOption(String(+y)); await loc.locator('select').nth(0).selectOption(String(+m)); };
    await pickMonth(id('wo-month'), `${prev.getFullYear()}-${String(prev.getMonth() + 1).padStart(2, '0')}`); await p.waitForTimeout(2000);
    let b = await body();
    say(/Công nhân Một/.test(b) && /Công nhân Hai/.test(b) && /CAT-01/.test(b) && /đã chốt/.test(await id('wo-note').innerText()), 'sản lượng tháng trước: hai công nhân, mã công đoạn lương, tháng đã chốt');
    say(/Lỗi: Dòng/.test(b) && /Đã gửi/.test(b), 'cột HRM: dòng đã gửi, dòng HRM báo lỗi'); await shot('san-luong');
    await p.locator('.dg-row, tbody tr', { hasText: 'Công nhân Hai' }).first().click();
    await p.getByRole('button', { name: 'Lịch sử' }).click(); await p.waitForTimeout(1200);
    say((await id('wo-history').locator('tbody tr').count()) >= 4 && /Điều chỉnh sau chốt/.test(flat(await id('wo-history').innerText())), 'lịch sử: sửa, xác nhận, điều chỉnh sau chốt'); await shot('lich-su');
    await dlg().getByRole('button', { name: 'Đóng', exact: true }).last().click();
    say(/Điều chỉnh/.test(await id('wo-edit').innerText()), 'tháng đã chốt: nút Sửa thành Điều chỉnh');
    await id('wo-edit').click(); await p.waitForTimeout(500); await id('wo-save').click(); await p.waitForTimeout(800);
    say(/lý do/i.test(await id('wo-err').innerText()), 'điều chỉnh thiếu lý do: báo lỗi'); await shot('dieu-chinh'); await dlg().getByRole('button', { name: 'Huỷ', exact: true }).last().click();
    await id('wo-tab-hrm').click(); await p.waitForTimeout(1500);
    say((await id('hrm-url').inputValue()) === 'http://localhost:9572' && /hrm-te/.test(await body()) && /thêm 2/.test(await id('hrm-last').innerText()), 'kết nối HRM: địa chỉ, vài ký tự đầu của khoá, lần kéo công nhân gần nhất');
    say((await id('hrm-key').inputValue()) === '', 'ô khoá API để trống, không trả khoá về'); await shot('ket-noi-hrm');

    await go('costing/shopfloor'); await id('sf-grp-cat').click(); await id('sf-tab-tools').click(); await p.waitForTimeout(2000);
    b = await body();
    say(/KHUON1/.test(b) && /Khuôn ghế/.test(b) && /GHE CĐ 10/.test(b), 'thẻ khuôn: khuôn, dùng cho công đoạn'); say(/giờ máy/.test(b) && /lần dập/.test(b) && /1\.003|1,003/.test(b), 'chỉ số tự động: giờ máy 1.003, lần dập'); await shot('khuon');
    await id('sf-mold-new').click(); await p.waitForTimeout(800); await id('sf-mold-save').click(); await p.waitForTimeout(500);
    say(/Chọn tài sản/.test(await id('sf-mold-err').innerText()), 'khai khuôn chưa chọn tài sản: báo lỗi'); await dlg().getByRole('button', { name: 'Huỷ', exact: true }).last().click();
    await id('sf-grp-mon').click(); await id('sf-tab-trace').click(); await p.waitForTimeout(800);
    await id('sf-trace-kind').selectOption('material'); await id('sf-trace-lot').fill('LOT-A'); await id('sf-trace-go').click(); await p.waitForTimeout(1500);
    const tr = flat(await id('sf-trace').innerText());
    say(/TCAT/.test(tr) && /MAY01/.test(tr) && /NV1 Công nhân Một/.test(tr) && /KHUON1/.test(tr) && /VAI lô LOT-A/.test(tr), 'truy xuất lô vải: trạm, máy, người làm, khuôn'); await shot('truy-xuat');
    await id('sf-grp-cat').click(); await id('sf-tab-workers').click(); await p.waitForTimeout(1200); say(await id('sf-wk-import').count() === 1 && (await id('sf-login-mode').inputValue()) === 'pin' && /B-0001/.test(await body()), 'thẻ công nhân: nhập Excel, cách đăng nhập ở trạm, mã thẻ');
    await id('sf-grp-cat').click(); await id('sf-tab-shifts').click(); await p.waitForTimeout(1000); say(await id('sf-sh-breaks-0').count() === 1, 'ca làm việc: ô giờ nghỉ cụ thể');
    await id('sf-grp-cat').click(); await id('sf-tab-tools').click(); await p.waitForTimeout(1000); say(await id('sf-mold-labels').count() === 1, 'khuôn: nút in nhãn QR');

    await go('costing/operations');
    await p.getByRole('button', { name: /Quy trình công nghệ/ }).first().click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: 'GHE' }).first().dblclick(); await p.waitForTimeout(2000);
    say((await id('rt-pay-10').inputValue()) === 'CAT-01' && /KHUON1/.test(await id('rt-tools-10').innerText()), 'quy trình: cột mã công đoạn lương, khuôn'); await shot('quy-trinh');
    await dlg().getByRole('button', { name: 'Huỷ', exact: true }).last().click();

    // ---------------- Trạm
    const t = await (await browser.newContext({ viewport: { width: 1280, height: 800 } })).newPage(); watch(t);
    const tid = (x) => t.locator(`[data-testid="${x}"]`);
    const tshot = (n) => dir && t.screenshot({ path: `${dir}/343-tram-${n}.png` });
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2000);
    say(/chưa lắp/.test(await tid('xg-tools').innerText()), 'trạm: chưa lắp khuôn');
    const job = t.locator('.xg-job').first();
    await job.click(); await t.waitForTimeout(1500);
    say(/cần khuôn KHUON1/.test(flat(await t.locator('body').innerText())) || /cần khuôn/.test(await tid('xg-msg').innerText().catch(() => '')), 'chưa lắp khuôn: bắt đầu bị từ chối, báo cần khuôn');
    await t.waitForTimeout(2500);
    await tid('xg-mount').click(); await tid('xg-scan-input').fill('KH:KHUON1'); await tid('xg-scan-ok').click(); await t.waitForTimeout(1500);
    say(/KHUON1/.test(await tid('xg-tools').innerText()), 'quét mã khuôn: đã lắp'); await tshot('lap-khuon');
    if (await tid('xg-run').count() === 0) { await t.locator('.xg-job').first().click(); await t.waitForTimeout(1800); }
    say(await tid('xg-run').count() === 1, 'lắp khuôn rồi bắt đầu được');
    await tid('xg-load').click(); await tid('xg-scan-input').fill('LOT-B'); await tid('xg-scan-ok').click(); await t.waitForTimeout(1800);
    say(/VAI lô LOT-B \(chưa xuất cho lệnh\)/.test(await tid('xg-loads').innerText()), 'nạp lô vải LOT-B: ghi lô, cảnh báo chưa xuất cho lệnh'); await tshot('nap-vat-tu');
    say(errs.filter((e) => !/400|409/.test(e)).length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
