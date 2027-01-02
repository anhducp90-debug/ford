using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>Trạng thái một dòng nhập liệu (giữ lại khi màn hình vẽ lại).</summary>
public sealed class LineState
{
    public string? Mat { get; set; }
    public string? Mat2 { get; set; }
    public string? Size { get; set; }
    public string Qty { get; set; } = "";
    public string Waste { get; set; } = "";
    /// <summary>Đơn vị nhập (null = đơn vị tồn) và hệ số quy đổi (vd. m/kg) khi nhập theo đơn vị phụ.</summary>
    public string? Unit { get; set; }
    public string Factor { get; set; } = "";
    /// <summary>Phiếu nhập (mục 81): số lượng theo chứng từ, theo đơn vị nhập. Trống = tự bằng số thực nhận; chỉ có giá trị khi thủ kho sửa.</summary>
    public string DocQty { get; set; } = "";
    /// <summary>Ghi chú chênh lệch (thiếu / thừa / lỗi).</summary>
    public string Note { get; set; } = "";
}

/// <summary>Bảng nhập dòng: NPL (+ NPL đích / size) + số lượng (+ hao hụt), thêm/xóa dòng.</summary>
public sealed class LinesEditor
{
    readonly List<LineState> _lines;
    readonly IList<Opt<string>> _mats;
    readonly IList<Opt<string>>? _mats2, _sizes;
    readonly bool _waste;
    readonly string _qtyLabel, _matLabel, _mat2Label;
    readonly StackPanel _rows = new() { Spacing = 4 };
    readonly Func<string, MaterialRow?>? _units;
    readonly bool _check;
    string _filter = "";

    public Control View { get; }
    /// <summary>Báo khi số lượng một dòng thay đổi (để cập nhật tổng, đếm dòng…).</summary>
    public Action? Changed { get; set; }

    /// <param name="units">Có giá trị: thêm cột đơn vị nhập + hệ số (nhập theo kg, quy ra đơn vị tồn).</param>
    public LinesEditor(List<LineState> lines, IList<Opt<string>> mats, string qtyLabel = "Số lượng", IList<Opt<string>>? sizes = null, bool waste = false,
        IList<Opt<string>>? mats2 = null, string matLabel = "Mã NPL", string mat2Label = "Mã NPL đích", Func<string, MaterialRow?>? units = null, bool check = false)
    {
        _lines = lines; _mats = mats; _mats2 = mats2; _sizes = sizes; _waste = waste; _qtyLabel = qtyLabel; _matLabel = matLabel; _mat2Label = mat2Label; _units = units; _check = check;
        if (_lines.Count == 0) _lines.Add(new LineState { Size = sizes is null ? null : "*" });
        Render();
        var filter = Ui.Input(240, "Lọc NPL theo mã / tên");
        filter.TextChanged += (_, _) => { _filter = (filter.Text ?? "").Trim(); Render(); };
        // Bảng dòng có cuộn ngang riêng khi màn hình hẹp (không đẩy cả màn hình rộng ra)
        var table = new StackPanel { Spacing = 4, Children = { Header(), _rows } };
        View = Ui.Col(_mats.Count > 8 || _lines.Count > 8 ? Ui.Row(filter, Ui.Hint("Lọc các dòng và danh sách chọn NPL theo mã / tên.")) : null, table,
            Ui.Row(Ui.Btn("+ Thêm dòng", () => { _lines.Add(new LineState { Size = _sizes is null ? null : "*" }); Render(); }), Ui.Hint("Enter ở ô số lượng dòng cuối: thêm dòng mới.")));
    }

