namespace QuanLyNPL.Data;

/// <summary>
/// Loại BOM cấp phát: Tổ cắt / Sản xuất / Đóng gói. Một phiếu cấp có thể gộp nhiều loại (ví dụ trọn gói A–Z cho một đơn vị).
/// Sổ cân đối tách theo (đơn, nơi nhận, mã NPL) – phạm vi sổ "NOI_NHAN"; số dư của nơi nhận này không dùng cho nơi nhận khác.
/// </summary>
public static class IssueScopes
{
    public const string All = "ALL", ToCat = "TO_CAT", SanXuat = "SAN_XUAT", DongGoi = "DONG_GOI";
    /// <summary>Phạm vi sổ cân đối của mọi phiếu cấp/trả/bù/điều chuyển theo nơi nhận.</summary>
    public const string Place = "NOI_NHAN";
    public static readonly string[] Types = { ToCat, SanXuat, DongGoi };
    /// <summary>Đối tượng sản xuất "cả bộ" (BOM theo bộ).</summary>
    public const string SetObject = Core.DemandCalculator.SetScope;

    /// <summary>Ghép danh sách loại BOM thành giá trị lưu trên phiếu (theo thứ tự Tổ cắt, Sản xuất, Đóng gói).</summary>
    public static string Join(IEnumerable<string> types) { var t = types.ToHashSet(); return string.Join(",", Types.Where(t.Contains)); }
    public static string[] Split(string? scope) => scope is null ? Array.Empty<string>() : scope.Split(',', StringSplitOptions.RemoveEmptyEntries);
    static bool IsTypeList(string s) { var p = Split(s); return p.Length > 0 && p.All(Types.Contains); }

    /// <summary>Phạm vi sổ cân đối ứng với phạm vi ghi trên phiếu: phiếu theo loại BOM (mới hoặc 1.3/1.4) → theo nơi nhận; sổ cũ trước bản 1.3 giữ nguyên.</summary>
    public static string Ledger(string scope) => scope == All || scope == Place || IsTypeList(scope) ? Place : scope;

    public static string Label(string? s) => s switch
    {
        null => "", All => "Cả bộ NPL (cũ)", Place => "Theo nơi nhận", ToCat => "Tổ cắt", SanXuat => "Sản xuất", DongGoi => "Đóng gói",
        Core.DemandCalculator.SetScope => "Theo bộ (cũ)",
        _ when IsTypeList(s) => Split(s).Length == Types.Length ? "Trọn gói (Cắt + SX + Đóng gói)" : string.Join(" + ", Split(s).Select(Label)),
        _ => "Chủng loại " + s + " (cũ)"
    };

    /// <summary>BOM Tổ cắt và Đóng gói không bắt buộc: mã hàng có thể không có hoặc không dùng đến. Thiếu thì bỏ qua, không chặn, không cảnh báo.</summary>
    public static bool Optional(string? type) => type is ToCat or DongGoi;

    public static void Require(string scope)
    {
        if (!Types.Contains(scope)) throw new BusinessException("Loại BOM cấp phát không hợp lệ: " + scope);
    }
}

/// <summary>
/// Loại cấp bổ sung cho nơi nhận: bù thiếu (tính vào cân đối) hoặc cấp thêm ngoài định mức do hỏng, mất… (mã nội bộ BuHaoHut / BU_HAO_HUT:
/// ghi là hao hụt, không làm nơi nhận dư / thiếu; tổng hợp riêng khi quyết toán).
/// </summary>
public enum SupplementKind { BuThieu, BuHaoHut }

public static class ExtraIssue
{
    public const string Label = "Cấp thêm ngoài định mức";
    /// <summary>Nhóm lý do cấp thêm; "Khác" phải ghi rõ.</summary>
    public static readonly string[] Reasons = { "Hỏng hóc", "Mất mát", "Lỗi NPL", "Khác" };

    /// <summary>Ghép lý do: "Nhóm: chi tiết". Nhóm bắt buộc; "Khác" bắt buộc ghi chi tiết.</summary>
    public static string Reason(string? group, string? detail)
    {
        group = group?.Trim(); detail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim();
        if (string.IsNullOrEmpty(group)) throw new BusinessException("Chọn lý do cấp thêm (hỏng hóc, mất mát, lỗi NPL, khác).");
        if (group == "Khác" && detail is null) throw new BusinessException("Lý do \"Khác\": ghi rõ lý do cấp thêm.");
        return detail is null ? group : $"{group}: {detail}";
    }
}
