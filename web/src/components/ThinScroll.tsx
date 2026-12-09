import { useCallback, useEffect, useId, useRef, useState, type KeyboardEvent, type PointerEvent, type ReactNode } from 'react';

const PAD = 6;

/**
 * Vùng cuộn dọc có thanh cuộn mảnh: một vạch kẻ (phần đã cuộn qua tô đậm) và một núm tròn kéo lên xuống.
 * Lăn chuột / cảm ứng vẫn cuộn như thường; bấm lên vạch để nhảy tới vị trí; núm nhận phím ↑ ↓ PageUp PageDown Home End.
 */
export function ThinScroll({ className, viewClassName, label, mark, knob: KNOB = 22, children }: {
  className?: string;
  viewClassName?: string;
  label: string;
  mark?: ReactNode;
  /** Đường kính núm (px). */
  knob?: number;
  children: ReactNode;
}) {
  const id = useId();
  const view = useRef<HTMLDivElement>(null);
  const content = useRef<HTMLDivElement>(null);
  const drag = useRef<{ y: number; top: number } | null>(null);
  const [m, setM] = useState({ show: false, pos: 0, track: 0, pct: 0 });

  const measure = useCallback(() => {
    const el = view.current;
    if (!el) return;
    const max = el.scrollHeight - el.clientHeight;
    const track = Math.max(0, el.clientHeight - KNOB - PAD * 2);
    const ratio = max > 0 ? Math.min(1, Math.max(0, el.scrollTop / max)) : 0;
    setM((o) => {
      const n = { show: max > 1, pos: ratio * track, track, pct: Math.round(ratio * 100) };
      return o.show === n.show && o.pos === n.pos && o.track === n.track ? o : n;
    });
  }, [KNOB]);

  useEffect(() => {
    measure();
    const ro = new ResizeObserver(measure);
    if (view.current) ro.observe(view.current);
    if (content.current) ro.observe(content.current);
    return () => ro.disconnect();
  }, [measure]);

  const scrollToRatio = (r: number, smooth: boolean) => {
    const el = view.current;
    if (!el) return;
    el.scrollTo({ top: Math.min(1, Math.max(0, r)) * (el.scrollHeight - el.clientHeight), behavior: smooth ? 'smooth' : 'auto' });
  };

  function onKnobDown(e: PointerEvent<HTMLButtonElement>) {
    e.preventDefault();
    e.stopPropagation();
    e.currentTarget.setPointerCapture(e.pointerId);
    drag.current = { y: e.clientY, top: m.pos };
  }
  function onKnobMove(e: PointerEvent<HTMLButtonElement>) {
    if (!drag.current || m.track <= 0) return;
    scrollToRatio((drag.current.top + e.clientY - drag.current.y) / m.track, false);
  }
  function onKnobUp(e: PointerEvent<HTMLButtonElement>) {
    drag.current = null;
    if (e.currentTarget.hasPointerCapture(e.pointerId)) e.currentTarget.releasePointerCapture(e.pointerId);
  }
  function onTrackDown(e: PointerEvent<HTMLDivElement>) {
    if (m.track <= 0) return;
    const box = e.currentTarget.getBoundingClientRect();
    scrollToRatio((e.clientY - box.top - PAD - KNOB / 2) / m.track, true);
  }
  function onKey(e: KeyboardEvent<HTMLButtonElement>) {
    const el = view.current;
    if (!el) return;
    const page = el.clientHeight * 0.85;
    const by: Record<string, number> = { ArrowUp: -40, ArrowDown: 40, PageUp: -page, PageDown: page };
    if (e.key in by) el.scrollBy({ top: by[e.key], behavior: 'smooth' });
    else if (e.key === 'Home') scrollToRatio(0, true);
    else if (e.key === 'End') scrollToRatio(1, true);
    else return;
    e.preventDefault();
  }

  return (
    <div className={'tscroll' + (className ? ' ' + className : '')}>
      <div id={id} className={'tscroll-view' + (viewClassName ? ' ' + viewClassName : '')} ref={view} onScroll={measure}>
        <div ref={content}>{children}</div>
      </div>
      {m.show && (
        <div className="tscroll-track" onPointerDown={onTrackDown}>
          <span className="tscroll-line" />
          <span className="tscroll-fill" style={{ top: PAD, height: m.pos + KNOB / 2 }} />
          <button
            type="button"
            className="tscroll-knob"
            style={{ top: PAD + m.pos, width: KNOB, height: KNOB, marginLeft: -KNOB / 2 }}
            role="scrollbar"
            aria-controls={id}
            aria-orientation="vertical"
            aria-label={label}
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={m.pct}
            title={label}
            onPointerDown={onKnobDown}
            onPointerMove={onKnobMove}
            onPointerUp={onKnobUp}
            onPointerCancel={onKnobUp}
            onKeyDown={onKey}
          >
            {mark}
          </button>
        </div>
      )}
    </div>
  );
}
