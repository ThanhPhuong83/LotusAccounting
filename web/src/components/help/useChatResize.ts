import { pageRect, pageZoom, viewH, viewW } from '../../lib/theme';
import { useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';

type Size = { w: number; h: number };
const SIZE_KEY = 'erp.helpChat.size';
export const CHAT_MIN: Size = { w: 320, h: 380 };
const MAX_PRESET: Size = { w: 920, h: 900 };
/* Chừa thanh menu trên cùng (~52px) để phóng to / kéo cao không che menu. */
const TOP_GAP = 60;

function readSize(): Size | null {
  try {
    const v = JSON.parse(localStorage.getItem(SIZE_KEY) || 'null');
    return v && Number.isFinite(v.w) && Number.isFinite(v.h) ? { w: v.w, h: v.h } : null;
  } catch { return null; }
}

function storeSize(size: Size | null) {
  try {
    if (size) localStorage.setItem(SIZE_KEY, JSON.stringify(size));
    else localStorage.removeItem(SIZE_KEY);
  } catch { /* Kích thước vẫn dùng được trong phiên khi trình duyệt chặn bộ nhớ. */ }
}

/**
 * Kéo góc trên-trái để đổi kích thước hộp chat. Hộp neo theo right/bottom nên kéo sang trái / lên trên là to ra;
 * chiều tối đa = khoảng trống từ mép phải/dưới của hộp tới mép màn hình (không bao giờ tràn khỏi màn hình).
 */
export function useChatResize() {
  const panel = useRef<HTMLElement>(null);
  const [size, setSize] = useState<Size | null>(readSize);
  const [resizing, setResizing] = useState(false);
  // Chỉ là trạng thái nút Phóng to/Thu nhỏ; kéo hay bấm phím đổi cỡ là thôi "đang phóng to".
  const [maximized, setMaximized] = useState(false);
  const prevBeforeMax = useRef<Size | null>(null);
  const drag = useRef<{ id: number; x: number; y: number; start: Size } | null>(null);

  function limits(): Size {
    const box = panel.current ? pageRect(panel.current) : null;
    return { w: Math.max(CHAT_MIN.w, (box?.right ?? viewW()) - 8), h: Math.max(CHAT_MIN.h, (box?.bottom ?? viewH()) - TOP_GAP) };
  }
  function clamp(next: Size): Size {
    const max = limits();
    return { w: Math.round(Math.max(CHAT_MIN.w, Math.min(next.w, max.w))), h: Math.round(Math.max(CHAT_MIN.h, Math.min(next.h, max.h))) };
  }
  function currentSize(): Size {
    const box = panel.current ? pageRect(panel.current) : null;
    return { w: box?.width ?? 390, h: box?.height ?? 590 };
  }
  function commit(next: Size | null, persist = false) {
    const safe = next ? clamp(next) : null;
    setSize(safe);
    if (persist) storeSize(safe);
  }

  function onPointerDown(event: PointerEvent<HTMLElement>) {
    if (event.button !== 0 || !event.isPrimary) return;
    event.preventDefault();
    drag.current = { id: event.pointerId, x: event.clientX, y: event.clientY, start: currentSize() };
    prevBeforeMax.current = null;
    setMaximized(false);
    setResizing(true);
    event.currentTarget.setPointerCapture(event.pointerId);
  }
  function onPointerMove(event: PointerEvent<HTMLElement>) {
    const active = drag.current;
    if (!active || active.id !== event.pointerId) return;
    commit({ w: active.start.w - (event.clientX - active.x) / pageZoom(), h: active.start.h - (event.clientY - active.y) / pageZoom() });
  }
  function finish(event: PointerEvent<HTMLElement>) {
    const active = drag.current;
    if (!active || active.id !== event.pointerId) return;
    drag.current = null;
    setResizing(false);
    setSize((s) => { storeSize(s); return s; });
    if (event.currentTarget.hasPointerCapture(event.pointerId)) event.currentTarget.releasePointerCapture(event.pointerId);
  }
  function onKeyDown(event: KeyboardEvent<HTMLElement>) {
    if (!['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) return;
    event.preventDefault();
    setMaximized(false);
    const step = event.shiftKey ? 64 : 24, s = currentSize();
    commit({ w: s.w + (event.key === 'ArrowLeft' ? step : event.key === 'ArrowRight' ? -step : 0),
      h: s.h + (event.key === 'ArrowUp' ? step : event.key === 'ArrowDown' ? -step : 0) }, true);
  }


  function toggleMaximize() {
    if (maximized) {
      const back = prevBeforeMax.current;
      prevBeforeMax.current = null;
      setMaximized(false);
      commit(back, true);
    } else {
      prevBeforeMax.current = size;
      setMaximized(true);
      commit(MAX_PRESET, true);
    }
  }

  return {
    panel, size, resizing, maximized, toggleMaximize,
    reset: () => { prevBeforeMax.current = null; setMaximized(false); commit(null, true); },
    grip: { onPointerDown, onPointerMove, onPointerUp: finish, onPointerCancel: finish, onLostPointerCapture: finish, onKeyDown },
  };
}
