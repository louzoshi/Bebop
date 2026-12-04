using TrustFinance.App;

namespace TrustFinance.Tests.App;

public class MoneyParseTests
{
    [Theory]
    [InlineData("12,50", 12.50)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("R$ 12", 12)]
    [InlineData("R$1.234,5", 1234.5)]
    [InlineData("12.5", 12.5)]
    [InlineData("12.50", 12.50)]
    [InlineData("1.234", 1234)]
    [InlineData("1.234.567,89", 1234567.89)]
    [InlineData(" 7 ", 7)]
    [InlineData(",5", 0.5)]
    [InlineData("10,", 10)]
    [InlineData("12.", 12)]
    public void Should_Read_What_People_Type(string text, double expected)
    {
        Money.TryParse(text, out var value).Should().BeTrue();
        value.Should().Be((decimal)expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-12")]
    [InlineData("1,2,3")]
    [InlineData("12,345")]
    [InlineData("1.23.4")]
    [InlineData("12.34,5.6")]
    public void Should_Refuse_What_Is_Not_An_Amount(string? text)
    {
        Money.TryParse(text, out _).Should().BeFalse();
    }
}
