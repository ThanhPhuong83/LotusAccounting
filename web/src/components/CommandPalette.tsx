import { useEffect, useMemo, useRef, useState } from 'react';
import { Search, Star } from 'lucide-react';
import { screenIcon } from '../lib/screenIcons';
import { MODULES, moduleOf, type ModuleKey, type ScreenDef } from '../screens/registry';
import { plain } from '../lib/format';
import { navigate, toggleFav, useFavs } from './Shell';

/** Tìm nhanh chức năng (Ctrl+K): gõ không dấu, lọc theo phân hệ, ↑↓ chọn, Enter mở. */
export function CommandPalette({ screens, onClose }: { screens: ScreenDef[]; onClose: () => void }) {
  const [q, setQ] = useState('');
  const [mod, setMod] = useState<ModuleKey | 'all' | 'fav'>('all');
  const [hi, setHi] = useState(0);
  const favs = useFavs();
  const listRef = useRef<HTMLDivElement>(null);

  const results = useMemo(() => {
    const words = plain(q).split(/\s+/).filter(Boolean);
    return screens.filter((s) => {
      if (mod === 'fav' && !favs.includes(s.key)) return false;
      if (mod !== 'all' && mod !== 'fav' && s.module !== mod) return false;
      const hay = plain(`${s.title} ${moduleOf(s.module).title} ${s.group} ${s.keywords ?? ''}`);
      return words.every((w) => hay.includes(w));
    });
  }, [q, mod, screens, favs]);

  useEffect(() => setHi(0), [q, mod]);
  useEffect(() => {
    listRef.current?.querySelector('.is-hi')?.scrollIntoView({ block: 'nearest' });
  }, [hi]);

  const open = (s: ScreenDef) => {
    navigate(s.key);
    onClose();
  };

  const chips: { key: ModuleKey | 'all' | 'fav'; title: string }[] = [
    { key: 'all', title: 'Tất cả' },
    { key: 'fav', title: 'Hay dùng' },
    ...MODULES.filter((m) => !m.soon && m.key !== 'fav' && screens.some((s) => s.module === m.key)).map((m) => ({ key: m.key, title: m.title })),
  ];

  return (
    <div className="dlg-backdrop palette-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="palette" role="dialog" aria-label="Tìm nhanh chức năng">
        <div className="palette-input">
          <Search size={18} />
          <input
            autoFocus
            value={q}
            placeholder="Tìm nhanh chức năng, sổ sách, báo cáo… (Ctrl + K)"
            onChange={(e) => setQ(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Escape') onClose();
              else if (e.key === 'ArrowDown') { e.preventDefault(); setHi((h) => Math.min(results.length - 1, h + 1)); }
              else if (e.key === 'ArrowUp') { e.preventDefault(); setHi((h) => Math.max(0, h - 1)); }
              else if (e.key === 'Enter' && results[hi]) open(results[hi]);
            }}
          />
          <kbd>ESC</kbd>
        </div>
        <div className="palette-chips">
          {chips.map((c) => (
            <button key={c.key} className={'chip' + (mod === c.key ? ' is-on' : '')} onClick={() => setMod(c.key)}>
              {c.key === 'fav' && <Star size={12} />} {c.title}
            </button>
          ))}
        </div>
        <div className="palette-count">{results.length} chức năng — gõ để tìm</div>
        <div className="palette-list" ref={listRef}>
          {results.map((s, i) => (
            <div
              key={s.key}
              className={'palette-item' + (i === hi ? ' is-hi' : '')}
              onMouseEnter={() => setHi(i)}
              onClick={() => open(s)}
            >
              <span className="palette-ico">{screenIcon(s)}</span>
              <div className="palette-text">
                <div>{s.title}</div>
                <small>{moduleOf(s.module).title} › {s.group}</small>
              </div>
              <span className="tag">{moduleOf(s.module).title}</span>
              <button
                className={'side-star' + (favs.includes(s.key) ? ' is-fav' : '')}
                onClick={(e) => {
                  e.stopPropagation();
                  toggleFav(s.key);
                }}
                title="Hay dùng"
              >
                <Star size={14} />
              </button>
            </div>
          ))}
          {results.length === 0 && <div className="empty">Không tìm thấy chức năng phù hợp</div>}
        </div>
        <div className="palette-foot">
          <span><kbd>↑</kbd><kbd>↓</kbd> di chuyển</span>
          <span><kbd>Enter</kbd> mở</span>
          <span><kbd>Esc</kbd> đóng</span>
        </div>
      </div>
    </div>
  );
}
