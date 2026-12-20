import { pageRect, viewH } from '../lib/theme';
import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { createPortal } from 'react-dom';
import { CalendarDays, ChevronDown } from 'lucide-react';
import { fmtDate, fmtMoney, parseDateVN, parseMoney, plain } from '../lib/format';

/* ---------------- Ô ngày dd/MM/yyyy ---------------- */
export function DateInput(props: {
  value: string | null | undefined; // yyyy-MM-dd
  onChange: (v: string | null) => void;
  id?: string;
  disabled?: boolean;
  className?: string;
  autoFocus?: boolean;
}) {
  const [text, setText] = useState(fmtDate(props.value));
  const [bad, setBad] = useState(false);
  const pickerRef = useRef<HTMLInputElement>(null);
  useEffect(() => {
    setText(fmtDate(props.value));
    setBad(false);
  }, [props.value]);
  const commit = () => {
    if (!text.trim()) {
      props.onChange(null);
      return;
    }
    const iso = parseDateVN(text);
    if (iso) {
      setBad(false);
      setText(fmtDate(iso));
      if (iso !== props.value) props.onChange(iso);
    } else setBad(true);
  };
  return (
    <span className={'date-input ' + (props.className ?? '') + (bad ? ' is-bad' : '')}>
      <input
        id={props.id}
        className="inp"
        value={text}
        placeholder="dd/mm/yyyy"
        disabled={props.disabled}
        autoFocus={props.autoFocus}
        onChange={(e) => setText(e.target.value)}
        onBlur={commit}
        onKeyDown={(e) => e.key === 'Enter' && commit()}
        title={bad ? 'Ngày không hợp lệ (dd/mm/yyyy)' : undefined}
      />
      <button
        type="button"
        className="date-btn"
        tabIndex={-1}
        disabled={props.disabled}
        onClick={() => pickerRef.current?.showPicker?.()}
        aria-label="Chọn ngày"
      >
        <CalendarDays size={15} />
      </button>
      <input
        ref={pickerRef}
        type="date"
        className="date-native"
        tabIndex={-1}
        aria-hidden="true"
        value={props.value ?? ''}
        onChange={(e) => e.target.value && props.onChange(e.target.value)}
      />
    </span>
  );
}

/* ---------------- Ô tháng: Tháng / Năm ---------------- */
/**
 * Chọn tháng bằng hai ô chọn (01–12 và năm) thay `input type=month` của trình duyệt — ô đó hiện theo ngôn ngữ trình duyệt
 * ("December 2026" trên máy tiếng Anh). Giá trị 'yyyy-MM'; `min` chặn tháng trước mốc.
 */
export function MonthInput(props: {
  value: string; // yyyy-MM
  onChange: (v: string) => void;
  min?: string;
  disabled?: boolean;
  testId?: string;
  label?: string;
}) {
  const [y, m] = (props.value || '').split('-').map(Number);
  const now = new Date().getFullYear();
  const [minY, minM] = (props.min || '').split('-').map(Number);
  const years = useMemo(() => {
    const set = new Set<number>();
    for (let k = now - 10; k <= now + 2; k++) set.add(k);
    if (y) set.add(y);
    return [...set].filter((k) => !minY || k >= minY).sort((a, b) => a - b);
  }, [now, y, minY]);
  const emit = (yy: number, mm: number) => {
    if (minY && (yy < minY || (yy === minY && mm < minM))) mm = minM;
    props.onChange(`${yy}-${String(mm).padStart(2, '0')}`);
  };
  const label = props.label ?? 'Tháng';
  return (
    <span className="month-input" data-testid={props.testId}>
      <select className="inp" aria-label={label} value={m || ''} disabled={props.disabled} onChange={(e) => emit(y || now, Number(e.target.value))}>
        {!m && <option value="">--</option>}
        {Array.from({ length: 12 }, (_, i) => i + 1).map((k) => (
          <option key={k} value={k} disabled={!!minY && (y || now) === minY && k < minM}>{String(k).padStart(2, '0')}</option>
        ))}
      </select>
      <span className="muted">/</span>
      <select className="inp" aria-label={`${label} — năm`} value={y || ''} disabled={props.disabled} onChange={(e) => emit(Number(e.target.value), m || 1)}>
        {!y && <option value="">----</option>}
        {years.map((k) => <option key={k} value={k}>{k}</option>)}
      </select>
    </span>
  );
}

