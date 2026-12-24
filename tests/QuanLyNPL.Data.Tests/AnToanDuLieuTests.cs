using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Audit an toàn dữ liệu (12/2026): lỗi giữa chừng không để dữ liệu ghi dở, tệp sai không làm "lỗi không mong muốn",
/// tệp khóa hỏng vẫn mở được bằng mã khôi phục, PIN không bị khóa chết, nhật ký ghi đúng thiết lập đã đổi.
/// </summary>
[Collection("MasterData")]
public class AnToanDuLieuTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "gs_antoan_" + Guid.NewGuid().ToString("N"));
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_root, true); } catch (IOException) { } }

    /// <summary>Giả lập lỗi ghi đĩa / lỗi bất ngờ ở một câu lệnh ghi (trigger báo lỗi khi gặp điều kiện).</summary>
    static int _trig;
    static void FailWhen(SqliteConnection c, string table, string when, string op = "INSERT") =>
        Db.Exec(c, $"CREATE TEMP TRIGGER gs_fail_{Interlocked.Increment(ref _trig)} BEFORE {op} ON \"{table}\" WHEN {when} BEGIN SELECT RAISE(ABORT,'lỗi ghi giả lập'); END;");

    static long Count(SqliteConnection c, string sql) => Convert.ToInt64(Db.Scalar(c, sql));

    // ---------- Nhập Excel: lỗi giữa chừng → không ghi dòng nào ----------

    [Fact]
    public void ImportMaterials_LoiGiuaChung_KhongGhiDongNao()
    {
        using var f = new Fixture();
        var before = Count(f.C, "SELECT COUNT(*) FROM material");
        FailWhen(f.C, "material", "NEW.code='KH1-NPL2'");
        var rows = new List<MaterialExcelLine> { new(2, "NPL1", "Nút", "cái", null, null, null), new(3, "NPL2", "Chun", "m", null, null, null) };
        Assert.ThrowsAny<Exception>(() => f.Cat.ImportMaterials(f.Cust, rows, prefix: true));
        Assert.Equal(before, Count(f.C, "SELECT COUNT(*) FROM material"));   // NPL1 không được ghi lẻ
        Assert.Equal(0, Count(f.C, "SELECT COUNT(*) FROM audit_log WHERE ref_text='KH1-NPL1'"));
    }

    static MemoryStream ProductFile(params object[][] bomRows)
    {
        using var wb = new XLWorkbook();
        var v = wb.AddWorksheet("Chủng loại");
        v.Cell(1, 1).Value = "Mã chủng loại"; v.Cell(1, 2).Value = "Tên"; v.Cell(1, 3).Value = "Nhóm"; v.Cell(1, 4).Value = "SL / bộ";
        v.Cell(2, 1).Value = "A1"; v.Cell(2, 2).Value = "Áo"; v.Cell(2, 3).Value = "Áo"; v.Cell(2, 4).Value = 1;
        v.Cell(3, 1).Value = "Q1"; v.Cell(3, 2).Value = "Quần"; v.Cell(3, 3).Value = "Quần"; v.Cell(3, 4).Value = 1;
        var b = wb.AddWorksheet("BOM");
        var head = new[] { "Loại BOM", "Áp dụng", "Mã NPL", "Size code", "Số lượng", "Kích thước", "Đơn vị kích thước", "Vị trí sử dụng", "Hao hụt %" };
        for (var i = 0; i < head.Length; i++) b.Cell(1, i + 1).Value = head[i];
        for (var r = 0; r < bomRows.Length; r++)
            for (var k = 0; k < bomRows[r].Length; k++)
                b.Cell(r + 2, k + 1).Value = bomRows[r][k] switch { string s => s, var o => Convert.ToDouble(o) };
        var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0; return ms;
    }

    [Fact]
    public void ProductExcel_LoiOBomSau_KhongTaoMaHangDo()
    {
        using var f = new Fixture();
        // BOM chủng loại A1 hợp lệ; BOM Q1 có đơn vị kích thước sai – chỉ bị phát hiện khi ghi phiên bản BOM
        var file = ProductFile(new object[] { "Sản xuất", "A1", "VAI", "*", 1, "", "", "", 0 },
                               new object[] { "Sản xuất", "Q1", "VAI", "*", 2, 30, "gang tay", "", 0 });
        var ex = Assert.Throws<BusinessException>(() => ProductExcel.Import(f.C, f.Cust, "MH9", "Mã mới", f.Grid, file, new DateTime(2026, 1, 1)));
        Assert.Contains("đơn vị kích thước", ex.Message);
        Assert.Equal(0, Count(f.C, "SELECT COUNT(*) FROM product WHERE code='MH9'"));   // không để mã hàng ghi dở (chủng loại, BOM A1)
        Assert.Equal(0, Count(f.C, "SELECT COUNT(*) FROM variant WHERE code IN ('A1','Q1')"));
    }

    [Fact]
    public void TonDauKy_NgayChungTuSai_KhongDePhieuNhapDo()
    {
        using var f = new Fixture();
        Assert.Throws<BusinessException>(() => f.Stock.CreateOpening("TD9", new[] { ("VAI", 10m) }, f.Cust, DateTime.Today.AddDays(1)));
        Assert.Equal(0, Count(f.C, "SELECT COUNT(*) FROM stock_doc WHERE doc_no='TD9'"));   // lập lại với ngày đúng không bị "số phiếu đã tồn tại"
        f.Stock.CreateOpening("TD9", new[] { ("VAI", 10m) }, f.Cust, DateTime.Today);
    }

    // ---------- Số nhập tay / từ Excel: không đọc sai lặng lẽ ----------

    [Theory]
    [InlineData("1,234.5", 1234.5)]          // ô chữ từ Excel / máy cài kiểu Anh: dấu cuối cùng là thập phân
    [InlineData("12,500.25", 12500.25)]
    [InlineData("1.234,5", 1234.5)]          // kiểu Việt Nam (giữ nguyên)
    [InlineData("-1.234.567,89", -1234567.89)]
    public void SoCoCaHaiDau_DauCuoiLaThapPhan(string text, double expected)
    {
        Assert.True(Num.TryDec(text, out var v));
        Assert.Equal((decimal)expected, v);
    }

    [Theory]
    [InlineData("1.23,4")] [InlineData("1,23.4")] [InlineData("12,34,5.6")] [InlineData("1.2.3,4")]
    public void SoCoCaHaiDau_SaiNhomNghin_TuChoi(string text) => Assert.False(Num.TryDec(text, out _));   // không đoán: báo sai để người dùng sửa

    // ---------- Tệp không phải Excel / hỏng ----------

    public static IEnumerable<object[]> BadFiles() => new[]
    {
        new object[] { "csv", Encoding.UTF8.GetBytes("Mã NPL,Tên NPL,ĐVT\nVAI,Vải,m\n") },
        new object[] { "rỗng", Array.Empty<byte>() },
        new object[] { "zip hỏng", new byte[] { 0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5, 6, 7, 8 } },
    };

    [Theory, MemberData(nameof(BadFiles))]
    public void DocExcel_TepKhongPhaiXlsx_BaoLoiDeHieu(string kind, byte[] bytes)
    {
        using var f = new Fixture();
        var readers = new (string name, Action<Stream> read)[]
        {
            ("NPL", s => MaterialExcel.Read(s)),
            ("Phiếu nhập", s => ReceiptExcel.Read(s)),
            ("Đơn hàng", s => OrderExcel.Read(f.C, s)),
            ("Mã hàng", s => ProductExcel.Import(f.C, f.Cust, "MHX", "x", f.Grid, s, DateTime.Now)),
            ("BOM", s => BomExcel.Import(f.Bom, f.Bom.CreateBom(f.VAo, BomType.ToCat), s, DateTime.Now)),
            ("Đối chiếu tổng", s => CustomerTotalsCompare.Read(s)),
        };
        foreach (var (name, read) in readers)
        {
            var ex = Record.Exception(() => read(new MemoryStream(bytes)));
            Assert.True(ex is BusinessException, $"{name} – tệp {kind}: cần báo lỗi nghiệp vụ dễ hiểu, thực tế {ex?.GetType().Name}: {ex?.Message}");
            Assert.Contains("Excel", ex!.Message);
        }
    }

    [Fact]
    public void MoTepExcel_DangMoOChuongTrinhKhac_VanDocDuoc()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "npl.xlsx");
        using (var fs = File.Create(path)) MaterialExcel.WriteTemplate(Array.Empty<MaterialRow>(), fs);
        // Excel đang mở tệp: giữ quyền ghi, cho người khác đọc
        using var excel = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        using var s = ExcelFile.OpenRead(path);
        Assert.Single(MaterialExcel.Read(s));
    }

    // ---------- Tệp khóa dữ liệu hỏng ----------

    [Theory]
    [InlineData("{\"V\":1,\"Fp\":\"x\",\"W\":\"!!khong-phai-base64!!\",\"Confirmed\":true}")]
    [InlineData("{\"V\":1,\"Fp\":\"x\",\"W\":\"AAAA\",\"Confirmed\":true}")]
    [InlineData("{\"V\":1,\"Fp\":\"x\",\"Confirmed\":true}")]
    [InlineData("\0\0\0\0")]
    public void TepKhoaHong_HoiMaKhoiPhuc_KhongLoiKhoiDong(string keyFile)
    {
        var m = MachineIdentity.FromSeed("MAY-ANTOAN");
        var d = Path.Combine(_root, "d" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d);
        var v = DataVault.Prepare(d, m);
        using (var c = Db.Open(v.DbPath, v.Key)) new CatalogRepository(c).AddCustomer("KH9", "Khách 9");
        SqliteConnection.ClearAllPools();
        File.WriteAllText(Path.Combine(d, DataVault.KeyFileName), keyFile);   // mất điện / ổ hỏng làm hỏng tệp khóa
        Assert.Throws<RecoveryCodeNeededException>(() => DataVault.Prepare(d, m));
        var back = DataVault.FromCode(d, m, v.RecoveryCode);   // nhập mã khôi phục → mở lại được, tệp khóa ghi lại
        Assert.True(Db.CanOpen(back.DbPath, back.Key));
        Assert.Equal(v.RecoveryCode, DataVault.Prepare(d, m).RecoveryCode);
    }

    // ---------- Phục hồi: dữ liệu vừa phục hồi được tự kiểm tra như lúc mở máy ----------

    [Fact]
    public void PhucHoi_TuKiemTraLaiSoLieuCuaDuLieuMoi()
    {
        Directory.CreateDirectory(_root);
        string Make(string name, bool broken)
        {
            var path = Path.Combine(_root, name + ".db");
            using var c = Db.Open(path);
            var k = new CatalogRepository(c).AddCustomer("KH" + name, "Khách " + name);
            new CatalogRepository(c).AddMaterial("VAI" + name, "Vải", "m", k);
            var st = new StockService(c);
            st.Confirm(st.CreateDraft("IN", "PN" + name, new[] { ("VAI" + name, 10m) }, null, "Nhập", k));
            if (broken) Db.Exec(c, "UPDATE stock_txn SET qty_signed='7'");   // bản sao lưu có số liệu lệch (giao dịch ≠ dòng phiếu)
            c.Close(); SqliteConnection.ClearAllPools();
            return path;
        }
        var cur = Make("A", false); var bak = Make("B", true);
        using var live = Db.Open(cur);
        Assert.DoesNotContain(IntegrityService.Refresh(live), i => i.Level == "Lỗi");
        new BackupService(live).Restore(bak, Path.Combine(_root, "safety"));
        Assert.Contains(IntegrityService.LastResult!, i => i.Level == "Lỗi" && i.Message.Contains("PNB"));   // Việc cần làm báo đúng dữ liệu đang dùng
    }

    // ---------- Sao lưu: một tệp duy nhất, không để tệp phụ -wal / -shm ----------

    [Fact]
    public void SaoLuu_MotTepDocLap_KhongDeTepPhu()
    {
        Directory.CreateDirectory(_root);
        using var live = Db.Open(Path.Combine(_root, "data.db"));   // dữ liệu đang mở ở chế độ WAL
        new CatalogRepository(live).AddCustomer("KH1", "Khách 1");
        var usb = Path.Combine(_root, "usb"); Directory.CreateDirectory(usb);
        var bs = new BackupService(live);
        bs.Backup(Path.Combine(usb, "QuanLyNPL_1.db"));
        bs.Backup(Path.Combine(usb, "QuanLyNPL_2.db"));
        SqliteConnection.ClearAllPools();
        Assert.Equal(new[] { "QuanLyNPL_1.db", "QuanLyNPL_2.db" }, Directory.GetFiles(usb).Select(Path.GetFileName).OrderBy(x => x));   // trước: mỗi lần sao lưu để lại .tmp-wal + .tmp-shm
        var header = new byte[20];
        using (var fs = File.OpenRead(Path.Combine(usb, "QuanLyNPL_1.db"))) fs.ReadExactly(header);
        Assert.Equal(1, header[18]);   // tệp sao lưu không ở chế độ WAL: mở được từ USB / thư mục chỉ đọc, chép một tệp là đủ
        BackupService.Validate(Path.Combine(usb, "QuanLyNPL_1.db"));
        Assert.Single(Directory.GetFiles(usb, "QuanLyNPL_1.db*"));
    }

    // ---------- PIN: đổi PIN lỗi giữa chừng không làm mất PIN cũ ----------

    [Fact]
    public void DoiPin_LoiGiuaChung_PinCuVanMoDuoc()
    {
        using var f = new Fixture();
        var pin = new PinService(f.C);
        pin.SetPin("1234");
        FailWhen(f.C, "app_setting", "NEW.key='pin_hash'", "UPDATE");
        Assert.ThrowsAny<Exception>(() => pin.SetPin("5678"));
        Assert.True(pin.Verify("1234"));   // không bị khóa ngoài: muối mới + băm cũ = không PIN nào mở được

        pin.SetManagerPin("9999");
        FailWhen(f.C, "app_setting", "NEW.key='mgr_pin_hash'", "UPDATE");   // lần đặt sau: ON CONFLICT DO UPDATE
        Assert.ThrowsAny<Exception>(() => pin.SetManagerPin("8888"));
        Assert.True(pin.VerifyManager("9999"));
    }

    [Fact]
    public void NhapSaiPin_TatMoLaiPhanMem_VanDangKhoa()
    {
        using var f = new Fixture();
        var now = new DateTime(2026, 1, 1, 8, 0, 0);
        var p = new PinService(f.C) { Now = () => now };
        p.SetPin("1234");
        for (var i = 0; i < 5; i++) Assert.False(p.Verify("0000"));
        Assert.Equal(30, p.BlockedSeconds);
        var restarted = new PinService(f.C) { Now = () => now };   // tắt phần mềm mở lại: không được xóa bộ đếm (thử PIN không giới hạn)
        Assert.Equal(30, restarted.BlockedSeconds);
        now = now.AddSeconds(31);
        for (var i = 0; i < 5; i++) Assert.False(restarted.Verify("0000"));
        Assert.Equal(60, new PinService(f.C) { Now = () => now }.BlockedSeconds);   // lần 10: tăng dần như cũ
        now = now.AddSeconds(61);
        Assert.True(new PinService(f.C) { Now = () => now }.Verify("1234"));
        Assert.Equal(0, new PinService(f.C) { Now = () => now }.BlockedSeconds);
        // đồng hồ máy bị chỉnh lùi: không khóa quá 15 phút
        for (var i = 0; i < 5; i++) Assert.False(p.Verify("0000"));
        now = now.AddDays(-2);
        Assert.InRange(new PinService(f.C) { Now = () => now }.BlockedSeconds, 0, 900);
    }

    // ---------- Nhật ký: ghi đúng tên thiết lập đã đổi ----------

    [Fact]
    public void NhatKy_ThietLapDonVi_GhiDungTen()
    {
        using var f = new Fixture();
        var co = new CompanyInfo(f.C);
        co.Phone = "0909 000 111"; co.Operator = "Thủ kho A"; co.ExportRoot = "D:\\TaiLieu"; co.CloseTolerancePct = 1.5m; co.UiScale = "110";
        var refs = Db.Query(f.C, "SELECT ref_text FROM audit_log WHERE entity='setting' ORDER BY id", r => r.GetString(0));
        Assert.Equal(new[] { "Điện thoại đơn vị", "Người vận hành", "Thư mục lưu tài liệu", "Dung sai đóng đơn (%)", "Tỉ lệ hiển thị" }, refs);
    }
}
