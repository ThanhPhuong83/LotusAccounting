namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một ca của trung tâm trong một ngày (giờ Việt Nam): khoảng ca, giờ nghỉ cụ thể, hoặc số phút nghỉ chia đều khi không khai giờ nghỉ.</summary>
/// <param name="Lanes">Số làn (máy) chạy trong ca — khung làm thêm khai số máy (298); null = mọi máy. Làn số k ≥ Lanes không làm trong ca này.</param>
public sealed record ShiftWindow(string Code, Span Window, int BreakMinutes, IReadOnlyList<Span>? Breaks = null, int? Lanes = null)
{
    /// <summary>Các khoảng làm được và tỷ lệ phút làm / phút đồng hồ (nghỉ không có giờ cụ thể thì chia đều cả ca).</summary>
    public IEnumerable<(Span Part, double Rate)> Parts()
    {
        if (Breaks is { Count: > 0 } bs)
        {
            var t = Window.Start;
            foreach (var b in bs.Where(b => b.End > Window.Start && b.Start < Window.End).OrderBy(b => b.Start))
            {
                if (b.Start > t) yield return (new Span(t, b.Start), 1);
                if (b.End > t) t = b.End;
            }
            if (Window.End > t) yield return (new Span(t, Window.End), 1);
            yield break;
        }
        var len = Window.Minutes;
        if (len > 0 && BreakMinutes < len) yield return (Window, (len - BreakMinutes) / len);
    }
}

/// <summary>
/// Công đoạn đưa vào xếp giờ, ca: thứ tự xếp của chuỗi (nhỏ trước), công đoạn liền trước trong chuỗi, số làn (máy) dùng, giờ máy từng ngày theo lịch ngày (269).
/// </summary>
/// <param name="RunStart">Đang chạy ở trạm (291): giờ bắt đầu lượt sớm nhất còn mở; null = chưa chạy.</param>
/// <param name="ElapsedMinutes">Phút máy đã chạy của các lượt còn mở (cộng các trạm, bỏ lúc tạm dừng) — chưa báo số nên chưa trừ vào giờ còn lại của lịch ngày.</param>
/// <param name="PinAt">Giờ bắt đầu người lập lịch đã ghim trên bảng giờ, ca (293); null = xếp tự động.</param>
/// <param name="PinnedAt">Lúc ghim: ghim trước giữ chỗ, ghim sau trùng giờ thì lấy giờ trống kế tiếp.</param>
/// <param name="PinOverlap">Ghim cho chồng (299): đặt đúng giờ ghim dù máy đã có việc, không giữ chỗ — việc khác không dời.</param>
/// <param name="Group">Nhóm chuẩn bị (301: khuôn, màu, cỡ); null = không đổi giờ chuẩn bị theo thứ tự (không gắn nhóm, hoặc đã chuẩn bị xong — đã báo số / đang chạy).</param>
/// <param name="Setup">Giờ chuẩn bị đã tính trong <paramref name="Days"/> (của quy trình, hoặc của lần xếp giờ, ca trước — 303) — thay bằng giờ của ma trận chuẩn bị theo việc chạy liền trước trên máy.</param>
/// <param name="RoutingSetup">Giờ chuẩn bị của quy trình, dùng khi ma trận không có dòng khớp; null = bằng <paramref name="Setup"/>.</param>
public sealed record ShiftOp(int Id, int Order, int Seq, int? Prev, int Center, int Lanes, IReadOnlyDictionary<DateTime, decimal> Days, DateTime? RunStart = null, double ElapsedMinutes = 0,
    DateTime? PinAt = null, DateTime? PinnedAt = null, bool PinOverlap = false, int? Group = null, decimal Setup = 0, decimal? RoutingSetup = null)
{
    public bool Running => RunStart is not null;
    /// <summary>Ghim còn hiệu lực: việc đã chạy ở trạm theo thực tế, bỏ qua ghim.</summary>
    public bool Pinned => PinAt is not null && !Running;
}

public sealed record ShiftSlot(int OpId, DateTime Start, DateTime End, string Shift, int Lanes);

