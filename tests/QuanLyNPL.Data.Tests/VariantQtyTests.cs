using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Đơn đặt số lượng khác nhau theo chủng loại: số bộ theo size vẫn nhập (BOM theo bộ, thùng / kiện, tiến độ bộ),
/// số chiếc từng chủng loại đặt riêng (BOM theo chủng loại, cấp phát, nhập thành phẩm).
/// </summary>
public class VariantQtyTests
{
    const string A = "110/56", B = "110/60";
    static Dictionary<string, decimal> P(decimal ao, decimal quan) => new() { ["AO"] = ao, ["QUAN"] = quan };

    [Fact]
    public void Demand_UsesPiecesPerVariant_SetBomUsesSets_OnlyDifferencesStored()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });                                   // theo chủng loại: 1 m / chiếc
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d0, new[] { new BomLineInput("KHOA", "*", 1m) });   // theo bộ
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 100, P(120, 100)), new OrderLine(B, 50) });
        var lines = f.Orders.LoadLines(o);
        Assert.Equal((120m, 100m), (lines[0].PiecesOf("AO", 1), lines[0].PiecesOf("QUAN", 1)));
        Assert.Null(lines[1].Pieces);                                                                 // size không đặt riêng
        Assert.Equal(1L, Db.Scalar(f.C, "SELECT COUNT(*) FROM order_variant_qty WHERE order_id=" + o)); // chỉ lưu AO (QUAN = số bộ × 1)
        var d = f.Orders.CalculateDemand(o);
        Assert.Equal(120m + 100m + 50m * 2, d.TotalByMaterial["VAI"]);
        Assert.Equal(150m, d.TotalByMaterial["KHOA"]);                                                // BOM theo bộ: số bộ
        Assert.True(d.IsComplete);
        Assert.Contains("AO 120", Db.Scalar(f.C, "SELECT after_json FROM audit_log WHERE action='Lập đơn'") as string);
        Assert.Empty(OrderService.PieceNotes(f.Orders.LoadSnapshot(o), lines));                       // BOM theo bộ chỉ là Đóng gói
    }

    [Fact]
    public void Validation_NegativeFractionUnknownVariant_Rejected()
    {
        var f = new Fixture();
        Assert.Throws<BusinessException>(() => f.Orders.CreateOrder(f.Prod, "D1", DateTime.Today, new[] { new OrderLine(A, 10, P(-1, 10)) }));
        Assert.Throws<BusinessException>(() => f.Orders.CreateOrder(f.Prod, "D2", DateTime.Today, new[] { new OrderLine(A, 10, P(1.5m, 10)) }));
        Assert.Throws<BusinessException>(() => f.Orders.CreateOrder(f.Prod, "D3", DateTime.Today, new[] { new OrderLine(A, 10, new Dictionary<string, decimal> { ["XX"] = 3 }) }));
        var o = f.Orders.CreateOrder(f.Prod, "D4", DateTime.Today, new[] { new OrderLine(A, 0, P(0, 15)) });   // chỉ đặt quần
        Assert.Equal(15m, f.Orders.LoadLines(o).Single().PiecesOf("QUAN", 1));
    }

    [Fact]
    public void Issue_OrderedPerVariant_IsPieces_SetIssueLimitedByFewerVariant()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 100, P(120, 100)) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("CHI", 1000m) }));
        var objs = f.Iss.Objects(o, IssueScopes.SanXuat).ToDictionary(x => x.Code, x => x.Sizes.Single().Ordered);
        Assert.Equal((120m, 100m), (objs["AO"], objs["QUAN"]));
        var cap = f.Iss.Capacity(o, new[] { IssueScopes.SanXuat }, new[] { "AO", "QUAN" }).sizes.Single();
        Assert.Equal(100m, cap.MaxSets);                                                            // cả bộ: giới hạn bởi quần
        Assert.Equal(120m, f.Iss.Capacity(o, new[] { IssueScopes.SanXuat }, new[] { "AO" }).sizes.Single().MaxSets);
        f.Iss.IssueNow(o, f.Place("TO1"), new[] { IssueScopes.SanXuat }, new[] { "AO", "QUAN" }, new[] { new OrderLine(A, 100) }, "X1");
        f.Iss.IssueNow(o, f.Place("TO1"), new[] { IssueScopes.SanXuat }, new[] { "AO" }, new[] { new OrderLine(A, 20) }, "X2");   // lẻ 20 áo
        Assert.All(f.Iss.Objects(o, IssueScopes.SanXuat), x => Assert.Equal(0m, x.Sizes.Single().Remaining));
        f.Iss.CloseOrder(o);                                                                        // cấp đủ: đóng được, không hỏi thiếu
    }

    [Fact]
    public void Adjust_KeepsOrChangesPieces_WarnsBelowIssued()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 100, P(120, 100)) });
        var adj = new OrderAdjustmentService(f.C, f.Orders, f.Stock);
        var pv = adj.Preview(o, new[] { new OrderLine(A, 100, P(130, 90)) });
        Assert.Equal((220m, 220m), (pv.Deltas.Single().Before, pv.Deltas.Single().After));
        adj.Apply(o, new[] { new OrderLine(A, 100, P(130, 90)) }, "Khách đổi cơ cấu");
        var l = f.Orders.LoadLines(o).Single();
        Assert.Equal((130m, 90m), (l.PiecesOf("AO", 1), l.PiecesOf("QUAN", 1)));
        adj.Apply(o, new[] { new OrderLine(A, 80) }, "Về theo bộ");
        Assert.Null(f.Orders.LoadLines(o).Single().Pieces);
        Assert.Equal(0L, Db.Scalar(f.C, "SELECT COUNT(*) FROM order_variant_qty"));
    }

    [Fact]
    public void FinishedGoods_OrderedPieces_FollowVariantQty()
    {
        var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 100, P(120, 100)) });
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        Assert.Equal((120m, 100m), (fg.OrderedPieces(o)[("AO", A)], fg.OrderedPieces(o)[("QUAN", A)]));
        fg.Receive(o, f.Place("TO1"), new[] { new FgLineInput("AO", A, 120), new FgLineInput("QUAN", A, 100) }, "N1");
        Assert.Equal(100m, fg.SizeStock(o).Single().Synced);                                         // đồng bộ = 100 bộ, 20 áo lẻ
        var sbv = fg.StockByVariant(o); var row = sbv.Rows.Single(r => (string)sbv.Val(r, "Chủng loại")! == "AO");
        Assert.Equal((120m, 120m), ((decimal)sbv.Val(row, "Số lượng đơn (chiếc)")!, (decimal)sbv.Val(row, "Đã nhập (chiếc)")!));
    }
}

