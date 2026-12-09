import { useEffect, useRef, useState, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { AlertTriangle, CheckCircle2, Info, X } from 'lucide-react';

/* ---------------- Hộp thoại ---------------- */
export function Dialog(props: {
  title: ReactNode;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  width?: number | string;
  bodyClass?: string;
}) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && ref.current && isTopDialog(ref.current)) {
        e.stopPropagation();
        props.onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [props]);
  return (
    <div className="dlg-backdrop">
      <div className="dlg" ref={ref} style={{ width: props.width ?? 560 }} role="dialog" aria-modal="true">
        <div className="dlg-head">
          <div className="dlg-title">{props.title}</div>
          <button className="icon-btn" onClick={props.onClose} title="Đóng (Esc)" aria-label="Đóng">
            <X size={18} />
          </button>
        </div>
        <div className={'dlg-body ' + (props.bodyClass ?? '')}>{props.children}</div>
        {props.footer && <div className="dlg-foot">{props.footer}</div>}
      </div>
    </div>
  );
}

function isTopDialog(el: HTMLElement) {
  const all = document.querySelectorAll('.dlg');
  return all[all.length - 1] === el;
}

/* ---------------- Thông báo nhanh ---------------- */
type ToastKind = 'ok' | 'error' | 'info' | 'warn';
type ToastItem = { id: number; kind: ToastKind; text: string };
let pushToast: ((t: ToastItem) => void) | null = null;
let seq = 0;

export function toast(text: string, kind: ToastKind = 'ok') {
  pushToast?.({ id: ++seq, kind, text });
}

export function ToastHost() {
  const [items, setItems] = useState<ToastItem[]>([]);
  useEffect(() => {
    pushToast = (t) => {
      setItems((l) => [...l, t]);
      setTimeout(() => setItems((l) => l.filter((x) => x.id !== t.id)), t.kind === 'error' || t.kind === 'warn' ? 8000 : 3500);
    };
    let lastCut = 0;
    const onCut = (e: Event) => {
      if (Date.now() - lastCut < 8000) return;
      lastCut = Date.now();
      const n = Number((e as CustomEvent<number>).detail).toLocaleString('vi-VN');
      toast(`Kết quả quá nhiều — chỉ hiện ${n} dòng. Thu hẹp khoảng ngày hoặc thêm điều kiện lọc để xem đủ số liệu.`, 'warn');
    };
    window.addEventListener('erp:truncated', onCut);
    return () => {
      pushToast = null;
      window.removeEventListener('erp:truncated', onCut);
    };
  }, []);
  return (
    <div className="toasts" aria-live="polite">
      {items.map((t) => (
        <div key={t.id} className={'toast toast-' + t.kind}>
          {t.kind === 'ok' ? <CheckCircle2 size={18} /> : t.kind === 'error' || t.kind === 'warn' ? <AlertTriangle size={18} /> : <Info size={18} />}
          <span>{t.text}</span>
        </div>
      ))}
    </div>
  );
}

/* ---------------- Xác nhận ---------------- */
export function confirmDialog(message: ReactNode, opts: { title?: string; okText?: string; cancelText?: string; danger?: boolean } = {}): Promise<boolean> {
  return new Promise((resolve) => {
    const host = document.createElement('div');
    document.body.appendChild(host);
    const root = createRoot(host);
    const done = (v: boolean) => {
      root.unmount();
      host.remove();
      resolve(v);
    };
    root.render(
      <Dialog
        title={opts.title ?? 'Xác nhận'}
        onClose={() => done(false)}
        width={420}
        footer={
          <>
            <button className="btn" onClick={() => done(false)}>{opts.cancelText ?? 'Huỷ'}</button>
            <button className={'btn ' + (opts.danger ? 'btn-danger' : 'btn-primary')} autoFocus onClick={() => done(true)}>
              {opts.okText ?? 'Đồng ý'}
            </button>
          </>
        }
      >
        <div className="confirm-text">{message}</div>
      </Dialog>,
    );
  });
}

/* ---------------- Trạng thái ---------------- */
export function Empty({ text = 'Không có dữ liệu' }: { text?: string }) {
  return <div className="empty">{text}</div>;
}

export function Spinner() {
  return <span className="spinner" aria-label="Đang tải" />;
}