/// <param name="Spill">Không xếp hết giờ trong các ngày lịch ngày đã định (thiếu ca, chờ công đoạn trước) — phần dư đã dồn sang ngày sau.</param>
/// <param name="Left">Giờ máy còn lại chưa xếp được trong khoảng xét.</param>
/// <param name="Overrun">Đang chạy ở trạm và đã chạy hết số giờ còn lại dự kiến mà chưa báo xong.</param>
/// <param name="PinDays">Công đoạn ghim: giờ máy từng ngày (ngày của ca) theo giờ đã xếp — để lịch ngày khớp bảng giờ, ca.</param>
/// <param name="SetupHours">Giờ chuẩn bị đã dùng khi xếp (301) — theo ma trận chuẩn bị, hoặc giờ của quy trình khi không có dòng khớp; null = không tính theo thứ tự.</param>
/// <param name="SetupFrom">Nhóm chuẩn bị của việc chạy liền trước trên máy; null = chưa biết.</param>
public sealed record ShiftPlanned(int OpId, DateTime? Start, DateTime? End, List<ShiftSlot> Slots, bool Spill, decimal Left, bool Overrun = false,
    IReadOnlyDictionary<DateTime, decimal>? PinDays = null, decimal? SetupHours = null, int? SetupFrom = null);

/// <summary>
/// Xếp giờ, ca (289): lấy giờ máy từng ngày của lịch ngày, đặt vào các ca của trung tâm theo thứ tự xếp lệnh; mỗi trung tâm có số làn bằng số máy, công đoạn dùng
/// m máy chiếm m làn cùng lúc, thời gian chạy = giờ máy / (m × hiệu suất). Công đoạn sau của chuỗi không bắt đầu trước khi công đoạn trước xong. Hết ca của ngày thì
/// phần còn lại dồn sang ngày làm việc sau (đánh dấu). Trung tâm không khai ca không xếp giờ.
/// Việc đang chạy ở trạm (291) giữ máy trước các việc khác của trung tâm, không chờ công đoạn trước, giờ còn lại trừ phần đã chạy; giờ bắt đầu là giờ bắt đầu thực tế.
/// Công đoạn ghim (293) đặt sau việc đang chạy, trước các việc khác, ghim trước đặt trước: toàn bộ giờ còn lại liền một mạch theo ca từ giờ ghim (hoặc giờ máy trống
/// kế tiếp nếu giờ ghim đã có việc đang chạy / công đoạn ghim trước), không chờ công đoạn trước (người lập lịch quyết). Việc khác không chen giữa khung đã ghim: phần của ngày không vừa trước khung
/// thì bắt đầu sau khung (chế độ chèn — việc sau dời ra sau). Ghim cho chồng (299) đặt đúng giờ ghim, không tránh việc khác và không giữ chỗ (việc khác không dời);
/// chế độ chỉ giờ trống tìm giờ lúc thả (<see cref="FirstGap"/>) rồi ghim chèn vào đó.
/// Thời gian chuẩn bị phụ thuộc thứ tự (301): công đoạn gắn nhóm chuẩn bị, lúc đặt lần đầu lấy nhóm của việc kết thúc gần nhất trước đó trên các máy được chọn,
/// thay giờ chuẩn bị của quy trình bằng giờ của <see cref="SetupMatrix"/> (máy đổi lâu nhất khi dùng nhiều máy). Việc xếp theo thứ tự lệnh nên việc đặt sau
/// mà chen vào trước trên cùng máy không làm tính lại việc đã đặt.
/// Trung tâm tự gom theo nhóm chuẩn bị (302): trong mỗi ngày, việc của trung tâm không theo thứ tự xếp lệnh mà chọn lần lượt việc mất ít giờ máy nhất
/// (chờ + chuẩn bị) — việc cùng nhóm chạy liền, hết nhóm thì sang nhóm đổi ít giờ nhất; không kéo việc sang ngày khác của lịch ngày.
/// </summary>
public static class ShiftPlan
{
    private const int MaxExtraDays = 60;