    IList<Opt<string>> Filtered(string? selected) => _filter.Length == 0 ? _mats
        : _mats.Where(o => o.Value == selected || o.Text.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)).ToList();

    Grid NewGrid()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(), Margin = new Thickness(0) };
        // Cột NPL co giãn theo bề rộng màn hình (tối thiểu 200, tối đa 360); các cột số cố định
        g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200, MaxWidth = 360 });
        if (_mats2 is not null) g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200, MaxWidth = 360 });
        if (_sizes is not null) g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel));
        if (_check) g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel));
        g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel));
        if (_waste) g.ColumnDefinitions.Add(new ColumnDefinition(110, GridUnitType.Pixel));
        if (_units is not null) { g.ColumnDefinitions.Add(new ColumnDefinition(100, GridUnitType.Pixel)); g.ColumnDefinitions.Add(new ColumnDefinition(110, GridUnitType.Pixel)); g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel)); }
        if (_check) g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 160, MaxWidth = 300 });
        g.ColumnDefinitions.Add(new ColumnDefinition(60, GridUnitType.Pixel));
        return g;
    }

    Control Header()
    {
        var g = NewGrid(); var col = 0;
        void H(string t) { var tb = new TextBlock { Text = t, Foreground = Ui.Muted, FontSize = 12, FontWeight = FontWeight.SemiBold }; Grid.SetColumn(tb, col++); g.Children.Add(tb); }
        H(_matLabel); if (_mats2 is not null) H(_mat2Label); if (_sizes is not null) H("Size"); if (_check) H("SL chứng từ"); H(_qtyLabel); if (_waste) H("Hao hụt %");
        if (_units is not null) { H("Đơn vị nhập"); H("Hệ số quy đổi"); H("Quy ra tồn"); }
        if (_check) H("Ghi chú kiểm nhận (thiếu / thừa / lỗi)");
        return g;
    }

    void Render()
    {
        _rows.Children.Clear();
        foreach (var l in _lines.ToList())
        {
            // Ô lọc: ẩn dòng đã chọn NPL không khớp mã/tên (dòng trống luôn hiện)
            if (_filter.Length > 0 && l.Mat is not null && !(_mats.FirstOrDefault(o => o.Value == l.Mat)?.Text ?? l.Mat).Contains(_filter, StringComparison.CurrentCultureIgnoreCase)) continue;
            var g = NewGrid(); var col = 0;
            void Add(Control c) { c.Margin = new Thickness(0, 0, 8, 0); Grid.SetColumn(c, col++); g.Children.Add(c); }
            var m = Ui.Combo(Filtered(l.Mat), l.Mat, double.NaN, v => { l.Mat = v; l.Unit = null; l.Factor = ""; if (_units is not null) Render(); });
            m.HorizontalAlignment = HorizontalAlignment.Stretch; m.Classes.Add("line-mat"); Add(m);
            if (_mats2 is not null) { var m2 = Ui.Combo(_mats2, l.Mat2, double.NaN, v => l.Mat2 = v); m2.HorizontalAlignment = HorizontalAlignment.Stretch; m2.Classes.Add("line-mat2"); Add(m2); }
            if (_sizes is not null) Add(Ui.Combo(_sizes, l.Size, 110, v => l.Size = v));
            TextBox? dq = null;
            if (_check) { dq = Ui.Input(110, "0", l.DocQty); dq.HorizontalContentAlignment = HorizontalAlignment.Right; dq.Classes.Add("line-docqty"); Add(dq); }
            var q = Ui.Input(110, "0", l.Qty); q.HorizontalContentAlignment = HorizontalAlignment.Right; Add(q);
            if (dq is not null)   // gõ SL chứng từ: thực nhập để trống / đang bằng chứng từ cũ thì điền theo (chỉ sửa dòng chênh lệch)
                dq.TextChanged += (_, _) => { var old = l.DocQty; l.DocQty = dq.Text ?? ""; if (string.IsNullOrWhiteSpace(q.Text) || q.Text == old) q.Text = l.DocQty; };
            q.Classes.Add("line-qty");
            Paste.Hook(q, text =>
            {
                var (n, unknown) = ApplyPaste(_lines, l, text, _mats);
                Render(); Changed?.Invoke();
                App.Main?.Status($"Đã dán {n} dòng từ Excel." + (unknown.Count > 0 ? $" Không thấy NPL: {string.Join(", ", unknown.Take(8))}" : ""), unknown.Count > 0 ? "warn" : "ok");
                return true;
            });
            q.SetValue(KeyNav.OnEnterProperty, () =>
            {   // Enter ở dòng cuối: thêm dòng mới, đứng sẵn ở ô chọn NPL của dòng đó (dòng cuối còn trống thì thôi – sang nút chính)
                if (_lines.LastOrDefault() != l || string.IsNullOrWhiteSpace(q.Text)) return false;
                l.Qty = q.Text ?? "";
                _lines.Add(new LineState { Size = _sizes is null ? null : "*" }); Render();
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(_rows).OfType<ComboBox>().LastOrDefault(c => c.Classes.Contains("line-mat")) is { } c) KeyNav.Focus(c);
                }, Avalonia.Threading.DispatcherPriority.Background);
                return true;
            });
            if (_waste) { var w = Ui.Input(100, "0", l.Waste); w.TextChanged += (_, _) => l.Waste = w.Text ?? ""; w.HorizontalContentAlignment = HorizontalAlignment.Right; Add(w); }
            TextBlock? conv = null;
            void Conv()
            {
                if (conv is null) return;
                var mr = l.Mat is null ? null : _units!(l.Mat);
                if (mr?.AltUnit is null || l.Unit is null) { conv.Text = ""; return; }
                try { conv.Text = $"= {Ui.N(Math.Round(Ui.Dec(l.Qty, "số lượng") * Ui.Dec(l.Factor, "hệ số"), 2, MidpointRounding.AwayFromZero))} {mr.Unit}"; }
                catch (BusinessException) { conv.Text = "(nhập số lượng, hệ số)"; }
            }
            q.TextChanged += (_, _) => { l.Qty = q.Text ?? ""; Conv(); Changed?.Invoke(); };
            if (_units is not null)
            {
                var mr = l.Mat is null ? null : _units(l.Mat);
                var opts = mr is null ? new List<Opt<string?>>() : new List<Opt<string?>> { new(mr.Unit, null) };
                if (mr?.AltUnit is not null) opts.Add(new(mr.AltUnit, mr.AltUnit));
                var f = Ui.Input(100, mr?.AltFactor is decimal df ? Ui.N(df) : "hệ số", l.Factor); f.HorizontalContentAlignment = HorizontalAlignment.Right;
                f.IsEnabled = l.Unit is not null;
                f.TextChanged += (_, _) => { l.Factor = f.Text ?? ""; Conv(); };
                var u = Ui.Combo(opts, l.Unit, 90, v =>
                {
                    l.Unit = v; f.IsEnabled = v is not null;
                    if (v is not null && string.IsNullOrWhiteSpace(l.Factor) && mr?.AltFactor is decimal d0) { l.Factor = Ui.N(d0); f.Text = l.Factor; }
                    Conv();
                });
                u.IsEnabled = mr?.AltUnit is not null;
                Add(u); Add(f);
                conv = Ui.Text("", Ui.Muted); Add(conv); Conv();
            }
            if (_check) { var nt = Ui.Input(double.NaN, "", l.Note); nt.HorizontalAlignment = HorizontalAlignment.Stretch; nt.Classes.Add("line-note"); nt.TextChanged += (_, _) => l.Note = nt.Text ?? ""; Add(nt); }
            Add(Ui.Btn("✕", () => { _lines.Remove(l); Render(); }, danger: true));
            _rows.Children.Add(g);
        }
    }

    /// <summary>
    /// Dán từ Excel vào bảng dòng: (1) 2 cột "mã NPL | số lượng" → điền số lượng đúng dòng NPL (thêm dòng nếu chưa có;
    /// mã ngắn tự khớp mã có tiền tố khách hàng); (2) một cột số → điền lần lượt từ dòng đang đứng xuống dưới.
    /// Trả về số dòng đã điền và các mã không tìm thấy.
    /// </summary>
    public static (int filled, List<string> unknown) ApplyPaste(List<LineState> lines, LineState at, string text, IList<Opt<string>> mats)
    {
        var rows = Paste.Parse(text); var unknown = new List<string>(); var n = 0;
        if (rows.Count == 0) return (0, unknown);
        bool IsNum(string s) => s.Trim().Length == 0 || QuanLyNPL.Data.Num.TryDec(s, out _);
        if (rows.All(r => r.Length >= 2) && rows.Any(r => !IsNum(r[0])))
        {
            foreach (var r in rows)
            {
                var code = r[0].Trim(); if (code.Length == 0) continue;
                var m = mats.FirstOrDefault(o => string.Equals(o.Value, code, StringComparison.OrdinalIgnoreCase))
                        ?? mats.FirstOrDefault(o => o.Value.EndsWith("-" + code, StringComparison.OrdinalIgnoreCase));
                if (m is null) { if (!code.StartsWith("Mã", StringComparison.OrdinalIgnoreCase)) unknown.Add(code); continue; }   // bỏ dòng tiêu đề
                var line = lines.FirstOrDefault(x => x.Mat == m.Value);
                if (line is null) { line = lines.FirstOrDefault(x => string.IsNullOrEmpty(x.Mat)) ?? new LineState(); if (!lines.Contains(line)) lines.Add(line); line.Mat = m.Value; }
                line.Qty = r[1].Trim(); line.Unit = null; line.Factor = ""; n++;
            }
            return (n, unknown);
        }
        var idx = Math.Max(0, lines.IndexOf(at));
        foreach (var r in rows)
        {
            if (idx >= lines.Count) break;
            lines[idx].Qty = r[0].Trim(); idx++; n++;
        }
        return (n, unknown);
    }

    /// <summary>Đọc dòng kèm đơn vị nhập: số lượng theo đơn vị đã chọn; unit/factor null khi nhập theo đơn vị tồn.</summary>
    public static List<(string mat, decimal qty, string? unit, decimal? factor)> ReadUnits(IEnumerable<LineState> lines) =>
        lines.Where(l => !string.IsNullOrEmpty(l.Mat)).Select((l, i) => (l.Mat!, Ui.Dec(l.Qty, $"số lượng dòng {i + 1}"), l.Unit,
            l.Unit is null ? (decimal?)null : Ui.Dec(l.Factor, $"hệ số quy đổi dòng {i + 1}"))).ToList();

    /// <summary>Đọc các dòng đã chọn NPL; dòng trống bị bỏ qua.</summary>
    public static List<(string mat, decimal qty)> Read(IEnumerable<LineState> lines, string qtyField = "số lượng") =>
        lines.Where(l => !string.IsNullOrEmpty(l.Mat)).Select((l, i) => (l.Mat!, Ui.Dec(l.Qty, $"{qtyField} dòng {i + 1}"))).ToList();
}
