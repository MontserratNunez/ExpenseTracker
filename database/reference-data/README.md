# Datos de referencia de nómina (esquema `ref`)

Porcentajes y topes de SFS y AFP, y la escala del ISR. La app solo los lee. Los carga un administrador de base de datos con los scripts de esta carpeta, **no** con migraciones.

Antes de cargar, confirma los valores en las publicaciones oficiales de la TSS (`tss.gob.do`) y la DGII (`dgii.gov.do`). La escala 2027 sembrada sale de la Ley 30-26 y sus cuotas fijas se calcularon de los tramos: verifícala contra la resolución de la DGII antes del 1 de enero de 2027.

## Reglas

| # | Regla |
|---|---|
| A1 | Nunca actualizar ni borrar un registro que ya tuvo efecto: para cambiar una tasa se inserta otro con su `EffectiveFrom`. |
| A2 | `EffectiveFrom` es el día 1 del mes en que entra en vigor. |
| A3 | Usar fechas actuales o futuras. Una fecha pasada cambia el neto de meses sin ingreso confirmado; si es una corrección, documéntala en `LegalReference`. |
| A4 | Una escala de ISR se inserta completa (todos los tramos con el mismo `EffectiveFrom`) en una transacción. |
| A5 | La app toma los valores nuevos en un máximo de 15 minutos; reiniciarla los aplica al instante. |

## Scripts

| Archivo | Para qué |
|---|---|
| `01-nuevas-tasas-tss.sql` | Ejemplo: nuevos topes de SFS y AFP. |
| `02-nueva-escala-isr.sql` | Ejemplo: escala de un año nuevo (cambia fecha y montos). |
| `03-consultar-vigentes.sql` | Qué rige en una fecha. |
| `04-validar-escalas.sql` | Los tramos deben ser continuos; debe devolver 0 filas. |
| `../permissions.sql` | Permisos del login de la app en producción. |
