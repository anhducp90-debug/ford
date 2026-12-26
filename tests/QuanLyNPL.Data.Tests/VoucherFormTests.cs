using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Mẫu phiếu nhập / xuất (mục 81, chủ dự án duyệt 26/12/2026).</summary>
public class VoucherFormTests
{
    const string A = "110/56", B = "110/60", SX = IssueScopes.SanXuat;
    static readonly DateTime D0 = new(2026, 1, 1);
    static DocRow Doc(Fixture f, long id) => new Queries(f.C).Docs().Single(d => d.Id == id);
    static DocLineRow Line(Fixture f, long id, string m) => new Queries(f.C).DocLines(id).Single(l => l.Material == m);

    [Fact]
    public void Receipt_DocQuantity_IsForComparisonOnly_StockUsesReceived()
    {
        using var f = new Fixture();
        var id = f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 95m), ("CHI", 3m), ("KHOA", 0m) });
        f.Stock.SetDocQuantities(id, new (string, decimal, string?)[] { ("VAI", 100m, " Khách giao bù "), ("CHI", 3m, null), ("KHOA", 20m, "") });
        Assert.Equal((100m, "Khách giao bù"), (Line(f, id, "VAI").DocQty!.Value, Line(f, id, "VAI").LineNote));
        Assert.Null(Line(f, id, "KHOA").LineNote);
        Assert.Throws<BusinessException>(() => f.Stock.SetDocQuantities(id, new (string, decimal, string?)[] { ("VAI", -1m, null) }));
        Assert.Throws<BusinessException>(() => f.Stock.SetDocQuantities(id, new (string, decimal, string?)[] { ("NUT_LA", 1m, null) }));
        f.Stock.Confirm(id);
        Assert.Equal((95m, 0m), (f.Stock.OnHand("VAI"), f.Stock.OnHand("KHOA")));   // tồn theo thực nhận
        Assert.Throws<BusinessException>(() => f.Stock.SetDocQuantities(id, new (string, decimal, string?)[] { ("VAI", 1m, null) }));
        using var ms = new MemoryStream(); VoucherPdf.Generate(f.C, id, ms); Assert.True(ms.Length > 1000);
        var adj = f.Stock.CreateDraft("ADJUST_UP", "DC1", new[] { ("VAI", 1m) }, note: "Thử");
        Assert.Throws<BusinessException>(() => f.Stock.SetDocQuantities(adj, new (string, decimal, string?)[] { ("VAI", 1m, null) }));
    }

    [Fact]
    public void Heading_SaysPurpose_InfoSkipsEmpty()
    {
        using var f = new Fixture();
        var id = f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 95m) }, note: "Khách hàng giao NPL");
        Assert.Equal(("PHIẾU NHẬP KHO NGUYÊN PHỤ LIỆU", "Khách hàng giao NPL"), VoucherPdf.Heading(Doc(f, id)));
        var shown = VoucherPdf.Info(f.C, Doc(f, id)).Where(x => !string.IsNullOrWhiteSpace(x.Value)).Select(x => x.Label);
        Assert.Equal(new[] { "Khách hàng" }, shown);   // chưa có hóa đơn, đơn hàng, nơi giao: không in nhãn trống
        f.Stock.SetInvoice(id, "HD01");
        Assert.Contains(VoucherPdf.Info(f.C, Doc(f, id)), x => x.Label == "Chứng từ của khách" && x.Value == "HD01");
    }

    /// <summary>NPL không cắt: định mức, vị trí, chủng loại / size dùng ghi ngay ở dòng NPL (thay trang "Phiếu cấp NPL theo định mức").</summary>
    [Fact]
    public void IssueLine_CarriesUsagePositionsAndSizes()
    {
        using var f = new Fixture();
        foreach (var m in new[] { "NUT", "MAC", "DAY", "DEU" }) f.Cat.AddMaterial(m, m, "cái", f.Cust);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), D0, new[]
        {
            new BomLineInput("NUT", "*", 2m, Part: "Ngực"), new BomLineInput("NUT", "*", 4m, Part: "Tay"),
            new BomLineInput("MAC", A, 1m), new BomLineInput("DAY", A, 2m), new BomLineInput("DAY", B, 3m), new BomLineInput("DEU", "*", 1m),
            new BomLineInput("KHOA", "*", 0, 0, "Túi", 2, 30, "cm"),
        });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), D0, new[] { new BomLineInput("DEU", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", D0, new[] { new OrderLine(A, 10), new OrderLine(B, 20) });
        var id = f.Iss.CreateIssueDraftCells(o, f.Place("MAY1"), new[] { SX }, new[] { new IssueCell("AO", A, 10), new IssueCell("AO", B, 20), new IssueCell("QUAN", A, 10), new IssueCell("QUAN", B, 20) }, null, "PX1");
        var cells = VoucherPdf.QtyCells(f.C, Doc(f, id)); var cuts = f.Iss.CutList(id);
        (string per, string detail) Note(string m) => VoucherPdf.LineNote(cuts.Where(x => x.Material == m).ToList(), cells, new[] { A, B }, v => v == "AO" ? "Áo" : "Quần");
        Assert.Equal(("6", "Ngực (2), Tay (4) · chỉ dùng cho Áo"), Note("NUT"));
        Assert.Equal(("1", $"Chỉ dùng cho Áo · chỉ dùng cho size {A}"), Note("MAC"));
        Assert.Equal(("theo size", $"Định mức – {A}: 2; {B}: 3 · chỉ dùng cho Áo"), Note("DAY"));
        Assert.Equal(("1", ""), Note("DEU"));
        Assert.Contains("xem Phiếu cắt", Note("KHOA").detail);
        Assert.Equal(new Dictionary<string, decimal> { [A] = 10, [B] = 20 }, cuts.Single(x => x.Material == "KHOA").BySize);
        Assert.Equal(("PHIẾU XUẤT KHO NGUYÊN PHỤ LIỆU", "Cấp cho sản xuất · Khâu may"), VoucherPdf.Heading(Doc(f, id)));
        Assert.Contains(VoucherPdf.Info(f.C, Doc(f, id)), x => x.Label == "Người nhận" && x.Value == Doc(f, id).IssuePlace);
    }

    /// <summary>Tiến độ in trên phiếu thành phẩm tính đến chính phiếu đó: in lại phiếu cũ vẫn ra số cũ; phiếu hủy không tính.</summary>
    [Fact]
    public void FinishedGoods_ProgressAsOfVoucher()
    {
        using var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", D0, new[] { new OrderLine(A, 10), new OrderLine(B, 6) });
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true }; var ch = f.Place("CH1");
        var n1 = fg.Receive(o, ch, new[] { new FgLineInput("AO", A, 4) }, "N1");
        var huy = fg.Receive(o, ch, new[] { new FgLineInput("AO", A, 1) }, "N2"); fg.Cancel(huy, "Nhầm");
        var n3 = fg.Receive(o, ch, new[] { new FgLineInput("AO", A, 6), new FgLineInput("AO", B, 6), new FgLineInput("QUAN", A, 10), new FgLineInput("QUAN", B, 6) }, "N3");
        FgDocRow D(long id) => fg.Docs(o).Single(x => x.Id == id);
        Assert.Equal((16m, 0m, 4m, 12m), FgVoucherPdf.ReceiptProgress(fg, D(n1)).Where(x => x.Variant == "AO").Select(x => (x.Ordered, x.Before, x.Now, x.Left)).Single());
        Assert.Equal((16m, 4m, 12m, 0m), FgVoucherPdf.ReceiptProgress(fg, D(n3)).Where(x => x.Variant == "AO").Select(x => (x.Ordered, x.Before, x.Now, x.Left)).Single());

        fg.ShipRows(o, "X1", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(A, 3) }, "Lẻ");
        fg.ShipRows(o, "X2", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(A, 2), new FgSizeSets(B, 6) }, "Lẻ");
        var x1 = FgVoucherPdf.ShipProgress(f.C, fg, fg.Docs(o, "OUT").Single(x => x.DocNo == "X1")); var x2 = FgVoucherPdf.ShipProgress(f.C, fg, fg.Docs(o, "OUT").Single(x => x.DocNo == "X2"));
        Assert.Equal(new[] { (A, 10m, 0m, 3m, 7m), (B, 6m, 0m, 0m, 6m) }, x1.Select(x => (x.Size, x.Ordered, x.Before, x.Now, x.Left)));
        Assert.Equal(new[] { (A, 10m, 3m, 2m, 5m), (B, 6m, 0m, 6m, 0m) }, x2.Select(x => (x.Size, x.Ordered, x.Before, x.Now, x.Left)));
        foreach (var d in fg.Docs(o)) foreach (var lang in new[] { FgVoucherPdf.Vi, FgVoucherPdf.Ru }) { using var ms = new MemoryStream(); FgVoucherPdf.Generate(f.C, fg, d.Id, lang, ms); Assert.True(ms.Length > 1000); }
    }

    /// <summary>Phiếu dài: nhiều NPL, có cắt, nhiều size – vẫn in được. Đặt VOUCHER_SAMPLES để xuất PDF ra xem.</summary>
    [Fact]
    public void LongVouchers_ManyLinesAndSizes()
    {
        using var f = new Fixture(); new CompanyInfo(f.C) { Name = "Công ty May Mẫu", Address = "01 Đường Mẫu" };
        var many = Enumerable.Range(0, 12).Select(i => $"{150 + i}/80").ToArray();
        var lines = new List<BomLineInput>
        {
            new("KHOA", "*", 0, 0, "Ngực", 2, 60, "cm"), new("KHOA", A, 0, 0, "Lưng", 1, 40, "cm"), new("KHOA", B, 0, 0, "Lưng", 1, 42.5m, "cm"), new("CHI", "*", 0.02m),
        };
        for (var i = 1; i <= 34; i++) { f.Cat.AddMaterial("PL" + i, "Phụ liệu số " + i, "cái", f.Cust); lines.Add(new BomLineInput("PL" + i, "*", 2m, Part: i % 3 == 0 ? "Túi sườn" : null)); }
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), D0, lines.ToArray());
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), D0, lines.Skip(3).ToArray());
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), D0, new[] { new BomLineInput("KHOA", "*", 0, 0, "Cửa quần", 1, 18, "cm") });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", D0, new[] { new OrderLine(A, 1200), new OrderLine(B, 20) });
        var both = new[] { new IssueCell("AO", A, 1200), new IssueCell("AO", B, 20), new IssueCell("QUAN", A, 10) };
        var docs = new Dictionary<string, long>
        {
            ["cat_2_loai"] = f.Iss.CreateIssueDraftCells(o, f.Place("MAY1"), new[] { SX }, both, null, "PX1"),
            ["cap_dai"] = f.Iss.CreateIssueDraftCells(o, f.Place("HT"), new[] { IssueScopes.DongGoi }, new[] { new IssueCell("AO", A, 5), new IssueCell("QUAN", A, 5) }, null, "PX2"),
        };
        var dir = Environment.GetEnvironmentVariable("VOUCHER_SAMPLES");
        foreach (var (name, id) in docs)
        {
            using var ms = new MemoryStream(); VoucherPdf.Generate(f.C, id, ms); Assert.True(ms.Length > 1000);
            if (dir is not null) File.WriteAllBytes(Path.Combine(dir, name + ".pdf"), ms.ToArray());
        }
        var g = f.Cat.AddGrid("G12", "Nhiều size", many.Select(z => (z, (string?)z.Split('/')[0], (string?)"80"))); var p = f.Cat.AddProduct(f.Cust, "SP12", "Áo nhiều size", g); f.Cat.AddVariant(p, "AO", "Áo", "Áo", 1m);
        var o2 = f.Orders.CreateOrder(p, "DH2", D0, many.Select(z => new OrderLine(z, 1500)).ToArray());
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o2, f.Place("CH1"), many.Select(z => new FgLineInput("AO", z, 1000)), "N1");
        fg.ShipRows(o2, "X1", Array.Empty<FgShipRow>(), many.Select(z => new FgSizeSets(z, 1000)), "Giao thẳng");
        foreach (var d in fg.Docs(o2)) { using var ms = new MemoryStream(); FgVoucherPdf.Generate(f.C, fg, d.Id, "vi", ms); if (dir is not null) File.WriteAllBytes(Path.Combine(dir, d.DocNo + ".pdf"), ms.ToArray()); }
    }
}
