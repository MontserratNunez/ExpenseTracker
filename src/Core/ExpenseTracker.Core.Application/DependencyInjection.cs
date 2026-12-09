using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseTracker.Core.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Application services are registered here as each module is added (all Scoped).
        services.AddScoped<CategoryService>();
        services.AddScoped<CurrencyService>();
        services.AddScoped<IncomeService>();
        services.AddScoped<IIncomeResolver>(p => p.GetRequiredService<IncomeService>());
        services.AddScoped<IExchangeRateProvider>(p => p.GetRequiredService<CurrencyService>());
        services.AddScoped<DebtService>();
        services.AddScoped<MonthlyLedgerService>();
        services.AddScoped<ExpenseService>();
        services.AddScoped<RecurringExpenseService>();
        services.AddScoped<CertificateInterestService>();
        services.AddScoped<CertificateService>();
        services.AddScoped<AutoConfirmService>();
        services.AddScoped<AccountBalanceService>();
        services.AddScoped<AccountService>();
        services.AddScoped<AccountMovementService>();
        services.AddScoped<CreditCardService>();
        services.AddScoped<BudgetPlanService>();
        services.AddScoped<BudgetService>();
        services.AddScoped<SavingsImpactService>();
        services.AddScoped<GoalService>();
        services.AddScoped<CardProjectionService>();
        services.AddScoped<ForecastService>();
        services.AddScoped<CashFlowService>();
        services.AddScoped<MoneyTodayService>();
        services.AddScoped<PendingConfirmationService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<NetWorthService>();
        services.AddScoped<ReportService>();
        services.AddScoped<MonthCloseService>();
        services.AddScoped<ReconciliationService>();

        return services;
    }
}
