// Kiểm tra bộ file nhập (danh mục NPL + BOM từng chủng loại) bằng chính phần mềm:
// tạo CSDL trống, nhập file, tính định mức từng NPL ở từng size cho từng chủng loại, xuất JSON để đối chiếu.
using System.Text.Json;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

var dir = args[0]; var gridList = File.ReadAllText(args[1]).Trim(); var outPath = args[2];
var files = args.Skip(3).ToArray();   // npl.xlsx, bom1.xlsx, bom2.xlsx…
using var c = Db.Open(":memory:");
var cat = new CatalogRepository(c);
var cust = cat.AddCustomer("KH307", "Khách hàng 307");
var items = SizeRules.ParseList(gridList);
var grid = cat.AddGrid("G307", "Lưới 307", items.Select(i => (i.Code, i.Voc, i.Cao)));
using (var fs = File.OpenRead(Path.Combine(dir, files[0]))) cat.ImportMaterials(cust, MaterialExcel.Read(fs));
foreach (var f in files.Skip(1))
{
    using var fs = File.OpenRead(Path.Combine(dir, f));
    var r = ProductExcel.Import(c, cust, "307", "Áo quần 307", grid, fs, new DateTime(2026, 1, 1));
    Console.WriteLine($"{f}: tạo mã hàng={r.ProductCreated}, thêm {r.VariantsAdded} chủng loại, {r.BomVersions} BOM; ghi chú: {string.Join(" | ", r.Notes)}");
}
var orders = new OrderService(c);
var prod = new Queries(c).Products().Single();
var snap = orders.BuildSnapshot(prod.Id, new DateTime(2026, 2, 1));
var result = new List<object>();
foreach (var v in snap.Variants)
{
    var only = snap with { Boms = snap.Boms.Where(b => b.ScopeVariant == v.Code).ToList(), Variants = new() { v }, Maps = snap.Maps.Where(m => m.Variant == v.Code).ToList() };
    foreach (var s in items)
    {
        var d = OrderService.Calculate(only, new[] { new OrderLine(s.Code, 1) });
        foreach (var src in d.Sources.GroupBy(x => x.MaterialCode))
            result.Add(new { var = v.Code, size = s.Code, mat = src.Key, qty = src.Sum(x => x.Qty) });
        foreach (var i in d.Issues.Where(i => i.Material is not null)) Console.WriteLine($"ISSUE {v.Code} {s.Code}: {i.Message}");
    }
}
File.WriteAllText(outPath, JsonSerializer.Serialize(result));
// Xuất file mẫu từng BOM (đúng định dạng màn BOM & định mức) nếu có biến môi trường QLNPL_EXPORT_DIR
if (Environment.GetEnvironmentVariable("QLNPL_EXPORT_DIR") is { Length: > 0 } ex)
{
    Directory.CreateDirectory(ex);
    foreach (var b in new Queries(c).Boms(prod.Id))
    {
        var path = Path.Combine(ex, $"BOM_{b.Name.Replace(" – ", "_").Replace(" ", "_")}_307.xlsx");
        using var fs = File.Create(path); BomExcel.WriteTemplate(c, b.Id, fs);
        Console.WriteLine("Xuất " + path);
    }
}
Console.WriteLine($"Đã tính {result.Count} ô (chủng loại × size × NPL).");
