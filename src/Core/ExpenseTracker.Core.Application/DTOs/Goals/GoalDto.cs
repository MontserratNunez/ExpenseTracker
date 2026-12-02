using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Goals;

public class GoalDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal TargetAmount { get; set; }
    public GoalPeriod Period { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public GoalTrackingMode TrackingMode { get; set; }

    /// <summary>Linked savings accounts (only for goals measured by balance).</summary>
    public List<int> AccountIds { get; set; } = new();

    public List<string> AccountNames { get; set; } = new();
    public string? Icon { get; set; }
}

public enum GoalState
{
    /// <summary>The projection reaches the target.</summary>
    OnTrack = 1,

    /// <summary>The projection falls short of the target.</summary>
    Behind = 2,

    /// <summary>Progress already reached the target.</summary>
    Completed = 3,

    /// <summary>The period has not started yet.</summary>
    NotStarted = 4,

    /// <summary>The period is over and the target was not reached.</summary>
    Missed = 5
}

public class GoalStatusDto
{
    public GoalDto Goal { get; set; } = new();

    /// <summary>Money saved within the goal period (base currency). Negative when more left than came in.</summary>
    public decimal Progress { get; set; }

    public decimal ProgressPercent { get; set; }

    /// <summary>Target minus progress (0 once reached).</summary>
    public decimal Remaining { get; set; }

    /// <summary>Whole months from today to the end of the period (at least 1).</summary>
    public int RemainingMonths { get; set; }

    /// <summary>What must be contributed each remaining month to reach the target.</summary>
    public decimal RequiredMonthly { get; set; }

    /// <summary>Average contributed per elapsed month so far.</summary>
    public decimal AverageMonthly { get; set; }

    /// <summary>Progress plus the average monthly contribution over the remaining months.</summary>
    public decimal Projection { get; set; }

    /// <summary>How much the projection misses the target by (0 when on track).</summary>
    public decimal Shortfall { get; set; }

    public GoalState State { get; set; }

    /// <summary>Savings reserve of next month's plan, or null when no plan rules it.</summary>
    public decimal? PlannedMonthly { get; set; }

    /// <summary>True when the goal needs more per month than that reserve.</summary>
    public bool PlanBelowRequired { get; set; }

    /// <summary>Reserve that would cover the goal (meaningful when <see cref="PlanBelowRequired"/>).</summary>
    public decimal SuggestedReserve { get; set; }
}
