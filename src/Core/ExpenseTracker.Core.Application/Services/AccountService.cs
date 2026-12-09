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
    private readonly IRepository<Income> _incomes;
    private readonly IRepository<Expense> _expenses;
    private readonly IRepository<CreditCardPayment> _cardPayments;
    private readonly IRepository<CreditCardBalance> _cardBalances;
    private readonly IRepository<CreditCard> _cards;
    private readonly IDebtRepository _debts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public AccountService(
        IRepository<Account> accounts,
        IRepository<Transfer> transfers,
        IRepository<AccountAdjustment> adjustments,
        IRepository<Income> incomes,
        IRepository<Expense> expenses,
        IRepository<CreditCardPayment> cardPayments,
        IRepository<CreditCardBalance> cardBalances,
        IRepository<CreditCard> cards,
        IDebtRepository debts,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _accounts = accounts;
        _transfers = transfers;
        _adjustments = adjustments;
        _incomes = incomes;
        _expenses = expenses;
        _cardPayments = cardPayments;
        _cardBalances = cardBalances;
        _cards = cards;
        _debts = debts;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    private sealed class Data
    {
        public List<Account> Accounts { get; init; } = new();
        public List<Transfer> Transfers { get; init; } = new();
        public List<AccountAdjustment> Adjustments { get; init; } = new();
        public List<Income> Incomes { get; init; } = new();
        public List<Expense> Expenses { get; init; } = new();
        public List<CreditCardPayment> CardPayments { get; init; } = new();
        public List<Debt> Debts { get; init; } = new();
        public IEnumerable<DebtPayment> DebtPayments => Debts.SelectMany(d => d.Payments);
    }

    /// <summary>The user confirmed the real balance of a migrated account.</summary>
    public async Task MarkBalanceReviewedAsync(int id)
    {
        var account = await _accounts.GetByIdAsync(id) ?? throw new InvalidOperationException("La cuenta no existe.");
        account.NeedsBalanceReview = false;
        await _accounts.UpdateAsync(account);
    }

    // ---------- Queries ----------

    /// <summary>Active accounts first, then by type and name, each with its balance today.</summary>
    public async Task<List<AccountDto>> ListAsync() => await ToDtosAsync(await LoadAllAsync());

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
        var data = await LoadAllAsync();
        var account = data.Accounts.FirstOrDefault(a => a.Id == accountId)
            ?? throw new InvalidOperationException("La cuenta no existe.");
        var names = data.Accounts.ToDictionary(a => a.Id);

        var lines = new List<(StatementLineDto Line, int Order)>
        {
            (new StatementLineDto
            {
                Date = account.OpeningDate, Kind = StatementKind.Opening, Description = "Saldo inicial",
                Amount = account.OpeningBalance
            }, 0)
        };

        foreach (var t in data.Transfers.Where(t => t.FromAccountId == accountId || t.ToAccountId == accountId))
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

        foreach (var a in data.Adjustments.Where(a => a.AccountId == accountId))
        {
            lines.Add((new StatementLineDto
            {
                Date = a.Date, Kind = StatementKind.Adjustment, Description = $"Ajuste: {a.Reason}",
                Amount = a.Amount, MovementId = a.Id
            }, 2));
        }

        foreach (var i in data.Incomes.Where(i => i.AccountId == accountId))
        {
            lines.Add((new StatementLineDto
            {
                Date = i.Date, Kind = StatementKind.Income, Description = $"Ingreso: {i.Description}",
                Amount = i.Amount, MovementId = i.Id
            }, 3));
        }

        foreach (var e in data.Expenses.Where(e => e.AccountId == accountId))
        {
            lines.Add((new StatementLineDto
            {
                Date = e.Date,
                Kind = e.IsRefund ? StatementKind.Refund : StatementKind.Expense,
                Description = e.IsRefund ? $"Devolución: {e.Name}" : $"Gasto: {e.Name}",
                Amount = e.AccountEffect,
                MovementId = e.Id
            }, 4));
        }

        foreach (var p in data.Debts.SelectMany(d => d.Payments.Select(p => (Debt: d, Payment: p))).Where(x => x.Payment.FromAccountId == accountId))
        {
            lines.Add((new StatementLineDto
            {
                Date = p.Payment.Date, Kind = StatementKind.DebtPayment,
                Description = p.Payment.Kind == DebtPaymentKind.ExtraPrincipal ? $"Abono a capital: {p.Debt.Name}" : $"Pago de deuda: {p.Debt.Name}",
                Amount = -p.Payment.Amount, MovementId = p.Payment.Id
            }, 6));
        }

        var payments = data.CardPayments.Where(p => p.FromAccountId == accountId).ToList();
        if (payments.Count > 0)
        {
            var balances = (await _cardBalances.ListAsync()).ToDictionary(b => b.Id);
            var cards = (await _cards.ListAsync()).ToDictionary(c => c.Id);
            foreach (var p in payments)
            {
                var card = balances.TryGetValue(p.CreditCardBalanceId, out var balance) ? cards.GetValueOrDefault(balance.CreditCardId) : null;
                lines.Add((new StatementLineDto
                {
                    Date = p.Date, Kind = StatementKind.CardPayment, Description = $"Pago de tarjeta: {card?.Name}",
                    Amount = -p.AmountDebited, MovementId = p.Id,
                    OtherAmount = balance is not null && balance.Currency != account.Currency ? p.AmountCredited : null,
                    OtherCurrency = balance is not null && balance.Currency != account.Currency ? balance.Currency : null
                }, 5));
            }
        }

        // Oldest first to add up, with the opening balance leading its day.
        var ordered = lines.Where(l => l.Line.Date <= _dateProvider.Today).OrderBy(l => l.Line.Date).ThenBy(l => l.Order).ThenBy(l => l.Line.MovementId).Select(l => l.Line).ToList();
        decimal running = 0m;
        foreach (var line in ordered)
        {
            running += line.Amount;
            line.BalanceAfter = running;
        }

        // The balance shown is today's: what is dated later is not in it yet.
        ordered.Reverse();
        var shown = filter switch
        {
            StatementFilter.Transfers => ordered.Where(l => l.Kind is StatementKind.TransferIn or StatementKind.TransferOut),
            StatementFilter.Adjustments => ordered.Where(l => l.Kind == StatementKind.Adjustment),
            StatementFilter.Incomes => ordered.Where(l => l.Kind == StatementKind.Income),
            StatementFilter.Expenses => ordered.Where(l => l.Kind is StatementKind.Expense or StatementKind.Refund),
            StatementFilter.CardPayments => ordered.Where(l => l.Kind == StatementKind.CardPayment),
            StatementFilter.DebtPayments => ordered.Where(l => l.Kind == StatementKind.DebtPayment),
            _ => ordered.AsEnumerable()
        };

        return new StatementDto
        {
            Account = (await ToDtosAsync(data)).Single(a => a.Id == accountId),
            Lines = shown.ToList()
        };
    }

    // ---------- Changes ----------

    public async Task<AccountDto> CreateAsync(AccountInput input)
    {
        if (input.AccountType == AccountType.Certificate)
            throw new InvalidOperationException("Los certificados se crean con «Nuevo certificado».");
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
        if ((await GetByIdAsync(id))!.HasMovements)
            throw new InvalidOperationException("La cuenta tiene movimientos y no se puede eliminar. Desactívala para conservar su historial.");

        if (entity.AccountType == AccountType.Certificate)
            throw new InvalidOperationException("Un certificado se elimina desde su detalle.");

        await _accounts.DeleteAsync(entity);
    }

    /// <summary>The cash account every user starts with.</summary>
    public static Account NewCashAccount(Currency currency, DateOnly today) => new()
    {
        Name = CashAccountName,
        AccountType = AccountType.Cash,
        Purpose = AccountPurpose.Operating,
        Currency = currency,
        OpeningDate = new DateOnly(today.Year - 1, 1, 1)   // opens early: nobody loses the chance to register last month's expenses
    };

    // ---------- Helpers ----------

    private async Task<Data> LoadAllAsync() => new()
    {
        Accounts = await _accounts.ListAsync(),
        Transfers = await _transfers.ListAsync(),
        Adjustments = await _adjustments.ListAsync(),
        Incomes = await _incomes.ListAsync(),
        Expenses = await _expenses.ListAsync(e => e.AccountId != null),
        CardPayments = await _cardPayments.ListAsync(),
        Debts = await _debts.GetAllWithPaymentsAsync()
    };

    private async Task<List<AccountDto>> ToDtosAsync(Data data)
    {
        var today = _dateProvider.Today;
        var balances = AccountBalanceService.Calculate(data.Accounts, data.Transfers, data.Adjustments, data.Incomes, data.Expenses, data.CardPayments, data.DebtPayments, today);
        var used = data.Transfers.SelectMany(t => new[] { t.FromAccountId, t.ToAccountId })
            .Concat(data.Adjustments.Select(a => a.AccountId))
            .Concat(data.Incomes.Select(i => i.AccountId))
            .Concat(data.CardPayments.Select(p => p.FromAccountId))
            .Concat(data.DebtPayments.Where(p => p.FromAccountId is not null).Select(p => p.FromAccountId!.Value))
            .Concat(data.Expenses.Where(e => e.AccountId is not null).Select(e => e.AccountId!.Value))
            .ToHashSet();

        CurrencyConverter? converter = null;
        try
        {
            converter = await _currency.GetConverterAsync(data.Accounts.Select(a => a.Currency));
        }
        catch (InvalidOperationException)
        {
            // Without rates the balances still show in their own currency.
        }

        return data.Accounts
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
                NeedsBalanceReview = a.NeedsBalanceReview,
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