/* ---------------- Ô số tiền ---------------- */
export function MoneyInput(props: {
  value: number | null | undefined;
  onChange: (v: number | null) => void;
  decimals?: number;
  disabled?: boolean;
  className?: string;
  placeholder?: string;
  autoFocus?: boolean;
  /** Tên cho trình đọc màn hình khi ô không nằm trong <label> (vd ô trong bảng sửa trực tiếp). */
  ariaLabel?: string;
}) {
  const [focus, setFocus] = useState(false);
  const [text, setText] = useState('');
  const show = focus ? text : fmtMoney(props.value, props.decimals ?? 0);
  return (
    <input
      className={'inp num ' + (props.className ?? '')}
      value={show}
      disabled={props.disabled}
      placeholder={props.placeholder}
      autoFocus={props.autoFocus}
      aria-label={props.ariaLabel}
      inputMode="decimal"
      onFocus={(e) => {
        setFocus(true);
        setText(fmtMoney(props.value, props.decimals ?? 0));
        requestAnimationFrame(() => e.target.select());
      }}
      onChange={(e) => {
        setText(e.target.value);
        props.onChange(parseMoney(e.target.value));
      }}
      onBlur={() => setFocus(false)}
    />
  );
}

/* ---------------- Ô chọn có gõ tìm ---------------- */
/** value: giá trị lưu (id hoặc mã); code: mã hiển thị/tìm nếu khác value. */
export type ComboOption = { value: string; label: string; code?: string; sub?: string; disabled?: boolean };