    /// <param name="windows">Ca của trung tâm trong ngày (rỗng = không làm).</param>
    /// <param name="units">Số máy (làn) của trung tâm; <paramref name="efficiency"/>: hiệu suất %.</param>
    /// <param name="now">Giờ hiện tại (giờ Việt Nam): không xếp trước lúc này.</param>
    public static List<ShiftPlanned> Run(IReadOnlyList<ShiftOp> ops, Func<int, DateTime, IReadOnlyList<ShiftWindow>> windows, Func<int, int> units, Func<int, decimal> efficiency, DateTime now,
        SetupMatrix? matrix = null)
    {
        // Việc đang chạy: trừ giờ máy đã chạy (phút máy × hiệu suất) vào các ngày sớm nhất của lịch ngày.
        ops = [.. ops.Select(o => o.Running && o.ElapsedMinutes > 0 ? o with { Days = Consume(o.Days, (decimal)(o.ElapsedMinutes / 60 * (double)efficiency(o.Center) / 100)) } : o)];
        // Lượt thử chỉ với việc đang chạy: biết máy nào bận lúc nào để đặt công đoạn ghim tránh ra.
        var p = Pass(ops, windows, units, efficiency, now, matrix, null);
        // Công đoạn ghim đặt trước các việc tự động nên chưa biết việc nào chạy trước nó trên máy: xếp lần hai, lấy việc liền trước theo lần một.
        if (matrix is not null && ops.Any(o => o.Pinned && o.Group is not null)) p = Pass(ops, windows, units, efficiency, now, matrix, p.Hist);
        return [.. ops.Select(p.Result)];
    }

    private static Planner Pass(IReadOnlyList<ShiftOp> ops, Func<int, DateTime, IReadOnlyList<ShiftWindow>> windows, Func<int, int> units, Func<int, decimal> efficiency, DateTime now,
        SetupMatrix? matrix, Dictionary<int, List<(int Lane, DateTime Start, DateTime End, int? Group, int Op)>>? hint)
    {
        var probe = new Planner(ops, windows, units, efficiency, now) { Matrix = matrix };
        probe.DayLoop([.. ops.Where(o => o.Running)], record: true);
        var p = new Planner(ops, windows, units, efficiency, now) { Blocks = probe.Blocks, Matrix = matrix, Hist = probe.Hist.ToDictionary(x => x.Key, x => x.Value.ToList()), Hint = hint };
        foreach (var o in ops.Where(o => o.Pinned).OrderBy(o => o.PinOverlap).ThenBy(o => o.PinnedAt ?? DateTime.MinValue).ThenBy(o => o.PinAt).ThenBy(o => o.Order).ThenBy(o => o.Seq).ThenBy(o => o.Id))
            p.PlacePinned(o);
        p.DayLoop([.. ops.Where(o => !o.Pinned)], record: false);
        return p;
    }

    /// <summary>
    /// Chế độ thả "chỉ giờ trống" (299): giờ bắt đầu đầu tiên từ giờ ghim của <paramref name="op"/> mà cả công đoạn chạy liền theo ca được, không chồng việc đã xếp
    /// (<paramref name="busy"/>: các đoạn giờ, ca của việc khác ở trung tâm, kèm số máy chiếm). null = không còn ca trong khoảng xét.
    /// </summary>
    public static DateTime? FirstGap(ShiftOp op, Func<int, DateTime, IReadOnlyList<ShiftWindow>> windows, Func<int, int> units, Func<int, decimal> efficiency, DateTime now,
        IReadOnlyList<(DateTime Start, DateTime End, int Lanes)> busy)
        => new Planner([op], windows, units, efficiency, now).Gap(op, op.PinAt ?? now, busy);

    /// <summary>
    /// Lúc đầu tiên trong các đoạn <paramref name="mine"/> mà số máy việc khác đang chiếm + <paramref name="lanes"/> vượt <paramref name="units"/>; trả giờ sớm nhất một việc đang chiếm
    /// lúc đó xong (để thử lại từ đó). null = không vượt.
    /// </summary>
    public static DateTime? Conflict(IEnumerable<(DateTime Start, DateTime End)> mine, int lanes, IReadOnlyList<(DateTime Start, DateTime End, int Lanes)> busy, int units)
    {
        foreach (var (s, e) in mine.OrderBy(x => x.Start))
        {
            var near = busy.Where(b => b.Start < e && s < b.End).ToList();
            if (near.Count == 0) continue;
            foreach (var p in near.Select(b => b.Start).Where(x => x > s).Append(s).Distinct().Order())
            {
                var on = near.Where(b => b.Start <= p && p < b.End).ToList();
                if (on.Sum(b => b.Lanes) + lanes > units) return on.Min(b => b.End);
            }
        }
        return null;
    }

