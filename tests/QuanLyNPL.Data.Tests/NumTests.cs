using QuanLyNPL.Data;
using Xunit;

public class NumTests
{
    [Theory]
    [InlineData("2x28", 56)] [InlineData("2*37,0", 74)] [InlineData("6×11", 66)] [InlineData("13.34", 13.34)] [InlineData("1x16,0", 16)] [InlineData("1.234,5", 1234.5)]
    public void Qty_Expressions(string t, double expected)
    {
        Assert.True(Num.TryQty(t, out var v));
        Assert.Equal((decimal)expected, v);
    }

    [Fact]
    public void Qty_Invalid() => Assert.False(Num.TryQty("abc", out _));
}