export function Combo(props: {
  value: string | null | undefined;
  options: ComboOption[];
  onChange: (v: string | null, opt?: ComboOption) => void;
  placeholder?: string;
  disabled?: boolean;
  className?: string;
  /** Hiện giá trị (mã) trong ô thay vì nhãn đầy đủ. */
  showValue?: boolean;
  allowClear?: boolean;
  autoFocus?: boolean;
  dropdownWidth?: number;
  id?: string;
  /** Tên cho trình đọc màn hình khi ô không nằm trong <label>. */
  ariaLabel?: string;
}) {
  const [open, setOpen] = useState(false);
  const [q, setQ] = useState('');
  const [hi, setHi] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const [rect, setRect] = useState<ReturnType<typeof pageRect> | null>(null);
  const listId = useId();

  const selected = props.options.find((o) => o.value === props.value);
  const display = selected ? (props.showValue ? selected.code ?? selected.value : selected.label) : props.value ?? '';

  const filtered = useMemo(() => {
    const t = plain(q.trim());
    const list = t
      ? props.options.filter((o) => plain(o.code ?? o.value).startsWith(t) || plain(o.label).includes(t) || plain(o.sub).includes(t))
      : props.options;
    return list.slice(0, 300);
  }, [q, props.options]);

  // Hàm đóng mới nhất cho trình nghe sự kiện (tránh giữ q/filtered cũ).
  const closeRef = useRef<(pick: boolean) => void>(() => undefined);

  useEffect(() => {
    if (!open) return;
    const place = () => inputRef.current && setRect(pageRect(inputRef.current));
    place();
    const onDoc = (e: MouseEvent) => {
      const t = e.target as Node;
      if (!inputRef.current?.parentElement?.contains(t) && !listRef.current?.contains(t)) closeRef.current(false);
    };
    window.addEventListener('mousedown', onDoc);
    window.addEventListener('resize', place);
    window.addEventListener('scroll', place, true);
    return () => {
      window.removeEventListener('mousedown', onDoc);
      window.removeEventListener('resize', place);
      window.removeEventListener('scroll', place, true);
    };
  }, [open]);

  useEffect(() => {
    listRef.current?.querySelector('.is-hi')?.scrollIntoView({ block: 'nearest' });
  }, [hi]);

  function openList() {
    if (props.disabled) return;
    setQ('');
    const idx = props.options.findIndex((o) => o.value === props.value);
    setHi(Math.max(0, idx));
    setOpen(true);
  }

  function close(pickHighlighted: boolean) {
    if (pickHighlighted) {
      const o = filtered[hi];
      if (o && !o.disabled) props.onChange(o.value, o);
    } else if (q.trim()) {
      // Gõ đúng mã rồi rời ô → nhận luôn.
      const exact = props.options.find((o) => plain(o.code ?? o.value) === plain(q.trim()) && !o.disabled);
      if (exact) props.onChange(exact.value, exact);
    }
    setOpen(false);
    setQ('');
  }

  closeRef.current = close;

  function onKey(e: KeyboardEvent<HTMLInputElement>) {
    if (!open) {
      if (e.key === 'ArrowDown' || e.key === 'F4') {
        e.preventDefault();
        openList();
      }
      return;
    }
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      setHi((h) => Math.min(filtered.length - 1, h + 1));
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      setHi((h) => Math.max(0, h - 1));
    } else if (e.key === 'Enter') {
      e.preventDefault();
      close(true);
    } else if (e.key === 'Escape') {
      e.stopPropagation();
      e.preventDefault();
      setOpen(false);
      setQ('');
    } else if (e.key === 'Tab') {
      if (q.trim() && filtered[hi]) close(true);
      else close(false);
    }
  }

  return (
    <span className={'combo ' + (props.className ?? '')}>
      <input
        id={props.id}
        ref={inputRef}
        aria-label={props.ariaLabel}
        className="inp"
        value={open ? q : display}
        placeholder={open ? display || props.placeholder : props.placeholder}
        disabled={props.disabled}
        autoFocus={props.autoFocus}
        role="combobox"
        aria-expanded={open}
        aria-controls={listId}
        title={selected ? `${selected.code ?? selected.value} — ${selected.label}` : undefined}
        onClick={() => (open ? undefined : openList())}
        onChange={(e) => {
          if (!open) openList();
          setQ(e.target.value);
          setHi(0);
        }}
        onKeyDown={onKey}
      />
      {props.allowClear && props.value && !props.disabled ? (
        <button type="button" className="combo-clear" tabIndex={-1} onClick={() => props.onChange(null)} aria-label="Xoá chọn">
          ×
        </button>
      ) : (
        <ChevronDown size={14} className="combo-caret" onClick={() => (open ? setOpen(false) : openList())} />
      )}
      {open &&
        rect &&
        createPortal(
          <div
            ref={listRef}
            id={listId}
            className="combo-list"
            role="listbox"
            style={{
              left: rect.left,
              top: rect.bottom + 2 + 320 > viewH() && rect.top > 340 ? rect.top - 322 : rect.bottom + 2,
              minWidth: Math.max(rect.width, props.dropdownWidth ?? 300),
            }}
          >
            {filtered.length === 0 && <div className="combo-empty">Không tìm thấy</div>}
            {filtered.map((o, i) => (
              <div
                key={o.value}
                role="option"
                aria-selected={o.value === props.value}
                className={'combo-opt' + (i === hi ? ' is-hi' : '') + (o.disabled ? ' is-disabled' : '') + (o.value === props.value ? ' is-sel' : '')}
                onMouseEnter={() => setHi(i)}
                onMouseDown={(e) => {
                  e.preventDefault();
                  if (o.disabled) return;
                  props.onChange(o.value, o);
                  setOpen(false);
                  setQ('');
                }}
              >
                <span className="combo-code">{o.code ?? o.value}</span>
                <span className="combo-label">{o.label}</span>
                {o.sub && <span className="combo-sub">{o.sub}</span>}
              </div>
            ))}
          </div>,
          document.body,
        )}
    </span>
  );
}
