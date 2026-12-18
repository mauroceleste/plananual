-- Vencimiento de la concesión de cada área (según Legajo de Áreas), guardado al empezar la carga. Nullable: no rompe lo existente.
-- Idempotente: se puede correr más de una vez. Aplicar ANTES de publicar la versión que lo usa.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261218144521_VencimientoConcesion') THEN
    ALTER TABLE presentaciones ADD vencimiento_concesion date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261218144521_VencimientoConcesion') THEN
    INSERT INTO __ef_migrations_history (migration_id, product_version)
    VALUES ('20261218144521_VencimientoConcesion', '10.0.15');
    END IF;
END $EF$;
COMMIT;

