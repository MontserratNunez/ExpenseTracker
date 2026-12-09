-- EJEMPLO HIPOTÉTICO. Cambia las fechas, la tasa y la referencia antes de ejecutarlo.
-- Los certificados usan estos datos; la app tarda hasta 15 minutos en verlos.
SET XACT_ABORT ON;
BEGIN TRAN;

-- Nueva retención de ISR sobre intereses (0.10 = 10 %). Solo afecta los pagos desde EffectiveFrom.
INSERT INTO ref.InterestWithholdingRates (Rate, EffectiveFrom, LegalReference)
VALUES (0.10, '2028-01-01', N'Norma XX-2027');

-- Feriados bancarios (opcional): los pagos que caen en ellos pasan al siguiente día hábil.
INSERT INTO ref.BankHolidays (Date, Name)
VALUES ('2027-01-01', N'Año Nuevo'),
       ('2027-01-21', N'Nuestra Señora de la Altagracia');

COMMIT;

SELECT * FROM ref.InterestWithholdingRates ORDER BY EffectiveFrom;
SELECT * FROM ref.BankHolidays ORDER BY Date;
