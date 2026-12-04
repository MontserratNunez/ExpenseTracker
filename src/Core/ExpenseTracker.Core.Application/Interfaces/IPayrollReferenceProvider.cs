using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Interfaces;

/// <summary>Reads the payroll reference data. There is deliberately no way to write it.</summary>
public interface IPayrollReferenceProvider
{
    Task<PayrollTables> LoadAsync();
}
