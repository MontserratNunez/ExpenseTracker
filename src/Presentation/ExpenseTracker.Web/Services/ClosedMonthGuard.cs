using ExpenseTracker.Core.Application.Services;

namespace ExpenseTracker.Web.Services;

/// <summary>
/// Asks before changing something that falls in a closed month. Pages call <see cref="ConfirmAsync"/> with the
/// dates they are about to touch; <c>ClosedMonthDialog</c> shows the question.
/// </summary>
public class ClosedMonthGuard
{
    private readonly MonthCloseService _closes;
    private TaskCompletionSource<bool>? _answer;

    public ClosedMonthGuard(MonthCloseService closes) => _closes = closes;

    /// <summary>The question on screen, or null.</summary>
    public string? Question { get; private set; }

    public event Action? Changed;

    /// <summary>True when the change can go on: no closed month is touched, or the user accepted.</summary>
    public async Task<bool> ConfirmAsync(params DateOnly[] dates)
    {
        var closed = await _closes.GetClosedAsync(dates);
        if (closed.Count == 0)
            return true;

        var names = string.Join(" y ", closed.Select(m => $"{UiLabels.MonthName(m.Month)} {m.Year}"));
        Answer(false);   // a question still open is dropped
        _answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Question = closed.Count == 1
            ? $"{names} está cerrado. Este cambio modificará sus reportes."
            : $"{names} están cerrados. Este cambio modificará sus reportes.";
        var pending = _answer.Task;
        Changed?.Invoke();

        if (!await pending)
            return false;

        await _closes.ReopenAsync(closed);
        return true;
    }

    public void Answer(bool accepted)
    {
        var answer = _answer;
        _answer = null;
        Question = null;
        Changed?.Invoke();
        answer?.TrySetResult(accepted);
    }
}