    private sealed record Seg(DateTime Start, DateTime End, string Code, DateTime Day, double Take);

    private sealed class Planner(IReadOnlyList<ShiftOp> ops, Func<int, DateTime, IReadOnlyList<ShiftWindow>> windows, Func<int, int> units, Func<int, decimal> efficiency, DateTime now)
    {
        private readonly Dictionary<int, ShiftOp> byId = ops.ToDictionary(o => o.Id);
        private readonly Dictionary<int, List<ShiftSlot>> slots = ops.ToDictionary(o => o.Id, _ => new List<ShiftSlot>());
        private readonly Dictionary<int, DateTime> end = [];
        private readonly Dictionary<int, double> carry = [];                          // phút làm còn lại (theo một làn) chưa xếp được
        private readonly Dictionary<int, DateTime> lastPlanned = ops.ToDictionary(o => o.Id, o => o.Days.Where(d => d.Value > 0).Select(d => d.Key.Date).DefaultIfEmpty(now.Date).Max());
        private readonly HashSet<int> spill = [];
        // Công đoạn đã xếp hết giờ (không còn giờ ở ngày sau, không còn phần dồn): công đoạn sau của chuỗi mới được bắt đầu.
        private readonly Dictionary<int, bool> done = ops.ToDictionary(o => o.Id, o => !o.Days.Any(d => d.Value > 0));
        private readonly Dictionary<int, Dictionary<DateTime, decimal>> pinDays = [];
        /// <summary>Khung máy đã bận (việc đang chạy, công đoạn ghim) theo trung tâm × làn — việc xếp tự động không chen vào.</summary>
        public Dictionary<int, List<Span>[]> Blocks { get; init; } = [];
        public SetupMatrix? Matrix { get; init; }
        /// <summary>Các đoạn đã đặt theo trung tâm (làn, giờ, nhóm chuẩn bị, công đoạn) — biết máy vừa chạy nhóm nào.</summary>
        public Dictionary<int, List<(int Lane, DateTime Start, DateTime End, int? Group, int Op)>> Hist { get; init; } = [];
        /// <summary>Các đoạn của lần xếp trước — công đoạn ghim tìm việc liền trước ở đây.</summary>
        public Dictionary<int, List<(int Lane, DateTime Start, DateTime End, int? Group, int Op)>>? Hint { get; init; }
        private readonly Dictionary<int, (decimal Hours, int? From)> setup = [];
        private readonly Dictionary<int, double> credit = [];                         // phút làm bớt được nhờ chuẩn bị ngắn hơn quy trình, trừ dần vào các ngày sau

        private void Record(ShiftOp o, int[] lanes, List<Seg> segs)
        {
            if (segs.Count == 0) return;
            if (!Hist.TryGetValue(o.Center, out var h)) Hist[o.Center] = h = [];
            foreach (var k in lanes) foreach (var s in segs) h.Add((k, s.Start, s.End, o.Group, o.Id));
        }

        /// <summary>Giờ chuẩn bị khi bắt đầu lúc <paramref name="start"/> trên các làn đã chọn (làn đổi lâu nhất), nhóm của việc liền trước; null = không tính theo thứ tự.</summary>
        private (decimal Hours, int? From)? Changeover(ShiftOp o, int[] lanes, DateTime start)
        {
            if (Matrix is null || o.Group is not int g || o.Running) return null;
            (decimal Hours, int? From)? best = null;
            foreach (var k in lanes)
            {
                int? from = null;
                if ((o.Pinned && Hint is not null ? Hint : Hist).TryGetValue(o.Center, out var h))
                {
                    var prev = h.Where(x => x.Lane == k && x.Op != o.Id && x.End <= start.AddSeconds(1)).OrderByDescending(x => x.End).Select(x => (int?)x.Op).FirstOrDefault();
                    if (prev is int pid) from = h.First(x => x.Op == pid).Group;
                }
                var hours = Matrix.Hours(o.Center, from, g) ?? o.RoutingSetup ?? o.Setup;
                if (best is null || hours > best.Value.Hours) best = (hours, from);
            }
            return best;
        }

        private int Lanes(ShiftOp o) => Math.Max(1, Math.Min(o.Lanes, units(o.Center)));
        private double Eff(ShiftOp o) => Math.Max(0.01, (double)efficiency(o.Center) / 100);
        private double Need(ShiftOp o, decimal hours) => (double)hours * 60 / (Lanes(o) * Eff(o));

