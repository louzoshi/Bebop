using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Planning;

namespace TrustFinance.Tests.Planning;

public class GoalPlanTests
{
    private static SavingsGoal Goal(decimal target, DateOnly? date, decimal saved = 0m) => new("Viagem", target, date, saved, 1);

    [Fact]
    public void Should_Count_The_Current_Month_As_One_To_Save_In()
    {
        // 3 Dec → 31 Jan: December and January, two paydays.
        var plan = GoalPlan.For(Goal(6000m, new DateOnly(2027, 1, 31), saved: 1000m), new DateOnly(2026, 12, 3), 3000m);

        plan.Remaining.Should().Be(5000m);
        plan.MonthsLeft.Should().Be(2);
        plan.NeededPerMonth.Should().Be(2500m);
        plan.OnTrack.Should().BeTrue();
    }

    [Fact]
    public void A_Goal_Due_This_Month_Needs_Everything_Now()
    {
        var plan = GoalPlan.For(Goal(1000m, new DateOnly(2026, 12, 31)), new DateOnly(2026, 12, 3), 0m);
        plan.MonthsLeft.Should().Be(1);
        plan.NeededPerMonth.Should().Be(1000m);
    }

    [Fact]
    public void End_Of_Month_To_End_Of_Month_Should_Not_Lose_A_Month()
    {
        var plan = GoalPlan.For(Goal(1200m, new DateOnly(2027, 2, 28)), new DateOnly(2027, 1, 31), 0m);
        plan.MonthsLeft.Should().Be(2);
        plan.NeededPerMonth.Should().Be(600m);
    }

    [Fact]
    public void Should_Round_The_Monthly_Need_To_Cents()
    {
        var plan = GoalPlan.For(Goal(1000m, new DateOnly(2027, 2, 3)), new DateOnly(2026, 12, 3), 0m);
        plan.MonthsLeft.Should().Be(3);
        plan.NeededPerMonth.Should().Be(333.33m);
    }

    [Theory]
    [InlineData("2026-12-03", "2027-02-01", 2)] // February's saving comes after the 1st
    [InlineData("2026-12-03", "2027-02-02", 2)]
    [InlineData("2026-12-03", "2027-02-03", 3)]
    [InlineData("2026-12-03", "2027-01-31", 2)]
    [InlineData("2026-12-03", "2026-12-31", 1)]
    [InlineData("2026-12-03", "2026-12-03", 1)]
    [InlineData("2026-12-10", "2027-01-05", 1)]
    [InlineData("2027-01-31", "2027-02-28", 2)] // last day of the month counts
    [InlineData("2028-01-31", "2028-02-29", 2)] // leap year
    [InlineData("2027-01-31", "2027-02-27", 1)]
    public void Months_To_Save_In(string today, string target, int expected)
    {
        GoalPlan.MonthsToSaveIn(DateOnly.Parse(today), DateOnly.Parse(target)).Should().Be(expected);
    }

    [Fact]
    public void A_Past_Due_Goal_Should_Need_All_Of_It_And_Say_So()
    {
        var plan = GoalPlan.For(Goal(1000m, new DateOnly(2026, 11, 30), saved: 400m), new DateOnly(2026, 12, 3), 100m);
        plan.IsOverdue.Should().BeTrue();
        plan.MonthsLeft.Should().Be(0);
        plan.NeededPerMonth.Should().Be(600m);
        plan.OnTrack.Should().BeFalse();
    }

