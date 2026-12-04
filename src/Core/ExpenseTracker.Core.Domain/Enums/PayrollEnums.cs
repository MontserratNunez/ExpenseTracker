namespace ExpenseTracker.Core.Domain.Enums;

public enum PayrollDeductionCode
{
    SFS = 1,
    AFP = 2
}

/// <summary>How the amounts of an income that arrived were obtained.</summary>
public enum IncomeDeductionMode
{
    /// <summary>The user typed what was received.</summary>
    NetEntered = 1,

    /// <summary>Calculated with the rates in force.</summary>
    Calculated = 2,

    /// <summary>Calculated and then adjusted to the pay slip.</summary>
    CalculatedEdited = 3
}
