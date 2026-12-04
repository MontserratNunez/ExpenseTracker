-- EJEMPLO. La escala 2027 ya viene sembrada: para otro año cambia la fecha, los montos y la referencia.
SET XACT_ABORT ON;
BEGIN TRAN;
INSERT INTO ref.IncomeTaxBrackets (EffectiveFrom, [Order], FromAmount, ToAmount, Rate, FixedAmount, LegalReference) VALUES
('2028-01-01', 1,       0.00,   480000.00, 0.00,       0.00, N'Resolución DGII XX-2028'),
('2028-01-01', 2,  480000.00,   685000.00, 0.15,       0.00, N'Resolución DGII XX-2028'),
('2028-01-01', 3,  685000.00,   910000.00, 0.20,   30750.00, N'Resolución DGII XX-2028'),
('2028-01-01', 4,  910000.00,  4800000.00, 0.25,   75750.00, N'Resolución DGII XX-2028'),
('2028-01-01', 5, 4800000.00,        NULL, 0.27, 1048250.00, N'Resolución DGII XX-2028');
COMMIT;
