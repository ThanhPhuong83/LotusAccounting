import { useEffect, useRef, useState, type CSSProperties, type KeyboardEvent, type PointerEvent } from 'react';
import { Activity, Calculator, Factory, Orbit, Package, Pause, Play, RotateCcw, Truck, Users } from 'lucide-react';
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
  const [playing, setPlaying] = useState(() => !window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  const [tilt, setTilt] = useState({ x: 0, y: 0 });
  const [dragging, setDragging] = useState(false);
  const animated = useRef<HTMLDivElement>(null);
  const drag = useRef<{ id: number; x: number; y: number } | null>(null);
  const zone = zones[selected];
  const ZoneIcon = zone.icon;

  useEffect(() => {
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const onMotionChange = () => {
      if (reducedMotion.matches) setPlaying(false);
    };
    reducedMotion.addEventListener('change', onMotionChange);
    return () => reducedMotion.removeEventListener('change', onMotionChange);
  }, []);

  function adjustTilt(x: number, y: number) {
    setPlaying(false);
    setTilt((position) => ({
      x: Math.min(11, Math.max(-11, position.x + x)),
      y: Math.min(17, Math.max(-17, position.y + y)),
    }));
  }

  function pointerDown(e: PointerEvent<HTMLDivElement>) {
    if (e.button !== 0 || drag.current || (e.target as Element).closest('button')) return;
    drag.current = { id: e.pointerId, x: e.clientX, y: e.clientY };
    e.currentTarget.setPointerCapture(e.pointerId);
  }

  function pointerMove(e: PointerEvent<HTMLDivElement>) {
    const start = drag.current;
    if (e.pointerId !== start?.id) return;
    const dx = e.clientX - start.x;
    const dy = e.clientY - start.y;
    if (!dx && !dy) return;
    setDragging(true);
    adjustTilt(-dy * 0.075, dx * 0.085);
    start.x = e.clientX;
    start.y = e.clientY;
  }

  function pointerUp(e: PointerEvent<HTMLDivElement>) {
    if (e.pointerId !== drag.current?.id) return;
    drag.current = null;
    setDragging(false);
  }

  function keyDown(e: KeyboardEvent<HTMLDivElement>) {
    if (e.target !== e.currentTarget) return;
    const x = (Number(e.key === 'ArrowUp') - Number(e.key === 'ArrowDown')) * 4;
    const y = (Number(e.key === 'ArrowRight') - Number(e.key === 'ArrowLeft')) * 5;
    if (!x && !y) return;
    e.preventDefault();
    adjustTilt(x, y);
  }

  function reset() {
    setPlaying(false);
    setTilt({ x: 0, y: 0 });
    animated.current?.getAnimations().forEach((animation) => { animation.currentTime = 0; });
  }

  return (
    <section className="login-factory" aria-labelledby="login-factory-title">
      <header className="login-factory-heading">
        <h1 id="login-factory-title">Nhà máy thông minh</h1>
        <p>Kéo để nghiêng phối cảnh hoặc chọn một phân khu để khám phá.</p>
      </header>
      <div className="login-factory-stage">
        <div className="login-factory-surface" data-dragging={dragging} tabIndex={0}
          role="group" aria-label="Phối cảnh nhà máy. Dùng phím mũi tên để nghiêng ảnh."
          onPointerDown={pointerDown} onPointerMove={pointerMove} onPointerUp={pointerUp}
          onPointerCancel={pointerUp} onLostPointerCapture={pointerUp} onKeyDown={keyDown}
          style={{ '--factory-pitch': `${tilt.x}deg`, '--factory-yaw': `${tilt.y}deg` } as CSSProperties}>
          <div ref={animated} className="login-factory-map" data-playing={playing}>
            <img src={factoryImage} width={1536} height={1024}
              alt="Phối cảnh mặt cắt nhà máy với xưởng sản xuất, kho và bãi giao nhận" draggable={false} />
            {zones.map((item, i) => (
              <button type="button" key={item.name} className="login-factory-point"
                style={{ left: `${item.x}%`, top: `${item.y}%`, backgroundColor: item.color }}
                aria-label={item.title} aria-controls="login-factory-detail" aria-pressed={i === selected}
                title={item.title} onClick={() => setSelected(i)}>{i + 1}</button>
            ))}
          </div>
        </div>
      </div>
      <div className="login-factory-panel">
        <div className="login-factory-controls" role="group" aria-label="Điều khiển phối cảnh">
          <Orbit size={16} aria-hidden="true" />
          <button type="button" onClick={() => setPlaying((value) => !value)}>
            {playing ? <Pause size={14} aria-hidden="true" /> : <Play size={14} aria-hidden="true" />}
            {playing ? 'Tạm dừng' : 'Phát chuyển động'}
          </button>
          <button type="button" title="Về góc nhìn ban đầu" aria-label="Về góc nhìn ban đầu" onClick={reset}>
            <RotateCcw size={15} aria-hidden="true" />
          </button>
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
      </div>
    </section>
  );
}
