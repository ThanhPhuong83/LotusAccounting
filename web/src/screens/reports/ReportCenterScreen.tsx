import { useMemo, useState } from 'react';
import { Bookmark, Clock, EyeOff, FolderOpen, Lock, Search, Star } from 'lucide-react';
import { Empty, toast } from '../../components/ui';
import { navigate, visibleScreens } from '../../components/Shell';
import { del, errorText } from '../../lib/api';
import { fmtDateTime, plain } from '../../lib/format';
import { openWithPreset, refreshReports, setFavorite, useReports, type ReportMeta } from '../../lib/reportCenter';
import { MODULES, REPORT_GROUP_PREFIX, type ScreenDef } from '../registry';

type Item = { s: ScreenDef; m: ReportMeta };

/**
 * Trung tâm báo cáo (195): mọi báo cáo người dùng được xem ở một chỗ — tìm, nhóm theo phân hệ / nhóm, ★ yêu thích, dùng gần đây, bộ lọc đã lưu.
 * Bấm báo cáo mở màn hình báo cáo có sẵn (giữ đúng mẫu biểu theo quy định). Báo cáo bị tắt / chưa được cấp không hiện.
 */
export function ReportCenterScreen({ module }: { module?: string } = {}) {
  const rs = useReports();
  const [q, setQ] = useState('');
  // Mở từ mục "Nhóm báo cáo" trên menu: lọc sẵn theo phân hệ.
  const [tab, setTab] = useState<'start' | 'all' | 'fav' | 'recent'>(module ? 'all' : 'start');
  const [mod, setMod] = useState<string>(module ?? '');

  const items: Item[] = useMemo(
    () => visibleScreens().flatMap((s) => {
      const m = rs.reports.get(s.key);
      return m && m.can_view ? [{ s, m }] : [];
    }),
    [rs],
  );
  const byModule = useMemo(() => {
    const map = new Map<string, Item[]>();
    for (const it of items) map.set(it.s.module, [...(map.get(it.s.module) ?? []), it]);
    return MODULES.filter((m) => map.has(m.key)).map((m) => ({ m, list: map.get(m.key)! }));
  }, [items]);

  const needle = plain(q.trim());
  const filtered = items.filter((it) =>
    (!needle || plain(`${it.s.title} ${it.s.keywords ?? ''} ${it.s.group}`).includes(needle)) && (!mod || it.s.module === mod)
    && (tab !== 'fav' || it.m.favorite) && (tab !== 'recent' || it.m.uses > 0));
  const recent = items.filter((it) => it.m.last_used).sort((a, b) => (b.m.last_used ?? '').localeCompare(a.m.last_used ?? '')).slice(0, 10);
  const favs = items.filter((it) => it.m.favorite);
  const presets = rs.presets.filter((p) => items.some((it) => it.s.key === p.screen_key));
  const showStart = tab === 'start' && !needle && !mod;

  async function fav(it: Item) {
    try { await setFavorite(it.s.key, !it.m.favorite); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removePreset(id: number) {
    try { await del(`/saved-filters/${id}`); await refreshReports(); } catch (e) { toast(errorText(e), 'error'); }
  }

  if (!rs.loaded) return <div className="empty">Đang tải danh mục báo cáo…</div>;
  return (
    <div className="split">
      <div className="toolbar rc-toolbar">
        <div className="rc-search">
          <Search size={15} />
          <input className="inp" placeholder="Tìm báo cáo theo tên, số hiệu mẫu (S38, B01…), từ khoá…" value={q} autoFocus
            onChange={(e) => { setQ(e.target.value); if (tab === 'start') setTab('all'); }} data-testid="rc-search" />
        </div>
        <div className="seg" data-testid="rc-tabs">
          {([['start', 'Trang đầu'], ['all', 'Tất cả'], ['fav', '★ Yêu thích'], ['recent', 'Dùng gần đây']] as const).map(([k, l]) => (
            <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{l}</button>
          ))}
        </div>
        <select className="inp tb-select" value={mod} onChange={(e) => {
            // Đang mở từ một nhóm trên menu: đổi phân hệ thì chuyển sang mục menu tương ứng (menu tô đúng nhóm).
            if (module) { navigate(e.target.value ? REPORT_GROUP_PREFIX + e.target.value : 'report/center'); return; }
            setMod(e.target.value); if (e.target.value && tab === 'start') setTab('all');
          }}
          style={{ width: 200 }} aria-label="Phân hệ" data-testid="rc-module">
          <option value="">Mọi phân hệ</option>
          {byModule.map(({ m, list }) => <option key={m.key} value={m.key}>{m.title} ({list.length})</option>)}
        </select>
        <span className="grow" />
        <span className="muted small">{items.length} báo cáo được xem</span>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="page-pad rc-page">
          {showStart ? (
            <>
              <section className="rc-sec" data-testid="rc-presets">
                <h3><Bookmark size={15} /> Bộ lọc đã lưu</h3>
                {presets.length === 0 ? <p className="muted small">Chưa có. Ở màn báo cáo, bấm "Mẫu" → "Lưu mẫu hiện tại" để lưu điều kiện hay dùng.</p> : (
                  <div className="rc-chips">
                    {presets.map((p) => {
                      const it = items.find((x) => x.s.key === p.screen_key)!;
                      return (
                        <span key={p.id} className="rc-chip">
                          <button className="link-btn" onClick={() => openWithPreset(p)} title={`Mở ${it.s.title} với bộ lọc "${p.name}"`}>
                            <b>{p.name}</b> <span className="muted">· {it.s.title}</span>
                          </button>
                          <button className="icon-btn" title="Xoá bộ lọc" onClick={() => removePreset(p.id)}>×</button>
                        </span>
                      );
                    })}
                  </div>
                )}
              </section>
              <section className="rc-sec" data-testid="rc-favs">
                <h3><Star size={15} /> Yêu thích</h3>
                {favs.length === 0 ? <p className="muted small">Bấm ☆ cạnh một báo cáo để ghim lên đây.</p> : <ReportList list={favs} onFav={fav} />}
              </section>
              <section className="rc-sec" data-testid="rc-recent">
                <h3><Clock size={15} /> Dùng gần đây</h3>
                {recent.length === 0 ? <p className="muted small">Chưa mở báo cáo nào.</p> : <ReportList list={recent} onFav={fav} showUse />}
              </section>
              <section className="rc-sec">
                <h3><FolderOpen size={15} /> Nhóm báo cáo</h3>
                <div className="rc-groups" data-testid="rc-groups">
                  {byModule.map(({ m, list }) => (
                    <button key={m.key} className="rc-group" onClick={() => navigate(REPORT_GROUP_PREFIX + m.key)}>
                      <span className="rc-group-ico">{m.icon}</span>
                      <span className="rc-group-name">{m.title}</span>
                      <span className="rc-group-count">{list.length} báo cáo</span>
                    </button>
                  ))}
                </div>
              </section>
            </>
          ) : filtered.length === 0 ? (
            <Empty text={tab === 'fav' ? 'Chưa có báo cáo yêu thích khớp điều kiện.' : 'Không tìm thấy báo cáo khớp điều kiện.'} />
          ) : (
            <GroupedList list={filtered} onFav={fav} showUse={tab === 'recent'} />
          )}
        </div>
      </div>
    </div>
  );
}

function GroupedList({ list, onFav, showUse }: { list: Item[]; onFav: (it: Item) => void; showUse?: boolean }) {
  const groups: { key: string; title: string; items: Item[] }[] = [];
  for (const it of list) {
    const key = `${it.s.module}|${it.s.group}`;
    let g = groups.find((x) => x.key === key);
    if (!g) groups.push((g = { key, title: `${MODULES.find((m) => m.key === it.s.module)?.title ?? it.s.module} › ${it.s.group}`, items: [] }));
    g.items.push(it);
  }
  return (
    <div data-testid="rc-list">
      {groups.map((g) => (
        <section key={g.key} className="rc-sec">
          <h3>{g.title} <span className="muted small">({g.items.length})</span></h3>
          <ReportList list={g.items} onFav={onFav} showUse={showUse} />
        </section>
      ))}
    </div>
  );
}

function ReportList({ list, onFav, showUse }: { list: Item[]; onFav: (it: Item) => void; showUse?: boolean }) {
  return (
    <div className="rc-list">
      {list.map((it) => (
        <div key={it.s.key} className="rc-item" data-testid="rc-item" data-key={it.s.key}>
          <button className={'side-star' + (it.m.favorite ? ' is-fav' : '')} onClick={() => onFav(it)}
            title={it.m.favorite ? 'Bỏ khỏi yêu thích' : 'Thêm vào yêu thích'} data-testid="rc-star">
            <Star size={14} />
          </button>
          <button className="link-btn rc-item-name" onClick={() => navigate(it.s.key)}>{it.s.title}</button>
          {it.m.confidential && <span className="badge badge-warn" title="Báo cáo bảo mật về lương"><Lock size={11} /> Bảo mật</span>}
          {!it.m.can_export && <span className="badge" title="Quản trị đặt chỉ xem trên màn hình, không xuất / in">Chỉ xem</span>}
          {!it.m.enabled && <span className="badge badge-err" title="Đã tắt ở đơn vị này — chỉ quản trị còn thấy"><EyeOff size={11} /> Đã tắt</span>}
          {showUse && it.m.last_used && <span className="muted small rc-use">{it.m.uses} lần · {fmtDateTime(it.m.last_used)}</span>}
        </div>
      ))}
    </div>
  );
}
