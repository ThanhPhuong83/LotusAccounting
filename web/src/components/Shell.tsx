import { lazy, Suspense, useEffect, useMemo, useRef, useState } from 'react';
import { Bot, Building, Check, ChevronDown, ChevronLeft, ChevronRight, ChevronsDownUp, ChevronsUpDown, Clock, Fingerprint, KeyRound, ListChecks, LogOut, Menu, MonitorSmartphone, Search, ShieldCheck, Star } from 'lucide-react';
import { BACKGROUND, errorText, get, logout, put } from '../lib/api';
import { toast } from './ui';
import { MODULES, REPORT_GROUP_PREFIX, REPORT_GROUP_TITLE, SCOPED_SCREENS, SCREENS, SUBGROUP, moduleOf, type ModuleKey, type ScreenDef } from '../screens/registry';
import { alwaysShown, inSuite, savedSuite, saveSuite, SUITES, suitesFor, type SuiteDef, type SuiteKey } from '../screens/suites';
import { can, getSession, setSession, currentCompany, dataScope, moduleOn, restricted, screenHidden, type DataScopeInfo, type User } from '../lib/session';
import { AppFooter } from './AppFooter';
import { ErrorBoundary } from './ErrorBoundary';
import { invalidate } from '../lib/catalog';
import { CommandPalette } from './CommandPalette';
import { useExportWatcher } from '../lib/exportJobs';
import { ChangePasswordDialog } from './ChangePasswordDialog';
import { PasswordBanner } from './PasswordBanner';
import { MySessionsDialog } from '../screens/system/LoginSessionsScreen';
import { MyMfaDialog } from '../screens/system/MfaScreens';
import { MyPasskeysDialog } from '../screens/system/PasskeyScreens';
import { SKINS, setSkinPref, setThemePref, skinPref, themePref, type ThemePref } from '../lib/theme';
import { ZoomSlider } from './ZoomSlider';
import { screenIcon } from '../lib/screenIcons';
import { ThinScroll } from './ThinScroll';
import { ScreenHelp } from './ScreenHelp';
import { NotificationBell } from './NotificationBell';
import { logReportUse, refreshReports, reportHidden, reportMeta, reportTitle, useReports } from '../lib/reportCenter';
const HelpChatBox = lazy(() => import('./help/HelpChatBox'));

/* ---------- Hay dùng & truy cập gần đây (lưu trên máy) ---------- */
const FAV_KEY = 'erp.fav';
const RECENT_KEY = 'erp.recent';
const favListeners = new Set<() => void>();

export function getFavs(): string[] {
  try {
    return JSON.parse(localStorage.getItem(FAV_KEY) ?? '[]');
  } catch {
    return [];
  }
}
export function toggleFav(key: string) {
  const f = getFavs();
  localStorage.setItem(FAV_KEY, JSON.stringify(f.includes(key) ? f.filter((x) => x !== key) : [...f, key]));
  favListeners.forEach((l) => l());
}
export function useFavs() {
  const [favs, setFavs] = useState(getFavs);
  useEffect(() => {
    const l = () => setFavs(getFavs());
    favListeners.add(l);
    return () => {
      favListeners.delete(l);
    };
  }, []);
  return favs;
}
function getRecent(): string[] {
  try {
    return JSON.parse(localStorage.getItem(RECENT_KEY) ?? '[]');
  } catch {
    return [];
  }
}
function pushRecent(key: string) {
  const r = [key, ...getRecent().filter((x) => x !== key)].slice(0, 8);
  localStorage.setItem(RECENT_KEY, JSON.stringify(r));
}

/* ---------- Nhóm menu trái đang thu gọn (lưu trên máy): "phân hệ|nhóm" và "phân hệ|nhóm|nhóm con" ---------- */
const CLOSED_KEY = 'erp.side.closed';
const REP_OPEN_KEY = 'erp.side.repOpen';
const RECENT_OPEN_KEY = 'erp.side.recent';
function getClosed(): string[] {
  try {
    return JSON.parse(localStorage.getItem(CLOSED_KEY) ?? '[]');
  } catch {
    return [];
  }
}

type SideNode = { kind: 'link'; s: ScreenDef } | { kind: 'sub'; name: string; items: ScreenDef[] };

/** Cây một nhóm: chức năng không có nhóm con nằm thẳng dưới nhóm; nhóm con đặt ở vị trí chức năng đầu tiên của nó. */
function sideTree(list: ScreenDef[], withSubs: boolean): SideNode[] {
  const out: SideNode[] = [];
  const subs = new Map<string, ScreenDef[]>();
  for (const s of list) {
    const sub = withSubs ? SUBGROUP[s.key] : undefined;
    if (!sub) {
      out.push({ kind: 'link', s });
      continue;
    }
    let items = subs.get(sub);
    if (!items) {
      items = [];
      subs.set(sub, items);
      out.push({ kind: 'sub', name: sub, items });
    }
    items.push(s);
  }
  return out;
}

