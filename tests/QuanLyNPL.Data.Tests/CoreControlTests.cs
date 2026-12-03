using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Bản 2.10.0: khóa sổ theo kỳ, tự kiểm tra dữ liệu, đối chiếu bảng tổng vật tư của khách.</summary>
public class CoreControlTests
{
    [Fact]
    public void PeriodLock_BlocksPostingIntoLockedPeriod_ButAllowsToday()
    {
        using var f = new Fixture();
        var lk = new PeriodLockService(f.C);
        var n1 = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 50m) }); f.Stock.SetDocDate(n1, DateTime.Today.AddDays(-5)); f.Stock.Confirm(n1);
        Assert.Throws<BusinessException>(() => lk.Lock(DateTime.Today.AddDays(1), "tương lai"));
        Assert.Throws<BusinessException>(() => lk.Lock(DateTime.Today.AddDays(-3), " "));
        lk.Lock(DateTime.Today.AddDays(-3), "Chốt số liệu");
        Assert.Equal(DateTime.Today.AddDays(-3), lk.LockedUntil());
        var n2 = f.Stock.CreateDraft("IN", "N2", new[] { ("VAI", 5m) });
        Assert.Contains("khóa sổ", Assert.Throws<BusinessException>(() => f.Stock.SetDocDate(n2, DateTime.Today.AddDays(-4))).Message);
        f.Stock.Confirm(n2);                                                           // hôm nay: được
        Assert.Throws<BusinessException>(() => new DeleteService(f.C).DeleteDoc(n1, "thử"));   // phiếu kỳ đã khóa không xóa được
        f.Stock.Reverse(n1, "Nhập nhầm", "HUY1");                                       // hủy bằng phiếu đảo hôm nay: được
        Assert.Empty(new IntegrityService(f.C).Run().Where(i => i.Level == "Lỗi"));    // kỳ đã khóa không đổi
        Assert.Throws<BusinessException>(() => lk.Lock(DateTime.Today.AddDays(-4), "lùi"));
        lk.Unlock("Sửa chứng từ tháng trước");
        Assert.Null(lk.LockedUntil());
        Assert.Equal(2, lk.History().Count);
    }

    [Fact]
    public void Integrity_Clean_ThenDetectsTampering()
    {
        using var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var d = f.IssueDraft(o, "X1"); f.Iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        var ig = new IntegrityService(f.C);
        Assert.Empty(ig.Run());
        // giả lập sửa tay cơ sở dữ liệu
        Db.Exec(f.C, "UPDATE stock_txn SET qty_signed='-25' WHERE doc_id=$d", null, ("$d", d));
        Db.Exec(f.C, "UPDATE carry_ledger SET closing='7' WHERE doc_id=$d", null, ("$d", d));
        var issues = ig.Run();
        Assert.Contains(issues, i => i.Area == "Giao dịch kho" && i.Level == "Lỗi");
        Assert.Contains(issues, i => i.Area == "Sổ cân đối" && i.Level == "Lỗi");
        Db.Exec(f.C, "UPDATE stock_txn SET qty_signed='-500' WHERE doc_id=$d", null, ("$d", d));
        Assert.Contains(ig.Run(), i => i.Area == "Tồn kho" && i.Message.Contains("âm"));
    }

    [Fact]
    public void Integrity_DetectsLockedPeriodChange()
    {
        using var f = new Fixture();
        var n1 = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 50m) }); f.Stock.SetDocDate(n1, DateTime.Today.AddDays(-5)); f.Stock.Confirm(n1);
        new PeriodLockService(f.C).Lock(DateTime.Today.AddDays(-1), "Chốt");
        Db.Exec(f.C, "UPDATE stock_txn SET qty_signed='40'");                          // sửa tay số liệu kỳ đã khóa
        Assert.Contains(new IntegrityService(f.C).Run(), i => i.Area == "Khóa sổ");
    }

    [Fact]
    public void CustomerTotals_ReadCustomerOwnLayout_MatchByName_Compare()
    {
        using var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 0.78m), new BomLineInput("CHI", "*", 0.08m, 5m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 1000) });   // 2000 SP (áo + quần)
        using var ms = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("NPL");
            ws.Cell(1, 2).Value = "BẢNG THỐNG KÊ NGUYÊN PHỤ LIỆU";
            string[] h = { "STT", "TÊN NPL", "ĐỊNH MỨC", "ĐƠN VỊ", "SỐ LƯỢNG HÀNG", "TỔNG VẬT TƯ", "GHI CHÚ" };
            for (var i = 0; i < h.Length; i++) ws.Cell(4, i + 1).Value = h[i];
            ws.Cell(5, 1).Value = 1; ws.Cell(5, 2).Value = "Vải chính"; ws.Cell(5, 4).Value = "M"; ws.Cell(5, 6).Value = 1560;
            ws.Cell(6, 1).Value = 2; ws.Cell(6, 2).Value = "CHỈ"; ws.Cell(6, 4).Value = "CUỘN"; ws.Cell(6, 6).Value = 169;
            ws.Cell(7, 1).Value = 3; ws.Cell(7, 2).Value = "Mác HDSD"; ws.Cell(7, 6).Value = 2040;
            wb.SaveAs(ms);
        }
        ms.Position = 0;
        var rows = CustomerTotalsCompare.Read(ms);
        Assert.Equal(3, rows.Count);
        var t = CustomerTotalsCompare.Compare(f.C, o, rows);
        object? Res(string name) => t.Rows.Single(r => (string)r[2]! == name)[8];
        Assert.Equal("KHỚP", Res("Vải chính"));                // 2000 × 0,78
        Assert.Equal("LỆCH NHỎ", Res("Chỉ"));                  // phần mềm 168, khách 169 → −0,6%
        Assert.Contains(t.Rows, r => (string)r[8]! == "KHÔNG TÌM THẤY NPL" && (string)r[2]! == "Mác HDSD");
        Assert.DoesNotContain(t.Rows, r => (string)r[8]! == "KHÔNG CÓ TRONG BẢNG KHÁCH");
    }
}
