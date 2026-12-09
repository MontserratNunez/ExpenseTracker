using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Interfaces;

public interface ICertificateReferenceProvider
{
    Task<CertificateTables> LoadAsync();
}
