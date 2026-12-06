using ClosedXML.Excel;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Ví dụ trong docs/PROMPT_TAO_FILE_BOM.md phải nhập được đúng: số lượng × kích thước quy về ĐVT tồn, vị trí cộng dồn.</summary>
public class PromptBomFormatTests
{
    [Fact]
    public void PromptExample_ImportsWithCorrectQtyAndDimension()
    {
        using var f = new Fixture();
        f.Cat.AddMaterial("VAI-CHINH", "Vải chính", "m", f.Cust);
        f.Cat.AddMaterial("KHOA-CUON-5", "Khóa cuộn #5", "m", f.Cust);
        f.Cat.AddMaterial("CHUN-3CM", "Chun 3cm", "m", f.Cust);
        f.Cat.AddMaterial("TUI-PE", "Túi PE", "cái", f.Cust);
        using var ms = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var v = wb.AddWorksheet("Chủng loại");
            v.Cell(1, 1).Value = "Mã chủng loại"; v.Cell(1, 2).Value = "Tên"; v.Cell(1, 3).Value = "Nhóm (Áo/Quần/Khác)"; v.Cell(1, 4).Value = "SL trong 1 bộ";
            v.Cell(2, 1).Value = "AO"; v.Cell(2, 2).Value = "Áo"; v.Cell(2, 3).Value = "Áo"; v.Cell(2, 4).Value = 1;
            v.Cell(3, 1).Value = "QUAN"; v.Cell(3, 2).Value = "Quần"; v.Cell(3, 3).Value = "Quần"; v.Cell(3, 4).Value = 1;
            var b = wb.AddWorksheet("BOM");
            var h = new[] { "Loại BOM (Tổ cắt/Sản xuất/Đóng gói)", "Áp dụng (mã chủng loại hoặc BỘ)" }.Concat(BomFlat.Headers).ToArray();
            for (var i = 0; i < h.Length; i++) b.Cell(1, i + 1).Value = h[i];
            object?[][] rows =
            {
                new object?[] { "Tổ cắt", "AO", "VAI-CHINH", "110/56", 1.786, null, null, null, 3 },
                new object?[] { "Sản xuất", "AO", "KHOA-CUON-5", "*", 2, 29, "cm", "Túi sườn", null },
                new object?[] { "Sản xuất", "AO", "KHOA-CUON-5", "*", 2, 21, "cm", "Túi tay", null },
                new object?[] { "Sản xuất", "QUAN", "CHUN-3CM", "110/56;110/60", 1, 58, "cm", "Cạp", null },
                new object?[] { "Đóng gói", "BỘ", "TUI-PE", "*", 1, null, null, null, null },
            };
            for (var r = 0; r < rows.Length; r++)
                for (var c = 0; c < rows[r].Length; c++)
                    if (rows[r][c] is { } val) b.Cell(r + 2, c + 1).Value = val is string s ? s : XLCellValue.FromObject(val);
            var cmp = wb.AddWorksheet("Đối chiếu"); cmp.Cell(1, 1).Value = "bỏ qua";
            wb.SaveAs(ms);
        }
        ms.Position = 0;
        var res = ProductExcel.Import(f.C, f.Cust, "MH-PROMPT", "Thử prompt", f.Grid, ms, new DateTime(2026, 1, 1));
        Assert.True(res.ProductCreated);
        var q = new Queries(f.C);
        var prod = q.Products(f.Cust).Single(p => p.Code == "MH-PROMPT");
        decimal Usage(string variant, string type, string mat, string size)
        {
            var bom = q.Boms(prod.Id).Single(x => x.Type == type && (variant == "BỘ" ? x.PerSet : x.VariantCode == variant));
            return q.BomLines(q.BomVersions(bom.Id).First().Id).Where(l => l.Material == mat && l.Size == size).Sum(l => l.Usage);
        }
        Assert.Equal(1.786m, Usage("AO", "SAN_XUAT", "VAI-CHINH", "110/56") + Usage("AO", "TO_CAT", "VAI-CHINH", "110/56"));
        Assert.Equal(1.0m, Usage("AO", "SAN_XUAT", "KHOA-CUON-5", "*"));     // 2×29 cm + 2×21 cm = 1,00 m
        Assert.Equal(0.58m, Usage("QUAN", "SAN_XUAT", "CHUN-3CM", "110/60"));
        Assert.Equal(1m, Usage("BỘ", "DONG_GOI", "TUI-PE", "*"));
    }
}
