using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Cấp phát theo Ô chủng loại × size (12/2026, chủ dự án dùng thử đơn DH-0001 đặt lệch 166 / 167 chiếc giữa chủng loại):
/// cấp đúng số chiếc từng ô (không bị kéo về số bộ nhỏ nhất), một phiếu cấp vài ô lẻ, vượt từng ô cần lý do,
/// nhu cầu NPL giống hệt cách nhập theo bộ, BOM theo bộ lấy dòng "bộ" (tự tính = đồng bộ của các ô), phiếu nháp sửa được số lượng.
/// </summary>
public class IssueCellTests
{
    const string A = "110/56", B = "110/60", C = "120/60";
    static Dictionary<string, decimal> P(decimal ao, decimal quan) => new() { ["AO"] = ao, ["QUAN"] = quan };

    static (Fixture f, long o) Setup(bool quanSanXuat = true)
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });                                              // Tổ cắt: 1 m vải / chiếc
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.01m) });
        if (quanSanXuat) f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.02m) });
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d0, new[] { new BomLineInput("KHOA", "*", 1m) });   // Đóng gói theo bộ
        var o = f.Orders.CreateOrder(f.Prod, "DH-0001", new DateTime(2026, 2, 1),
            new[] { new OrderLine(A, 166, P(167, 166)), new OrderLine(B, 166, P(166, 167)), new OrderLine(C, 166) });
        return (f, o);
    }

    static List<IssueQtyRow> Rows(Fixture f, long doc) => f.Iss.DocQuantities(doc).OrderBy(r => r.Type).ThenBy(r => r.Object).ThenBy(r => r.Size).ToList();

    [Fact]
    public void CellCapacity_ShowsPiecesOfEachVariant_NotTheSmallestSets()
    {
        var (f, o) = Setup();
        var (cells, sets, errs) = f.Iss.CellCapacity(o, new[] { IssueScopes.ToCat });
        Assert.Empty(errs);
        Assert.Empty(sets);                                                                                   // Tổ cắt khai theo chủng loại: không có dòng bộ
        Assert.Equal((167m, 167m), cells.Where(c => c.Variant == "AO" && c.Size == A).Select(c => (c.Ordered, c.Remaining)).Single());
        Assert.Equal((166m, 166m), cells.Where(c => c.Variant == "QUAN" && c.Size == A).Select(c => (c.Ordered, c.Remaining)).Single());
        Assert.Equal(167m, cells.Single(c => c.Variant == "QUAN" && c.Size == B).Remaining);
        Assert.Equal(998m, cells.Sum(c => c.Ordered));                                                         // 167+166 + 166+167 + 166+166
    }

    [Fact]
    public void OneDoc_IssuesSingleCells_OfDifferentVariantsAndSizes()
    {
        var (f, o) = Setup(); var to = f.Place("TO1");
        var doc = f.Iss.CreateIssueDraftCells(o, to, new[] { IssueScopes.ToCat },
            new[] { new IssueCell("AO", A, 100), new IssueCell("QUAN", C, 50) }, null, "PX1");
        Assert.Equal(new[] { new IssueQtyRow(IssueScopes.ToCat, "AO", A, 100), new IssueQtyRow(IssueScopes.ToCat, "QUAN", C, 50) }, Rows(f, doc));
        Assert.Equal(150m, f.Iss.CarryInfo(doc)["VAI"].demand);                                                  // 1 m × 150 chiếc
        var cells = IssueService.DocCells(f.C, doc);
        Assert.Equal(2, cells.Count);
        Assert.Contains(new IssueCell("AO", A, 100), cells);
        var (cap, _, _) = f.Iss.CellCapacity(o, new[] { IssueScopes.ToCat });
        Assert.Equal(67m, cap.Single(c => c.Variant == "AO" && c.Size == A).Remaining);                          // nháp giữ chỗ
    }

    [Fact]
    public void FullCell_167_IsIssuable_OverNeedsReason()
    {
        var (f, o) = Setup(); var to = f.Place("TO1");
        f.Iss.CreateIssueDraftCells(o, to, new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", A, 167), new IssueCell("QUAN", A, 166) }, null, "PX1");
        var to2 = f.Place("TO2");
        var ex = Assert.Throws<BusinessException>(() => f.Iss.CreateIssueDraftCells(o, to2, new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", A, 1) }, null, "PX2"));
        Assert.Contains("vượt", ex.Message);
        var d2 = f.Iss.CreateIssueDraftCells(o, to2, new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", A, 1) }, null, "PX2", "Khách cho làm dư 1 chiếc");
        Assert.Single(Rows(f, d2));
    }

    [Fact]
    public void Cells_GiveSameNplDemand_AsTheOldSetsEntry()
    {
        var (f, o) = Setup();
        var types = new[] { IssueScopes.ToCat, IssueScopes.SanXuat, IssueScopes.DongGoi };
        var old = f.Iss.CreateIssueDraft(o, f.Place("TO1"), types, new[] { "AO", "QUAN" }, new[] { new OrderLine(C, 10), new OrderLine(A, 20) }, "PX1");
        var neu = f.Iss.CreateIssueDraftCells(o, f.Place("TO2"), types,
            new[] { new IssueCell("AO", C, 10), new IssueCell("QUAN", C, 10), new IssueCell("AO", A, 20), new IssueCell("QUAN", A, 20) }, null, "PX2");
        Assert.Equal(Rows(f, old), Rows(f, neu));
        Assert.Equal(f.Iss.CarryInfo(old).ToDictionary(k => k.Key, k => k.Value.demand), f.Iss.CarryInfo(neu).ToDictionary(k => k.Key, k => k.Value.demand));
    }

    [Fact]
    public void SetBom_TakesTheSetRow_AutoFromCells_OrTyped()
    {
        var (f, o) = Setup();
        var types = new[] { IssueScopes.ToCat, IssueScopes.DongGoi };
        var auto = f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), types, new[] { new IssueCell("AO", A, 120), new IssueCell("QUAN", A, 100) }, null, "PX1");
        Assert.Contains(new IssueQtyRow(IssueScopes.DongGoi, IssueScopes.SetObject, A, 100), Rows(f, auto));     // đồng bộ = min(120, 100)
        var typed = f.Iss.CreateIssueDraftCells(o, f.Place("TO2"), types, new[] { new IssueCell("AO", C, 50), new IssueCell("QUAN", C, 50) },
            new[] { new OrderLine(C, 30) }, "PX2");
        Assert.Contains(new IssueQtyRow(IssueScopes.DongGoi, IssueScopes.SetObject, C, 30), Rows(f, typed));
        var only = f.Iss.CreateIssueDraftCells(o, f.Place("TO3"), new[] { IssueScopes.DongGoi }, Array.Empty<IssueCell>(), new[] { new OrderLine(B, 40) }, "PX3");
        Assert.Equal(new[] { new IssueQtyRow(IssueScopes.DongGoi, IssueScopes.SetObject, B, 40) }, Rows(f, only));
        var (_, sets, _) = f.Iss.CellCapacity(o, new[] { IssueScopes.DongGoi });
        Assert.Equal(166m - 40m, sets.Single(s => s.Size == B).Remaining);
    }

    [Fact]
    public void VariantWithoutSanXuatBom_IsBlocked_NotSkippedSilently()
    {
        var (f, o) = Setup(quanSanXuat: false);
        var ex = Assert.Throws<BusinessException>(() => f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), new[] { IssueScopes.SanXuat },
            new[] { new IssueCell("AO", A, 10), new IssueCell("QUAN", A, 10) }, null, "PX1"));
        Assert.Contains("QUAN", ex.Message);
        var (cells, _, _) = f.Iss.CellCapacity(o, new[] { IssueScopes.SanXuat });
        Assert.NotNull(cells.First(c => c.Variant == "QUAN").Missing);
        Assert.Null(cells.First(c => c.Variant == "AO").Missing);
        Assert.Throws<BusinessException>(() => f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), new[] { IssueScopes.ToCat }, Array.Empty<IssueCell>(), null, "PX1"));   // không có số nào
    }

    [Fact]
    public void Draft_QuantitiesCanBeEdited_DemandRecalculated()
    {
        var (f, o) = Setup(); var to = f.Place("TO1");
        var doc = f.Iss.CreateIssueDraftCells(o, to, new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", A, 10) }, null, "PX1");
        f.Iss.UpdateIssueDraftCells(doc, new[] { new IssueCell("AO", A, 167), new IssueCell("QUAN", B, 5) }, null);
        Assert.Equal(new[] { new IssueQtyRow(IssueScopes.ToCat, "AO", A, 167), new IssueQtyRow(IssueScopes.ToCat, "QUAN", B, 5) }, Rows(f, doc));
        Assert.Equal(172m, f.Iss.CarryInfo(doc)["VAI"].demand);
        Assert.Throws<BusinessException>(() => f.Iss.UpdateIssueDraftCells(doc, new[] { new IssueCell("AO", A, 168) }, null));   // vượt: phiếu không lập lại vượt
        Assert.Equal(167m, Rows(f, doc).First().Qty);                                                           // sửa không được thì giữ nguyên
    }
}
