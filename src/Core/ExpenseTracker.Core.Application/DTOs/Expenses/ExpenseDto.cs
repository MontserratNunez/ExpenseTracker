using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Expenses;

public class ExpenseDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public decimal AmountInBase { get; set; }
    public decimal ExchangeRateUsed { get; set; } = 1m;
    public DateOnly Date { get; set; }
    public int CategoryId { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public int? AccountId { get; set; }
    public int? CreditCardBalanceId { get; set; }
    public decimal? ChargedAmount { get; set; }
    public int? RecurringExpenseId { get; set; }
    public DateOnly? OccurrenceDate { get; set; }
    public bool IsExtraordinary { get; set; }
    public bool IsRefund { get; set; }
    public string? Notes { get; set; }
}