        /// <summary>Lúc làn <paramref name="k"/> rảnh từ <paramref name="x"/> (bỏ qua khung đã bận).</summary>
        private DateTime Free(int center, int k, DateTime x)
        {
            if (!Blocks.TryGetValue(center, out var bl) || k >= bl.Length) return x;
            for (var moved = true; moved;)
            {
                moved = false;
                foreach (var b in bl[k]) if (b.Start <= x && x < b.End) { x = b.End; moved = true; }
            }
            return x;
        }

        /// <summary>Khung bận đầu tiên của các làn đã chọn trùng với các đoạn; null = không trùng.</summary>
        private Span? Hit(int center, int[] lanes, List<Seg> segs)
            => !Blocks.TryGetValue(center, out var bl) ? null
                : lanes.Where(k => k < bl.Length).SelectMany(k => bl[k]).Where(b => segs.Any(s => s.Start < b.End && b.Start < s.End)).OrderBy(b => b.Start).FirstOrDefault();

        private void Block(int center, int[] lanes, IEnumerable<Seg> segs)
        {
            if (!Blocks.TryGetValue(center, out var bl)) Blocks[center] = bl = [.. Enumerable.Range(0, Math.Max(1, units(center))).Select(_ => new List<Span>())];
            foreach (var k in lanes) if (k < bl.Length) bl[k].AddRange(segs.Select(s => new Span(s.Start, s.End)));
        }

        /// <summary>Đặt <paramref name="need"/> phút làm vào các ca từ <paramref name="from"/> trên các làn <paramref name="lanes"/>; trả các đoạn và phút còn thiếu.
        /// Ca giới hạn số làn (khung làm thêm ít máy) mà có làn đã chọn nằm ngoài giới hạn thì bỏ qua ca đó — việc dừng ở khung, làm tiếp ở ca sau.</summary>
        /// <summary>Các ca của trung tâm từ ngày trước <paramref name="from"/> (ca đêm) tới hết khoảng xét.</summary>
        private IEnumerable<(DateTime Day, ShiftWindow W)> Ahead(int center, DateTime from)
            => Enumerable.Range(-1, MaxExtraDays + 2).Select(k => from.Date.AddDays(k)).SelectMany(d => windows(center, d).Select(w => (d, w)));

        /// <summary>Giờ bắt đầu đầu tiên từ <paramref name="t"/> mà cả công đoạn chạy liền được trên các máy còn trống (<paramref name="busy"/>: đoạn đã xếp của việc khác, số máy chiếm).</summary>
        public DateTime? Gap(ShiftOp o, DateTime t, IReadOnlyList<(DateTime Start, DateTime End, int Lanes)> busy)
        {
            var total = o.Days.Where(d => d.Value > 0).Sum(d => d.Value);
            if (total <= 0) return null;
            var lanes = Lanes(o);
            var cap = Math.Max(1, units(o.Center));
            int[] order = [.. Enumerable.Range(0, lanes)];
            if (t < now) t = now;
            for (var guard = 0; guard < 2000; guard++)
            {
                var from = t;
                var segs = Walk(Ahead(o.Center, from), from, Need(o, total), order, out _);
                if (segs.Count == 0) return null;
                if (Conflict(segs.Select(x => (x.Start, x.End)), lanes, busy, cap) is not DateTime next) return segs[0].Start;
                t = next;
            }
            return null;
        }

        /// <summary>Lúc làm được đầu tiên từ <paramref name="from"/> trong các ca (máy chưa có việc trong ngày thì là giờ vào ca, không phải bây giờ) — để tìm việc liền trước trên máy.</summary>
        private static DateTime Begin(IEnumerable<(DateTime Day, ShiftWindow W)> ws, DateTime from, int[] lanes)
            => Walk(ws, from, 0.001, lanes, out _) is { Count: > 0 } r ? r[0].Start : from;

