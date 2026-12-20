import { useMemo } from 'react';
import { RotateCcw } from 'lucide-react';
import { Empty } from '../../components/ui';
import { plain } from '../../lib/format';
import { moduleOf, MODULES, type ModuleKey, type ScreenDef } from '../registry';
import { defaultSuites, SUITES, type SuiteKey } from '../suites';

/** Chức năng đơn vị đánh dấu khác mặc định: mã màn → các phân hệ. */
export type Marks = Record<string, SuiteKey[]>;
export type MarkFilter = { q: string; owner: string; only: '' | 'custom' | 'none' };
type Owner = { code: string; name: string };

/** Bảng đánh dấu chức năng thuộc phân hệ nào (319): mỗi dòng một chức năng, mỗi cột một phân hệ, dòng mục menu đánh dấu cả mục. */
export function SuiteMarks({ screens, owners, ownerOf, isOff, suite, saved, marks, onMarks, disabled, filter, onFilter }: {
  screens: ScreenDef[]; owners: Owner[]; ownerOf: (key: string) => Owner | undefined; isOff: (key: string) => boolean;
  suite: SuiteKey | null; saved: Marks; marks: Marks; onMarks: (m: Marks) => void; disabled: boolean; filter: MarkFilter; onFilter: (f: MarkFilter) => void;
}) {
  const of = (m: Marks, key: string) => m[key] ?? defaultSuites(key);
  const rows = useMemo(() => {
    const words = plain(filter.q).split(/\s+/).filter(Boolean);
    return screens.filter((s) => {
      // Vừa bỏ dấu thì dòng vẫn ở lại tới khi lưu, khỏi biến mất ngay dưới con trỏ.
      if (suite && !of(saved, s.key).includes(suite) && !of(marks, s.key).includes(suite)) return false;
      if (filter.owner && (ownerOf(s.key)?.code ?? '-') !== filter.owner) return false;
      if (filter.only === 'custom' && !saved[s.key] && !marks[s.key]) return false;
      if (filter.only === 'none' && of(saved, s.key).length && of(marks, s.key).length) return false;
      const hay = plain(`${s.title} ${moduleOf(s.module).title} ${s.group} ${s.keywords ?? ''}`);
      return words.every((w) => hay.includes(w));
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [screens, suite, saved, marks, filter]);
  const groups = MODULES.map((m) => [m.key, rows.filter((s) => s.module === m.key)] as [ModuleKey, ScreenDef[]]).filter(([, l]) => l.length);
  const custom = screens.filter((s) => marks[s.key]).length;

  function mark(list: ScreenDef[], k: SuiteKey, on: boolean) {
    const next = { ...marks };
    for (const s of list) {
      const now = of(marks, s.key);
      const v = SUITES.map((x) => x.key).filter((x) => (x === k ? on : now.includes(x)));
      const def = defaultSuites(s.key);
      if (v.length === def.length && v.every((x) => def.includes(x))) delete next[s.key];
      else next[s.key] = v;
    }
    onMarks(next);
  }
  const reset = (key: string) => { const next = { ...marks }; delete next[key]; onMarks(next); };

  return (
    <>
      <div className="toolbar">
        <input className="inp w-220" placeholder="Tìm chức năng" aria-label="Tìm chức năng" value={filter.q} onChange={(e) => onFilter({ ...filter, q: e.target.value })} data-testid="mk-q" />
        <label className="tb-field">Bật, tắt theo
          <select className="inp tb-select mk-owner" value={filter.owner} onChange={(e) => onFilter({ ...filter, owner: e.target.value })} data-testid="mk-owner">
            <option value="">Mọi nhóm</option><option value="-">Luôn bật</option>
            {owners.map((o) => <option key={o.code} value={o.code}>{o.name}</option>)}
          </select>
        </label>
        <label className="tb-field">Hiện
          <select className="inp tb-select" value={filter.only} onChange={(e) => onFilter({ ...filter, only: e.target.value as MarkFilter['only'] })} data-testid="mk-only">
            <option value="">Mọi chức năng</option><option value="custom">Đã sửa khác mặc định</option><option value="none">Chưa thuộc phân hệ nào</option>
          </select>
        </label>
        <span className="toolbar-sep" />
        <span className="muted small" data-testid="mk-count">{rows.length} chức năng{custom ? ` · ${custom} đã sửa khác mặc định` : ''}</span>
        <button className="btn" disabled={disabled || Object.keys(marks).length === 0} onClick={() => onMarks({})} data-testid="mk-reset"><RotateCcw size={14} /> Về mặc định tất cả</button>
      </div>
      <p className="muted small mk-note">Chọn phân hệ ở thanh trên cùng thì menu chỉ còn chức năng có dấu ở cột đó. Một chức năng thuộc nhiều phân hệ được. Tổng quan, Báo cáo, Trợ lý AI, Hệ thống luôn hiện. Đánh dấu không đổi quyền của người dùng.</p>
      <div className="mk-scroll">
        {rows.length === 0 ? <Empty text="Không có chức năng nào khớp bộ lọc." /> : (
          <table className="tbl mk-table">
            <thead><tr><th>Chức năng</th><th>Nhóm menu</th><th>Bật, tắt theo</th>{SUITES.map((x) => <th key={x.key} className="mk-c" title={`${x.name}: ${x.hint}`}>{x.title}</th>)}<th style={{ width: 34 }} aria-label="Về mặc định" /></tr></thead>
            {groups.map(([m, list]) => (
              <tbody key={m}>
                <tr className="mk-group">
                  <th colSpan={3} scope="rowgroup">{moduleOf(m).title} <span className="muted">({list.length})</span></th>
                  {SUITES.map((x) => {
                    const n = list.filter((s) => of(marks, s.key).includes(x.key)).length;
                    return (
                      <td key={x.key} className="mk-c">
                        <input type="checkbox" checked={n === list.length} disabled={disabled} ref={(el) => { if (el) el.indeterminate = n > 0 && n < list.length; }}
                          onChange={() => mark(list, x.key, n < list.length)} title={`${n < list.length ? 'Đánh dấu' : 'Bỏ dấu'} ${list.length} chức năng đang hiện của ${moduleOf(m).title}`}
                          aria-label={`${moduleOf(m).title}: ${x.title}`} data-testid={`mk-all-${m}-${x.key}`} />
                      </td>
                    );
                  })}
                  <td />
                </tr>
                {list.map((s) => {
                  const v = of(marks, s.key);
                  const off = isOff(s.key);
                  return (
                    <tr key={s.key} className={marks[s.key] ? 'mk-custom' : undefined} data-testid={`mk-row-${s.key}`}>
                      <td>{s.title}{v.length === 0 && <small className="text-warn"> · chỉ thấy khi chọn Tất cả</small>}</td>
                      <td className="muted">{s.group}</td>
                      <td className="muted">{ownerOf(s.key)?.name ?? 'Luôn bật'}{off && <i className="suite-tag suite-off">Đang tắt</i>}</td>
                      {SUITES.map((x) => (
                        <td key={x.key} className="mk-c">
                          <input type="checkbox" checked={v.includes(x.key)} disabled={disabled} onChange={(e) => mark([s], x.key, e.target.checked)} aria-label={`${s.title}: ${x.title}`} data-testid={`mk-${s.key}-${x.key}`} />
                        </td>
                      ))}
                      <td>{marks[s.key] && <button className="icon-btn" disabled={disabled} onClick={() => reset(s.key)} title="Về mặc định" aria-label={`Về mặc định: ${s.title}`}><RotateCcw size={13} /></button>}</td>
                    </tr>
                  );
                })}
              </tbody>
            ))}
          </table>
        )}
      </div>
    </>
  );
}
