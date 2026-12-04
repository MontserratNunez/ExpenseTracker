namespace ExpenseTracker.Infrastructure.Persistence.Seed;

/// <summary>
/// Converts what the earlier migrations could not: savings expenses, credit card debts and debt payments without an
/// account. It is idempotent: each step only takes what is still pending, so running it again changes nothing.
/// </summary>
public static class LegacyDataScript
{
    public const string Sql = @"
SET XACT_ABORT ON;

IF OBJECT_ID('LegacyCardDebts') IS NULL
    CREATE TABLE LegacyCardDebts (DebtId int NOT NULL PRIMARY KEY);
IF OBJECT_ID('LegacySavingsCategories') IS NULL
    CREATE TABLE LegacySavingsCategories (CategoryId int NOT NULL PRIMARY KEY, UserId nvarchar(450) NOT NULL);

-- 1. 'Cuenta principal (migrada)' for whoever has pending data and does not have it yet.
INSERT INTO Accounts (Name, AccountType, Purpose, Currency, OpeningBalance, OpeningDate, IsActive, NeedsBalanceReview, CreatedAtUtc, UserId)
SELECT N'Cuenta principal (migrada)', 'Bank', 'Operating', s.BaseCurrency, 0, CAST(SYSDATETIME() AS date), 1, 1, SYSUTCDATETIME(), s.UserId
FROM UserSettings s
WHERE (EXISTS (SELECT 1 FROM Expenses e JOIN LegacySavingsCategories l ON l.CategoryId = e.CategoryId WHERE l.UserId = s.UserId)
       OR EXISTS (SELECT 1 FROM DebtPayments p WHERE p.UserId = s.UserId AND p.FromAccountId IS NULL))
  AND NOT EXISTS (SELECT 1 FROM Accounts a WHERE a.UserId = s.UserId AND a.Name = N'Cuenta principal (migrada)');

-- It has to be open since the oldest movement it receives.
UPDATE a SET a.OpeningDate = x.d
FROM Accounts a
JOIN (SELECT UserId, MIN(d) AS d
      FROM (SELECT e.UserId, e.[Date] AS d FROM Expenses e JOIN LegacySavingsCategories l ON l.CategoryId = e.CategoryId
            UNION ALL SELECT p.UserId, p.[Date] FROM DebtPayments p WHERE p.FromAccountId IS NULL) m
      GROUP BY UserId) x ON x.UserId = a.UserId
WHERE a.Name = N'Cuenta principal (migrada)' AND x.d < a.OpeningDate;

-- 2. Debt payments from before accounts existed left the main account.
UPDATE p SET p.FromAccountId = a.Id
FROM DebtPayments p
JOIN Accounts a ON a.UserId = p.UserId AND a.Name = N'Cuenta principal (migrada)'
WHERE p.FromAccountId IS NULL;

-- 3. Savings expenses become transfers to 'Ahorros (migrado)', and the category goes away.
INSERT INTO Accounts (Name, AccountType, Purpose, Currency, OpeningBalance, OpeningDate, IsActive, NeedsBalanceReview, CreatedAtUtc, UserId)
SELECT N'Ahorros (migrado)', 'Bank', 'Savings', s.BaseCurrency, 0,
       (SELECT MIN(e.[Date]) FROM Expenses e JOIN LegacySavingsCategories l ON l.CategoryId = e.CategoryId WHERE l.UserId = s.UserId),
       1, 1, SYSUTCDATETIME(), s.UserId
FROM UserSettings s
WHERE EXISTS (SELECT 1 FROM Expenses e JOIN LegacySavingsCategories l ON l.CategoryId = e.CategoryId WHERE l.UserId = s.UserId)
  AND NOT EXISTS (SELECT 1 FROM Accounts a WHERE a.UserId = s.UserId AND a.Name = N'Ahorros (migrado)');

-- A refund of savings goes the other way.
INSERT INTO Transfers (FromAccountId, ToAccountId, AmountFrom, AmountTo, [Date], Description, IsReconciled, IsReconciledTo, CreatedAtUtc, UserId)
SELECT CASE WHEN e.IsRefund = 1 THEN s.Id ELSE m.Id END, CASE WHEN e.IsRefund = 1 THEN m.Id ELSE s.Id END,
       ABS(e.AmountInBase), ABS(e.AmountInBase), e.[Date], e.Name, 0, 0, e.CreatedAtUtc, e.UserId
FROM Expenses e
JOIN LegacySavingsCategories l ON l.CategoryId = e.CategoryId
JOIN Accounts m ON m.UserId = e.UserId AND m.Name = N'Cuenta principal (migrada)'
JOIN Accounts s ON s.UserId = e.UserId AND s.Name = N'Ahorros (migrado)'
WHERE e.AmountInBase <> 0;

DELETE e FROM Expenses e JOIN LegacySavingsCategories l ON l.CategoryId = e.CategoryId;
DELETE r FROM RecurringExpenses r JOIN LegacySavingsCategories l ON l.CategoryId = r.CategoryId;
DELETE b FROM BudgetAllocations b JOIN LegacySavingsCategories l ON l.CategoryId = b.CategoryId;

-- Goals from before accounts existed measured those expenses: now they follow the savings account.
INSERT INTO GoalAccounts (GoalId, AccountId, UserId, CreatedAtUtc)
SELECT g.Id, s.Id, g.UserId, SYSUTCDATETIME()
FROM Goals g
JOIN Accounts s ON s.UserId = g.UserId AND s.Name = N'Ahorros (migrado)'
WHERE EXISTS (SELECT 1 FROM LegacySavingsCategories l WHERE l.UserId = g.UserId)
  AND NOT EXISTS (SELECT 1 FROM GoalAccounts x WHERE x.GoalId = g.Id)
  AND g.CreatedAtUtc <= (SELECT MIN(a.CreatedAtUtc) FROM Accounts a WHERE a.UserId = g.UserId);

UPDATE Goals SET TrackingMode = 'AccountBalance'
WHERE Id IN (SELECT x.GoalId FROM GoalAccounts x JOIN Accounts a ON a.Id = x.AccountId WHERE a.Name = N'Ahorros (migrado)')
  AND EXISTS (SELECT 1 FROM LegacySavingsCategories l WHERE l.UserId = Goals.UserId);

DELETE c FROM Categories c JOIN LegacySavingsCategories l ON l.CategoryId = c.Id;
DELETE FROM LegacySavingsCategories;

-- 4. Credit card debts become cards, and their payments become card payments.
DECLARE @debt int, @card int, @balance int, @name nvarchar(100), @user nvarchar(450);
WHILE EXISTS (SELECT 1 FROM LegacyCardDebts)
BEGIN
    SELECT TOP 1 @debt = DebtId FROM LegacyCardDebts ORDER BY DebtId;
    SELECT @name = NULL, @user = NULL;
    SELECT @name = Name, @user = UserId FROM Debts WHERE Id = @debt;