        private static List<Seg> Walk(IEnumerable<(DateTime Day, ShiftWindow W)> ws, DateTime from, double need, int[] lanes, out double left)
        {
            var r = new List<Seg>();
            left = need;
            var t = from;
            foreach (var (day, w) in ws)
            {
                if (w.Lanes is int cap && lanes.Any(k => k >= cap)) continue;
                foreach (var (part, rate) in w.Parts())
                {
                    if (left <= 0.0001 || part.End <= t) continue;
                    var s = part.Start > t ? part.Start : t;
                    var take = Math.Min(left, (part.End - s).TotalMinutes * rate);
                    if (take <= 0) continue;
                    var e = s.AddMinutes(take / rate);
                    r.Add(new Seg(s, e, w.Code, day, take));
                    left -= take;
                    t = e;
                }
            }
            return r;
        }

        /// <summary>Chọn <paramref name="lanes"/> làn rảnh sớm nhất từ <paramref name="t"/> (con trỏ làn của ngày <paramref name="fr"/>, khung bận); trả các làn và giờ bắt đầu.</summary>
        private (int[] Order, DateTime Start) Pick(int center, int lanes, DateTime[] fr, DateTime t, bool honor)
        {
            var cand = Enumerable.Range(0, fr.Length).Select(k => (k, at: honor ? Free(center, k, fr[k] > t ? fr[k] : t) : fr[k] > t ? fr[k] : t))
                .OrderBy(x => x.at).ThenBy(x => fr[x.k]).Take(lanes).ToArray();
            return ([.. cand.Select(x => x.k)], cand.Max(x => x.at));
        }

        /// <summary>Công đoạn ghim: toàn bộ giờ còn lại liền một mạch từ giờ ghim (hoặc giờ máy trống kế tiếp). Ghim cho chồng: đúng giờ ghim, không giữ chỗ.</summary>
        public void PlacePinned(ShiftOp o)
        {
            var total = o.Days.Where(d => d.Value > 0).Sum(d => d.Value);
            if (total <= 0) return;
            var need0 = Need(o, total);
            var lanes = Lanes(o);
            var fr = Enumerable.Repeat(DateTime.MinValue, Math.Max(1, units(o.Center))).ToArray();
            var t = o.PinAt!.Value > now ? o.PinAt.Value : now;
            var honor = !o.PinOverlap;
            int[] order;
            List<Seg> segs;
            double left;
            (decimal Hours, int? From)? co;
            for (var guard = 0; ; guard++)
            {
                (order, var start) = Pick(o.Center, lanes, fr, t, honor);
                var from = start;
                co = Changeover(o, order, Begin(Ahead(o.Center, from), from, order));
                var need = Math.Max(0, need0 + (co is { } c ? Need(o, c.Hours - o.Setup) : 0));
                segs = Walk(Ahead(o.Center, from), from, need, order, out left);
                if (!honor || Hit(o.Center, order, segs) is not Span b || guard > 500) break;
                t = b.End;
            }
            if (co is { } cs) setup[o.Id] = cs;
            slots[o.Id].AddRange(segs.Select(s => new ShiftSlot(o.Id, s.Start, s.End, s.Code, lanes)));
            Record(o, order, segs);
            if (honor) Block(o.Center, order, segs);
            if (segs.Count > 0) end[o.Id] = segs[^1].End;
            if (left > 0.0001) carry[o.Id] = left;
            done[o.Id] = left <= 0.0001;
            pinDays[o.Id] = segs.GroupBy(s => s.Day).ToDictionary(g => g.Key, g => decimal.Round((decimal)(g.Sum(s => s.Take) / 60 * lanes * Eff(o)), 3));
        }

