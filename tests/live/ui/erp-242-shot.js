// Nhóm báo cáo trong menu phân hệ Báo cáo (quản trị, đơn vị 1, chỉ đọc): mục "Nhóm báo cáo" ngay sau Trung tâm báo cáo, mỗi phân hệ có báo cáo một mục;
// bấm mục → Trung tâm báo cáo lọc theo phân hệ (menu tô đúng mục); thẻ nhóm ở trang đầu và ô Phân hệ chuyển sang mục menu tương ứng; tìm nhanh (Ctrl K) thấy nhóm.
const { chromium } = require('playwright');
const E = 'http://localhost:5180';

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.goto(E + '/#/report/center'); await pg.waitForTimeout(2000);

    const side = pg.locator('.side');
    const sideTxt = await side.innerText();
    say(sideTxt.includes('NHÓM BÁO CÁO') || sideTxt.includes('Nhóm báo cáo'), 'menu Báo cáo có mục Nhóm báo cáo');
    const cards = await pg.locator('[data-testid=rc-groups] .rc-group-name').allInnerTexts();
    say(cards.length > 0 && cards.every((c) => sideTxt.includes(c)), `menu có đủ ${cards.length} nhóm như trang đầu: ${cards.join(', ')}`);
    say(sideTxt.indexOf('Trung tâm báo cáo') < sideTxt.indexOf(cards[0]) && sideTxt.indexOf(cards[0]) < sideTxt.indexOf('Phân quyền báo cáo'),
      'thứ tự: Trung tâm báo cáo → Nhóm báo cáo → Quản trị');
    await pg.screenshot({ path: 'erp/242-menu.png' });

    await side.getByText('Bán hàng', { exact: true }).click(); await pg.waitForTimeout(1200);
    const body = await pg.locator('.screen').innerText();
    say(pg.url().endsWith('#/report/group/sales') && body.includes('Sổ chi tiết bán hàng') && !body.includes('Sổ chi tiết mua hàng'),
      'bấm Bán hàng → chỉ báo cáo bán hàng');
    say(await pg.locator('.side .side-link.is-on').first().innerText().then((t) => t.includes('Bán hàng')).catch(() => false),
      'menu tô mục Bán hàng');
    say((await pg.locator('.crumb').innerText()).includes('Bán hàng'), 'thanh đường dẫn: Báo cáo › Bán hàng');
    await pg.screenshot({ path: 'erp/242-sales.png' });

    await pg.selectOption('[data-testid=rc-module]', 'purchase'); await pg.waitForTimeout(1000);
    say(pg.url().endsWith('#/report/group/purchase') && (await pg.locator('.screen').innerText()).includes('Mua hàng › Báo cáo')
      && !(await pg.locator('.screen').innerText()).includes('Bán hàng › Báo cáo'), 'ô Phân hệ → chuyển sang nhóm Mua hàng');

    await pg.goto(E + '/#/report/center'); await pg.waitForTimeout(1200);
    await pg.locator('[data-testid=rc-groups] .rc-group').filter({ hasText: 'Tồn kho' }).click(); await pg.waitForTimeout(1000);
    say(pg.url().endsWith('#/report/group/inventory'), 'thẻ Tồn kho ở trang đầu → mục menu Tồn kho');

    await pg.keyboard.press('Control+k'); await pg.waitForTimeout(400);
    await pg.keyboard.type('nhom bao cao thue'); await pg.waitForTimeout(600);
    say((await pg.locator('.palette').innerText().catch(() => '')).includes('Thuế'), 'tìm nhanh thấy nhóm báo cáo Thuế');
    await pg.keyboard.press('Escape');

    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
