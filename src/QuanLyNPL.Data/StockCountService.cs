using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Kiểm kê theo mã NPL. Chênh lệch tính tại thời điểm chốt; dương → điều chỉnh tăng, âm → điều chỉnh giảm.</summary>
public sealed class StockCountService(SqliteConnection c, StockService stock)
{
    /// <summary>Phiếu kiểm kê thuộc một khách hàng (chọn hoặc suy ra từ NPL); mọi NPL phải thuộc khách hàng đó.</summary>
    /// <summary>
    /// UX-24 (mục 77): đọc số đếm từ chính file "Phiếu kiểm kê" đã xuất Excel (người đếm ghi cột "Số đếm thực tế"): tìm dòng tiêu đề có
    /// "Mã NPL" và "Số đếm thực tế", lấy các dòng có số; ô để trống = chưa đếm (bỏ qua – không điều chỉnh). Số sai báo theo dòng Excel.
    /// </summary>
    public static List<(string Material, decimal Counted)> ReadCountSheet(Stream input)
    {
        using var wb = ExcelFile.Load(input);
        var ws = wb.Worksheet(1);
        var head = ws.RowsUsed().Take(30).FirstOrDefault(r => r.CellsUsed().Any(x => x.GetString().Trim() == "Mã NPL") && r.CellsUsed().Any(x => x.GetString().Trim() == "Số đếm thực tế"))
            ?? throw new BusinessException("File không có dòng tiêu đề \"Mã NPL\" và \"Số đếm thực tế\" – dùng file Phiếu kiểm kê xuất từ phần mềm.");
        var cCode = head.CellsUsed().First(x => x.GetString().Trim() == "Mã NPL").Address.ColumnNumber;
        var cQty = head.CellsUsed().First(x => x.GetString().Trim() == "Số đếm thực tế").Address.ColumnNumber;
        var res = new List<(string, decimal)>(); var errs = new List<string>();
        foreach (var r in ws.RowsUsed().Where(r => r.RowNumber() > head.RowNumber()))
        {
            var code = r.Cell(cCode).GetString().Trim(); var q = r.Cell(cQty);
            if (code.Length == 0 || q.IsEmpty()) continue;
            decimal v;
            if (q.DataType == ClosedXML.Excel.XLDataType.Number) v = (decimal)q.GetDouble();
            else if (!Num.TryDec(q.GetString(), out v)) { errs.Add($"Dòng {r.RowNumber()} ({code}): số đếm \"{q.GetString()}\" không hợp lệ."); continue; }
            if (v < 0) { errs.Add($"Dòng {r.RowNumber()} ({code}): số đếm âm."); continue; }
            res.Add((code, v));
        }
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        if (res.Count == 0) throw new BusinessException("File chưa có số đếm nào (cột \"Số đếm thực tế\" để trống).");
        return res;
    }

