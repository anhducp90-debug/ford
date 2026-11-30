using System.Globalization;
using QuanLyNPL.Data;
using Xunit;

public class NumTests
{
    [Theory]
    [InlineData("2x28", 56)] [InlineData("2*37,0", 74)] [InlineData("6×11", 66)] [InlineData("13.34", 13.34)] [InlineData("1x16,0", 16)] [InlineData("1.234,5", 1234.5)]
    [InlineData("1.000", 1000)] [InlineData("12.500", 12500)] [InlineData("1.234.567", 1234567)] [InlineData("2.647,1", 2647.1)]
    [InlineData("0.125", 0.125)] [InlineData("1.5", 1.5)] [InlineData("1,5", 1.5)] [InlineData("2x1.000", 2000)]
    public void Qty_Expressions(string t, double expected)
    {
        Assert.True(Num.TryQty(t, out var v));
        Assert.Equal((decimal)expected, v);
    }

    [Fact]
    public void Qty_Invalid() => Assert.False(Num.TryQty("abc", out _));

    /// <summary>Số phần mềm hiển thị (định dạng Việt Nam) phải đọc lại đúng giá trị – lỗi cũ: "1.000" thành 1.</summary>
    [Theory]
    [InlineData(1000)] [InlineData(1000000)] [InlineData(2647.1)] [InlineData(0.56)] [InlineData(12500.25)] [InlineData(999)] [InlineData(1001)]
    public void DisplayedNumbers_RoundTrip(double d)
    {
        var shown = ((decimal)d).ToString("#,##0.####", CultureInfo.GetCultureInfo("vi-VN"));
        Assert.True(Num.TryDec(shown, out var back));
        Assert.Equal((decimal)d, back);
    }
}
