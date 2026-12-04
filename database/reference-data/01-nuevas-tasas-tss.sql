-- EJEMPLO HIPOTÉTICO. Cambia los topes, la fecha y la referencia antes de ejecutarlo.
SET XACT_ABORT ON;
BEGIN TRAN;
INSERT INTO ref.PayrollDeductionRates (Code, EmployeeRate, MonthlySalaryCap, EffectiveFrom, LegalReference)
VALUES (N'SFS', 0.0304, 250000.00, '2027-02-01', N'Resolución TSS XX-2027'),
       (N'AFP', 0.0287, 500000.00, '2027-02-01', N'Resolución TSS XX-2027');
COMMIT;
