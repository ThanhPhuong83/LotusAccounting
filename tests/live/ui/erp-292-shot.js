// Chuông thông báo (242). Chạy sau `python tests/live/t283.py run`, trước clean. Tham số: <company_id> [thư mục ảnh].
// Đăng nhập t283kt (người gửi duyệt, có việc CRM) và t283tp (người duyệt). API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const open = async (user) => {
    const pg = await (await browser.newContext({ viewport: { width: 1500, height: 900 } })).newPage();
    pg.on('pageerror', (e) => errs.push(e.message));
    pg.bell = [];
    pg.on('request', (r) => { if (/\/api\/(notifications(\?|$)|periods|assistant\/actions\/pending-count)/.test(r.url())) pg.bell.push({ url: r.url(), bg: !!r.headers()['x-background'] }); });
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', user); await pg.fill('input[type=password]', 'Thu@123456'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/overview/todo'); await pg.reload(); await pg.waitForTimeout(3000);
    return pg;
  };
  try {
    // 1. Người gửi: số chưa đọc, hai nhóm, mở chứng từ bị từ chối.
    const pg = await open('t283kt');
    const bell = pg.getByTestId('notif-bell'); const badge = pg.getByTestId('notif-badge'); const items = pg.getByTestId('notif-item');
    const n = Number(await badge.innerText());
    say(n > 0 && pg.bell.length > 0 && pg.bell.every((x) => x.bg), `số trên chuông ${n}; lượt tự hỏi có tiêu đề nền`);
    pg.bell.length = 0;
    await bell.click(); await pg.waitForTimeout(1500);
    say(pg.bell.some((x) => !x.bg), 'bấm mở chuông tính là thao tác');
    say(await pg.locator('.notif-item.is-unread').count() === n, 'số chưa đọc trong bảng khớp số trên chuông');
    say(await pg.locator('.notif-panel .top-menu-sec').allInnerTexts().then((t) => t.length === 2), 'hai nhóm: của bạn, việc của đơn vị');
    if (dir) await pg.screenshot({ path: dir + '/292-panel.png' });
    const rej = items.filter({ hasText: 'bị từ chối' }).first();
    const no = (await rej.locator('b').innerText()).split(' ')[0];
    await rej.click(); await pg.waitForTimeout(2500);
    say(await pg.getByTestId('notif-panel').count() === 0 && (await pg.content()).includes(no) && !pg.url().includes('overview/todo'), 'bấm mục bị từ chối: đóng bảng, mở chứng từ ' + no);
    if (dir) await pg.screenshot({ path: dir + '/292-doc.png' });
    say(Number(await badge.innerText()) === n - 1, 'mục đã bấm thành đã đọc');

    // 2. Đánh dấu tất cả; tải lại trang vẫn đã đọc, còn chấm nhỏ.
    await pg.goto(E + '/#/overview/todo'); await pg.waitForTimeout(1500);
    await bell.click(); await pg.waitForTimeout(1200);
    await pg.getByLabel('Đánh dấu tất cả đã đọc').click(); await pg.waitForTimeout(800);
    say(await badge.count() === 0 && await pg.locator('.notif-item.is-unread').count() === 0 && await items.count() > 0, 'đánh dấu tất cả: hết chưa đọc, mục vẫn còn');
    await pg.getByLabel('Tải lại thông báo').click(); await pg.waitForTimeout(1500);
    say(await pg.locator('.notif-item.is-unread').count() === 0, 'tải lại bảng: vẫn đã đọc');
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(200);
    say(await pg.getByTestId('notif-panel').count() === 0, 'Esc đóng bảng');
    await pg.reload(); await pg.waitForTimeout(3000);
    say(await badge.count() === 0 && await pg.locator('.notif-badge.is-dot').count() === 1, 'tải lại trang: không còn số, có chấm nhỏ');
    await pg.setViewportSize({ width: 390, height: 800 }); await bell.click(); await pg.waitForTimeout(1200);
    const b = await pg.getByTestId('notif-panel').boundingBox();
    say(b && b.x >= 0 && b.x + b.width <= 390, 'màn hẹp: bảng nằm trong màn hình ' + JSON.stringify(b));
    if (dir) await pg.screenshot({ path: dir + '/292-narrow.png' });

    // 3. Người duyệt: mục chờ duyệt mở màn Phê duyệt.
    const p2 = await open('t283tp');
    await p2.getByTestId('notif-bell').click(); await p2.waitForTimeout(1200);
    if (dir) await p2.screenshot({ path: dir + '/292-approver.png' });
    await p2.getByTestId('notif-item').filter({ hasText: 'chờ bạn duyệt' }).first().click(); await p2.waitForTimeout(1500);
    say(p2.url().includes('overview/approvals'), 'mục chờ duyệt mở màn Phê duyệt');
  } catch (e) { ok = false; console.log('BAD ' + e.message); } finally { await browser.close(); }
  if (errs.length) { ok = false; console.log('BAD lỗi trang: ' + errs.join(' | ')); }
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI'); process.exit(ok ? 0 : 1);
})();
