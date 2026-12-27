using System.Text.Json.Serialization;

namespace QuanLyNPL.Data;

/// <summary>Loại phiếu nhập trên điện thoại (mục 83).</summary>
public static class PhoneKinds
{
    public const string Npl = "NPL", Issue = "ISSUE", Fg = "FG", Count = "COUNT";
    public static string Label(string k) => k switch { Npl => "Nhập NPL", Issue => "Thực cấp", Fg => "Nhập thành phẩm", Count => "Kiểm kê", _ => k };
}

public sealed record PhoneDevice(long Id, string Uid, string Name, DateTime CreatedAt, DateTime? LastSeen, DateTime? RevokedAt, bool Paired)
{
    public string Status => RevokedAt is not null ? "Đã ngắt" : Paired ? "Đang dùng" : "Chờ quét mã";
}

/// <summary>Thông tin ghép máy (đưa vào mã QR). Khóa 256 bit riêng từng điện thoại.</summary>
public sealed record PhonePairing(long DeviceId, string DeviceUid, byte[] Key);

/// <summary>Một dòng trên phiếu điện thoại. m = mã NPL (hoặc chủng loại), z = size (thành phẩm), q = số đếm / thực nhận / thực cấp, d = theo chứng từ, s = phải cấp lúc soạn.</summary>
public sealed class PhoneLine
{
    [JsonPropertyName("m")] public string M { get; set; } = "";
    [JsonPropertyName("z")] public string? Z { get; set; }
    [JsonPropertyName("q")] public string Q { get; set; } = "0";
    [JsonPropertyName("d")] public string? D { get; set; }
    [JsonPropertyName("s")] public string? S { get; set; }
    /// <summary>Lúc đếm dòng này (kiểm kê), mili giây Unix theo giờ máy tính; trống = lúc lưu phiếu.</summary>
    [JsonPropertyName("t")] public long? T { get; set; }
}

public sealed class PhonePayload
{
    [JsonPropertyName("cust")] public long? Cust { get; set; }
    [JsonPropertyName("order")] public long? Order { get; set; }
    [JsonPropertyName("place")] public long? Place { get; set; }
    [JsonPropertyName("doc")] public long? Doc { get; set; }
    [JsonPropertyName("lines")] public List<PhoneLine> Lines { get; set; } = new();
}

public sealed record PhoneDocRow(long Id, string Uid, string Kind, string Device, DateTime EnteredAt, DateTime ReceivedAt, string Status, bool Edited, string? DocNo, string? Reason,
    PhonePayload Payload, string Target, string Summary)
{
    public string StatusText => Status switch { "WAIT" => "Chờ xác nhận", "DONE" => "Đã vào kho", _ => "Không nhận" };
}

/// <summary>Dòng hiện trên máy tính để đối chiếu và sửa trước khi xác nhận.</summary>
public sealed record PhoneLineView(int Index, string Code, string Name, string Unit, string Size, decimal Qty, decimal? Compare, decimal After, bool NeedLook);

/// <summary>Kết quả kiểm tra thử (chạy đúng nghiệp vụ xác nhận rồi hủy, không ghi gì). ok / warn (xác nhận được nhưng nên xem) / over (cần quản lý duyệt) / bad (chưa xác nhận được).</summary>
public sealed record PhoneCheck(string Level, string Text);