/** Phân hệ của đơn vị vừa đổi (màn Phân hệ sử dụng). */
export const MODULES_CHANGED = 'erp:modules-changed';

export function navigate(key: string) {
  window.location.hash = '#/' + key;
}

export function visibleScreens(): ScreenDef[] {
  // Người bị giới hạn phạm vi dữ liệu (164): chỉ chức năng đã hỗ trợ phạm vi + sơ đồ quy trình.
  // Phân hệ đơn vị đã tắt (262): ẩn mọi màn của phân hệ.
  // Báo cáo (195): ẩn báo cáo bị tắt / không được cấp ở đơn vị này; báo cáo đổi tên hiện tên riêng của đơn vị.
  const r = restricted();
  const list = SCREENS.filter((s) => (!s.perm || can(s.perm)) && (!r || SCOPED_SCREENS.has(s.key) || s.key.endsWith('/flow') || s.key.startsWith(REPORT_GROUP_PREFIX)) && !reportHidden(s.key) && !screenHidden(s.key));
  // Nhóm báo cáo (menu Báo cáo): chỉ hiện phân hệ có ít nhất một báo cáo người dùng xem được.
  const withReports = new Set(list.filter((s) => reportMeta(s.key)?.can_view).map((s) => s.module));
  return list.filter((s) => !s.key.startsWith(REPORT_GROUP_PREFIX) || withReports.has(s.key.slice(REPORT_GROUP_PREFIX.length) as ModuleKey))
    .map((s) => {
      const t = reportTitle(s.key, s.title);
      return t === s.title ? s : { ...s, title: t };
    });
}

