-- Producción. Ejecutar en la base de la app, después de aplicar las migraciones.
-- Los logins se crean aparte, con sus contraseñas fuera del repositorio.
--   expensetracker_app       : la app (lee y escribe sus datos; solo lee el esquema ref)
--   expensetracker_migrator  : aplica las migraciones (db_owner)
CREATE USER expensetracker_app FOR LOGIN expensetracker_app;
CREATE USER expensetracker_migrator FOR LOGIN expensetracker_migrator;

GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO expensetracker_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[identity] TO expensetracker_app;
GRANT SELECT ON SCHEMA::ref TO expensetracker_app;
DENY INSERT, UPDATE, DELETE ON SCHEMA::ref TO expensetracker_app;

ALTER ROLE db_owner ADD MEMBER expensetracker_migrator;
