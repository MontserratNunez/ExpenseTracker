using ExpenseTracker.Core.Application.Interfaces;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Confirms by themselves the expenses and incomes marked for it whose date arrived. The pages that show money call it
/// before loading; it runs once a day per session, and again when a template or a source is saved.
/// </summary>
public class AutoConfirmService
{
    private readonly RecurringExpenseService _expenses;
    private readonly IncomeService _incomes;
    private readonly IDateProvider _dateProvider;
    private readonly CertificateInterestService? _certificates;

    private DateOnly? _lastRun;

    public AutoConfirmService(RecurringExpenseService expenses, IncomeService incomes, IDateProvider dateProvider,
        CertificateInterestService? certificates = null)
    {
        _expenses = expenses;
        _incomes = incomes;
        _dateProvider = dateProvider;
        _certificates = certificates;
    }

    /// <summary>Returns how many occurrences were confirmed (0 when it already ran today).</summary>
    public async Task<int> RunAsync(bool force = false)
    {
        var today = _dateProvider.Today;
        if (!force && _lastRun == today)
            return 0;

        var confirmed = await _expenses.AutoConfirmDueAsync() + await _incomes.AutoConfirmDueAsync();
        if (_certificates is not null)
            confirmed += await _certificates.ProcessDueAsync();
        _lastRun = today;
        return confirmed;
    }
}
