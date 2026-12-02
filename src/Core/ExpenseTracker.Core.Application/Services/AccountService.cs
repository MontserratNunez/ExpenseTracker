using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.Services;

public class AccountService
{
    private const string CashAccountName = "Efectivo";

    private readonly IRepository<Account> _accounts;
    private readonly IRepository<Transfer> _transfers;
    private readonly IRepository<AccountAdjustment> _adjustments;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public AccountService(
        IRepository<Account> accounts,
        IRepository<Transfer> transfers,
        IRepository<AccountAdjustment> adjustments,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _accounts = accounts;
        _transfers = transfers;
        _adjustments = adjustments;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    // ---------- Queries ----------

    /// <summary>Active accounts first, then by type and name, each with its balance today.</summary>
    public async Task<List<AccountDto>> ListAsync()
    {
        var (accounts, transfers, adjustments) = await LoadAllAsync();
        return await ToDtosAsync(accounts, transfers, adjustments);
    }

    public async Task<AccountDto?> GetByIdAsync(int id)
        => (await ListAsync()).FirstOrDefault(a => a.Id == id);

    /// <summary>What there is for the day to day and what is kept aside, in the base currency, today.</summary>
    public async Task<AccountsSummaryDto> GetSummaryAsync()
    {
        var summary = new AccountsSummaryDto();
        foreach (var account in (await ListAsync()).Where(a => a.IsActive))
        {
            var inBase = account.BalanceInBase
                ?? throw new InvalidOperationException($"Configure la tasa de {account.Currency} en Configuración");
            if (account.Purpose == AccountPurpose.Savings)
                summary.Savings += inBase;
            else
                summary.Operating += inBase;
        }

        return summary;
    }

    /// <summary>The account as a bank statement: every movement with the balance it leaves, newest first.</summary>
    public async Task<StatementDto> GetStatementAsync(int accountId, StatementFilter filter = StatementFilter.All)
    {
        var (accounts, transfers, adjustments) = await LoadAllAsync();
        var account = accounts.FirstOrDefault(a => a.Id == accountId)
            ?? throw new InvalidOperationException("La cuenta no existe.");
        var names = accounts.ToDictionary(a => a.Id);

        var lines = new List<(StatementLineDto Line, int Order)>
        {
            (new StatementLineDto
            {
                Date = account.OpeningDate, Kind = StatementKind.Opening, Description = "Saldo inicial",
                Amount = account.OpeningBalance
            }, 0)
        };

        foreach (var t in transfers.Where(t => t.FromAccountId == accountId || t.ToAccountId == accountId))
        {
            var outgoing = t.FromAccountId == accountId;
            var other = names.GetValueOrDefault(outgoing ? t.ToAccountId : t.FromAccountId);
            var crossCurrency = other is not null && other.Currency != account.Currency;
            var text = outgoing ? $"Transferencia a {other?.Name}" : $"Transferencia desde {other?.Name}";

            lines.Add((new StatementLineDto
            {
                Date = t.Date,
                Kind = outgoing ? StatementKind.TransferOut : StatementKind.TransferIn,
                Description = string.IsNullOrWhiteSpace(t.Description) ? text : $"{text}: {t.Description}",
                Amount = outgoing ? -t.AmountFrom : t.AmountTo,
                MovementId = t.Id,
                OtherAmount = crossCurrency ? (outgoing ? t.AmountTo : t.AmountFrom) : null,
                OtherCurrency = crossCurrency ? other!.Currency : null
            }, 1));
        }

        foreach (var a in adjustments.Where(a => a.AccountId == accountId))
        {
            lines.Add((new StatementLineDto
            {
                Date = a.Date, Kind = StatementKind.Adjustment, Description = $"Ajuste: {a.Reason}",
                Amount = a.Amount, MovementId = a.Id
            }, 2));
        }

        // Oldest first to add up, with the opening balance leading its day.
        var ordered = lines.OrderBy(l => l.Line.Date).ThenBy(l => l.Order).ThenBy(l => l.Line.MovementId).Select(l => l.Line).ToList();
        decimal running = 0m;
        foreach (var line in ordered)
        {
            running += line.Amount;
            line.BalanceAfter = running;
        }

        ordered.Reverse();
        var shown = filter switch
        {
            StatementFilter.Transfers => ordered.Where(l => l.Kind is StatementKind.TransferIn or StatementKind.TransferOut),
            StatementFilter.Adjustments => ordered.Where(l => l.Kind == StatementKind.Adjustment),
            _ => ordered.AsEnumerable()
        };

        return new StatementDto
        {
            Account = (await ToDtosAsync(accounts, transfers, adjustments)).Single(a => a.Id == accountId),
            Lines = shown.ToList()
        };
    }

    // ---------- Changes ----------

    public async Task<AccountDto> CreateAsync(AccountInput input)
    {
        var name = await ValidateNameAsync(input.Name, null);
        if (!Enum.IsDefined(input.AccountType) || !Enum.IsDefined(input.Purpose) || !Enum.IsDefined(input.Currency))
            throw new ArgumentException("El tipo, el uso o la moneda no son válidos.");
        if (input.OpeningDate == default)
            throw new ArgumentException("La fecha del saldo inicial es obligatoria.");
        if (input.OpeningDate > _dateProvider.Today)
            throw new ArgumentException("El saldo inicial no puede ser de una fecha futura.");

        var entity = new Account
        {
            Name = name,
            AccountType = input.AccountType,
            Purpose = input.Purpose,
            Currency = input.Currency,
            OpeningBalance = input.OpeningBalance,
            OpeningDate = input.OpeningDate,
            IsActive = true
        };
        await _accounts.AddAsync(entity);
        return (await GetByIdAsync(entity.Id))!;
    }

    /// <summary>
    /// Only the name, the purpose and whether it is active change. The opening balance, currency and type are
    /// fixed: a balance that is wrong is corrected with an adjustment.
    /// </summary>
    public async Task<AccountDto> UpdateAsync(int id, AccountInput input)
    {
        var entity = await _accounts.GetByIdAsync(id) ?? throw new InvalidOperationException("La cuenta no existe.");
        entity.Name = await ValidateNameAsync(input.Name, id);
        if (!Enum.IsDefined(input.Purpose))
            throw new ArgumentException("El uso no es válido.");
        entity.Purpose = input.Purpose;

        if (entity.IsActive && !input.IsActive)
        {
            var current = await GetByIdAsync(id);
            if (current!.Balance != 0m)
                throw new InvalidOperationException("Mueve o ajusta el saldo a cero antes de desactivar la cuenta.");
        }

        entity.IsActive = input.IsActive;
        await _accounts.UpdateAsync(entity);
        return (await GetByIdAsync(id))!;
    }

    /// <summary>Only an account without movements is deleted; the others are deactivated to keep their history.</summary>
    public async Task DeleteAsync(int id)
    {
        var entity = await _accounts.GetByIdAsync(id) ?? throw new InvalidOperationException("La cuenta no existe.");
        if ((await _transfers.ListAsync(t => t.FromAccountId == id || t.ToAccountId == id)).Count > 0
            || (await _adjustments.ListAsync(a => a.AccountId == id)).Count > 0)
            throw new InvalidOperationException("La cuenta tiene movimientos y no se puede eliminar. Desactívala para conservar su historial.");

        await _accounts.DeleteAsync(entity);
    }

    /// <summary>The cash account every user starts with.</summary>
    public static Account NewCashAccount(Currency currency, DateOnly today) => new()
    {
        Name = CashAccountName,
        AccountType = AccountType.Cash,
        Purpose = AccountPurpose.Operating,
        Currency = currency,
        OpeningDate = today
    };

    // ---------- Helpers ----------

    private async Task<(List<Account> Accounts, List<Transfer> Transfers, List<AccountAdjustment> Adjustments)> LoadAllAsync()
        => (await _accounts.ListAsync(), await _transfers.ListAsync(), await _adjustments.ListAsync());

    private async Task<List<AccountDto>> ToDtosAsync(List<Account> accounts, List<Transfer> transfers, List<AccountAdjustment> adjustments)
    {
        var today = _dateProvider.Today;
        var balances = AccountBalanceService.Calculate(accounts, transfers, adjustments, today);
        var used = transfers.SelectMany(t => new[] { t.FromAccountId, t.ToAccountId })
            .Concat(adjustments.Select(a => a.AccountId))
            .ToHashSet();

        CurrencyConverter? converter = null;
        try
        {
            converter = await _currency.GetConverterAsync(accounts.Select(a => a.Currency));
        }
        catch (InvalidOperationException)
        {
            // Without rates the balances still show in their own currency.
        }

        return accounts
            .OrderByDescending(a => a.IsActive)
            .ThenBy(a => a.AccountType)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new AccountDto
            {
                Id = a.Id,
                Name = a.Name,
                AccountType = a.AccountType,
                Purpose = a.Purpose,
                Currency = a.Currency,
                OpeningBalance = a.OpeningBalance,
                OpeningDate = a.OpeningDate,
                IsActive = a.IsActive,
                Balance = balances[a.Id],
                BalanceInBase = TryToBase(converter, balances[a.Id], a.Currency, today),
                HasMovements = used.Contains(a.Id)
            })
            .ToList();
    }

    private static decimal? TryToBase(CurrencyConverter? converter, decimal amount, Currency currency, DateOnly date)
    {
        if (converter is null)
            return null;

        try
        {
            return converter.ToBase(amount, currency, date);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private async Task<string> ValidateNameAsync(string? value, int? currentId)
    {
        var name = value?.Trim() ?? string.Empty;
        if (name.Length == 0)
            throw new ArgumentException("El nombre es obligatorio.");
        if (name.Length > 100)
            throw new ArgumentException("El nombre no puede superar 100 caracteres.");

        var existing = await _accounts.ListAsync(a => a.Id != currentId);
        if (existing.Any(a => string.Equals(a.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidOperationException("Ya tienes una cuenta con ese nombre.");

        return name;
    }
}
