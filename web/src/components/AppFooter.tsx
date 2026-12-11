import { useEffect, useState } from 'react';
import { Building, CalendarCheck, Lock, Search, User, Wifi, WifiOff } from 'lucide-react';
import { get } from '../lib/api';
import { fmtDate } from '../lib/format';
import { can, currentCompany, getSession } from '../lib/session';

type Period = { month: number; is_locked: boolean };

/** Phiên bản + năm bản quyền (dùng cả ở trang đăng nhập). */
export function AppCredit() {
  const built = new Date(__BUILD_TIME__);
  return (
    <span className="foot-credit" title={`Bản dựng ${built.toLocaleString('vi-VN')}`}>
      © {new Date().getFullYear()} Scarlet Sails ERP · Phiên bản {__APP_VERSION__}
    </span>
  );
}

/**
 * Thanh trạng thái cuối màn hình: đơn vị đang làm việc (mã, tên, MST), ngày bắt đầu dùng phần mềm, tình trạng khoá sổ năm nay, người đăng nhập; kết nối máy chủ
 * (hỏi /api/ping mỗi phút và theo sự kiện mạng của trình duyệt), phím tắt tìm nhanh, phiên bản. companyVer đổi khi chọn đơn vị khác.
 */
export function AppFooter({ companyVer }: { companyVer: number }) {
  const s = getSession();
  const company = currentCompany();
  const year = new Date().getFullYear();
  const [lockedTo, setLockedTo] = useState<number | null | undefined>(undefined);
  const [online, setOnline] = useState(true);

  useEffect(() => {
    if (!company || !can('voucher.view')) return setLockedTo(undefined);
    let alive = true;
    const load = () => get<Period[]>('/periods', { year }).then(
      (ps) => alive && setLockedTo(ps.filter((p) => p.is_locked).reduce<number | null>((m, p) => Math.max(m ?? 0, p.month), null)),
      () => alive && setLockedTo(undefined));
    load();
    const t = window.setInterval(load, 5 * 60_000);
    return () => {
      alive = false;
      window.clearInterval(t);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [company?.id, companyVer, year]);

  useEffect(() => {
    let alive = true;
    const ping = () => {
      if (!navigator.onLine) return setOnline(false);
      const ctl = new AbortController();
      const t = window.setTimeout(() => ctl.abort(), 8000);
      fetch('/api/ping', { signal: ctl.signal, cache: 'no-store' })
        .then((r) => alive && setOnline(r.ok), () => alive && setOnline(false))
        .finally(() => window.clearTimeout(t));
    };
    ping();
    const t = window.setInterval(ping, 60_000);
    window.addEventListener('online', ping);
    window.addEventListener('offline', ping);
    return () => {
      alive = false;
      window.clearInterval(t);
      window.removeEventListener('online', ping);
      window.removeEventListener('offline', ping);
    };
  }, []);

  return (
    <footer className="app-footer" data-testid="app-footer">
      {company && (
        <span className="foot-item" title="Đơn vị đang làm việc">
          <Building size={12} /> <b>{company.code}</b> – {company.name}{company.tax_code ? ` · MST ${company.tax_code}` : ''}
        </span>
      )}
      {company && (
        <span className="foot-item foot-wide" title="Ngày bắt đầu dùng phần mềm (số dư đầu kỳ)">
          <CalendarCheck size={12} /> Bắt đầu dùng {fmtDate(company.start_date)}
        </span>
      )}
      {lockedTo !== undefined && (
        <a className="foot-item foot-wide foot-link" href="#/gl/periods" title="Tháng đã khoá sổ không thêm / sửa chứng từ được — bấm để mở Khoá sổ kỳ kế toán">
          <Lock size={12} /> {lockedTo ? `Đã khoá sổ đến tháng ${String(lockedTo).padStart(2, '0')}/${year}` : `Chưa khoá sổ tháng nào năm ${year}`}
        </a>
      )}
      {s && (
        <span className="foot-item foot-wide" title="Người đăng nhập">
          <User size={12} /> {s.user.full_name}{s.user.is_admin ? ' (quản trị)' : ''}
        </span>
      )}
      <span className="grow" />
      <span className={'foot-item ' + (online ? 'foot-ok' : 'foot-err')} role="status" data-testid="foot-conn"
        title={online ? 'Đang kết nối máy chủ' : 'Không kết nối được máy chủ — số liệu chưa lưu có thể bị mất, kiểm tra mạng'}>
        {online ? <Wifi size={12} /> : <WifiOff size={12} />} {online ? 'Đã kết nối' : 'Mất kết nối máy chủ'}
      </span>
      <span className="foot-item foot-wide"><Search size={12} /> <kbd>Ctrl K</kbd> tìm chức năng</span>
      <AppCredit />
    </footer>
  );
}
