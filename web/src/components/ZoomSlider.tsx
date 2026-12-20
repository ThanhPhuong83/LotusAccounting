import { useState } from 'react';
import { Minus, Plus } from 'lucide-react';
import { setZoomPref, zoomPref, ZOOM_MAX, ZOOM_MIN, ZOOM_STEP } from '../lib/theme';

/**
 * Cỡ hiển thị trong menu người dùng: thanh trượt 80–150 %, mặc định 100 %, lưu trên máy.
 * Kéo thanh trượt chỉ đổi số; thả chuột / nhấc phím mới áp — áp ngay khi đang kéo thì chính thanh trượt cũng phóng theo, con trỏ lệch khỏi nút kéo.
 */
export function ZoomSlider() {
  const [value, setValue] = useState(zoomPref);
  const [applied, setApplied] = useState(zoomPref);
  const apply = (v: number) => {
    const z = Math.min(ZOOM_MAX, Math.max(ZOOM_MIN, v));
    setValue(z);
    if (z !== applied) { setZoomPref(z); setApplied(z); }
  };
  return (
    <div className="zoom-opt" data-testid="zoom-opt">
      <button type="button" className="icon-btn" aria-label="Thu nhỏ" title="Thu nhỏ" disabled={value <= ZOOM_MIN} onClick={() => apply(value - ZOOM_STEP)}>
        <Minus size={14} />
      </button>
      <input type="range" min={ZOOM_MIN} max={ZOOM_MAX} step={ZOOM_STEP} value={value} aria-label="Cỡ hiển thị" aria-valuetext={`${value}%`}
        data-testid="zoom-range"
        onChange={(e) => setValue(Number(e.target.value))}
        onPointerUp={(e) => apply(Number(e.currentTarget.value))}
        onKeyUp={(e) => apply(Number(e.currentTarget.value))}
        onBlur={(e) => apply(Number(e.currentTarget.value))} />
      <button type="button" className="icon-btn" aria-label="Phóng to" title="Phóng to" disabled={value >= ZOOM_MAX} onClick={() => apply(value + ZOOM_STEP)}>
        <Plus size={14} />
      </button>
      <button type="button" className={'zoom-val' + (value === 100 ? '' : ' is-changed')} data-testid="zoom-reset"
        title={value === 100 ? 'Cỡ mặc định' : 'Bấm để về 100%'} onClick={() => apply(100)}>{value}%</button>
    </div>
  );
}
