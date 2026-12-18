import { useEffect, useSyncExternalStore } from 'react';
import { getSession, subscribeSession } from './lib/session';
import { Login } from './screens/Login';
import { Shell } from './components/Shell';
import { ToastHost } from './components/ui';
import { StationApp } from './xuong/StationApp';
import { KhoApp } from './kho/KhoApp';
import { BanApp } from './ban/BanApp';

export function App() {
  // Màn hình tại trạm ở xưởng (274): xác thực bằng mã trạm, không cần tài khoản.
  if (window.location.hash.startsWith('#/xuong')) return <StationApp />;
  // Máy cầm tay của kho (307): xác thực bằng mã máy.
  if (window.location.hash.startsWith('#/kho')) return <KhoApp />;
  // Bán hàng hiện trường trên điện thoại (310): đăng nhập bằng tài khoản người dùng (quyền dms.field).
  if (window.location.hash.startsWith('#/ban')) return <BanApp />;
  return <Office />;
}

function Office() {
  const session = useSyncExternalStore(subscribeSession, getSession);
  useEffect(() => {
    if (session?.companyId) localStorage.setItem('erp.lastCompany', String(session.companyId));
  }, [session?.companyId]);
  return (
    <>
      {session ? session.companyId ? <Shell key={session.user.id} /> : <NoCompany /> : <Login />}
      <ToastHost />
    </>
  );
}

function NoCompany() {
  return (
    <div className="empty" style={{ marginTop: 120 }}>
      Tài khoản chưa được gán đơn vị nào. Liên hệ quản trị để được cấp quyền.
    </div>
  );
}