        /// <summary>Xếp theo từng ngày của lịch ngày (việc đang chạy trước, rồi theo thứ tự xếp lệnh).</summary>
        /// <param name="record">Ghi các đoạn đã xếp thành khung bận (lượt thử việc đang chạy).</param>
        public void DayLoop(List<ShiftOp> list, bool record)
        {
            if (list.Count == 0) return;
            var first = list.SelectMany(o => o.Days.Keys).Select(d => d.Date).DefaultIfEmpty(now.Date).Min();
            if (first < now.Date) first = now.Date;
            var last = list.SelectMany(o => o.Days.Keys).Select(d => d.Date).DefaultIfEmpty(now.Date).Max();
            var mine = list.Select(o => o.Id).ToHashSet();
            for (var day = first; day <= last.AddDays(MaxExtraDays) && (day <= last || carry.Keys.Any(mine.Contains)); day = day.AddDays(1))
            {
                // Phút cần trong ngày: phần dồn từ trước + giờ lịch ngày (giờ trước hôm nay dồn vào hôm nay).
                var want = new Dictionary<int, double>();
                foreach (var o in list)
                {
                    var h = o.Days.Where(d => d.Key.Date == day || (day == first && d.Key.Date < first)).Sum(d => d.Value);
                    var m = (h > 0 ? Need(o, h) : 0) + carry.GetValueOrDefault(o.Id);
                    if (m > 0 && credit.TryGetValue(o.Id, out var cr) && cr > 0) { var tk = Math.Min(cr, m); m -= tk; credit[o.Id] = cr - tk; }
                    if (m > 0.0001) want[o.Id] = m;
                }
                foreach (var id in mine) carry.Remove(id);
                var free = new Dictionary<int, DateTime[]>();
                var queue = want.Keys.OrderBy(k => byId[k].Running ? 0 : 1).ThenBy(k => byId[k].Order).ThenBy(k => byId[k].Seq).ThenBy(k => k).ToList();
                while (queue.Count > 0)
                {
                    var id = Next(queue, free, day);
                    queue.Remove(id);
                    var o = byId[id];
                    var ws = windows(o.Center, day);
                    // Công đoạn trước chưa xong hết (còn giờ ở ngày sau, ví dụ dời tay): chờ, không chạy trước. Việc đã chạy ở trạm thì theo thực tế, không chờ.
                    if (ws.Count == 0 || !o.Running && o.Prev is int pw && done.TryGetValue(pw, out var pd) && !pd)
                    {
                        carry[id] = want[id];
                        if (day >= lastPlanned[id]) spill.Add(id);
                        continue;
                    }
                    var lanes = Lanes(o);
                    var fr = Free(free, o.Center);
                    var t = Ready(o);
                    // Việc xếp tự động không chen giữa khung bận (việc đang chạy, công đoạn ghim): phần của ngày không vừa trước khung thì bắt đầu sau khung.
                    var honor = !o.Running;
                    // Chuẩn bị theo thứ tự (301): tính một lần, lúc công đoạn đặt được phần đầu tiên.
                    var adjust = !setup.ContainsKey(id) && slots[id].Count == 0;
                    int[] order;
                    List<Seg> segs;
                    double left;
                    (decimal Hours, int? From)? co = null;
                    var need = want[id];
                    for (var guard = 0; ; guard++)
                    {
                        (order, var start) = Pick(o.Center, lanes, fr, t, honor);
                        co = adjust ? Changeover(o, order, Begin(ws.Select(w => (day, w)), start, order)) : null;
                        need = want[id] + (co is { } c ? Need(o, c.Hours - o.Setup) : 0);
                        segs = Walk(ws.Select(w => (day, w)), start, Math.Max(0, need), order, out left);
                        if (!honor || Hit(o.Center, order, segs) is not Span b || guard > 500) break;
                        t = b.End;
                    }
                    if (co is { } cs)
                    {
                        if (segs.Count > 0 || need <= 0.0001) { setup[id] = cs; if (need < 0) { credit[id] = -need; left = 0; } }
                        else left = want[id]; // hôm nay chưa đặt được: tính chuẩn bị lại khi đặt được
                    }
                    slots[id].AddRange(segs.Select(s => new ShiftSlot(id, s.Start, s.End, s.Code, lanes)));
                    Record(o, order, segs);
                    if (segs.Count > 0)
                    {
                        foreach (var k in order) fr[k] = segs[^1].End > fr[k] ? segs[^1].End : fr[k];
                        if (record) Block(o.Center, order, segs);
                    }
                    if (slots[id].Count > 0) end[id] = slots[id].Max(x => x.End);
                    if (left > 0.0001) carry[id] = left;
                    if (day > lastPlanned[id] && want[id] > 0.0001) spill.Add(id);
                    done[id] = left <= 0.0001 && day >= lastPlanned[id];
                }
            }
        }

        private DateTime[] Free(Dictionary<int, DateTime[]> free, int center)
            => free.TryGetValue(center, out var fr) ? fr : free[center] = Enumerable.Repeat(DateTime.MinValue, Math.Max(1, units(center))).ToArray();