    IF @user IS NOT NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM CreditCards WHERE UserId = @user AND Name = @name)
            SET @name = LEFT(@name, 80) + N' (migrada ' + CAST(@debt AS nvarchar(10)) + N')';

        INSERT INTO CreditCards (Name, Issuer, StatementDay, DueDay, IsActive, NeedsReview, CreatedAtUtc, UserId)
        SELECT @name, NULL, 1, 1, CASE WHEN d.IsClosed = 1 THEN 0 ELSE 1 END, 1, d.CreatedAtUtc, d.UserId
        FROM Debts d WHERE d.Id = @debt;
        SET @card = SCOPE_IDENTITY();

        -- Opening debt minus the payments below = what was still owed.
        INSERT INTO CreditCardBalances (CreditCardId, Currency, CreditLimit, OverLimitAllowance, OpeningBalance, OpeningDate, AnnualInterestRate, MinimumPaymentPercent, CreatedAtUtc, UserId)
        SELECT @card, d.Currency, d.OriginalAmount, 0, d.OriginalAmount - d.InitialPaidAmount,
               ISNULL((SELECT MIN(p.[Date]) FROM DebtPayments p WHERE p.DebtId = d.Id AND p.[Date] < d.StartDate), d.StartDate),
               NULLIF(d.AnnualInterestRate, 0), NULL, d.CreatedAtUtc, d.UserId
        FROM Debts d WHERE d.Id = @debt;
        SET @balance = SCOPE_IDENTITY();

        INSERT INTO CreditCardPayments (CreditCardBalanceId, FromAccountId, AmountDebited, AmountCredited, [Date], Notes, IsReconciled, CreatedAtUtc, UserId)
        SELECT @balance, p.FromAccountId, p.Amount, p.PrincipalPortion, p.[Date], p.Notes, p.IsReconciled, p.CreatedAtUtc, p.UserId
        FROM DebtPayments p WHERE p.DebtId = @debt;

        DELETE FROM DebtPayments WHERE DebtId = @debt;
        DELETE FROM Debts WHERE Id = @debt;
    END

    DELETE FROM LegacyCardDebts WHERE DebtId = @debt;
END
";
}