export function Shell() {
  const [route, setRoute] = useState(() => window.location.hash.replace(/^#\/?/, ''));
  const [paletteOpen, setPaletteOpen] = useState(false);
  useExportWatcher();   // xuất nền báo cáo (197): tự tải tệp về khi xong
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('erp.side') === '0');
  // Màn hẹp (điện thoại, máy tính bảng dọc ≤ 900 px): menu trái ẩn, mở bằng nút ☰ trên thanh trên, đè lên nội dung; chọn chức năng thì tự đóng.
  const [navOpen, setNavOpen] = useState(false);
  const [companyVer, setCompanyVer] = useState(0);
  const [closed, setClosed] = useState<string[]>(getClosed);
  const [recentOpen, setRecentOpen] = useState(() => localStorage.getItem(RECENT_OPEN_KEY) !== '0');
  // Nhóm báo cáo đang xổ ra ở menu Báo cáo (mặc định thu gọn — tổng cộng hơn trăm báo cáo).
  const [repOpen, setRepOpen] = useState<string[]>(() => { try { return JSON.parse(localStorage.getItem(REP_OPEN_KEY) ?? '[]'); } catch { return []; } });
  const favs = useFavs();
  const [scopeVer, setScopeVer] = useState(0);
  // Quyền có thể đã đổi từ lúc đăng nhập: lấy lại khi mở trang để menu, nút theo quyền hiện hành (máy chủ luôn kiểm quyền hiện hành).
  useEffect(() => {
    get<{ user: User }>('/auth/me').then(({ user }) => {
      const s = getSession();
      if (s && (s.user.is_admin !== user.is_admin || [...s.user.permissions].sort().join() !== [...user.permissions].sort().join()))
        setSession({ ...s, user: { ...s.user, is_admin: user.is_admin, permissions: user.permissions } });
    }, () => undefined);
  }, []);
  // Phạm vi dữ liệu của đơn vị đang làm việc: nạp khi vào / đổi đơn vị (menu chờ có phạm vi rồi mới hiện).
  useEffect(() => {
    const cid = getSession()?.companyId;
    if (!cid) return;
    let live = true;
    const apply = (r: Omit<DataScopeInfo, 'company_id'>) => {
      const s = getSession();
      if (!live || !s || s.companyId !== cid) return;
      setSession({ ...s, scope: { ...r, company_id: cid } });
      setScopeVer((v) => v + 1);
    };
    get<Omit<DataScopeInfo, 'company_id'>>('/data-scope/me').then(apply, (e) => {
      toast(errorText(e), 'error');
      apply({ restricted: false, warehouses: null, stat_codes: null, jobs: null });
    });
    refreshReports();
    return () => { live = false; };
  }, [companyVer]);
  // Bật / tắt phân hệ xong: nạp lại menu, quyền xem báo cáo.
  useEffect(() => {
    const on = () => setCompanyVer((v) => v + 1);
    window.addEventListener(MODULES_CHANGED, on);
    return () => window.removeEventListener(MODULES_CHANGED, on);
  }, []);
  // Mở đường dẫn tới màn của phân hệ đã tắt: nói rõ vì sao lại về màn đầu.
  useEffect(() => {
    if (screenHidden(route)) toast('Chức năng này thuộc phân hệ đang tắt ở đơn vị. Quản trị bật lại ở Hệ thống › Phân hệ sử dụng.', 'error');
  }, [route, scopeVer]);
  const rs = useReports();
  const screens = useMemo(visibleScreens, [scopeVer, companyVer, rs]); // eslint-disable-line react-hooks/exhaustive-deps

  const screen = screens.find((s) => s.key === route) ?? screens[0];
  // Hộp chat hướng dẫn (241) chỉ tìm trong hướng dẫn các màn người dùng mở được.
  const helpScreens = useMemo(() => screens.map((s) => ({ key: s.key, title: s.title, keywords: s.keywords })), [screens]);
  const [module, setModule] = useState<ModuleKey>(screen?.module ?? 'gl');
  // Phân hệ lớn đang chọn (319): menu chỉ còn chức năng của phân hệ. Ô tìm, Hay dùng, liên kết vẫn mở được mọi chức năng.
  const [suitePick, setSuitePick] = useState<SuiteKey | null>(savedSuite);
  const suites = useMemo(() => suitesFor(screens.map((s) => s.key)), [screens]);
  const suite = suites.length > 1 && suites.some((x) => x.key === suitePick) ? suitePick : null;
  const menu = useMemo(() => {
    if (!suite) return screens;
    const list = screens.filter((s) => inSuite(s.key, suite));
    const withReports = new Set(list.filter((s) => reportMeta(s.key)?.can_view).map((s) => REPORT_GROUP_PREFIX + s.module));
    return list.filter((s) => !s.key.startsWith(REPORT_GROUP_PREFIX) || withReports.has(s.key));
  }, [screens, suite]);
  const railModules = MODULES.filter((m) => (suite ? m.key === 'fav' || menu.some((s) => s.module === m.key)
    : !SCREENS.some((s) => s.module === m.key) || SCREENS.some((s) => s.module === m.key && !screenHidden(s.key))));

  useEffect(() => {
    const onHash = () => setRoute(window.location.hash.replace(/^#\/?/, ''));
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  useEffect(() => {
    if (!screen) return;
    pushRecent(screen.key);
    document.title = `${screen.title} · Scarlet Sails ERP`;
    // Mở chức năng ngoài phân hệ lớn đang chọn (từ ô tìm, liên kết) thì cũng giữ menu.
    // Đang ở Hay dùng / Báo cáo mà mở chức năng có trong menu đó (báo cáo con của Nhóm báo cáo) thì giữ nguyên menu.
    setModule((m) => ((m === 'fav' && favs.includes(screen.key)) || (m === 'report' && reportMeta(screen.key)?.can_view) || !menu.includes(screen) ? m : screen.module));
    if (module === 'report' && reportMeta(screen.key)?.can_view) setRepOpen((o) => (o.includes(screen.module) ? o : [...o, screen.module]));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [screen?.key]);
  // Nhật ký mở báo cáo (dùng gần đây ở Trung tâm báo cáo); chờ nạp quyền báo cáo xong.
  useEffect(() => {
    if (screen && rs.loaded) logReportUse(screen.key);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [screen?.key, rs.loaded, rs.companyId]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setPaletteOpen(true);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  useEffect(() => localStorage.setItem('erp.side', collapsed ? '0' : '1'), [collapsed]);
  useEffect(() => setNavOpen(false), [screen?.key]);
  useEffect(() => {
    if (!navOpen) return;
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setNavOpen(false);
    const onResize = () => window.matchMedia('(min-width: 901px)').matches && setNavOpen(false);
    window.addEventListener('keydown', onKey);
    window.addEventListener('resize', onResize);
    return () => { window.removeEventListener('keydown', onKey); window.removeEventListener('resize', onResize); };
  }, [navOpen]);
  useEffect(() => localStorage.setItem(CLOSED_KEY, JSON.stringify(closed)), [closed]);
  useEffect(() => localStorage.setItem(RECENT_OPEN_KEY, recentOpen ? '1' : '0'), [recentOpen]);
  useEffect(() => localStorage.setItem(REP_OPEN_KEY, JSON.stringify(repOpen)), [repOpen]);
  // Mở sẵn nhóm / nhóm con chứa chức năng đang xem (vd mở từ ô tìm hay "Truy cập gần đây").
  useEffect(() => {
    if (!screen) return;
    const g = `${screen.module}|${screen.group}`;
    const sub = SUBGROUP[screen.key];
    setClosed((c) => (c.includes(g) || (sub && c.includes(`${g}|${sub}`)) ? c.filter((k) => k !== g && k !== `${g}|${sub}`) : c));
  }, [screen?.key]); // eslint-disable-line react-hooks/exhaustive-deps

  const sideModule = suite && !railModules.some((m) => m.key === module) ? suiteHome(suite) : module;
  const mod = moduleOf(sideModule);
  const sideScreens = sideModule === 'fav' ? screens.filter((s) => favs.includes(s.key)) : menu.filter((s) => s.module === sideModule);
  const groups = groupBy(sideScreens, (s) => (sideModule === 'fav' ? moduleOf(s.module).title : s.group));
  const recent = getRecent().map((k) => screens.find((s) => s.key === k)).filter((s): s is ScreenDef => !!s).slice(0, 5);
  const groupKeys = groups.map(([g]) => `${sideModule}|${g}`);
  const anyOpen = groupKeys.some((k) => !closed.includes(k));
  const toggleKey = (k: string) => setClosed((c) => (c.includes(k) ? c.filter((x) => x !== k) : [...c, k]));
  const setAllGroups = (close: boolean) =>
    setClosed((c) => (close ? [...new Set([...c, ...groupKeys])] : c.filter((k) => !groupKeys.includes(k))));

  /** Mục menu mở sẵn của phân hệ lớn; không có thì mục đầu tiên còn chức năng (bỏ Tổng quan, Báo cáo). */
  function suiteHome(k: SuiteKey): ModuleKey {
    const own = screens.filter((s) => inSuite(s.key, k) && !alwaysShown(s.key));
    const home = SUITES.find((x) => x.key === k)!.home as ModuleKey;
    return own.some((s) => s.module === home) ? home : own[0]?.module ?? 'overview';
  }
  /** Đổi phân hệ lớn chỉ đổi menu, không rời màn đang mở (khỏi mất chứng từ đang nhập dở). */
  function pickSuite(k: SuiteKey | null) {
    setSuitePick(k);
    saveSuite(k);
    setCollapsed(false);
    setModule(k && !(screen && inSuite(screen.key, k) && !alwaysShown(screen.key)) ? suiteHome(k) : screen?.module ?? 'gl');
  }

  function pickModule(m: ModuleKey) {
    setModule(m);
    setCollapsed(false);
    const first = m === 'overview' || m === 'report' ? screens.find((s) => s.module === m) : undefined;
    if (first) navigate(first.key);
  }

  if (getSession()?.companyId && !dataScope()) return <div className="empty">Đang tải…</div>;
  if (!screen) return <div className="empty">Tài khoản chưa được cấp quyền xem chức năng nào. Liên hệ quản trị.</div>;

  return (
    <div className={'app' + (navOpen ? ' nav-open' : '')}>
      <TopBar route={screen.key} canOpen={(k) => screens.some((s) => s.key === k)} onSearch={() => setPaletteOpen(true)} onCompanyChanged={() => setCompanyVer((v) => v + 1)}
        suites={suites} suite={suite} onSuite={pickSuite} navOpen={navOpen} onNav={() => setNavOpen((o) => !o)} />
      <div className="main">
        {navOpen && <div className="nav-backdrop" onClick={() => setNavOpen(false)} aria-hidden="true" />}
        <nav className="rail" aria-label="Phân hệ">
          <ThinScroll className="rail-scroll" viewClassName="rail-view" label="Kéo để cuộn danh sách phân hệ" mark="S" knob={18}>
            {railModules.map((m) => (
              <button
                key={m.key}
                className={'rail-btn' + (m.key === sideModule ? ' is-on' : '') + (m.soon ? ' is-soon' : '')}
                onClick={() => pickModule(m.key)}
                title={m.soon ? `${m.title} — ${m.soon}` : m.title}
              >
                {m.icon}
                <span>{m.title}</span>
              </button>
            ))}
          </ThinScroll>
        </nav>

        {(!collapsed || navOpen) && (
          <aside className="side" id="side-menu" onClick={(e) => (e.target as HTMLElement).closest('a[href^="#/"]') && setNavOpen(false)}>
            {suites.length > 1 && (
              <div className="nav-suites" role="group" aria-label="Chọn phân hệ để lọc menu">
                <button className={suite ? '' : 'is-on'} aria-pressed={!suite} onClick={() => pickSuite(null)}>Tất cả</button>
                {suites.map((x) => (
                  <button key={x.key} className={suite === x.key ? 'is-on' : ''} aria-pressed={suite === x.key} onClick={() => pickSuite(x.key)}>{x.title}</button>
                ))}
              </div>
            )}
            <div className="side-head">
              <span className="grow">{mod.title}</span>
              {!mod.soon && groups.length > 1 && (
                <button className="icon-btn" onClick={() => setAllGroups(anyOpen)} title={anyOpen ? 'Thu gọn các nhóm' : 'Mở tất cả các nhóm'}
                  aria-label={anyOpen ? 'Thu gọn các nhóm' : 'Mở tất cả các nhóm'}>
                  {anyOpen ? <ChevronsDownUp size={15} /> : <ChevronsUpDown size={15} />}
                </button>
              )}
              <button className="icon-btn" onClick={() => (navOpen ? setNavOpen(false) : setCollapsed(true))} title={navOpen ? 'Đóng menu' : 'Thu gọn'} aria-label={navOpen ? 'Đóng menu' : 'Thu gọn menu'}>
                <ChevronLeft size={16} />
              </button>
            </div>
            {mod.soon ? (
              <div className="side-soon">
                <b>Đang phát triển</b>
                <p>{mod.soon}.</p>
                <p className="muted">Lõi kế toán (Tổng hợp, Tiền, Phải thu, Phải trả) đã dùng được.</p>
              </div>
            ) : (
              <ThinScroll className="side-scroll" viewClassName="side-body" label="Kéo để cuộn menu" mark="S">
                {sideModule !== 'fav' && recent.length > 0 && (
                  <div className={'side-recent' + (recentOpen ? '' : ' is-closed')}>
                    <button className="side-group-title side-recent-toggle" onClick={() => setRecentOpen((o) => !o)} aria-expanded={recentOpen}
                      title={recentOpen ? 'Thu gọn' : 'Mở ra'}>
                      <Clock size={12} />
                      <span className="grow">Truy cập gần đây</span>
                      {!recentOpen && <span className="side-count">{recent.length}</span>}
                      <ChevronDown size={14} className="side-chev-down" />
                    </button>
                    {recentOpen && recent.map((s) => (
                      <SideLink key={'r' + s.key} s={s} active={false} fav={favs.includes(s.key)} sub={moduleOf(s.module).title} />
                    ))}
                  </div>
                )}
                {sideModule === 'fav' && sideScreens.length === 0 && (
                  <p className="side-hint">Bấm ngôi sao ☆ cạnh một chức năng (hoặc trong ô tìm Ctrl+K) để ghim vào đây.</p>
                )}
                {groups.map(([g, list]) => {
                  const gk = `${sideModule}|${g}`;
                  const open = !closed.includes(gk);
                  return (
                    <div className="side-group" key={g}>
                      <button className="side-group-title" onClick={() => toggleKey(gk)} aria-expanded={open}>
                        <ChevronRight size={13} className="side-chev" />
                        <span className="grow">{g}</span>
                        <span className="side-count">{list.length}</span>
                      </button>
                      {open && sideModule === 'report' && g === REPORT_GROUP_TITLE && (
                        <div className="side-tree">
                          {list.map((grp) => {
                            const m = grp.key.slice(REPORT_GROUP_PREFIX.length);
                            const reports = menu.filter((s) => s.module === m && reportMeta(s.key)?.can_view);
                            const xo = repOpen.includes(m);
                            return (
                              <div className="side-rep" key={grp.key}>
                                <div className="side-rep-head">
                                  <button className="side-rep-toggle" onClick={() => setRepOpen((o) => (xo ? o.filter((x) => x !== m) : [...o, m]))}
                                    aria-expanded={xo} aria-label={(xo ? 'Thu gọn ' : 'Xổ ra ') + grp.title} title={xo ? 'Thu gọn' : 'Xem các báo cáo'}>
                                    <ChevronRight size={12} className="side-chev" />
                                  </button>
                                  <SideLink s={grp} active={grp.key === screen.key} fav={favs.includes(grp.key)} count={reports.length} />
                                </div>
                                {xo && (
                                  <div className="side-tree side-tree-2">
                                    {reports.map((s) => <SideLink key={s.key} s={s} active={s.key === screen.key} fav={favs.includes(s.key)} />)}
                                  </div>
                                )}
                              </div>
                            );
                          })}
                        </div>
                      )}
                      {open && !(sideModule === 'report' && g === REPORT_GROUP_TITLE) && (
                        <div className="side-tree">
                          {sideTree(list, sideModule !== 'fav').map((n) => {
                            if (n.kind === 'link')
                              return <SideLink key={n.s.key} s={n.s} active={n.s.key === screen.key} fav={favs.includes(n.s.key)} />;
                            const sk = `${gk}|${n.name}`;
                            const subOpen = !closed.includes(sk);
                            return (
                              <div className="side-sub" key={sk}>
                                <button className="side-sub-title side-sub-toggle" onClick={() => toggleKey(sk)} aria-expanded={subOpen}>
                                  <ChevronRight size={12} className="side-chev" />
                                  <span className="grow">{n.name}</span>
                                  <span className="side-count">{n.items.length}</span>
                                </button>
                                {subOpen && (
                                  <div className="side-tree side-tree-2">
                                    {n.items.map((s) => (
                                      <SideLink key={s.key} s={s} active={s.key === screen.key} fav={favs.includes(s.key)} />
                                    ))}
                                  </div>
                                )}
                              </div>
                            );
                          })}
                        </div>
                      )}
                    </div>
                  );
                })}
              </ThinScroll>
            )}
          </aside>
        )}

        <section className="content">
          <PasswordBanner />
          <div className="crumb">
            {collapsed && (
              <button className="icon-btn crumb-open" onClick={() => setCollapsed(false)} title="Mở menu" aria-label="Mở menu">
                <ChevronRight size={16} />
              </button>
            )}
            <span className="muted crumb-mod">{moduleOf(screen.module).title}</span>
            <span className="crumb-sep">›</span>
            <b className="crumb-title">{screen.title}</b>
            <button className="icon-btn fav-btn" onClick={() => toggleFav(screen.key)} title={favs.includes(screen.key) ? 'Bỏ khỏi Hay dùng' : 'Thêm vào Hay dùng'}>
              <Star size={15} className={favs.includes(screen.key) ? 'star-on' : ''} />
            </button>
            <ScreenHelp key={screen.key} screenKey={screen.key} title={screen.title} titleOf={(k) => SCREENS.find((s) => s.key === k)?.title} />
          </div>
          <div className="screen" key={screen.key + ':' + companyVer}>
            <ErrorBoundary resetKey={screen.key}>{screen.render()}</ErrorBoundary>
          </div>
        </section>
      </div>
      <AppFooter companyVer={companyVer} />
      {paletteOpen && <CommandPalette screens={screens} onClose={() => setPaletteOpen(false)} />}
      <Suspense fallback={null}>
        <HelpChatBox screens={helpScreens} route={screen.key} onNavigate={(k) => { window.location.hash = '#/' + k; }} />
      </Suspense>
    </div>
  );
}

function SideLink({ s, active, fav, sub, count }: { s: ScreenDef; active: boolean; fav: boolean; sub?: string; count?: number }) {
  return (
    <div className={'side-link' + (active ? ' is-on' : '')}>
      <a href={'#/' + s.key}>
        <span className="side-ico" aria-hidden="true">{screenIcon(s)}</span>
        <span className="side-text">
          {s.title}
          {sub && <small className="muted"> · {sub}</small>}
        </span>
        {count != null && <span className="side-count">{count}</span>}
      </a>
      <button className={'side-star' + (fav ? ' is-fav' : '')} onClick={() => toggleFav(s.key)} title={fav ? 'Bỏ khỏi Hay dùng' : 'Thêm vào Hay dùng'}>
        <Star size={13} />
      </button>
    </div>
  );
}

/** Nhắc đề xuất của trợ lý AI đang chờ chính người dùng duyệt (223): hỏi mỗi phút + khi duyệt / từ chối / đổi đơn vị. Bấm → màn trợ lý mở danh sách. */
export const AI_ACTIONS_CHANGED = 'erp:ai-actions-changed';
export const AI_OPEN_PENDING = 'erp.ai.openPending';

function AiPendingChip({ companyId }: { companyId: number | null }) {
  const [count, setCount] = useState(0);
  const allowed = can('ai.use') && moduleOn('ai');
  useEffect(() => {
    if (!allowed || !companyId) return;
    let alive = true;
    const load = () => get<{ count: number }>('/assistant/actions/pending-count', undefined, BACKGROUND).then((r) => alive && setCount(r.count), () => undefined);
    load();
    const t = window.setInterval(load, 60_000);
    window.addEventListener(AI_ACTIONS_CHANGED, load);
    return () => { alive = false; window.clearInterval(t); window.removeEventListener(AI_ACTIONS_CHANGED, load); };
  }, [allowed, companyId]);
  if (!allowed || count === 0) return null;
  return (
    <button className="top-chip top-chip-warn" data-testid="ai-pending-chip" title="Đề xuất của trợ lý AI chờ bạn duyệt"
      onClick={() => { sessionStorage.setItem(AI_OPEN_PENDING, '1'); navigate('ai/assistant'); window.dispatchEvent(new Event(AI_OPEN_PENDING)); }}>
      <Bot size={15} /><span>{count}<span className="top-chip-text"> đề xuất AI chờ duyệt</span></span>
    </button>
  );
}

function TopBar({ route, canOpen, onSearch, onCompanyChanged, suites, suite, onSuite, navOpen, onNav }: {
  route: string; canOpen: (key: string) => boolean; onSearch: () => void; onCompanyChanged: () => void;
  suites: SuiteDef[]; suite: SuiteKey | null; onSuite: (k: SuiteKey | null) => void; navOpen: boolean; onNav: () => void;
}) {
  const s = getSession()!;
  const company = currentCompany();
  const [menu, setMenu] = useState<'company' | 'user' | null>(null);
  const [pwd, setPwd] = useState(false);
  const [mySessions, setMySessions] = useState(false);
  const [myMfa, setMyMfa] = useState(false);
  const [myPasskeys, setMyPasskeys] = useState(false);
  // Tuỳ chọn cá nhân: nhận email tóm tắt việc cần làm mỗi sáng (đọc khi mở menu tài khoản).
  const [digest, setDigest] = useState<{ todo_digest: boolean; email: string | null } | null>(null);
  useEffect(() => {
    if (menu !== 'user') return;
    get<{ todo_digest: boolean; email: string | null }>('/auth/me/preferences').then(setDigest, () => setDigest(null));
  }, [menu]);
  async function toggleDigest() {
    if (!digest) return;
    try {
      await put('/auth/me/preferences', { todo_digest: !digest.todo_digest });
      setDigest({ ...digest, todo_digest: !digest.todo_digest });
      toast(!digest.todo_digest ? 'Sẽ nhận email việc cần làm mỗi sáng.' : 'Đã tắt email việc cần làm mỗi sáng.');
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const [theme, setTheme] = useState<ThemePref>(themePref());
  const [skin, setSkin] = useState(skinPref().key);
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!menu) return;
    const close = (e: MouseEvent) => !ref.current?.contains(e.target as Node) && setMenu(null);
    window.addEventListener('mousedown', close);
    return () => window.removeEventListener('mousedown', close);
  }, [menu]);

  return (
    <header className="topbar" ref={ref}>
      <button className="top-burger" onClick={onNav} aria-label={navOpen ? 'Đóng menu chức năng' : 'Mở menu chức năng'} aria-expanded={navOpen}
        aria-controls="side-menu" data-testid="nav-burger"><Menu size={20} /></button>
      <div className="brand">
        <span className="brand-mark">S</span>
        <span className="brand-text">
          Scarlet Sails <b>ERP</b>
        </span>
      </div>
      {suites.length > 1 && (
        <div className="top-suites" role="group" aria-label="Chọn phân hệ để lọc menu">
          <button className={suite ? '' : 'is-on'} aria-pressed={!suite} onClick={() => onSuite(null)} title="Menu hiện chức năng của mọi phân hệ" data-testid="suite-all">Tất cả</button>
          {suites.map((x) => (
            <button key={x.key} className={suite === x.key ? 'is-on' : ''} aria-pressed={suite === x.key} onClick={() => onSuite(x.key)} title={`${x.name}: ${x.hint}`} data-testid={`suite-${x.key}`}>{x.title}</button>
          ))}
        </div>
      )}
      <button className="top-search" onClick={onSearch}>
        <Search size={15} />
        <span>Tìm chức năng, báo cáo…</span>
        <kbd>Ctrl K</kbd>
      </button>
      <div className="top-right">
        <AiPendingChip companyId={company?.id ?? null} />
        <NotificationBell companyId={company?.id ?? null} route={route} canOpen={canOpen} onNavigate={navigate} />
        <div className="top-menu-wrap">
          <button className="top-chip" onClick={() => setMenu(menu === 'company' ? null : 'company')} aria-label={company ? `Đơn vị: ${company.code} - ${company.name}` : 'Chọn đơn vị'}>
            <Building size={15} />
            <span className="top-chip-text">{company ? `${company.code} - ${company.name}` : 'Chọn đơn vị'}</span>
            <ChevronDown size={14} />
          </button>
          {menu === 'company' && (
            <div className="top-menu">
              <div className="top-menu-head"><Building size={15} /> Đơn vị làm việc</div>
              {s.companies.map((c) => (
                <button
                  key={c.id}
                  className={'top-menu-item' + (c.id === s.companyId ? ' is-on' : '')}
                  onClick={() => {
                    setSession({ ...s, companyId: c.id });
                    invalidate();
                    setMenu(null);
                    onCompanyChanged();
                  }}
                >
                  <b className="top-menu-code">{c.code}</b> <span className="grow">{c.name}</span>
                  {c.id === s.companyId && <Check size={14} />}
                </button>
              ))}
            </div>
          )}
        </div>
        <div className="top-menu-wrap">
          <button className="top-chip" data-testid="user-menu" onClick={() => setMenu(menu === 'user' ? null : 'user')} aria-label={`Tài khoản: ${s.user.username}`}>
            <span className="avatar">{s.user.full_name.split(' ').pop()?.charAt(0) ?? 'U'}</span>
            <span className="top-chip-text">{s.user.username}</span>
            <ChevronDown size={14} />
          </button>
          {menu === 'user' && (
            <div className="top-menu top-menu-right">
              <div className="top-menu-head">
                <span className="avatar">{s.user.full_name.split(' ').pop()?.charAt(0) ?? 'U'}</span>
                <span className="top-menu-who"><b>{s.user.full_name}</b><span>{s.user.username}</span></span>
              </div>
              <button className="top-menu-item" onClick={() => { setMenu(null); setPwd(true); }}>
                <KeyRound size={15} /> Đổi mật khẩu
              </button>
              <button className="top-menu-item" data-testid="my-sessions" onClick={() => { setMenu(null); setMySessions(true); }}>
                <MonitorSmartphone size={15} /> Phiên đăng nhập của tôi
              </button>
              <button className="top-menu-item" data-testid="my-mfa-open" onClick={() => { setMenu(null); setMyMfa(true); }}>
                <ShieldCheck size={15} /> Xác thực 2 lớp
              </button>
              <button className="top-menu-item" data-testid="my-passkeys-open" onClick={() => { setMenu(null); setMyPasskeys(true); }}>
                <Fingerprint size={15} /> Passkey
              </button>
              {digest && (
                <button className="top-menu-item" onClick={toggleDigest}
                  title={digest.email ? `Gửi tới ${digest.email} (khi đơn vị bật gửi thư)` : 'Tài khoản chưa có email — nhờ quản trị khai email để nhận thư'}>
                  <ListChecks size={15} /> Nhận email việc cần làm mỗi sáng
                  <span className="grow" />{digest.todo_digest ? <Check size={15} /> : <span className="muted small">tắt</span>}
                </button>
              )}
              <div className="top-menu-sec">Tông màu</div>
              <div className="skin-opt" role="radiogroup" aria-label="Tông màu">
                {SKINS.map((k) => (
                  <button key={k.key} role="radio" aria-checked={skin === k.key} className={skin === k.key ? 'on' : ''} title={k.label}
                    onClick={() => { setSkinPref(k.key); setSkin(k.key); }}>
                    <span className="skin-dot" style={{ background: `linear-gradient(135deg, ${k.topNav} 0 50%, ${k.primary} 50% 100%)` }} />
                    <span>{k.label}</span>
                  </button>
                ))}
              </div>
              <div className="top-menu-sec">Giao diện</div>
              <div className="theme-opt">
                {([['light', 'Sáng'], ['dark', 'Tối'], ['system', 'Theo máy']] as const).map(([k, label]) => (
                  <button key={k} className={theme === k ? 'on' : ''} onClick={() => { setThemePref(k); setTheme(k); }}>{label}</button>
                ))}
              </div>
              <div className="top-menu-sec">Cỡ hiển thị</div>
              <ZoomSlider />
              <button className="top-menu-item top-menu-danger" onClick={() => void logout()}>
                <LogOut size={15} /> Đăng xuất
              </button>
            </div>
          )}
        </div>
      </div>
      {pwd && <ChangePasswordDialog onClose={() => setPwd(false)} />}
      {mySessions && <MySessionsDialog onClose={() => setMySessions(false)} />}
      {myMfa && <MyMfaDialog onClose={() => setMyMfa(false)} />}
      {myPasskeys && <MyPasskeysDialog onClose={() => setMyPasskeys(false)} />}
    </header>
  );
}

function groupBy<T>(list: T[], key: (t: T) => string): [string, T[]][] {
  const m = new Map<string, T[]>();
  for (const x of list) {
    const k = key(x);
    if (!m.has(k)) m.set(k, []);
    m.get(k)!.push(x);
  }
  return [...m.entries()];
}
