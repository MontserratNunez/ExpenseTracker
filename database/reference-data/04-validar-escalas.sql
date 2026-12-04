-- Debe devolver 0 filas: cada tramo termina donde empieza el siguiente y solo el último no tiene límite.
SELECT a.EffectiveFrom, a.[Order], a.ToAmount, b.FromAmount
FROM ref.IncomeTaxBrackets a
JOIN ref.IncomeTaxBrackets b ON b.EffectiveFrom = a.EffectiveFrom AND b.[Order] = a.[Order] + 1
WHERE a.ToAmount IS NULL OR a.ToAmount <> b.FromAmount;
