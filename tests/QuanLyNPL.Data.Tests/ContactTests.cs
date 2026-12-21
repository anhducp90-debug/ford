using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

namespace QuanLyNPL.Data.Tests;

/// <summary>Địa chỉ + điện thoại liên hệ của nơi xuất/nơi nhận và khách hàng (in kèm trên phiếu).</summary>
[Collection("MasterData")]
public class ContactTests
{
    [Theory]
    [InlineData("0912 345 678", "0912 345 678")]
    [InlineData(" +84 (28) 3822-1234 ", "+84 (28) 3822-1234")]
    [InlineData("0912345678, 0283822123", "0912345678, 0283822123")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public void Phone_Valid(string input, string? expected) => Assert.Equal(expected, Contacts.Phone(input));

    [Theory]
    [InlineData("abc123456")]
    [InlineData("12345")]
    [InlineData("0912#345678")]
    public void Phone_Invalid_Throws(string input) => Assert.Throws<BusinessException>(() => Contacts.Phone(input));

    [Fact]
    public void Text_JoinsAddressAndPhone()
    {
        Assert.Equal("12 Lê Lợi · ĐT: 0912345678", Contacts.Text(" 12 Lê Lợi ", "0912345678"));
        Assert.Equal("ĐT: 0912345678", Contacts.Text(null, "0912345678"));
        Assert.Equal("", Contacts.Text(" ", null));
    }

    [Fact]
    public void Place_StoresAddressAndPhone()
    {
        using var f = new Fixture(); var p = new PlaceService(f.C);
        var id = p.Add("KHO_A", "Kho A", PlaceKind.CaHai, "KCN Tân Bình", "028 3822 1234");
        Assert.Equal(("KCN Tân Bình", "028 3822 1234"), Contacts.OfPlace(f.C, id));
        p.Update(id, "Kho A", PlaceKind.CaHai, "KCN Tân Tạo", null);
        Assert.Equal(("KCN Tân Tạo", (string?)null), Contacts.OfPlace(f.C, id));
        Assert.Throws<BusinessException>(() => p.Update(id, "Kho A", PlaceKind.CaHai, null, "gọi anh Ba"));
        var row = new Queries(f.C).Places().Single(x => x.Id == id);
        Assert.Equal("KCN Tân Tạo", row.Contact);
    }

    [Fact]
    public void CustomerContact_EditableInCustomerEdition_Audited()
    {
        using var f = new Fixture();
        var id = f.Cat.AddCustomer("KH_LH", "Khách liên hệ", "Quận 1", "0901234567");
        Assert.Equal(("Quận 1", "0901234567"), Contacts.OfCustomer(f.C, id));
        MasterData.Locked = true; MasterData.Bound = true;
        try
        {
            Assert.Throws<BusinessException>(() => f.Cat.AddCustomer("KH_X", "Không được thêm"));
            f.Cat.UpdateCustomerContact(id, "Quận 3", "0281234567");
            Assert.Throws<BusinessException>(() => f.Cat.UpdateCustomerContact(id, null, "xyz"));
        }
        finally { MasterData.Locked = false; MasterData.Bound = false; }
        var row = new Queries(f.C).Customers().Single(x => x.Id == id);
        Assert.Equal(("Quận 3", "0281234567"), (row.Address, row.Phone));
        Assert.Contains(new Queries(f.C).Audit(new AuditFilter()), a => a.Action == "Sửa liên hệ");
    }

    [Fact]
    public void Voucher_Pdf_WithAndWithoutContacts()
    {
        using var f = new Fixture(); var p = new PlaceService(f.C);
        new CompanyInfo(f.C) { Name = "Công ty May", Address = "KCN A", Phone = "028 1234 5678" };
        var from = p.Add("NCC_LH", "Nhà cung cấp", PlaceKind.Xuat, "Bình Dương", "0274 123 456");
        var to = p.Add("KHO_LH", "Kho chính", PlaceKind.Nhan);       // chưa có liên hệ: in dòng chấm để ghi tay
        var d = f.Stock.CreateDraft("IN", "N_LH", new[] { ("VAI", 5m) });
        p.SetDocPlaces(d, from, to);
        var ms = new MemoryStream(); VoucherPdf.Generate(f.C, d, ms);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(ms.ToArray(), 0, 4));
    }
}
