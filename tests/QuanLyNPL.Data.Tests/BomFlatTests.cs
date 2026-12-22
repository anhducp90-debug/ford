using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Nguyên tắc khai báo BOM mới: Mã NPL | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %.</summary>
public class BomFlatTests
{
    static Fixture F()
    {
        var f = new Fixture();   // lưới 110/56, 110/60, 120/60
        f.Cat.AddMaterial("KC5", "Khóa cuộn #5", "m", f.Cust);
        f.Cat.AddMaterial("MATMEO", "Mắt mèo", "cái", f.Cust);
        return f;
    }

    static MemoryStream Book(params object?[][] rows)
    {
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("BOM");
        for (var i = 0; i < BomFlat.Headers.Length; i++) ws.Cell(1, i + 1).Value = BomFlat.Headers[i];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] is string s) ws.Cell(r + 2, c + 1).Value = s; else if (rows[r][c] is not null) ws.Cell(r + 2, c + 1).Value = Convert.ToDouble(rows[r][c]);
        var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0; return ms;
    }

    [Fact]
    public void NewTemplate_Import_QtyDim_QtyOnly_SizeLists()
    {
        using var f = F();
        var bom = f.Bom.CreateBom(f.VAo, BomType.SanXuat);
        var v = BomExcel.Import(f.Bom, bom, Book(
            new object?[] { "KC5", "*", 2, 29, "cm", "Túi sườn" },
            new object?[] { "KC5", "110/56;110/60", 2, 43, "cm", "Nách", 3 },
            new object?[] { "KC5", "C:60", 2, 45, "cm", "Nách", 3 },
            new object?[] { "VAI", "V:120", 1.25, null, null, "Thân" },              // không kích thước: số lượng = định mức theo m
            new object?[] { "MATMEO", "*", 2, null, null, "Gấu áo" }), new DateTime(2026, 1, 1));
        var res = f.Bom.Resolve(v).Where(r => r.Size == "110/60").ToDictionary(r => (r.Material, r.Part));
        Assert.Equal(0.58m, res[("KC5", "Túi sườn")].Usage);
        Assert.Equal(0.86m, res[("KC5", "Nách")].Usage);                               // size cụ thể ưu tiên hơn C:60
        Assert.Equal(3m, res[("KC5", "Nách")].Waste);
        Assert.Null(res[("VAI", "Thân")].Usage);                                       // vóc 110 không dùng
        Assert.Equal(2m, res[("MATMEO", "Gấu áo")].Usage);
        // Xuất lại theo mẫu mới (gộp size cùng số liệu) rồi nhập lại → y hệt
        var rows = BomFlat.FromVersion(f.C, v);
        Assert.Contains(rows, r => r.Material == "KC5" && r.Part == "Nách" && r.Sizes == "110/56;110/60" && r.Qty == 2 && r.Dim == 43);
        var tpl = new MemoryStream(); BomExcel.WriteTemplate(f.C, bom, tpl); tpl.Position = 0;
        var v2 = BomExcel.Import(f.Bom, bom, tpl, new DateTime(2026, 1, 2));
        string Key(long ver) => string.Join("|", f.Bom.Resolve(ver).OrderBy(r => r.Material).ThenBy(r => r.Part).ThenBy(r => r.Size).Select(r => $"{r.Material}{r.Part}{r.Size}{r.Usage}{r.Waste}"));
        Assert.Equal(Key(v), Key(v2));
        Assert.Equal(BomFlat.FromVersion(f.C, v).Select(BomFlat.Text), BomFlat.FromVersion(f.C, v2).Select(BomFlat.Text));
    }

    [Fact]
    public void Errors_ReportRow()
    {
        using var f = F();
        var bom = f.Bom.CreateBom(f.VAo, BomType.SanXuat);
        var ex = Assert.Throws<BusinessException>(() => BomExcel.Import(f.Bom, bom, Book(
            new object?[] { "KC5", "*", 2, 29, null, "Túi" },          // thiếu đơn vị
            new object?[] { "KC5", "", 2, 29, "cm", "Tay" },           // thiếu size
            new object?[] { "KC5", "*", "abc", null, null, "X" },      // số lượng sai
            new object?[] { "KC5", "999/1", 1, null, null, "Y" }), DateTime.Now));
        foreach (var t in new[] { "Dòng 2", "Dòng 3", "Dòng 4" }) Assert.Contains(t, ex.Message);
    }

    [Fact]
    public void ProductExcel_NewFormat()
    {
        using var f = F();
        var ms = new MemoryStream(); ProductExcel.WriteTemplate(ms, f.Cat.ProductSizeItems(f.Prod), new Queries(f.C).Materials()); ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var b = wb.Worksheet("BOM");
        Assert.Equal(new[] { "Mã NPL", "Tên NPL", "ĐVT tồn", "Size code", "Số lượng", "Kích thước", "Đơn vị kích thước", "Vị trí sử dụng" }, Enumerable.Range(3, 8).Select(c => b.Cell(1, c).GetString()));
        wb.Worksheet("Chủng loại").Row(2).Clear();
        object[][] rows = { new object[] { "Sản xuất", "AO", "KC5", "*", 2, 29, "cm", "Túi sườn", 3 }, new object[] { "Sản xuất", "AO", "MATMEO", "*", 2, "", "", "Gấu" } };
        for (var i = 0; i < rows.Length; i++) for (var j = 0; j < rows[i].Length; j++) b.Cell(i + 2, j < 3 ? j + 1 : j + 3).Value = rows[i][j] is string s ? s : Convert.ToDouble(rows[i][j]);   // bỏ qua Tên NPL, ĐVT
        var o = new MemoryStream(); wb.SaveAs(o); o.Position = 0;
        ProductExcel.Import(f.C, f.Cust, "MH1", "x", 0, o, new DateTime(2026, 1, 1));
        var vid = new Queries(f.C).BomVersions(f.Bom.Find(f.VAo, BomType.SanXuat)!.Value).First().Id;
        var l = new Queries(f.C).BomLines(vid);
        Assert.Equal((0.58m, 3m), (l.Single(x => x.Material == "KC5").Usage, l.Single(x => x.Material == "KC5").Waste));
        Assert.Equal((2m, 2m), (l.Single(x => x.Material == "MATMEO").Usage, l.Single(x => x.Material == "MATMEO").Qty!.Value));
    }
}
