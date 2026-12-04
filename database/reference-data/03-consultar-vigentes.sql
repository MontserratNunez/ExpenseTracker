DECLARE @d date = '2027-01-01';

SELECT * FROM ref.PayrollDeductionRates r
WHERE EffectiveFrom = (SELECT MAX(EffectiveFrom) FROM ref.PayrollDeductionRates
                       WHERE Code = r.Code AND EffectiveFrom <= @d);

SELECT * FROM ref.IncomeTaxBrackets
WHERE EffectiveFrom = (SELECT MAX(EffectiveFrom) FROM ref.IncomeTaxBrackets WHERE EffectiveFrom <= @d)
ORDER BY [Order];
