import { useEffect, useMemo, useRef, useState } from 'react';
import { Building, Check, ChevronDown, ChevronLeft, ChevronRight, Clock, KeyRound, ListChecks, LogOut, Search, Star } from 'lucide-react';
import { errorText, get, put } from '../lib/api';
import { toast } from './ui';
import { MODULES, SCREENS, moduleOf, screenByKey, type ModuleKey, type ScreenDef } from '../screens/registry';
import { can, getSession, setSession, currentCompany } from '../lib/session';
import { invalidate } from '../lib/catalog';
import { CommandPalette } from './CommandPalette';
import { ChangePasswordDialog } from './ChangePasswordDialog';
import { SKINS, setSkinPref, setThemePref, skinPref, themePref, type ThemePref } from '../lib/theme';
import { screenIcon } from '../lib/screenIcons';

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

export function navigate(key: string) {
  window.location.hash = '#/' + key;
}

export function visibleScreens(): ScreenDef[] {
  return SCREENS.filter((s) => !s.perm || can(s.perm));
}

export function Shell() {
  const [route, setRoute] = useState(() => window.location.hash.replace(/^#\/?/, ''));
  const [paletteOpen, setPaletteOpen] = useState(false);
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('erp.side') === '0');
  const [companyVer, setCompanyVer] = useState(0);
  const favs = useFavs();
  const screens = useMemo(visibleScreens, []);

  const screen = screenByKey(route) && screens.some((s) => s.key === route) ? screenByKey(route)! : screens[0];
  const [module, setModule] = useState<ModuleKey>(screen?.module ?? 'gl');

  useEffect(() => {
    const onHash = () => setRoute(window.location.hash.replace(/^#\/?/, ''));
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  useEffect(() => {
    if (!screen) return;
    pushRecent(screen.key);
    document.title = `${screen.title} · Scarlet Sails ERP`;
    setModule((m) => (m === 'fav' && favs.includes(screen.key) ? m : screen.module));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [screen?.key]);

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

  const mod = moduleOf(module);
  const sideScreens = module === 'fav' ? screens.filter((s) => favs.includes(s.key)) : screens.filter((s) => s.module === module);
  const groups = groupBy(sideScreens, (s) => (module === 'fav' ? moduleOf(s.module).title : s.group));
  const recent = getRecent().map(screenByKey).filter((s): s is ScreenDef => !!s && screens.includes(s)).slice(0, 5);

  function pickModule(m: ModuleKey) {
    setModule(m);
    setCollapsed(false);
    const first = m === 'overview' ? screens.find((s) => s.module === 'overview') : undefined;
    if (first) navigate(first.key);
  }

  if (!screen) return <div className="empty">Tài khoản chưa được cấp quyền xem chức năng nào. Liên hệ quản trị.</div>;

  return (
    <div className="app">
      <TopBar onSearch={() => setPaletteOpen(true)} onCompanyChanged={() => setCompanyVer((v) => v + 1)} />
      <div className="main">
        <nav className="rail" aria-label="Phân hệ">
          {MODULES.map((m) => (
            <button
              key={m.key}
              className={'rail-btn' + (m.key === module ? ' is-on' : '') + (m.soon ? ' is-soon' : '')}
              onClick={() => pickModule(m.key)}
              title={m.soon ? `${m.title} — ${m.soon}` : m.title}
            >
              {m.icon}
              <span>{m.title}</span>
            </button>
          ))}
        </nav>

        {!collapsed && (
          <aside className="side">
            <div className="side-head">
              <span>{mod.title}</span>
              <button className="icon-btn" onClick={() => setCollapsed(true)} title="Thu gọn" aria-label="Thu gọn menu">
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
              <div className="side-body">
                {module !== 'fav' && recent.length > 0 && (
                  <div className="side-group">
                    <div className="side-group-title"><Clock size={12} /> Truy cập gần đây</div>
                    {recent.map((s) => (
                      <SideLink key={'r' + s.key} s={s} active={false} fav={favs.includes(s.key)} sub={moduleOf(s.module).title} />
                    ))}
                  </div>
                )}
                {module === 'fav' && sideScreens.length === 0 && (
                  <p className="side-hint">Bấm ngôi sao ☆ cạnh một chức năng (hoặc trong ô tìm Ctrl+K) để ghim vào đây.</p>
                )}
                {groups.map(([g, list]) => (
                  <div className="side-group" key={g}>
                    <div className="side-group-title">{g}</div>
                    {list.map((s) => (
                      <SideLink key={s.key} s={s} active={s.key === screen.key} fav={favs.includes(s.key)} />
                    ))}
                  </div>
                ))}
              </div>
            )}
          </aside>
        )}

        <section className="content">
          <div className="crumb">
            {collapsed && (
              <button className="icon-btn" onClick={() => setCollapsed(false)} title="Mở menu" aria-label="Mở menu">
                <ChevronRight size={16} />
              </button>
            )}
            <span className="muted">{moduleOf(screen.module).title}</span>
            <span className="crumb-sep">›</span>
            <b>{screen.title}</b>
            <button className="icon-btn fav-btn" onClick={() => toggleFav(screen.key)} title={favs.includes(screen.key) ? 'Bỏ khỏi Hay dùng' : 'Thêm vào Hay dùng'}>
              <Star size={15} className={favs.includes(screen.key) ? 'star-on' : ''} />
            </button>
          </div>
          <div className="screen" key={screen.key + ':' + companyVer}>
            {screen.render()}
          </div>
        </section>
      </div>
      {paletteOpen && <CommandPalette screens={screens} onClose={() => setPaletteOpen(false)} />}
    </div>
  );
}

function SideLink({ s, active, fav, sub }: { s: ScreenDef; active: boolean; fav: boolean; sub?: string }) {
  return (
    <div className={'side-link' + (active ? ' is-on' : '')}>
      <a href={'#/' + s.key}>
        <span className="side-ico" aria-hidden="true">{screenIcon(s)}</span>
        <span className="side-text">
          {s.title}
          {sub && <small className="muted"> · {sub}</small>}
        </span>
      </a>
      <button className={'side-star' + (fav ? ' is-fav' : '')} onClick={() => toggleFav(s.key)} title={fav ? 'Bỏ khỏi Hay dùng' : 'Thêm vào Hay dùng'}>
        <Star size={13} />
      </button>
    </div>
  );
}

function TopBar({ onSearch, onCompanyChanged }: { onSearch: () => void; onCompanyChanged: () => void }) {
  const s = getSession()!;
  const company = currentCompany();
  const [menu, setMenu] = useState<'company' | 'user' | null>(null);
  const [pwd, setPwd] = useState(false);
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
      <div className="brand">
        <span className="brand-mark">S</span>
        <span className="brand-text">
          Scarlet Sails <b>ERP</b>
        </span>
      </div>
      <button className="top-search" onClick={onSearch}>
        <Search size={15} />
        <span>Tìm chức năng, báo cáo…</span>
        <kbd>Ctrl K</kbd>
      </button>
      <div className="top-right">
        <div className="top-menu-wrap">
          <button className="top-chip" onClick={() => setMenu(menu === 'company' ? null : 'company')}>
            <Building size={15} />
            <span>{company ? `${company.code} - ${company.name}` : 'Chọn đơn vị'}</span>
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
          <button className="top-chip" onClick={() => setMenu(menu === 'user' ? null : 'user')}>
            <span className="avatar">{s.user.full_name.split(' ').pop()?.charAt(0) ?? 'U'}</span>
            <span>{s.user.username}</span>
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
              <button className="top-menu-item top-menu-danger" onClick={() => setSession(null)}>
                <LogOut size={15} /> Đăng xuất
              </button>
            </div>
          )}
        </div>
      </div>
      {pwd && <ChangePasswordDialog onClose={() => setPwd(false)} />}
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
