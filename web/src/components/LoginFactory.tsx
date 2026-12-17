import { useState } from 'react';
import { Activity, Calculator, Factory, Package, Truck, Users } from 'lucide-react';
import factoryImage from '../assets/login-factory.webp';

const zones = [
  { name: 'Kế toán', title: 'Kế toán & tài chính', icon: Calculator, color: '#087857', x: 13, y: 42,
    description: 'Quản lý chứng từ, thu chi, ngân hàng, công nợ, sổ sách và báo cáo tài chính theo từng đơn vị.' },
  { name: 'Sản xuất', title: 'Điều hành sản xuất', icon: Factory, color: '#ba252d', x: 44, y: 34,
    description: 'Lập lệnh sản xuất, quản lý định mức nguyên vật liệu và theo dõi tiến độ, sản lượng, giá thành.' },
  { name: 'Kho vận', title: 'Quản lý kho vận', icon: Package, color: '#9d5606', x: 76, y: 36,
    description: 'Theo dõi nhập, xuất, tồn theo kho và vị trí. Quản lý lô hàng, số sê-ri và kiểm kê.' },
  { name: 'Phân phối', title: 'Bán hàng & phân phối', icon: Truck, color: '#6e3cba', x: 88, y: 55,
    description: 'Theo dõi đơn đặt hàng, khả năng đáp ứng, giao hàng và công nợ khách hàng.' },
  { name: 'Giám sát', title: 'Giám sát sản xuất', icon: Activity, color: '#0c639c', x: 54, y: 64,
    description: 'Theo dõi báo cáo hoàn thành, kết quả kiểm tra chất lượng và truy xuất lô sản xuất.' },
  { name: 'Nhân sự', title: 'Kết nối nhân sự & tiền lương', icon: Users, color: '#a92256', x: 25, y: 59,
    description: 'Tiếp nhận bảng lương và chi phí nhân sự để hạch toán vào sổ kế toán.' },
];

export function LoginFactory() {
  const [selected, setSelected] = useState(1);
  const zone = zones[selected];
  const ZoneIcon = zone.icon;

  return (
    <section className="login-factory" aria-labelledby="login-factory-title">
      <header className="login-factory-heading">
        <h1 id="login-factory-title">Mô hình nhà máy thông minh</h1>
        <p>Chọn một phân khu để khám phá cách ERP hỗ trợ nhà máy.</p>
      </header>
      <div className="login-factory-stage">
        <div className="login-factory-map">
          <img src={factoryImage} width={1536} height={1024} alt="Phối cảnh mặt cắt nhà máy với xưởng sản xuất, kho và bãi giao nhận" />
          {zones.map((item, i) => (
            <button type="button" key={item.name} className="login-factory-point"
              style={{ left: `${item.x}%`, top: `${item.y}%`, backgroundColor: item.color }}
              aria-label={item.title} aria-controls="login-factory-detail" aria-pressed={i === selected}
              title={item.title} onClick={() => setSelected(i)}>{i + 1}</button>
          ))}
        </div>
      </div>
      <div className="login-factory-detail" id="login-factory-detail" aria-live="polite">
        <span className="login-factory-detail-icon" style={{ color: zone.color, backgroundColor: `${zone.color}15` }}>
          <ZoneIcon size={20} aria-hidden="true" />
        </span>
        <div>
          <h2>{zone.title}</h2>
          <p>{zone.description}</p>
        </div>
      </div>
      <div className="login-factory-zones" role="group" aria-label="Phân khu nhà máy">
        {zones.map(({ name, icon: Icon, color }, i) => (
          <button type="button" key={name} aria-controls="login-factory-detail" aria-pressed={i === selected}
            onClick={() => setSelected(i)}>
            <Icon size={15} color={color} aria-hidden="true" /> {name}
          </button>
        ))}
      </div>
    </section>
  );
}
