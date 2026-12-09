namespace ExpenseTracker.Core.Domain.Entities;

public class BankHoliday
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = string.Empty;
}
