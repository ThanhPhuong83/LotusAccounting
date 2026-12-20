import { pageZoom } from '../lib/theme';
import { useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactElement } from 'react';
import { Maximize2, Minus, Plus } from 'lucide-react';
import '../styles/tilemap.css';

// ================================================================ Bản đồ ô ảnh (311): nền bản đồ theo địa chỉ máy chủ bản đồ trong cấu hình, không cần thư viện
// Mẫu địa chỉ ô ảnh dạng https://…/{z}/{x}/{y}.png ({s} = a / b / c). Không có máy chủ bản đồ thì nền ô lưới, điểm vẫn đúng vị trí tương đối.

export type MapPoint = { id: string; lat: number; lng: number; color: string; label?: string; title?: string; small?: boolean; testid?: string };
export type MapLine = { id: string; points: [number, number][]; color: string; dashed?: boolean };

const T = 256;
const world = (lat: number, lng: number, z: number): [number, number] => {
  const s = T * 2 ** z;
  const r = (Math.max(-85, Math.min(85, lat)) * Math.PI) / 180;
  return [((lng + 180) / 360) * s, ((1 - Math.log(Math.tan(r) + 1 / Math.cos(r)) / Math.PI) / 2) * s];
};

function fit(points: { lat: number; lng: number }[], w: number, h: number) {
  if (points.length === 0) return { z: 5, c: world(16.0, 106.0, 5) };   // cả nước
  for (let z = 17; z >= 3; z--) {
    const ps = points.map((p) => world(p.lat, p.lng, z));
    const xs = ps.map((p) => p[0]); const ys = ps.map((p) => p[1]);
    const [x0, x1, y0, y1] = [Math.min(...xs), Math.max(...xs), Math.min(...ys), Math.max(...ys)];
    if (x1 - x0 <= w - 80 && y1 - y0 <= h - 80) return { z, c: [(x0 + x1) / 2, (y0 + y1) / 2] as [number, number] };
  }
  const p = points[0];
  return { z: 3, c: world(p.lat, p.lng, 3) };
}

export function TileMap({ points, lines = [], tiles, attribution, height = 460, onPick, selected }: {
  points: MapPoint[]; lines?: MapLine[]; tiles: string | null; attribution?: string | null; height?: number; onPick?: (id: string) => void; selected?: string | null;
}) {
  const box = useRef<HTMLDivElement>(null);
  const [w, setW] = useState(800);
  const [view, setView] = useState(() => fit(points, 800, height));
  const drag = useRef<{ x: number; y: number; c: [number, number]; moved: boolean } | null>(null);
  const sig = useMemo(() => points.map((p) => `${p.lat},${p.lng}`).join('|'), [points]);

  useLayoutEffect(() => {
    const el = box.current;
    if (!el) return;
    const ro = new ResizeObserver(() => setW(el.clientWidth || 800));
    ro.observe(el); setW(el.clientWidth || 800);
    return () => ro.disconnect();
  }, []);
  const refit = () => setView(fit(points, w, height));
  useEffect(refit, [sig, w, height]); // eslint-disable-line react-hooks/exhaustive-deps

  const { z, c } = view;
  const left = c[0] - w / 2;
  const top = c[1] - height / 2;
  const n = 2 ** z;
  const tileEls: ReactElement[] = [];
  if (tiles) {
    for (let tx = Math.floor(left / T); tx <= Math.floor((left + w) / T); tx++)
      for (let ty = Math.max(0, Math.floor(top / T)); ty <= Math.min(n - 1, Math.floor((top + height) / T)); ty++) {
        const x = ((tx % n) + n) % n;
        const url = tiles.replace('{z}', String(z)).replace('{x}', String(x)).replace('{y}', String(ty)).replace('{s}', 'abc'[(x + ty) % 3]);
        tileEls.push(<img key={`${z}/${tx}/${ty}`} src={url} alt="" draggable={false} className="tm-tile" style={{ left: tx * T - left, top: ty * T - top }} />);
      }
  }
  const zoom = (d: number) => setView((v) => {
    const nz = Math.max(3, Math.min(19, v.z + d));
    const k = 2 ** (nz - v.z);
    return { z: nz, c: [v.c[0] * k, v.c[1] * k] };
  });
  const pos = (lat: number, lng: number) => { const [x, y] = world(lat, lng, z); return [x - left, y - top]; };

  return (
    <div className={`tm ${tiles ? '' : 'tm-grid'}`} ref={box} style={{ height }} data-testid="tile-map"
      onPointerDown={(e) => { if ((e.target as HTMLElement).closest('.tm-ctl, .tm-pin')) return; drag.current = { x: e.clientX, y: e.clientY, c, moved: false }; (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId); }}
      onPointerMove={(e) => { const d = drag.current; if (!d) return; const dx = (e.clientX - d.x) / pageZoom(); const dy = (e.clientY - d.y) / pageZoom(); if (Math.abs(dx) + Math.abs(dy) > 3) d.moved = true; setView((v) => ({ z: v.z, c: [d.c[0] - dx, d.c[1] - dy] })); }}
      onPointerUp={() => { drag.current = null; }}
      onDoubleClick={(e) => { if (!(e.target as HTMLElement).closest('.tm-ctl, .tm-pin')) zoom(1); }}>
      {tileEls}
      <svg className="tm-svg" width={w} height={height}>
        {lines.map((l) => <polyline key={l.id} fill="none" stroke={l.color} strokeWidth={2} strokeDasharray={l.dashed ? '5 4' : undefined} opacity={0.8}
          points={l.points.map(([la, ln]) => pos(la, ln).join(',')).join(' ')} />)}
      </svg>
      {points.map((p) => {
        const [x, y] = pos(p.lat, p.lng);
        if (x < -20 || y < -20 || x > w + 20 || y > height + 20) return null;
        return (
          <button key={p.id} type="button" className={`tm-pin ${p.small ? 'tm-small' : ''} ${selected === p.id ? 'tm-sel' : ''}`} style={{ left: x, top: y, background: p.color }}
            title={p.title} onClick={() => onPick?.(p.id)} data-testid={p.testid}>{p.small ? '' : p.label ?? ''}</button>
        );
      })}
      <div className="tm-ctl">
        <button type="button" onClick={() => zoom(1)} title="Phóng to"><Plus size={14} /></button>
        <button type="button" onClick={() => zoom(-1)} title="Thu nhỏ"><Minus size={14} /></button>
        <button type="button" onClick={refit} title="Vừa các điểm"><Maximize2 size={14} /></button>
      </div>
      <div className="tm-attr">{tiles ? attribution ?? '' : 'Chưa cấu hình máy chủ bản đồ (Dms:MapTiles) — nền ô lưới'}</div>
    </div>
  );
}
