using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Freelance;

namespace TrustFinance.Tests.Freelance;

public class FreelanceJobTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    private static FreelanceJob Job(decimal amount = 2500m, DateOnly? due = null) =>
        new("Padaria do Zé", "Site institucional", amount, due, null, 1);

    private static Transaction Income(decimal amount) =>
        new("Freela", amount, Today, TransactionType.Income, 1, 1, 1);

    [Fact]
    public void A_New_Job_Should_Start_As_A_Proposal()
    {
        var job = Job();
        job.IsValid.Should().BeTrue();
        job.Status.Should().Be(FreelanceStatus.Proposal);
        job.IsOpen.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "Site", 100)]
    [InlineData("Zé", "", 100)]
    [InlineData("Zé", "Site", 0)]
    [InlineData("Zé", "Site", -5)]
    public void Should_Refuse_Missing_Client_Title_Or_Amount(string client, string title, decimal amount)
    {
        new FreelanceJob(client, title, amount, null, null, 1).IsInvalid.Should().BeTrue();
    }

    [Fact]
    public void Paying_Should_Require_The_Same_Amount_As_Income()
    {
        var job = Job(2500m);
        job.MarkPaid(Today, Income(2400m));
        job.IsInvalid.Should().BeTrue();
        job.Status.Should().Be(FreelanceStatus.Proposal);
    }

    [Fact]
    public void Paying_Then_Undoing_Should_Return_To_Delivered()
    {
        var job = Job();
        job.MarkPaid(Today, Income(2500m));
        job.Status.Should().Be(FreelanceStatus.Paid);
        job.PaidOn.Should().Be(Today);
        job.IsOpen.Should().BeFalse();

        job.UndoPayment();
        job.IsValid.Should().BeTrue();
        job.Status.Should().Be(FreelanceStatus.Delivered);
        job.PaidOn.Should().BeNull();
    }

    [Fact]
    public void A_Paid_Job_Cannot_Be_Paid_Again_Or_Moved()
    {
        var job = Job();
        job.MarkPaid(Today, Income(2500m));

        job.MarkPaid(Today, Income(2500m));
        job.IsInvalid.Should().BeTrue();

        var other = Job();
        other.MarkPaid(Today, Income(2500m));
        other.MoveTo(FreelanceStatus.InProgress);
        other.IsInvalid.Should().BeTrue();
        other.Status.Should().Be(FreelanceStatus.Paid);
    }

    [Fact]
    public void A_Cancelled_Job_Cannot_Be_Paid()
    {
        var job = Job();
        job.MoveTo(FreelanceStatus.Cancelled);
        job.MarkPaid(Today, Income(2500m));
        job.IsInvalid.Should().BeTrue();
    }

    [Fact]
    public void MoveTo_Paid_Should_Be_Refused()
    {
        var job = Job();
        job.MoveTo(FreelanceStatus.Paid);
        job.IsInvalid.Should().BeTrue();
    }

    [Fact]
    public void A_Paid_Jobs_Amount_Cannot_Change()
    {
        var job = Job(2500m);
        job.MarkPaid(Today, Income(2500m));
        job.Describe("Padaria do Zé", "Site institucional", 3000m, null, null);
        job.Amount.Should().Be(2500m);
        job.IsInvalid.Should().BeTrue();
    }

    [Fact]
    public void Late_Means_Past_Due_And_Not_Delivered()
    {
        var late = Job(due: Today.AddDays(-1));
        late.IsLate(Today).Should().BeTrue();

        late.MoveTo(FreelanceStatus.Delivered);
        late.IsLate(Today).Should().BeFalse();

        Job(due: Today).IsLate(Today).Should().BeFalse();
        Job().IsLate(Today).Should().BeFalse();
    }

    [Fact]
    public void Summary_Should_Add_Up_By_Status_And_Year()
    {
        var delivered = Job(1000m); delivered.MoveTo(FreelanceStatus.Delivered);
        var doing = Job(700m); doing.MoveTo(FreelanceStatus.InProgress);
        var paid = Job(300m); paid.MarkPaid(Today, Income(300m));
        var paidLastYear = Job(900m); paidLastYear.MarkPaid(Today.AddYears(-1), Income(900m));
        var late = Job(50m, Today.AddDays(-3));

        var summary = FreelanceSummary.From([delivered, doing, paid, paidLastYear, late], Today);

        summary.ToReceive.Should().Be(1000m);
        summary.InProgress.Should().Be(700m);
        summary.ReceivedThisYear.Should().Be(300m);
        summary.Late.Should().Be(1);
    }
}
