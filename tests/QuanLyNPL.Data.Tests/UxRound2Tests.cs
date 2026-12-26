using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Cải tiến trải nghiệm Đợt 2 (mục 77). Mỗi bài không đạt trên mã cũ.</summary>
public class UxRound2Tests
{
    const string SX = IssueScopes.SanXuat;

    /// <summary>UX-02: NPL khai theo size (không có dòng *) mà thiếu size của đơn → cảnh báo, không âm thầm tính 0; ghi 0 tường minh hoặc dòng * thì hết cảnh báo.</summary>
    [Fact]
    public void Ux02_SizeSpecificMaterialMissingSize_IsWarned()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[]
        {
            new BomLineInput("CHI", "*", 0.1m),
            new BomLineInput("KHOA", "110/56", 1m), new BomLineInput("KHOA", "110/60", 1m),   // khóa chỉ khai 2 size
        });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10), new OrderLine("120/60", 5) });
        var d = f.Orders.CalculateDemand(o);
        Assert.True(d.IsComplete);                                                             // không chặn (mục 17)
        var g = Assert.Single(d.Gaps);
        Assert.Equal(("KHOA", "120/60"), (g.Material, g.Size));
        Assert.Contains("size 120/60: KHOA", OrderService.GapText(d.Gaps));
        Assert.Equal(new[] { "KHOA" }, OrderService.GapsBySize(f.Orders.LoadSnapshot(o), new[] { "110/56", "120/60" })["120/60"]);
        // ghi 0 tường minh: hết cảnh báo
        var bomAo = Db.Scalar(f.C, "SELECT id FROM bom WHERE scope_variant_id=$v", null, ("$v", f.VAo)) is long id ? id : 0;
        f.Bom.AddVersion(bomAo, d0.AddDays(1), new[] { new BomLineInput("CHI", "*", 0.1m), new BomLineInput("KHOA", "110/56", 1m), new BomLineInput("KHOA", "110/60", 1m), new BomLineInput("KHOA", "120/60", 0m) });
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", d0.AddDays(2), new[] { new OrderLine("120/60", 5) });
        Assert.Empty(f.Orders.CalculateDemand(o2).Gaps);
    }

    /// <summary>UX-14: màn cấp phát xem trước "NPL sẽ cấp" trước khi bấm Cấp ngay – đúng số phiếu nháp sẽ lập.</summary>
    [Fact]
    public void Ux14_PreviewIssue_MatchesDraftLines()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.15m), new BomLineInput("KHOA", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("CHI", 2m), ("KHOA", 100m) }));
        var cells = new[] { new IssueCell("AO", "110/56", 10), new IssueCell("QUAN", "110/56", 10) };
        var pv = f.Iss.PreviewCells(o, f.Place("TO1"), new[] { SX }, cells, null);
        var id = f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), new[] { SX }, cells, null, "PX1");
        var lines = new Queries(f.C).DocLines(id);
        Assert.Equal(lines.Select(l => (l.Material, l.Suggested ?? 0)).OrderBy(x => x.Material), pv.Select(p => (p.Material, p.Suggested)).OrderBy(x => x.Material));
        var chi = pv.Single(p => p.Material == "CHI");
        Assert.Equal((3m, 3m, 2m), (chi.Demand, chi.Suggested, chi.Available));                // 20 × 0,15 = 3 cuộn; tồn 2 → thiếu
        Assert.True(chi.Short);
    }

    /// <summary>UX-11: phiếu nhập thấy các đơn mở còn cần bao nhiêu và sau phiếu thừa / thiếu.</summary>
    [Fact]
    public void Ux11_OpenNeedBalance_ForReceiptLines()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 30) });           // cần 60
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 20m) }));
        var nb = new ReportService(f.C, f.Orders, f.Stock).OpenNeedBalance();
        Assert.Equal((60m, (decimal?)-40m), nb["VAI"]);                                        // còn thiếu 40 → nhập 40 là đủ
    }

    /// <summary>UX-16: cấp tròn – phần thực cấp vượt đề xuất được chọn là hao hụt cho phép: tổ không bị nhắc trả, quyết toán ghi hao hụt.</summary>
    [Fact]
    public void Ux16_RoundingExcess_AsAllowedLoss()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 1.35m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 20) });   // 54 m
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 200m) }));
        var a = f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 20), new IssueCell("QUAN", "110/56", 20) }, null, "PX1");
        f.Iss.SetActual(a, "VAI", 55m);                                                         // cấp tròn 55 m
        f.Stock.Confirm(a, roundingAsLoss: true);
        Assert.Equal(0m, f.Closing(o, "VAI"));
        var s = f.Iss.Settlement(o).Single(x => x.Material == "VAI");
        Assert.Equal((0m, 1m), (s.Due, s.Loss));
        // mặc định (không chọn): phần vượt là dư của tổ như cũ
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", d0, new[] { new OrderLine("110/56", 20) });
        var b = f.Iss.CreateIssueDraftCells(o2, f.Place("TO1"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 20), new IssueCell("QUAN", "110/56", 20) }, null, "PX2");
        f.Iss.SetActual(b, "VAI", 55m); f.Stock.Confirm(b);
        Assert.Equal(1m, f.Closing(o2, "VAI"));
    }

    /// <summary>UX-20: chân chữ ký gọn theo loại phiếu (phiếu cấp / trả: Thủ kho · Bên nhận / Bên giao); tên người vận hành in dưới Thủ kho.</summary>
    [Fact]
    public void Ux20_CompactSignatures()
    {
        Assert.Equal(new[] { Signatures.ThuKho, Signatures.BenNhan }, Signatures.Issue);
        Assert.Equal(new[] { Signatures.BenGiao, Signatures.ThuKho }, Signatures.Receipt);
        Assert.Equal(new[] { Signatures.ThuKho, Signatures.KeHoach, Signatures.BenNhan }, Signatures.FgShip);
        Assert.Equal(Signatures.ThuKho, Signatures.OperatorUnder(Signatures.Issue));
        Assert.Equal(Signatures.NguoiLap, Signatures.OperatorUnder(Signatures.Report));
    }

    /// <summary>UX-24: nhập lại số đếm từ chính file phiếu kiểm kê đã xuất; dòng để trống = chưa đếm (không điều chỉnh).</summary>
    [Fact]
    public void Ux24_ReadCountedFromExportedSheet()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 50m), ("CHI", 10m) }));
        var sheet = new ReportService(f.C, f.Orders, f.Stock).CountSheet(f.Cust, true);
        using var ms = new MemoryStream(); ReportExporter.ToExcel(sheet, ms); ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        var head = ws.RowsUsed().First(r => r.Cells().Any(c => c.GetString() == "Số đếm thực tế"));
        var col = head.Cells().First(c => c.GetString() == "Số đếm thực tế").Address.ColumnNumber;
        var codeCol = head.Cells().First(c => c.GetString() == "Mã NPL").Address.ColumnNumber;
        ws.RowsUsed().First(r => r.Cell(codeCol).GetString() == "VAI").Cell(col).Value = 48;   // CHI để trống: chưa đếm
        using var out2 = new MemoryStream(); wb.SaveAs(out2); out2.Position = 0;
        var counted = StockCountService.ReadCountSheet(out2);
        Assert.Equal(new[] { ("VAI", 48m) }, counted);
    }

    /// <summary>UX-09: file mẫu BOM có danh sách chọn (Mã NPL, size, đơn vị kích thước); lỗi size liệt kê size của lưới, lưới size chữ không nhắc vóc / chiều cao.</summary>
    [Fact]
    public void Ux09_BomTemplateLists_AndSizeErrorListsGrid()
    {
        using var ms = new MemoryStream();
        BomExcel.WriteTemplate(ms, "KH1", "MH1", "AO", "BOM", new[] { "S", "M", "L" }, null, new[] { ("VAI", "Vải", "m"), ("CHI", "Chỉ", "cuộn") });
        ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet("BOM");
        bool Has(int col) => ws.DataValidations.Any(v => v.AllowedValues == XLAllowedValues.List && v.Ranges.Any(r => r.Contains(ws.Cell(2, col))));
        Assert.True(Has(1) && Has(4) && Has(7));                                               // Mã NPL, Size code, Đơn vị kích thước
        Assert.DoesNotContain(wb.Worksheet("HƯỚNG DẪN").CellsUsed(), c => c.GetString().Contains("V:52"));   // lưới size chữ: không nhắc vóc / chiều cao

        using var f = new Fixture();
        var g = f.Cat.AddGrid("G_CHU", "S M L", new[] { ("S", (string?)null, (string?)null), ("M", null, null), ("L", null, null) });
        var p = f.Cat.AddProduct(f.Cust, "MH2", "Áo", g); var v = f.Cat.AddVariant(p, "TS", "Áo thun", "Áo", 1);
        var ex = Assert.Throws<BusinessException>(() => f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), DateTime.Today, new[] { new BomLineInput("CHI", "XXL", 1m) }));
        Assert.Contains("S, M, L", ex.Message);
        Assert.DoesNotContain("V:<vóc>", ex.Message);
    }

    /// <summary>UX-16: NPL đếm được (cuộn chỉ) cấp nguyên cuộn – phần lẻ dưới 1 đơn vị ghi "lẻ do cấp nguyên", không ghi % hao hụt lớn (vd. 150%).</summary>
    [Fact]
    public void Ux16_Settlement_SmallCountLeftover_NoBigPercent()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.05m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 4) });   // 8 SP × 0,05 = 0,4 cuộn → đề xuất 1 cuộn
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("CHI", 10m) }));
        var to = f.Place("TO1");
        f.Iss.IssueNowCells(o, to, new[] { SX }, new[] { new IssueCell("AO", "110/56", 4), new IssueCell("QUAN", "110/56", 4) }, null, "PX1");
        new FinishedGoodsService(f.C, f.Orders, f.Iss).Receive(o, to, new[] { new FgLineInput("AO", "110/56", 4), new FgLineInput("QUAN", "110/56", 4) }, "NTP1");
        var rep = new ReportService(f.C, f.Orders, f.Stock).SettlementReport(o);
        var line = Assert.Single(rep.Filters, x => x.StartsWith("Hao hụt thực tế"));
        Assert.Contains("lẻ do cấp nguyên", line);
        Assert.DoesNotContain("150%", line);
    }

    /// <summary>Bảng không có tiêu đề (bảng xem trước "NPL sẽ cấp") xuất Excel không lỗi – lỗi do lượt bấm thử mọi nút tìm ra (sheetName trống).</summary>
    [Fact]
    public void UntitledTable_ExportsToExcel()
    {
        var t = new ReportTable("", Array.Empty<string>(), new[] { "Mã" }, new List<object?[]> { new object?[] { "X" } });
        using var ms = new MemoryStream();
        ReportExporter.ToExcel(t, ms);
        ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        Assert.Equal("Bang", wb.Worksheet(1).Name);
    }
}
