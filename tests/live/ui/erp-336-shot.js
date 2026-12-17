// Xếp lịch theo giờ máy còn trống (269): bảng lịch, kéo thả công đoạn, hộp xếp lịch (xem trước, giữ nguyên lệnh, trung tâm làm thay, lưu), quy trình khai làm thay, mức ưu tiên, thứ tự xếp.
// Chạy trong lúc `python tests/live/t326.py run ui` còn đợi Enter (đơn vị T326). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const D = (n) => { const d = new Date(); d.setDate(d.getDate() + n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/336-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    const tab = async (t) => { await id('op-tabs').getByRole('button', { name: t }).click(); await p.waitForTimeout(1200); };
    const cell = async (wc, n) => flat(await id(`sb-${wc}-${D(n)}`).innerText());
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await go('costing/operations'); await tab('Bảng lịch');
    say(/16\/8 giờ · quá tải/.test(await cell('CNC', 2)), 'bảng lịch: CNC ngày thứ 2 quá tải 16/8 giờ'); await shot('bang-lich');

    // Xếp lịch: xem trước, gợi ý, giữ nguyên
    await id('sb-plan').click(); await p.waitForTimeout(1500);
    say(/1 lệnh trễ/.test(await id('sp-sum').innerText()) && /1 ngày/.test(await id('sp-TUA').innerText()) && /vật tư chưa về/.test(await id('sp-TUA').innerText()), 'xem trước: tủ A trễ 1 ngày, vật tư chưa về');
    say(/CNC/.test(await id('sp-centers').innerText()) && /CNC2.*kịp hạn/.test(flat(await id('sp-offer-TUA').innerText())), 'nêu trung tâm thiếu giờ và gợi ý CNC2'); await shot('xem-truoc');
    await id('sp-TUA').getByRole('button', { name: /^LSX/ }).click(); await p.waitForTimeout(300); say(/THEP thiếu 16.*DM01.*về/.test(flat(await dlg().innerText())), 'mở lệnh: từng công đoạn, thép theo đơn mua nào, ngày về'); await shot('chi-tiet-lenh');
    await id('sp-TUB').locator('input').uncheck(); await p.waitForTimeout(1200); say(/Giữ nguyên/.test(await id('sp-TUB').innerText()), 'bỏ chọn B: giữ nguyên'); await id('sp-TUB').locator('input').check(); await p.waitForTimeout(1200);
    await id('sp-mode').getByRole('button', { name: 'Sớm nhất có thể' }).click(); await p.waitForTimeout(1200); await shot('som-nhat'); await id('sp-mode').getByRole('button', { name: 'Sát ngày phải xong' }).click(); await p.waitForTimeout(1200);
    await id('sp-offer-TUA').locator('input').click(); await p.waitForTimeout(1500); say(/0 lệnh trễ/.test(await id('sp-sum').innerText()) && /đã chuyển từ CNC sang CNC2/.test(await id('sp-offers').innerText()), 'chọn gợi ý: không còn lệnh trễ'); await shot('chon-goi-y');
    await id('sp-save').click(); await p.waitForTimeout(2000);
    say(await id('sp-save').count() === 0 && /8\/8 giờ/.test(await cell('CNC', 2)) && !/quá tải/.test(await id('sb-table').innerText()), 'lưu: bảng lịch không còn ô quá tải'); await shot('da-luu');

    // Kéo thả: A từ CNC2 về CNC ngày 6, rồi thả sang trung tâm không khai
    const op = () => id('sb-table').locator('[data-testid^="sb-op-"][data-testid$="-10"]', { hasText: 'TUA' }).first();
    await op().dragTo(id(`sb-CNC-${D(6)}`)); await p.waitForTimeout(1800);
    say(/TUA/.test(await cell('CNC', 6)) && /TUA/.test(await cell('CNC', 7)), 'kéo Tiện của A về CNC ngày 6: nằm hai ngày'); await shot('keo-tha');
    await op().dragTo(id(`sb-SON-${D(6)}`)); await p.waitForTimeout(900); say(/chưa khai làm thay/.test(await p.locator('body').innerText()) && /TUA/.test(await cell('CNC', 6)), 'thả sang Sơn: báo chưa khai làm thay, không đổi');
    await op().click(); await p.waitForTimeout(500); say(/Vật tư chưa về|còn 16 giờ/.test(await dlg().innerText()) && await dlg().getByRole('button', { name: 'Lịch tự động' }).count() === 1, 'bấm công đoạn: hộp chi tiết, trả về lịch tự động'); await shot('cong-doan');
    await id('sb-move').click(); await p.waitForTimeout(1500); say(await p.locator('.dlg').count() === 0, 'dời bằng ô nhập ngày');

    // Quy trình, tuỳ chọn, mức ưu tiên
    await tab('Quy trình công nghệ'); await p.getByText('TUA', { exact: true }).first().dblclick(); await p.waitForTimeout(1200);
    say(await id('rt-altrow-10').count() === 1, 'quy trình hiện trung tâm làm thay'); await id('rt-alt-20').click(); say(await id('rt-altrow-20').count() === 1, 'thêm dòng làm thay'); await shot('quy-trinh');
    await id('rt-altrow-20').getByTitle('Bỏ trung tâm làm thay').click(); await id('rt-save').click(); await p.waitForTimeout(1000); say(await p.locator('.dlg').count() === 0, 'lưu quy trình');
    await id('op-settings').click(); await p.waitForTimeout(700); say(/Thứ tự xếp lệnh/.test(await dlg().innerText()), 'tuỳ chọn có thứ tự xếp'); await shot('tuy-chon'); await dlg().getByRole('button', { name: 'Lưu' }).click(); await p.waitForTimeout(600);
    await go('costing/production-orders'); say(/Gấp/.test(await p.locator('body').innerText()), 'danh sách lệnh có cột ưu tiên'); await p.locator('.split-top').getByText(/^LSX/).first().click(); await p.waitForTimeout(600);
    await p.getByRole('button', { name: 'Sửa', exact: true }).first().click(); await p.waitForTimeout(800); await id('po-priority').selectOption('2'); await shot('muc-uu-tien'); await dlg().getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(1500); say(/Cao/.test(await p.locator('.split-top').innerText()), 'đổi mức ưu tiên thành Cao');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('costing/operations'); await tab('Bảng lịch'); await shot('hep'); await id('sb-plan').click(); await p.waitForTimeout(1500); await shot('hep-xep'); { const b = await id('sp-save').boundingBox(); say(b && b.x + b.width <= 1100, 'màn hẹp: nút Lưu lịch nằm trong khung'); }
    say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