        /// <summary>Giờ sớm nhất công đoạn được bắt đầu: bây giờ, hoặc lúc công đoạn trước của chuỗi xong (việc đang chạy ở trạm không chờ).</summary>
        private DateTime Ready(ShiftOp o)
            => !o.Running && o.Prev is int p && end.TryGetValue(p, out var pe) && pe > now ? pe : now;

        /// <summary>
        /// Việc xếp kế tiếp trong ngày: theo thứ tự xếp lệnh; trung tâm tự gom theo nhóm chuẩn bị (302) thì trong các việc của trung tâm còn lại trong ngày
        /// (công đoạn trước của chuỗi đã xếp) chọn việc mất ít giờ máy nhất — giờ chờ máy trống / công đoạn trước + giờ chuẩn bị theo việc liền trước trên máy;
        /// bằng nhau thì theo thứ tự xếp lệnh. Việc đã bắt đầu ở ngày trước làm tiếp trước (chuẩn bị đã tính).
        /// </summary>
        private int Next(List<int> queue, Dictionary<int, DateTime[]> free, DateTime day)
        {
            if (Matrix is not { AnySequenced: true }) return queue[0];
            var rest = queue.ToHashSet();
            bool Waits(ShiftOp o) => !o.Running && o.Prev is int p && rest.Contains(p);
            var head = queue.Select(k => byId[k]).First(o => !Waits(o));
            if (head.Running || !Matrix.Sequenced(head.Center)) return head.Id;
            var cands = queue.Select(k => byId[k]).Where(o => o.Center == head.Center && !o.Running && !Waits(o)).ToList();
            if (cands.FirstOrDefault(o => slots[o.Id].Count > 0) is { } started) return started.Id;
            if (cands.Count == 1) return head.Id;
            var fr = Free(free, head.Center);
            var ws = windows(head.Center, day).Select(w => (day, w)).ToList();
            var cost = cands.Select(o =>
            {
                var (order, at) = Pick(o.Center, Lanes(o), fr, Ready(o), true);
                var start = Begin(ws, at, order);
                var co = Changeover(o, order, start);
                return (o.Id, start, setup: (double)(co?.Hours ?? o.Setup));
            }).ToList();
            var first = cost.Min(c => c.start);
            return cost.MinBy(c => (c.start - first).TotalHours + c.setup).Id;
        }

        public ShiftPlanned Result(ShiftOp o)
        {
            var s = Merge(slots[o.Id]);
            var leftMin = carry.GetValueOrDefault(o.Id);
            var leftHours = decimal.Round((decimal)(leftMin / 60 * Lanes(o) * Eff(o)), 3);
            var overrun = o.Running && !o.Days.Any(d => d.Value > 0);
            var startAt = o.RunStart is DateTime rs && (s.Count == 0 || rs < s[0].Start) ? rs : s.FirstOrDefault()?.Start;
            var endAt = s.LastOrDefault()?.End ?? (overrun ? now : null);
            var su = setup.TryGetValue(o.Id, out var x) ? x : ((decimal Hours, int? From)?)null;
            return new ShiftPlanned(o.Id, startAt, endAt, s, spill.Contains(o.Id) || leftHours > 0, leftHours, overrun, pinDays.GetValueOrDefault(o.Id), su?.Hours, su?.From);
        }
    }

    /// <summary>Trừ <paramref name="hours"/> vào các ngày theo thứ tự thời gian.</summary>
    public static Dictionary<DateTime, decimal> Consume(IReadOnlyDictionary<DateTime, decimal> days, decimal hours)
    {
        var r = new Dictionary<DateTime, decimal>();
        foreach (var (d, h) in days.OrderBy(x => x.Key))
        {
            var take = Math.Min(Math.Max(0, h), Math.Max(0, hours));
            hours -= take;
            if (h - take > 0) r[d] = h - take;
        }
        return r;
    }

    /// <summary>Gộp các đoạn liền nhau cùng ca.</summary>
    private static List<ShiftSlot> Merge(List<ShiftSlot> xs)
    {
        var r = new List<ShiftSlot>();
        foreach (var x in xs.OrderBy(x => x.Start))
            if (r.Count > 0 && r[^1].Shift == x.Shift && Math.Abs((x.Start - r[^1].End).TotalSeconds) < 1) r[^1] = r[^1] with { End = x.End };
            else r.Add(x);
        return r;
    }
}