    public long Create(string docNo, IReadOnlyList<(string material, decimal counted)> lines, string? reason = null, long? customerId = null)
    {
        if (lines.Any(l => l.counted < 0)) throw new BusinessException("Số thực đếm không được âm.");
        if (lines.GroupBy(l => l.material).Any(g => g.Count() > 1)) throw new BusinessException("Trùng mã NPL trong phiếu kiểm kê.");
        var cat = new CatalogRepository(c);
        var cust = cat.ResolveDocCustomer(lines.Select(l => l.material), customerId);
        var ids = lines.Select(l => (id: cat.MaterialId(l.material), l.counted)).ToList();
        using var tx = Db.Begin(c);
        var id = Db.Insert(c, "INSERT INTO stock_count(doc_no,reason,created_at,customer_id) VALUES($n,$r,$t,$k)", tx, ("$n", docNo), ("$r", reason), ("$t", Db.Date(DateTime.Now)), ("$k", cust));
        foreach (var (m, q) in ids)
            Db.Exec(c, "INSERT INTO stock_count_line(count_id,material_id,counted) VALUES($c,$m,$q)", tx, ("$c", id), ("$m", m), ("$q", Db.D(q)));
        AuditLog.Write(c, "stock_count", "Lập phiếu nháp", docNo, null, string.Join("; ", lines.Select(l => $"{l.material}: {AuditLog.N(l.counted)}")), reason, id, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Ngày kiểm kê (chứng từ) cho phiếu nháp; null = ngày chốt. Lùi tối đa StockService.MaxBackDays ngày.</summary>
    public void SetDate(long countId, DateTime? date)
    {
        var st = Db.Scalar(c, "SELECT status FROM stock_count WHERE id=$i", null, ("$i", countId)) as string ?? throw new BusinessException("Phiếu kiểm kê không tồn tại.");
        if (st != "DRAFT") throw new BusinessException("Phiếu kiểm kê đã xác nhận.");
        if (date is DateTime d) { StockService.ValidateDocDate(d); PeriodLockService.EnsureOpen(c, d, "kiểm kê"); }
        Db.Exec(c, "UPDATE stock_count SET doc_date=$v WHERE id=$i", null, ("$v", date is DateTime x && x.Date != DateTime.Today ? Db.Date(x.Date) : null), ("$i", countId));
    }

    /// <summary>Hủy phiếu kiểm kê nháp (chưa phát sinh điều chỉnh), có ghi nhật ký.</summary>
    public void DeleteDraft(long countId, string reason)
    {
        using var tx = Db.Begin(c);
        var st = Db.Scalar(c, "SELECT status FROM stock_count WHERE id=$i", tx, ("$i", countId)) as string ?? throw new BusinessException("Phiếu kiểm kê không tồn tại.");
        if (st != "DRAFT") throw new BusinessException("Phiếu kiểm kê đã chốt, không xóa.");
        var no = Db.Scalar(c, "SELECT doc_no FROM stock_count WHERE id=$i", tx, ("$i", countId)) as string;   // đọc trước khi xóa để nhật ký có số phiếu
        Db.Exec(c, "DELETE FROM stock_count_line WHERE count_id=$i", tx, ("$i", countId));
        Db.Exec(c, "DELETE FROM stock_count WHERE id=$i", tx, ("$i", countId));
        AuditLog.Write(c, "stock_count", "Hủy phiếu nháp", no, reason: reason, entityId: countId, tx: tx);
        tx.Commit();
    }

    public void Confirm(long countId)
    {
        using var tx = Db.Begin(c, deferred: false);
        var st = Db.Query(c, "SELECT status,doc_no FROM stock_count WHERE id=$i", r => (r.GetString(0), r.GetString(1)), tx, ("$i", countId)).SingleOrDefault();
        if (st == default) throw new BusinessException("Phiếu kiểm kê không tồn tại.");
        if (st.Item1 != "DRAFT") throw new BusinessException("Phiếu kiểm kê đã xác nhận.");
        var lines = Db.Query(c, "SELECT l.id,l.material_id,m.code,l.counted FROM stock_count_line l JOIN material m ON m.id=l.material_id WHERE l.count_id=$c",
            r => (lid: r.GetInt64(0), mid: r.GetInt64(1), code: r.GetString(2), counted: Db.D(r.GetString(3))), tx, ("$c", countId));
        if (lines.Count == 0) throw new BusinessException("Phiếu kiểm kê rỗng.");
        // Kiểm kê lùi ngày: tồn sổ tính đến hết ngày chứng từ, điều chỉnh ghi vào ngày đó.
        var docDate = Db.Scalar(c, "SELECT doc_date FROM stock_count WHERE id=$i", tx, ("$i", countId)) is string ds ? Db.Date(ds) : (DateTime?)null;
        var at = StockService.BusinessTime(docDate, DateTime.Now);
        PeriodLockService.EnsureOpen(c, at, "chốt kiểm kê", tx);
        var now = Db.Date(at);
        long? up = null, down = null;
        foreach (var l in lines)
        {
            var book = docDate is null ? stock.OnHand(l.code, tx) : stock.OnHandBefore(l.code, docDate.Value.Date.AddDays(1), tx);
            var diff = l.counted - book;
            Db.Exec(c, "UPDATE stock_count_line SET book_qty=$b, diff=$d WHERE id=$i", tx, ("$b", Db.D(book)), ("$d", Db.D(diff)), ("$i", l.lid));
            if (diff == 0) continue;
            ref long? target = ref (diff > 0 ? ref up : ref down);
            target ??= Db.Insert(c, "INSERT INTO stock_doc(type,doc_no,status,note,created_at,confirmed_at,customer_id,doc_date) VALUES($t,$n,'CONFIRMED',$note,$d,$d,(SELECT customer_id FROM stock_count WHERE id=$cid),$dd)", tx, ("$cid", countId), ("$dd", docDate is null ? null : Db.Date(docDate.Value.Date)),
                ("$t", diff > 0 ? "ADJUST_UP" : "ADJUST_DOWN"), ("$n", st.Item2 + (diff > 0 ? "-TANG" : "-GIAM")), ("$note", "Điều chỉnh từ kiểm kê"), ("$d", now));
            Db.Exec(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty) VALUES($d,$m,$q)", tx, ("$d", target), ("$m", l.mid), ("$q", Db.D(Math.Abs(diff))));
            Db.Exec(c, "INSERT INTO stock_txn(doc_id,material_id,qty_signed,created_at) VALUES($d,$m,$q,$t)", tx, ("$d", target), ("$m", l.mid), ("$q", Db.D(diff)), ("$t", now));
            AuditLog.Write(c, "stock_count", "Chốt kiểm kê", $"{st.Item2} / {l.code}", $"Tồn sổ {AuditLog.N(book)}", $"Thực đếm {AuditLog.N(l.counted)} (chênh lệch {AuditLog.Signed(diff)})",
                Db.Scalar(c, "SELECT reason FROM stock_count WHERE id=$i", tx, ("$i", countId)) as string, countId, tx);
        }
        Db.Exec(c, "UPDATE stock_count SET status='CONFIRMED', confirmed_at=$t WHERE id=$i", tx, ("$t", now), ("$i", countId));
        tx.Commit();
    }
}
