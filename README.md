# Expense Tracker

Aplicación para llevar el historial de ingresos, gastos y deudas, comparar el gasto contra un plan mensual, seguir metas financieras y estimar los gastos del próximo mes, del resto del año y del próximo año.

**Stack:** C# · .NET 10 · Blazor Web App (Interactive Server) · Onion Architecture · ASP.NET Core Identity · EF Core 10 · SQL Server

## Funcionalidades

| Pantalla | Qué hace |
|---|---|
| Inicio | Gráfico del mes (disponible / gastado / comprometido), próximos pagos, plan, metas y estimación del próximo mes. |
| Ingresos | Fuentes recurrentes (con cambios de monto o frecuencia a partir de un mes e historial corregible), esperadas hasta que las confirmas, e ingresos del mes que siempre entran a una cuenta. |
| Gastos | Gastos reales con su origen (efectivo o cuenta) y plantillas recurrentes que son solo una expectativa hasta confirmarlas u omitirlas (o confirmarse solas si lo eliges). |
| Cuentas y ahorros | Cuentas de banco y efectivo (para el día a día o para ahorrar) con su saldo calculado, depósitos, retiros, transferencias entre cuentas y ajuste de saldo. Mover dinero entre cuentas no es un gasto. |
| Certificados financieros | Dentro de Cuentas y ahorros: interés generado, pagos (reinvertidos o a una cuenta) con su retención, tasa variable, proyección, renovación, retiro y cancelación anticipada. |
| Tarjetas | Tarjetas de crédito con saldos por moneda, límite, fecha de corte y fecha límite de pago; las compras son gastos y pagar la tarjeta es una transferencia desde una cuenta, así que no se cuenta dos veces. |
| Deudas | Solo préstamos e hipotecas. Cada pago sale de una cuenta y se divide en interés, cargos y capital (editable según el banco); abonos a capital que muestran cuánto acortan y ahorran; costo total de la deuda y tabla de amortización. |
| Plan | Planes con vigencia por meses: asignación por categoría (monto fijo o % del ingreso), estimado a fin de mes y línea de tiempo. El ahorro es una reserva del plan (lo mínimo a no gastar), no un gasto: se avisa al acercarse a ella. Un mes sin plan vigente se muestra "Sin plan". |
| Metas | Progreso, aporte mensual necesario y proyección. |
| Estimaciones | Próximo mes, resto del año y próximo año. |
| Configuración | Moneda base, tasas de cambio con historial (cada una rige desde su fecha) y categorías. |

## Cómo registrar

| Caso | Qué hacer |
|---|---|
| Saqué dinero del cajero | **Cuentas y ahorros** → la cuenta del banco → *Retirar* hacia efectivo. No es un gasto. |
| Pagué la tarjeta | **Tarjetas** → la tarjeta → *Pagar*, eligiendo la cuenta de donde salió. No es un gasto: la compra ya contó. |
| Compré con tarjeta | **Gastos** → *Nuevo gasto*, pagado con esa tarjeta. |
| El banco cobró intereses o un cargo | **Tarjetas** → la tarjeta → registrar el cargo (categoría "Costos financieros"). |
| Me pagaron el sueldo | **Ingresos** → confirma el ingreso esperado e indica la cuenta. |
| Guardé dinero en ahorros | **Cuentas y ahorros** → *Transferir* (o *Depositar* desde la cuenta de ahorro). No es un gasto. |
| Pagué la cuota del préstamo | **Deudas** → el préstamo → registrar el pago desde una cuenta. |
| El saldo no coincide con el banco | *Conciliar* en la cuenta, revisa los movimientos y, si hace falta, crea el ajuste. |

## Requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- SQL Server. En desarrollo basta **LocalDB** (viene con Visual Studio) o un SQL Server local.
- Opcional: [Docker](https://www.docker.com/) para correr todo en contenedores.

## Cómo correr (desarrollo)

```bash
dotnet restore
dotnet build
dotnet run --project src/Presentation/ExpenseTracker.Web
```

La app usa LocalDB por defecto (`appsettings.Development.json`, clave `ConnectionStrings:ExpenseTracker`). Para usar otro servidor, cambia esa cadena o guárdala en *user-secrets*, que no entran al repositorio:

```bash
dotnet user-secrets set "ConnectionStrings:ExpenseTracker" "Server=...;Database=ExpenseTracker;..." --project src/Presentation/ExpenseTracker.Web
```

En desarrollo las migraciones se aplican solas al iniciar. Regístrate en `/Account/Register`: se crean tu configuración (moneda base DOP) y las categorías por defecto.

## Pruebas

```bash
dotnet test
```

Cubren el dominio (recurrencias, saldo de deuda), los servicios de Application con repositorios falsos en memoria y una fecha fija (ingresos, gastos, deudas, plan, metas, estimaciones, inicio), el aislamiento entre usuarios, el número de consultas por mes del libro de movimientos y los componentes y formularios de la interfaz (con bUnit).

### Pruebas con navegador (E2E)

`tests/ExpenseTracker.E2E` usa Playwright para .NET: arranca la app real en un puerto libre contra su propia base de datos (`ExpenseTrackerE2E`, que se borra al terminar) y abre el Chrome (o Edge) instalado, sin descargar navegadores. Prueba flujos reales (abrir formularios, validar, guardar, editar, eliminar) y guarda capturas en `tests/ExpenseTracker.E2E/artifacts/` (ignorada por git).

Solo corren con `E2E=1`; sin esa variable se omiten, así que `dotnet test` y el CI no las ejecutan (necesitan Chrome y SQL Server LocalDB).

```bash
dotnet build
E2E=1 dotnet test tests/ExpenseTracker.E2E                 # en PowerShell: $env:E2E=1; dotnet test tests/ExpenseTracker.E2E
E2E=1 E2E_HEADED=1 dotnet test tests/ExpenseTracker.E2E    # para ver el navegador
```

## Migraciones

Hay dos contextos, cada uno con su historial de migraciones. Se generan con el proyecto Web como proyecto de inicio:

```bash
# Datos de la aplicación (esquema dbo)
dotnet ef migrations add NombreMigracion -p src/Infrastructure/ExpenseTracker.Infrastructure.Persistence -s src/Presentation/ExpenseTracker.Web -c AppDbContext -o Migrations

# Identity (esquema identity)
dotnet ef migrations add NombreMigracion -p src/Infrastructure/ExpenseTracker.Infrastructure.Identity -s src/Presentation/ExpenseTracker.Web -c IdentityContext -o Migrations
```

`dotnet ef` está en `dotnet-tools.json`: ejecuta `dotnet tool restore` una vez.

Fuera de desarrollo las migraciones se aplican al iniciar solo si `ApplyMigrationsOnStartup` es `true`.

## Actualizar desde una versión anterior

**Antes de actualizar, respalda la base de datos.** La migración convierte los datos al modelo nuevo y borra las tablas y filas antiguas.

```sql
-- LocalDB o SQL Server (SSMS o sqlcmd). La ruta es del servidor.
BACKUP DATABASE ExpenseTracker TO DISK = 'C:\respaldos\ExpenseTracker.bak' WITH INIT;
```

```bash
# Con Docker (usa la contraseña de .env)
docker compose exec db sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -Q "BACKUP DATABASE ExpenseTracker TO DISK = N'\''/var/opt/mssql/ExpenseTracker.bak'\'' WITH INIT"'
```

Después de migrar:

- Los gastos de la categoría "Ahorro" pasan a ser transferencias de "Cuenta principal (migrada)" a "Ahorros (migrado)", y dejan de contar como gasto.
- Las cuentas migradas empiezan en cero: la app pide **ajustar su saldo real**.
- Las deudas de tarjeta pasan a **Tarjetas**, con corte y pago el día 1 y la marca "Revisar" (edítalas para corregir los días). Sus pagos pasan a ser pagos de tarjeta y dejan de contar como gasto.
- Una base que ya había aplicado la migración de la fase 20 conserva esas deudas como préstamos: no se pueden distinguir.

## Deducciones de ley (SFS, AFP e ISR)

En **Ingresos**, cada fuente indica si su monto es un sueldo bruto con descuentos; la app usa el **neto** en todas partes. Las tasas, topes y escalas viven en el esquema `ref` con fecha de vigencia y la app solo los lee: cómo actualizarlos está en [database/reference-data](database/reference-data/README.md).

En producción la app debe conectarse con un login propio (no `sa`) con los permisos de [database/permissions.sql](database/permissions.sql), y las migraciones aplicarse con otro login (`ApplyMigrationsOnStartup=false` en la app). El `docker-compose.yml` de desarrollo sigue usando `sa`.

Son estimaciones para planificar; el certificado del empleador es el oficial.

## Docker

```bash
cp .env.example .env        # y edita DB_PASSWORD
docker compose up --build
```

- La app queda en <http://localhost:8080> y la salud en <http://localhost:8080/health> (responde `Healthy` cuando la base de datos está disponible).
- `docker-compose.yml` levanta la app y SQL Server 2022, aplica las migraciones al iniciar y guarda los datos y las llaves de las cookies en volúmenes.
- `.env` está en `.gitignore`; nunca subas la contraseña.

## CI/CD (GitHub Actions)

- **CI** (`.github/workflows/ci.yml`): en cada `push` y `pull_request` a `main` restaura, compila y ejecuta las pruebas.
- **CD** (`.github/workflows/cd.yml`): cuando el CI pasa en `main`, o al crear un tag `v*`, construye la imagen y la publica en `ghcr.io/<usuario>/<repo>` con las etiquetas `latest` (solo desde `main`), el SHA del commit y la versión del tag.
- **Despliegue opcional:** define la variable de repositorio `DEPLOY_ENABLED=true` y los secretos `DEPLOY_HOST`, `DEPLOY_USER` y `DEPLOY_SSH_KEY` para que `cd.yml` ejecute `docker compose pull && docker compose up -d` por SSH.
- **Proteger `main`:** en *Settings → Branches → Add branch protection rule* para `main`, activa *Require status checks to pass before merging* y elige el check `build-test`. Así un PR con una prueba fallida no se puede fusionar.

## Estructura

```
ExpenseTracker.slnx
├── src/
│   ├── Core/
│   │   ├── ExpenseTracker.Core.Domain          Entidades, enums y recurrencias (sin dependencias)
│   │   └── ExpenseTracker.Core.Application     Servicios, DTOs e interfaces
│   ├── Infrastructure/
│   │   ├── ExpenseTracker.Infrastructure.Persistence   AppDbContext, repositorios, migraciones
│   │   └── ExpenseTracker.Infrastructure.Identity      Usuarios y autenticación
│   └── Presentation/
│       └── ExpenseTracker.Web                  Blazor, componentes y Program.cs
├── tests/ExpenseTracker.Tests                  xUnit
├── Dockerfile
└── docker-compose.yml
```

Las dependencias apuntan siempre hacia el centro: Web → Application/Persistence/Identity → Domain.

## Seguridad

- Cada dato lleva el `UserId` de su dueño y un filtro global de EF lo aplica a todas las consultas: pedir por URL el `id` de otro usuario no devuelve nada.
- La protección antiforgery de Blazor está activa.
- Las cadenas de conexión de producción van en variables de entorno (`ConnectionStrings__ExpenseTracker`), nunca en el repositorio.
