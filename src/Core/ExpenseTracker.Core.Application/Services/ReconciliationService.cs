using ExpenseTracker.Core.Application.DTOs.Reports;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>Comparing what the app calculates with what the statement of the bank or the card says.</summary>
public class ReconciliationService
{
    private const int RecentDays = 31;

    private readonly IRepository<Income> _incomes;
    private readonly IRepository<Expense> _expenses;
    private readonly IRepository<Transfer> _transfers;
    private readonly IRepository<AccountAdjustment> _adjustments;
    private readonly IRepository<CreditCardPayment> _cardPayments;
    private readonly IRepository<DebtPayment> _debtPayments;
    private readonly IDebtRepository _debts;
    private readonly AccountBalanceService _balances;
    private readonly CreditCardService _cards;
    private readonly AccountMovementService _movements;

    public ReconciliationService(
        IRepository<Income> incomes,
        IRepository<Expense> expenses,
        IRepository<Transfer> transfers,
        IRepository<AccountAdjustment> adjustments,
        IRepository<CreditCardPayment> cardPayments,
        IRepository<DebtPayment> debtPayments,
        IDebtRepository debts,
        AccountBalanceService balances,
        CreditCardService cards,
        AccountMovementService movements)
    {
        _incomes = incomes;
        _expenses = expenses;
        _transfers = transfers;
        _adjustments = adjustments;
        _cardPayments = cardPayments;
        _debtPayments = debtPayments;
        _debts = debts;
        _balances = balances;
        _cards = cards;
        _movements = movements;
    }

    /// <summary>The balance on the date and what is left to check up to it (plus what was checked in the last month).</summary>
    public async Task<AccountReconciliationDto> GetAccountAsync(int accountId, DateOnly date)
    {
        var result = new AccountReconciliationDto { Calculated = await _balances.GetBalanceAsync(accountId, date) };
        var list = result.Movements;

        void Add(ReconciliationKind kind, int id, DateOnly on, string description, decimal amount, bool reconciled)
        {
            if (on <= date && (!reconciled || on > date.AddDays(-RecentDays)))
                list.Add(new ReconciliationMovementDto { Kind = kind, Id = id, Date = on, Description = description, Amount = amount, IsReconciled = reconciled });
        }

        foreach (var i in await _incomes.ListAsync(i => i.AccountId == accountId))
            Add(ReconciliationKind.Income, i.Id, i.Date, i.Description, i.Amount, i.IsReconciled);
        foreach (var e in await _expenses.ListAsync(e => e.AccountId == accountId))
            Add(ReconciliationKind.Expense, e.Id, e.Date, e.Name, e.AccountEffect, e.IsReconciled);
        foreach (var t in await _transfers.ListAsync(t => t.FromAccountId == accountId))
            Add(ReconciliationKind.TransferOut, t.Id, t.Date, t.Description ?? "Transferencia enviada", -t.AmountFrom, t.IsReconciled);
        foreach (var t in await _transfers.ListAsync(t => t.ToAccountId == accountId))
            Add(ReconciliationKind.TransferIn, t.Id, t.Date, t.Description ?? "Transferencia recibida", t.AmountTo, t.IsReconciledTo);
        foreach (var a in await _adjustments.ListAsync(a => a.AccountId == accountId))
            Add(ReconciliationKind.Adjustment, a.Id, a.Date, $"Ajuste: {a.Reason}", a.Amount, a.IsReconciled);
        foreach (var p in await _cardPayments.ListAsync(p => p.FromAccountId == accountId))
            Add(ReconciliationKind.CardPayment, p.Id, p.Date, "Pago de tarjeta", -p.AmountDebited, p.IsReconciled);

        var names = (await _debts.GetAllWithPaymentsAsync()).ToDictionary(d => d.Id, d => d.Name);
        foreach (var p in (await _debts.GetPaymentsAsync()).Where(p => p.FromAccountId == accountId))
            Add(ReconciliationKind.DebtPayment, p.Id, p.Date, $"Pago de préstamo: {names.GetValueOrDefault(p.DebtId)}", -p.Amount, p.IsReconciled);

        result.Movements = list.OrderByDescending(m => m.Date).ThenByDescending(m => m.Id).ToList();
        return result;
    }

    public async Task SetReconciledAsync(ReconciliationKind kind, int id, bool value)
    {
        switch (kind)
        {
            case ReconciliationKind.Income: await SetAsync(_incomes, id, e => e.IsReconciled = value); break;
            case ReconciliationKind.Expense: await SetAsync(_expenses, id, e => e.IsReconciled = value); break;
            case ReconciliationKind.TransferOut: await SetAsync(_transfers, id, e => e.IsReconciled = value); break;
            case ReconciliationKind.TransferIn: await SetAsync(_transfers, id, e => e.IsReconciledTo = value); break;
            case ReconciliationKind.Adjustment: await SetAsync(_adjustments, id, e => e.IsReconciled = value); break;
            case ReconciliationKind.CardPayment: await SetAsync(_cardPayments, id, e => e.IsReconciled = value); break;
            case ReconciliationKind.DebtPayment: await SetAsync(_debtPayments, id, e => e.IsReconciled = value); break;
            default: throw new ArgumentException("El movimiento no es válido.");
        }
    }

    /// <summary>Records the difference with the statement as an adjustment of exactly that amount.</summary>
    public Task<decimal> AdjustAsync(int accountId, decimal statementBalance, DateOnly date)
        => _movements.AdjustToBalanceAsync(accountId, statementBalance, date, "Conciliación con estado de cuenta");

    public async Task<CardCheckDto> CheckCardAsync(int cardBalanceId, DateOnly statementDate, decimal statementBalance)
    {
        var debts = await _cards.GetDebtsOnAsync(statementDate);
        if (!debts.TryGetValue(cardBalanceId, out var calculated))
            throw new InvalidOperationException("La tarjeta no existe.");

        var difference = statementBalance - calculated;
        return new CardCheckDto
        {
            Calculated = calculated,
            Difference = difference,
            Suggestion = difference switch
            {
                0 => "El saldo coincide con el estado de la tarjeta.",
                > 0 => "El estado dice que debes más: puede faltar registrar un cargo del banco (intereses, seguro, comisión) o una compra.",
                _ => "El estado dice que debes menos: puede faltar registrar un pago o una devolución, o haber una compra repetida."
            }
        };
    }

    private static async Task SetAsync<T>(IRepository<T> repository, int id, Action<T> change) where T : Core.Domain.Common.UserOwnedEntity
    {
        var entity = await repository.GetByIdAsync(id) ?? throw new InvalidOperationException("El movimiento no existe.");
        change(entity);
        await repository.UpdateAsync(entity);
    }
}
