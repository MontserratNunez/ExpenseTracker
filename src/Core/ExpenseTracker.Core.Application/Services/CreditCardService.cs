using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Credit cards: what each one owes per currency, its billing cycle and its payments. A purchase is an expense (it is
/// registered in Gastos); paying the card is a transfer from an account, so it is not spent twice.
/// </summary>
public class CreditCardService
{
    public const string FinancialCostsName = "Costos financieros";

    private const int DaysToWarn = 5;
    private const decimal HighUtilization = 0.70m;

    private readonly IRepository<CreditCard> _cards;
    private readonly IRepository<CreditCardBalance> _balances;
    private readonly IRepository<CreditCardPayment> _payments;
    private readonly IRepository<Expense> _expenses;
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<Category> _categories;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public CreditCardService(
        IRepository<CreditCard> cards,
        IRepository<CreditCardBalance> balances,
        IRepository<CreditCardPayment> payments,
        IRepository<Expense> expenses,
        IRepository<Account> accounts,
        IRepository<Category> categories,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _cards = cards;
        _balances = balances;
        _payments = payments;
        _expenses = expenses;
        _accounts = accounts;
        _categories = categories;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    private sealed class Data
    {
        public List<CreditCard> Cards { get; init; } = new();
        public List<CreditCardBalance> Balances { get; init; } = new();
        public List<CreditCardPayment> Payments { get; init; } = new();
        public List<Expense> Expenses { get; init; } = new();
    }

    // ---------- Queries ----------

    /// <summary>Active cards first, then by name.</summary>
    public async Task<List<CreditCardDto>> ListAsync() => await ToDtosAsync(await LoadAsync());

    public async Task<CreditCardDto?> GetByIdAsync(int id)
        => (await ListAsync()).FirstOrDefault(c => c.Id == id);

    /// <summary>What all the active cards owe, in the base currency, today.</summary>
    public async Task<CreditCardsSummaryDto> GetSummaryAsync()
    {
        var total = 0m;
        foreach (var card in (await ListAsync()).Where(c => c.IsActive))
        foreach (var balance in card.Balances)
            total += balance.DebtInBase ?? throw new InvalidOperationException($"Configure la tasa de {balance.Currency} en Configuración");

        return new CreditCardsSummaryDto { TotalDebtInBase = total };
    }

    /// <summary>
    /// The movements of one billing cycle: the days after the previous cut up to the cut given (the cycle in course when none).
    /// A purchase of the day after the cut goes in the next cycle.
    /// </summary>
    public async Task<CardCycleDto> GetCycleAsync(int balanceId, DateOnly? statementDate = null)
    {
        var data = await LoadAsync();
        var balance = data.Balances.FirstOrDefault(b => b.Id == balanceId) ?? throw new InvalidOperationException("La tarjeta no existe.");
        var card = data.Cards.First(c => c.Id == balance.CreditCardId);
        var today = _dateProvider.Today;

        var closing = statementDate is { } given
            ? CreditCardCycle.StatementOnOrAfter(given, card.StatementDay)
            : CreditCardCycle.Next(CreditCardCycle.LastStatementOnOrBefore(today, card.StatementDay), card.StatementDay);
        var previous = CreditCardCycle.Previous(closing, card.StatementDay);
        var firstClosing = CreditCardCycle.StatementOnOrAfter(balance.OpeningDate, card.StatementDay);

        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id);
        var categories = (await _categories.ListAsync()).ToDictionary(c => c.Id);
        var movements = new List<(CardMovementDto Movement, int Order)>();

        if (balance.OpeningBalance != 0 && balance.OpeningDate > previous && balance.OpeningDate <= closing)
        {
            movements.Add((new CardMovementDto
            {
                Date = balance.OpeningDate, Kind = CardMovementKind.Opening, Description = "Deuda inicial", Amount = balance.OpeningBalance
            }, 0));
        }

        foreach (var e in data.Expenses.Where(e => e.CreditCardBalanceId == balanceId && e.Date > previous && e.Date <= closing && e.Date <= today))
        {
            var isCharge = categories.TryGetValue(e.CategoryId, out var category) && category.IsSystem;
            movements.Add((new CardMovementDto
            {
                Date = e.Date,
                Kind = e.IsRefund ? CardMovementKind.Refund : isCharge ? CardMovementKind.Charge : CardMovementKind.Purchase,
                Description = e.Name,
                Amount = e.CardEffect,
                MovementId = e.Id
            }, 1));
        }

        foreach (var p in data.Payments.Where(p => p.CreditCardBalanceId == balanceId && p.Date > previous && p.Date <= closing && p.Date <= today))
        {
            accounts.TryGetValue(p.FromAccountId, out var from);
            var crossCurrency = from is not null && from.Currency != balance.Currency;
            movements.Add((new CardMovementDto
            {
                Date = p.Date,
                Kind = CardMovementKind.Payment,
                Description = string.IsNullOrWhiteSpace(p.Notes) ? "Pago" : $"Pago: {p.Notes}",
                Amount = -p.AmountCredited,
                MovementId = p.Id,
                AccountName = from?.Name,
                AmountDebited = crossCurrency ? p.AmountDebited : null,
                AccountCurrency = crossCurrency ? from!.Currency : null,
                RateApplied = crossCurrency && p.AmountCredited > 0 ? Math.Round(p.AmountDebited / p.AmountCredited, 4, MidpointRounding.AwayFromZero) : null
            }, 2));
        }

        return new CardCycleDto
        {
            BalanceId = balanceId,
            Currency = balance.Currency,
            StatementDate = closing,
            PreviousStatementDate = previous,
            DueDate = CreditCardCycle.DueDate(closing, card.StatementDay, card.DueDay),
            IsCurrent = closing > today,
            HasPrevious = closing > firstClosing,
            Movements = movements.OrderByDescending(m => m.Movement.Date).ThenByDescending(m => m.Order).ThenByDescending(m => m.Movement.MovementId)
                .Select(m => m.Movement).ToList()
        };
    }

    /// <summary>What each balance owed on a date, keyed by balance id.</summary>
    public async Task<Dictionary<int, decimal>> GetDebtsOnAsync(DateOnly date)
    {
        var data = await LoadAsync();
        return data.Balances.ToDictionary(b => b.Id, b => DebtOn(b, data, date));
    }

    // ---------- Changes ----------

    public async Task<CreditCardDto> CreateAsync(CreditCardInput input)
    {
        var name = await ValidateAsync(input, currentId: null);

        var card = new CreditCard
        {
            Name = name,
            Issuer = NormalizeText(input.Issuer),
            StatementDay = input.StatementDay,
            DueDay = input.DueDay,
            IsActive = input.IsActive
        };
        await _cards.AddAsync(card);

        foreach (var balance in input.Balances)
            await _balances.AddAsync(NewBalance(card.Id, balance));

        return (await GetByIdAsync(card.Id))!;
    }

    /// <summary>
    /// The name, the days, the limits and the rates change. The debt that was opened and the currency are fixed: a debt
    /// is explained with purchases and payments. A currency that is new is added; one that is gone is removed if it has no movements.
    /// </summary>
    public async Task<CreditCardDto> UpdateAsync(int id, CreditCardInput input)
    {
        var card = await _cards.GetByIdAsync(id) ?? throw new InvalidOperationException("La tarjeta no existe.");
        var name = await ValidateAsync(input, currentId: id);
        var data = await LoadAsync();
        var current = await GetByIdAsync(id);

        if (!input.IsActive && card.IsActive && current!.Balances.Any(b => b.Debt != 0))
            throw new InvalidOperationException("Paga la deuda de la tarjeta antes de desactivarla.");

        var existing = data.Balances.Where(b => b.CreditCardId == id).ToList();
        foreach (var gone in existing.Where(b => input.Balances.All(i => i.Currency != b.Currency)))
        {
            if (current!.Balances.First(b => b.Id == gone.Id).HasMovements)
                throw new InvalidOperationException($"El saldo en {gone.Currency} tiene movimientos y no se puede quitar.");
            await _balances.DeleteAsync(gone);
        }

        foreach (var wanted in input.Balances)
        {
            var balance = existing.FirstOrDefault(b => b.Currency == wanted.Currency);
            if (balance is null)
            {
                if (wanted.OpeningDate == default || wanted.OpeningDate > _dateProvider.Today)
                    throw new ArgumentException("La fecha de la deuda es obligatoria y no puede ser futura.");
                await _balances.AddAsync(NewBalance(id, wanted));
                continue;
            }

            balance.CreditLimit = wanted.CreditLimit;
            balance.OverLimitAllowance = wanted.OverLimitAllowance;
            balance.AnnualInterestRate = wanted.AnnualInterestRate;
            balance.MinimumPaymentPercent = wanted.MinimumPaymentPercent;
            await _balances.UpdateAsync(balance);
        }

        card.Name = name;
        card.Issuer = NormalizeText(input.Issuer);
        card.StatementDay = input.StatementDay;
        card.DueDay = input.DueDay;
        card.IsActive = input.IsActive;
        card.NeedsReview = false;
        await _cards.UpdateAsync(card);

        return (await GetByIdAsync(id))!;
    }

    /// <summary>Only a card without purchases or payments is deleted; the others are deactivated to keep their history.</summary>
    public async Task DeleteAsync(int id)
    {
        var card = await _cards.GetByIdAsync(id) ?? throw new InvalidOperationException("La tarjeta no existe.");
        if ((await GetByIdAsync(id))!.HasMovements)
            throw new InvalidOperationException("La tarjeta tiene movimientos y no se puede eliminar. Desactívala para conservar su historial.");

        foreach (var balance in await _balances.ListAsync(b => b.CreditCardId == id))
            await _balances.DeleteAsync(balance);
        await _cards.DeleteAsync(card);
    }

    /// <summary>
    /// Pays a card from an account. Between currencies both amounts are given (what left and what was credited), so the
    /// rate the bank applied is kept. It is not an expense.
    /// </summary>
    public async Task<int> PayAsync(CreditCardPaymentInput input)
    {
        var balance = await _balances.GetByIdAsync(input.CreditCardBalanceId) ?? throw new InvalidOperationException("La tarjeta no existe.");
        var card = await _cards.GetByIdAsync(balance.CreditCardId) ?? throw new InvalidOperationException("La tarjeta no existe.");
        var account = await _accounts.GetByIdAsync(input.FromAccountId) ?? throw new InvalidOperationException("La cuenta no existe.");
        if (!card.IsActive)
            throw new InvalidOperationException($"La tarjeta «{card.Name}» está desactivada.");
        if (!account.IsActive)
            throw new InvalidOperationException($"La cuenta «{account.Name}» está desactivada.");

        if (input.Date == default)
            throw new ArgumentException("La fecha es obligatoria.");
        if (input.Date > _dateProvider.Today)
            throw new ArgumentException("La fecha no puede ser futura.");
        if (input.Date < account.OpeningDate)
            throw new ArgumentException($"La cuenta «{account.Name}» empieza el {account.OpeningDate:d}: no puede tener movimientos anteriores.");
        if (input.Date < balance.OpeningDate)
            throw new ArgumentException($"La tarjeta «{card.Name}» empieza el {balance.OpeningDate:d}: no puede tener pagos anteriores.");

        if (input.AmountDebited <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        var sameCurrency = account.Currency == balance.Currency;
        if (!sameCurrency && input.AmountCredited <= 0)
            throw new ArgumentException($"Escribe cuánto se abonó en {balance.Currency}.");

        var notes = NormalizeText(input.Notes);
        if (notes?.Length > 200)
            throw new ArgumentException("Las notas no pueden superar 200 caracteres.");

        var credited = sameCurrency ? input.AmountDebited : input.AmountCredited;
        var data = await LoadAsync();
        if (credited > DebtOn(balance, data, input.Date))
            throw new InvalidOperationException("El pago no puede ser mayor que lo que debe la tarjeta.");

        var payment = new CreditCardPayment
        {
            CreditCardBalanceId = balance.Id,
            FromAccountId = account.Id,
            AmountDebited = input.AmountDebited,
            AmountCredited = credited,
            Date = input.Date,
            Notes = notes
        };
        await _payments.AddAsync(payment);
        return payment.Id;
    }

    public async Task DeletePaymentAsync(int id)
    {
        var payment = await _payments.GetByIdAsync(id) ?? throw new InvalidOperationException("El pago no existe.");
        await _payments.DeleteAsync(payment);
    }

    /// <summary>
    /// Interest, a fee or an insurance the bank charged: a real expense paid with the card, in "Costos financieros".
    /// It raises the debt and counts as spending of that category.
    /// </summary>
    public async Task<int> ChargeAsync(CardChargeInput input)
    {
        var balance = await _balances.GetByIdAsync(input.CreditCardBalanceId) ?? throw new InvalidOperationException("La tarjeta no existe.");
        var card = await _cards.GetByIdAsync(balance.CreditCardId) ?? throw new InvalidOperationException("La tarjeta no existe.");
        if (!card.IsActive)
            throw new InvalidOperationException($"La tarjeta «{card.Name}» está desactivada.");

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
            throw new ArgumentException("El nombre es obligatorio.");
        if (name.Length > 100)
            throw new ArgumentException("El nombre no puede superar 100 caracteres.");
        if (input.Amount <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        if (input.Date == default)
            throw new ArgumentException("La fecha es obligatoria.");
        if (input.Date > _dateProvider.Today)
            throw new ArgumentException("La fecha no puede ser futura.");
        if (input.Date < balance.OpeningDate)
            throw new ArgumentException($"La tarjeta «{card.Name}» empieza el {balance.OpeningDate:d}: no puede tener cargos anteriores.");

        var category = await FinancialCostsCategoryAsync();
        var expense = new Expense
        {
            Name = name,
            Amount = input.Amount,
            Currency = balance.Currency,
            AmountInBase = await _currency.ConvertToBaseAsync(input.Amount, balance.Currency, input.Date),
            ExchangeRateUsed = await _currency.GetRateAsync(balance.Currency, input.Date),
            Date = input.Date,
            CategoryId = category.Id,
            PaymentMethod = PaymentMethod.CreditCard,
            CreditCardBalanceId = balance.Id,
            Notes = NormalizeText(input.Notes)
        };
        await _expenses.AddAsync(expense);
        return expense.Id;
    }

    /// <summary>The system category of what the banks charge. It is made the first time it is needed.</summary>
    public async Task<Category> FinancialCostsCategoryAsync()
    {
        var existing = (await _categories.ListAsync(c => c.Name == FinancialCostsName)).FirstOrDefault();
        if (existing is not null)
        {
            // A category the user made with that name becomes the system one instead of failing on the repeated name.
            if (!existing.IsSystem || !existing.IsActive)
            {
                existing.IsSystem = true;
                existing.IsActive = true;
                await _categories.UpdateAsync(existing);
            }

            return existing;
        }

        var category = new Category { Name = FinancialCostsName, Color = "#C0392B", Icon = "percent", IsSystem = true };
        await _categories.AddAsync(category);
        return category;
    }

    // ---------- Calculations ----------

    /// <summary>What a balance owes on a date: the opening debt plus purchases and charges, minus refunds and payments.</summary>
    private static decimal DebtOn(CreditCardBalance balance, Data data, DateOnly date)
        => balance.OpeningBalance
           + data.Expenses.Where(e => e.CreditCardBalanceId == balance.Id && e.Date <= date).Sum(e => e.CardEffect)
           - data.Payments.Where(p => p.CreditCardBalanceId == balance.Id && p.Date <= date).Sum(p => p.AmountCredited);

    private CreditCardBalanceDto ToDto(CreditCard card, CreditCardBalance balance, Data data, DateOnly today, CurrencyConverter? converter)
    {
        var debt = DebtOn(balance, data, today);
        var last = CreditCardCycle.LastStatementOnOrBefore(today, card.StatementDay);
        var statementBalance = Math.Max(0m, DebtOn(balance, data, last));
        var paid = data.Payments.Where(p => p.CreditCardBalanceId == balance.Id && p.Date > last && p.Date <= today).Sum(p => p.AmountCredited);
        var toPay = Math.Max(0m, statementBalance - paid);
        var due = CreditCardCycle.DueDate(last, card.StatementDay, card.DueDay);
        var utilization = balance.CreditLimit > 0 ? debt / balance.CreditLimit : 0m;

        decimal? minimum = null;
        if (balance.MinimumPaymentPercent is { } percent && toPay > 0)
            minimum = Math.Min(toPay, Math.Round(statementBalance * percent / 100m, 2, MidpointRounding.AwayFromZero));

        var alerts = new List<CardAlert>();
        if (toPay > 0 && today <= due && due.DayNumber - today.DayNumber <= DaysToWarn)
            alerts.Add(CardAlert.PaymentSoon);
        if (toPay > 0 && today > due)
            alerts.Add(CardAlert.PaymentOverdue);
        if (debt > balance.CreditLimit + balance.OverLimitAllowance)
            alerts.Add(CardAlert.OverAllowance);
        else if (debt > balance.CreditLimit)
            alerts.Add(CardAlert.OverLimit);
        else if (utilization >= HighUtilization)
            alerts.Add(CardAlert.HighUtilization);

        return new CreditCardBalanceDto
        {
            Id = balance.Id,
            CreditCardId = card.Id,
            Currency = balance.Currency,
            CreditLimit = balance.CreditLimit,
            OverLimitAllowance = balance.OverLimitAllowance,
            OpeningBalance = balance.OpeningBalance,
            OpeningDate = balance.OpeningDate,
            AnnualInterestRate = balance.AnnualInterestRate,
            MinimumPaymentPercent = balance.MinimumPaymentPercent,
            Debt = debt,
            Available = balance.CreditLimit + balance.OverLimitAllowance - debt,
            Utilization = utilization,
            LastStatementDate = last,
            StatementBalance = statementBalance,
            PaidSinceStatement = paid,
            ToPay = toPay,
            DueDate = due,
            MinimumPayment = minimum,
            CycleSpending = data.Expenses.Where(e => e.CreditCardBalanceId == balance.Id && e.Date > last && e.Date <= today).Sum(e => e.CardEffect),
            NextStatementDate = CreditCardCycle.Next(last, card.StatementDay),
            Alerts = alerts,
            HasMovements = data.Expenses.Any(e => e.CreditCardBalanceId == balance.Id) || data.Payments.Any(p => p.CreditCardBalanceId == balance.Id),
            DebtInBase = TryToBase(converter, debt, balance.Currency, today)
        };
    }

    // ---------- Helpers ----------

    private async Task<Data> LoadAsync() => new()
    {
        Cards = await _cards.ListAsync(),
        Balances = await _balances.ListAsync(),
        Payments = await _payments.ListAsync(),
        Expenses = await _expenses.ListAsync(e => e.CreditCardBalanceId != null)
    };

    private async Task<List<CreditCardDto>> ToDtosAsync(Data data)
    {
        var today = _dateProvider.Today;

        CurrencyConverter? converter = null;
        try
        {
            converter = await _currency.GetConverterAsync(data.Balances.Select(b => b.Currency));
        }
        catch (InvalidOperationException)
        {
            // Without rates the debts still show in their own currency.
        }

        return data.Cards
            .OrderByDescending(c => c.IsActive)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new CreditCardDto
            {
                Id = c.Id,
                Name = c.Name,
                Issuer = c.Issuer,
                StatementDay = c.StatementDay,
                DueDay = c.DueDay,
                NeedsReview = c.NeedsReview,
                IsActive = c.IsActive,
                Balances = data.Balances.Where(b => b.CreditCardId == c.Id)
                    .OrderBy(b => b.Currency)
                    .Select(b => ToDto(c, b, data, today, converter))
                    .ToList()
            })
            .ToList();
    }

    private CreditCardBalance NewBalance(int cardId, CreditCardBalanceInput input) => new()
    {
        CreditCardId = cardId,
        Currency = input.Currency,
        CreditLimit = input.CreditLimit,
        OverLimitAllowance = input.OverLimitAllowance,
        OpeningBalance = input.OpeningBalance,
        OpeningDate = input.OpeningDate,
        AnnualInterestRate = input.AnnualInterestRate,
        MinimumPaymentPercent = input.MinimumPaymentPercent
    };

    private async Task<string> ValidateAsync(CreditCardInput input, int? currentId)
    {
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
            throw new ArgumentException("El nombre es obligatorio.");
        if (name.Length > 100)
            throw new ArgumentException("El nombre no puede superar 100 caracteres.");
        if (NormalizeText(input.Issuer)?.Length > 100)
            throw new ArgumentException("El emisor no puede superar 100 caracteres.");
        if (input.StatementDay is < 1 or > 28)
            throw new ArgumentException("El día de corte va de 1 a 28.");
        if (input.DueDay is < 1 or > 28)
            throw new ArgumentException("El día límite de pago va de 1 a 28.");

        if (input.Balances.Count == 0)
            throw new ArgumentException("Agrega al menos un saldo con su moneda y su límite.");
        if (input.Balances.Select(b => b.Currency).Distinct().Count() != input.Balances.Count)
            throw new ArgumentException("Cada moneda solo puede aparecer una vez.");

        foreach (var balance in input.Balances)
        {
            if (!Enum.IsDefined(balance.Currency))
                throw new ArgumentException("La moneda no es válida.");
            if (balance.CreditLimit <= 0)
                throw new ArgumentException($"El límite en {balance.Currency} debe ser mayor que cero.");
            if (balance.OverLimitAllowance < 0 || balance.OpeningBalance < 0)
                throw new ArgumentException("El sobregiro y la deuda inicial no pueden ser negativos.");
            if (balance.AnnualInterestRate is < 0 or > 1000)
                throw new ArgumentException("La tasa anual no es válida.");
            if (balance.MinimumPaymentPercent is < 0 or > 100)
                throw new ArgumentException("El porcentaje de pago mínimo no es válido.");
            if (currentId is null)
            {
                if (balance.OpeningDate == default)
                    throw new ArgumentException("La fecha de la deuda es obligatoria.");
                if (balance.OpeningDate > _dateProvider.Today)
                    throw new ArgumentException("La fecha de la deuda no puede ser futura.");
            }
        }

        var others = await _cards.ListAsync(c => c.Id != currentId);
        if (others.Any(c => string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidOperationException("Ya tienes una tarjeta con ese nombre.");

        return name;
    }

    private static string? NormalizeText(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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
}