/// <summary>Bản Lite: kho thành phẩm độc lập – không kho NPL, không BOM; giới hạn nhập theo số lượng đơn, vượt cần lý do (PIN ở giao diện).</summary>
public class FgStandaloneTests
{
    const string A = "110/56", B = "110/60";
    static FgLineInput L(string v, string s, decimal q) => new(v, s, q);

    static (Fixture f, long o, FinishedGoodsService fg) Setup()
    {
        var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 10), new OrderLine(B, 0, new Dictionary<string, decimal> { ["AO"] = 0, ["QUAN"] = 4 }) },
            DateTime.Today.AddDays(30));
        return (f, o, new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true });
    }

    [Fact]
    public void Receive_CappedByOrderAcrossPlaces_OverNeedsReason()
    {
        var (f, o, fg) = Setup();
        Assert.Equal(new[] { A, B }, fg.ActiveSizes(o));
        Assert.Contains(fg.Progress(), p => p.OrderId == o);                                        // hiện cả đơn chưa nhập gì
        fg.Receive(o, f.Place("TO1"), new[] { L("AO", A, 6), L("QUAN", A, 6) }, "N1");
        fg.Receive(o, f.Place("TO2"), new[] { L("AO", A, 4) }, "N2");                              // nơi giao khác, cùng giới hạn của đơn
        var ex = Assert.Throws<FgOverOrderException>(() => fg.Receive(o, f.Place("TO2"), new[] { L("AO", A, 1), L("QUAN", A, 4) }, "N3"));
        Assert.Contains("AO size 110/56: nhập 1, đơn 10, đã nhập 10, còn 0", ex.Message);
        Assert.Throws<FgOverOrderException>(() => fg.Receive(o, f.Place("TO2"), new[] { L("AO", B, 1) }, "N3"));   // size đơn không đặt áo
        var id = fg.Receive(o, f.Place("TO2"), new[] { L("AO", A, 1), L("QUAN", A, 4) }, "N3", overReason: "Khách đặt thêm 1 áo mẫu");
        Assert.Equal("Nhập vượt đơn: Khách đặt thêm 1 áo mẫu", fg.Docs(o).Single(d => d.Id == id).Reason);
        Assert.Equal(1L, Db.Scalar(f.C, "SELECT COUNT(*) FROM audit_log WHERE action='Nhập thành phẩm vượt đơn'"));
        Assert.Contains(fg.Progress().Single().Problems, p => p.StartsWith("Nhập vượt đơn: AO 110/56 +1"));
        Assert.Equal(2, fg.Sources(o).Count);
        fg.Receive(o, null, new[] { L("QUAN", B, 4) }, "N4");                                       // không ghi nơi giao
        Assert.Contains(fg.Sources(o), s => s.Place == "(không ghi nơi giao)");
        Assert.Throws<BusinessException>(() => fg.Receive(o, null, new[] { L("XX", A, 1) }, "N5", overReason: "x"));
    }

    [Fact]
    public void NoNplChecks_PackShipAndClose()
    {
        var (f, o, fg) = Setup();
        fg.Receive(o, f.Place("TO1"), new[] { L("AO", A, 10), L("QUAN", A, 10) }, "N1");
        Assert.Null(fg.SizeStock(o).First().PackagingSets);
        fg.DeclareRows(o, new[] { new FgPackRow(FinishedGoodsService.Thung, "1-2", A, 5) });
        Assert.Equal(2, fg.ConfirmRows(o, new[] { new FgPackRow(FinishedGoodsService.Thung, "1-2", A, 5) }));
        fg.ShipRows(o, "X1", new[] { new FgShipRow(FinishedGoodsService.Thung, A, "1-2") });
        fg.CloseOrder(o);                                                                           // không quyết toán NPL
        Assert.Equal("CLOSED", Db.Scalar(f.C, "SELECT status FROM \"order\" WHERE id=" + o));
    }
}

