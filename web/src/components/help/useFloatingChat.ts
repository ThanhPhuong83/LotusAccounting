import { pageRect, pageZoom, viewH, viewW } from '../../lib/theme';
import { useLayoutEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';

type Position = { right: number; bottom: number };
const POSITION_KEY = 'erp.helpChat.position';

function readPosition(): Position | null {
  try {
    const value = JSON.parse(localStorage.getItem(POSITION_KEY) || 'null');
    return value && Number.isFinite(value.right) && Number.isFinite(value.bottom)
      ? { right: value.right, bottom: value.bottom } : null;
  } catch { return null; }
}

/** Hộp chat hướng dẫn (239): kéo nút / thanh tiêu đề để di chuyển (chuột, cảm ứng, Alt + phím mũi tên); luôn nằm trong màn hình. */
export function useFloatingChat(open: boolean) {
  const root = useRef<HTMLDivElement>(null);
  const [position, setPosition] = useState<Position | null>(readPosition);
  const current = useRef(position);
  const drag = useRef<{ id: number; x: number; y: number; start: Position; moved: boolean } | null>(null);
  const suppressClick = useRef(false);
  const [dragging, setDragging] = useState(false);

  function clamp(next: Position): Position {
    const box = root.current ? pageRect(root.current) : null;
    return {
      right: Math.max(4, Math.min(next.right, viewW() - (box?.width ?? 52) - 8)),
      bottom: Math.max(4, Math.min(next.bottom, viewH() - (box?.height ?? 52) - 8)),
    };
  }
  function commit(next: Position, persist = false) {
    const safe = clamp(next);
    current.current = safe;
    setPosition(safe);
    if (persist) {
      try { localStorage.setItem(POSITION_KEY, JSON.stringify(safe)); } catch { /* trình duyệt chặn bộ nhớ: vẫn di chuyển được trong phiên */ }
    }
  }
  function origin(): Position {
    const box = pageRect(root.current!);
    return { right: viewW() - box.right, bottom: viewH() - box.bottom };
  }
  useLayoutEffect(() => {
    const fit = () => { if (current.current) commit(current.current, true); };
    fit();
    window.addEventListener('resize', fit);
    return () => window.removeEventListener('resize', fit);
    // Vị trí và cỡ hộp đọc từ ref, kể cả sau khi mở / đóng.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  function onPointerDown(event: PointerEvent<HTMLButtonElement>) {
    if (event.button !== 0 || !event.isPrimary) return;
    suppressClick.current = false;
    drag.current = { id: event.pointerId, x: event.clientX, y: event.clientY, start: origin(), moved: false };
    event.currentTarget.setPointerCapture(event.pointerId);
  }
  function onPointerMove(event: PointerEvent<HTMLButtonElement>) {
    const active = drag.current;
    if (!active || active.id !== event.pointerId) return;
    const dx = (event.clientX - active.x) / pageZoom(), dy = (event.clientY - active.y) / pageZoom();
    if (!active.moved && Math.hypot(dx, dy) < 6) return;
    active.moved = true;
    suppressClick.current = true;
    setDragging(true);
    commit({ right: active.start.right - dx, bottom: active.start.bottom - dy });
  }
  function finish(event: PointerEvent<HTMLButtonElement>) {
    const active = drag.current;
    if (!active || active.id !== event.pointerId) return;
    drag.current = null;
    setDragging(false);
    if (active.moved && current.current) commit(current.current, true);
    if (event.type === 'pointercancel') suppressClick.current = false;
    if (event.currentTarget.hasPointerCapture(event.pointerId)) event.currentTarget.releasePointerCapture(event.pointerId);
  }
  function onKeyDown(event: KeyboardEvent<HTMLButtonElement>) {
    suppressClick.current = false;
    if (!event.altKey || !['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) return;
    event.preventDefault();
    const step = event.shiftKey ? 32 : 16, start = origin();
    commit({ right: start.right + (event.key === 'ArrowLeft' ? step : event.key === 'ArrowRight' ? -step : 0),
      bottom: start.bottom + (event.key === 'ArrowUp' ? step : event.key === 'ArrowDown' ? -step : 0) }, true);
  }
  return {
    root, dragging, style: position ?? undefined,
    move: { onPointerDown, onPointerMove, onPointerUp: finish, onPointerCancel: finish, onLostPointerCapture: finish, onKeyDown },
    consumeDragClick: () => { const moved = suppressClick.current; suppressClick.current = false; return moved; },
  };
}
