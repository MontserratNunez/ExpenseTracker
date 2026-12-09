using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Moves money between accounts and corrects balances. None of this is an expense or an income:
/// it never appears in Gastos or in the plan.
/// </summary>
public class AccountMovementService
{
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<Transfer> _transfers;
    private readonly IRepository<AccountAdjustment> _adjustments;
    private readonly AccountBalanceService _balances;
    private readonly IDateProvider _dateProvider;

    public AccountMovementService(
        IRepository<Account> accounts,
        IRepository<Transfer> transfers,
        IRepository<AccountAdjustment> adjustments,
        AccountBalanceService balances,
        IDateProvider dateProvider)
    {
        _accounts = accounts;
        _transfers = transfers;
        _adjustments = adjustments;
        _balances = balances;
        _dateProvider = dateProvider;
    }

    /// <summary>
    /// Moves money from one account to another. Between accounts with different currencies both amounts are given
    /// (what left and what arrived), so the rate the bank applied is kept.
    /// </summary>
    public async Task<int> TransferAsync(TransferInput input)
    {
        if (input.FromAccountId == input.ToAccountId)
            throw new ArgumentException("Elige dos cuentas distintas.");

        var from = await ActiveAccountAsync(input.FromAccountId);
        var to = await ActiveAccountAsync(input.ToAccountId);
        ValidateDate(input.Date, from, to);

        if (input.AmountFrom <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");

        var sameCurrency = from.Currency == to.Currency;
        if (!sameCurrency && input.AmountTo <= 0)
            throw new ArgumentException($"Escribe cuánto llegó en {to.Currency}.");

        var description = input.Description?.Trim();
        if (description?.Length > 200)
            throw new ArgumentException("La descripción no puede superar 200 caracteres.");

        var transfer = new Transfer
        {
            FromAccountId = from.Id,
            ToAccountId = to.Id,
            AmountFrom = input.AmountFrom,
            AmountTo = sameCurrency ? input.AmountFrom : input.AmountTo,
            Date = input.Date,
            Description = string.IsNullOrEmpty(description) ? null : description
        };
        await _transfers.AddAsync(transfer);
        return transfer.Id;
    }

    public async Task DeleteTransferAsync(int id)
    {
        var transfer = await _transfers.GetByIdAsync(id) ?? throw new InvalidOperationException("La transferencia no existe.");
        await _transfers.DeleteAsync(transfer);
    }

    /// <summary>A correction of an exact amount (positive adds, negative takes out).</summary>
    public async Task<int> AdjustAsync(AdjustmentInput input)
    {
        var account = await ActiveAccountAsync(input.AccountId);
        ValidateDate(input.Date, account);

        if (input.Amount == 0)
            throw new ArgumentException("El ajuste no puede ser cero.");

        var reason = input.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
            throw new ArgumentException("Escribe el motivo del ajuste.");
        if (reason.Length > 200)
            throw new ArgumentException("El motivo no puede superar 200 caracteres.");

        var adjustment = new AccountAdjustment { AccountId = account.Id, Amount = input.Amount, Date = input.Date, Reason = reason };
        await _adjustments.AddAsync(adjustment);
        return adjustment.Id;
    }

    /// <summary>
    /// "My bank says RD$ 12,430": creates the adjustment for the difference with the balance calculated on that date.
    /// Returns the amount of the adjustment (positive or negative).
    /// </summary>
    public async Task<decimal> AdjustToBalanceAsync(int accountId, decimal realBalance, DateOnly date, string reason)
    {
        var difference = await GetAdjustmentNeededAsync(accountId, realBalance, date);
        if (difference == 0)
            throw new InvalidOperationException("El saldo ya coincide: no hace falta ajustar.");

        await AdjustAsync(new AdjustmentInput { AccountId = accountId, Amount = difference, Date = date, Reason = reason });
        return difference;
    }

    /// <summary>What an adjustment would have to be for the account to show <paramref name="realBalance"/> on that date.</summary>
    public async Task<decimal> GetAdjustmentNeededAsync(int accountId, decimal realBalance, DateOnly date)
        => realBalance - await _balances.GetBalanceAsync(accountId, date);

    public async Task DeleteAdjustmentAsync(int id)
    {
        var adjustment = await _adjustments.GetByIdAsync(id) ?? throw new InvalidOperationException("El ajuste no existe.");
        await _adjustments.DeleteAsync(adjustment);
    }

    // ---------- Helpers ----------

    private async Task<Account> ActiveAccountAsync(int id)
    {
        var account = await _accounts.GetByIdAsync(id) ?? throw new InvalidOperationException("La cuenta no existe.");
        if (!account.IsActive)
            throw new InvalidOperationException($"La cuenta «{account.Name}» está desactivada.");
        if (account.AccountType == AccountType.Certificate)
            throw new InvalidOperationException("El dinero de un certificado está inmovilizado: usa las acciones del certificado.");
        return account;
    }

    private void ValidateDate(DateOnly date, params Account[] accounts)
    {
        if (date == default)
            throw new ArgumentException("La fecha es obligatoria.");
        if (date > _dateProvider.Today)
            throw new ArgumentException("La fecha no puede ser futura.");

        var late = accounts.FirstOrDefault(a => date < a.OpeningDate);
        if (late is not null)
            throw new ArgumentException($"La cuenta «{late.Name}» empieza el {late.OpeningDate:d}: no puede tener movimientos anteriores.");
    }
}