public class OrderInfoTests
{
    [Fact]
    public void UpdateInfo_DatesWithReason_Audited_RulesChecked()
    {
        var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 12, 1), new[] { new OrderLine("110/56", 10) }, new DateTime(2027, 1, 1));
        Assert.Throws<BusinessException>(() => f.Orders.UpdateInfo(o, new DateTime(2026, 12, 1), new DateTime(2026, 12, 25), " "));          // thiếu lý do
        Assert.Throws<BusinessException>(() => f.Orders.UpdateInfo(o, new DateTime(2026, 12, 1), new DateTime(2026, 11, 30), "x"));         // hạn trước ngày đặt
        Assert.Throws<BusinessException>(() => f.Orders.UpdateInfo(o, new DateTime(2026, 12, 1), new DateTime(2027, 1, 1), "x"));           // không đổi
        f.Orders.UpdateInfo(o, new DateTime(2026, 12, 2), new DateTime(2026, 12, 25), "Khách giao sớm");
        var r = new Queries(f.C).Orders().Single();
        Assert.Equal((new DateTime(2026, 12, 2), (DateTime?)new DateTime(2026, 12, 25)), (r.OrderDate, r.DueDate));
        Assert.Equal("Ngày đặt 01/12/2026; hạn giao 01/01/2027", Db.Scalar(f.C, "SELECT before_json FROM audit_log WHERE action='Sửa thông tin đơn'"));
        f.Orders.UpdateInfo(o, new DateTime(2026, 12, 2), null, "Bỏ hạn");
        Assert.Null(new Queries(f.C).Orders().Single().DueDate);
        f.Orders.SetStatus(o, false);
        Assert.Throws<BusinessException>(() => f.Orders.UpdateInfo(o, new DateTime(2026, 12, 2), new DateTime(2027, 1, 5), "x"));           // đơn đã đóng
    }
}