    [Fact]
    public void A_Reached_Goal_Is_Done_Even_Past_Its_Date()
    {
        var plan = GoalPlan.For(Goal(1000m, new DateOnly(2026, 1, 1), saved: 1500m), new DateOnly(2026, 12, 3), -200m);
        plan.IsReached.Should().BeTrue();
        plan.Remaining.Should().Be(0m);
        plan.Percent.Should().Be(100m);
        plan.IsOverdue.Should().BeFalse();
        plan.OnTrack.Should().BeTrue();
        plan.EstimatedDate.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-500)]
    public void With_No_Surplus_There_Is_No_Estimate(decimal surplus)
    {
        var plan = GoalPlan.For(Goal(1000m, new DateOnly(2027, 6, 1)), new DateOnly(2026, 12, 3), surplus);
        plan.EstimatedDate.Should().BeNull();
        plan.OnTrack.Should().BeFalse();
    }

    [Fact]
    public void The_Estimate_Should_Follow_The_Surplus()
    {
        var plan = GoalPlan.For(Goal(1000m, null), new DateOnly(2026, 12, 3), 300m);
        // ceil(1000/300) = 4 months of saving: Dec, Jan, Feb, Mar.
        plan.EstimatedDate.Should().Be(new DateOnly(2027, 3, 3));
        plan.NeededPerMonth.Should().BeNull("no date, nothing to divide by");
        plan.OnTrack.Should().BeNull();
    }

    [Fact]
    public void A_Surplus_That_Covers_The_Need_Should_Arrive_Within_The_Deadline()
    {
        // 2 months (Dec, Jan) at 2.500 = 5.000: done in January, not February.
        var plan = GoalPlan.For(Goal(5000m, new DateOnly(2027, 1, 31)), new DateOnly(2026, 12, 3), 2500m);
        plan.OnTrack.Should().BeTrue();
        plan.EstimatedDate!.Value.Month.Should().Be(1);
        plan.EstimatedDate.Value.Should().BeOnOrBefore(new DateOnly(2027, 1, 31));
    }

    [Fact]
    public void Saving_This_Month_Alone_Should_Arrive_This_Month()
    {
        var plan = GoalPlan.For(Goal(500m, null), new DateOnly(2026, 12, 3), 800m);
        plan.EstimatedDate.Should().Be(new DateOnly(2026, 12, 3));
    }

    [Fact]
    public void The_Total_Need_Should_Add_Unfinished_Goals_Only()
    {
        var today = new DateOnly(2026, 12, 3);
        var plans = new[]
        {
            GoalPlan.For(Goal(2000m, new DateOnly(2027, 1, 31)), today, 0m),            // 1.000/mês
            GoalPlan.For(Goal(900m, new DateOnly(2027, 2, 28)), today, 0m),             // 300/mês
            GoalPlan.For(Goal(500m, new DateOnly(2027, 1, 31), saved: 500m), today, 0m), // reached
            GoalPlan.For(Goal(800m, null), today, 0m),                                  // no date
        };
        GoalPlan.TotalNeededPerMonth(plans).Should().Be(1300m);
    }

    [Fact]
    public void Below_The_Need_Is_Not_On_Track()
    {
        var plan = GoalPlan.For(Goal(6000m, new DateOnly(2027, 2, 28)), new DateOnly(2026, 12, 3), 1500m);
        plan.NeededPerMonth.Should().Be(2000m);
        plan.OnTrack.Should().BeFalse();
    }

    [Fact]
    public void Deposits_Cannot_Take_Out_More_Than_Saved()
    {
        var goal = Goal(1000m, null, saved: 100m);
        goal.Deposit(-150m);
        goal.IsInvalid.Should().BeTrue();
        goal.SavedAmount.Should().Be(100m);
    }
}

public class SurplusTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    private static Transaction Tx(decimal amount, TransactionType type, DateOnly date) =>
        new("x x", amount, date, type, 1, 1, 1);

    [Fact]
    public void Should_Average_Complete_Months_And_Ignore_This_One()
    {
        var rows = new[]
        {
            Tx(5000m, TransactionType.Income, new(2026, 9, 5)),
            Tx(3000m, TransactionType.Expense, new(2026, 9, 20)),   // Sep +2000
            Tx(5000m, TransactionType.Income, new(2026, 10, 5)),
            Tx(4000m, TransactionType.Expense, new(2026, 10, 20)),  // Oct +1000
            Tx(5000m, TransactionType.Income, new(2026, 11, 5)),    // Nov +5000
            Tx(9999m, TransactionType.Expense, new(2026, 12, 1)),   // this month: ignored
            Tx(9999m, TransactionType.Income, new(2026, 8, 31)),    // before the window
        };

        Surplus.MonthlyAverage(rows, Today).Should().Be(2666.67m);
    }

    [Fact]
    public void A_Ledger_Started_Last_Month_Is_Not_Diluted_By_Empty_Months()
    {
        var rows = new[] { Tx(1200m, TransactionType.Income, new(2026, 11, 10)) };
        Surplus.MonthlyAverage(rows, Today).Should().Be(1200m);
    }

    [Fact]
    public void Transfers_Are_Neither_Income_Nor_Expense()
    {
        var (outgoing, incoming) = Transaction.Transfer("Guardar", 800m, new DateOnly(2026, 11, 10), 1, 1, 2, 1);
        var rows = new[] { Tx(1000m, TransactionType.Income, new(2026, 11, 5)), outgoing, incoming };
        Surplus.MonthlyAverage(rows, Today).Should().Be(1000m);
    }

    [Fact]
    public void No_History_Means_No_Surplus()
    {
        Surplus.MonthlyAverage([], Today).Should().Be(0m);
    }

    [Fact]
    public void Spending_More_Than_Earning_Gives_A_Negative_Surplus()
    {
        var rows = new[] { Tx(1000m, TransactionType.Income, new(2026, 11, 5)), Tx(1500m, TransactionType.Expense, new(2026, 11, 6)) };
        Surplus.MonthlyAverage(rows, Today).Should().Be(-500m);
    }
}
