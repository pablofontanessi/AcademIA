CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE EXTENSION IF NOT EXISTS unaccent;
    CREATE EXTENSION IF NOT EXISTS vector;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    DROP TEXT SEARCH CONFIGURATION IF EXISTS es_unaccent;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE TEXT SEARCH CONFIGURATION es_unaccent (COPY = pg_catalog.spanish);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    ALTER TEXT SEARCH CONFIGURATION es_unaccent ALTER MAPPING FOR hword, hword_part, word WITH unaccent, spanish_stem;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE TABLE corridas (
        corrida_id bigint GENERATED ALWAYS AS IDENTITY,
        inicio timestamp with time zone NOT NULL,
        fin timestamp with time zone,
        modo character varying(20) NOT NULL,
        estado character varying(20) NOT NULL,
        candidatos integer NOT NULL,
        nuevos integer NOT NULL,
        modificados integer NOT NULL,
        reactivados integer NOT NULL,
        sin_cambios integer NOT NULL,
        duplicados integer NOT NULL,
        bajas integer NOT NULL,
        en_uso integer NOT NULL,
        ignorados integer NOT NULL,
        errores integer NOT NULL,
        mensaje text,
        CONSTRAINT "PK_corridas" PRIMARY KEY (corrida_id),
        CONSTRAINT ck_corridas_estado CHECK (estado IN ('ok', 'con_errores', 'fallida')),
        CONSTRAINT ck_corridas_modo CHECK (modo IN ('manual', 'vigilancia'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE TABLE proyectos (
        id_inv integer NOT NULL,
        titulo text NOT NULL,
        tipo_proyecto character varying(50),
        codigos_carrera integer[] NOT NULL,
        carreras text[] NOT NULL,
        director text,
        integrantes text[] NOT NULL,
        palabras_clave text[] NOT NULL,
        fecha_inicio date,
        fecha_fin date,
        convocatoria integer,
        resumen text,
        enlace_web text,
        vigente boolean NOT NULL,
        fecha_sincronizacion timestamp with time zone NOT NULL,
        CONSTRAINT "PK_proyectos" PRIMARY KEY (id_inv)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE TABLE corrida_detalle (
        id bigint GENERATED ALWAYS AS IDENTITY,
        corrida_id bigint NOT NULL,
        id_act integer NOT NULL,
        documento_id uuid,
        nombre_archivo text,
        resultado character varying(20) NOT NULL,
        motivo text,
        fecha timestamp with time zone NOT NULL,
        CONSTRAINT "PK_corrida_detalle" PRIMARY KEY (id),
        CONSTRAINT ck_corrida_detalle_resultado CHECK (resultado IN ('nuevo', 'modificado', 'reactivado', 'sin_cambios', 'duplicado', 'baja', 'en_uso', 'ignorado', 'error')),
        CONSTRAINT "FK_corrida_detalle_corridas_corrida_id" FOREIGN KEY (corrida_id) REFERENCES corridas (corrida_id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE TABLE documentos (
        documento_id uuid NOT NULL,
        id_act integer NOT NULL,
        id_inv integer NOT NULL,
        tipo_actividad character varying(30) NOT NULL,
        fecha_actividad date,
        ruta_pdf_sitio text NOT NULL,
        nombre_archivo text NOT NULL,
        ruta_publica text,
        ruta_copia text,
        tamano_bytes bigint NOT NULL,
        fecha_modificacion_origen timestamp with time zone,
        hash_sha256 character varying(64) NOT NULL,
        version integer NOT NULL,
        estado character varying(20) NOT NULL,
        motivo text,
        duplicado_de uuid,
        idioma character varying(5),
        total_paginas integer,
        total_chunks integer,
        modelo_embedding character varying(100),
        fecha_indexacion timestamp with time zone,
        fecha_alta timestamp with time zone NOT NULL,
        fecha_actualizacion timestamp with time zone NOT NULL,
        CONSTRAINT "PK_documentos" PRIMARY KEY (documento_id),
        CONSTRAINT ck_documentos_estado CHECK (estado IN ('pendiente', 'indexado', 'error', 'duplicado', 'baja')),
        CONSTRAINT ck_documentos_version CHECK (version >= 1),
        CONSTRAINT "FK_documentos_documentos_duplicado_de" FOREIGN KEY (duplicado_de) REFERENCES documentos (documento_id) ON DELETE SET NULL,
        CONSTRAINT "FK_documentos_proyectos_id_inv" FOREIGN KEY (id_inv) REFERENCES proyectos (id_inv) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE TABLE chunks (
        chunk_id bigint GENERATED ALWAYS AS IDENTITY,
        documento_id uuid NOT NULL,
        indice integer NOT NULL,
        pagina_inicio integer NOT NULL,
        pagina_fin integer NOT NULL,
        seccion character varying(300),
        texto text NOT NULL,
        tokens integer NOT NULL,
        embedding vector(1024),
        tsv tsvector GENERATED ALWAYS AS (to_tsvector('es_unaccent', texto)) STORED,
        CONSTRAINT "PK_chunks" PRIMARY KEY (chunk_id),
        CONSTRAINT ck_chunks_paginas CHECK (pagina_inicio >= 1 AND pagina_fin >= pagina_inicio),
        CONSTRAINT "FK_chunks_documentos_documento_id" FOREIGN KEY (documento_id) REFERENCES documentos (documento_id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE TABLE paginas (
        documento_id uuid NOT NULL,
        numero_pagina integer NOT NULL,
        texto text NOT NULL,
        CONSTRAINT "PK_paginas" PRIMARY KEY (documento_id, numero_pagina),
        CONSTRAINT "FK_paginas_documentos_documento_id" FOREIGN KEY (documento_id) REFERENCES documentos (documento_id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE UNIQUE INDEX "IX_chunks_documento_id_indice" ON chunks (documento_id, indice);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_chunks_embedding" ON chunks USING hnsw (embedding vector_cosine_ops) WITH (ef_construction=64, m=16);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_chunks_tsv" ON chunks USING gin (tsv);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_corrida_detalle_corrida_id" ON corrida_detalle (corrida_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_corrida_detalle_id_act" ON corrida_detalle (id_act);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_corridas_inicio" ON corridas (inicio);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_documentos_duplicado_de" ON documentos (duplicado_de);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_documentos_estado" ON documentos (estado);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_documentos_hash_sha256" ON documentos (hash_sha256);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE UNIQUE INDEX "IX_documentos_id_act" ON documentos (id_act);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_documentos_id_inv" ON documentos (id_inv);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_proyectos_codigos_carrera" ON proyectos USING gin (codigos_carrera);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_proyectos_convocatoria" ON proyectos (convocatoria);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_proyectos_palabras_clave" ON proyectos USING gin (palabras_clave);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    CREATE INDEX "IX_proyectos_tipo_proyecto" ON proyectos (tipo_proyecto);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210214109_Inicial') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261210214109_Inicial', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks DROP CONSTRAINT ck_chunks_paginas;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ALTER COLUMN pagina_inicio DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ALTER COLUMN pagina_fin DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ALTER COLUMN documento_id DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ADD contexto text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks DROP COLUMN tsv;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ADD tsv tsvector GENERATED ALWAYS AS (to_tsvector('es_unaccent', contexto || ' ' || texto)) STORED;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    CREATE INDEX "IX_chunks_tsv" ON chunks USING gin (tsv);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ADD id_inv integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ADD tipo character varying(20) NOT NULL DEFAULT 'fragmento';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    CREATE INDEX "IX_chunks_id_inv" ON chunks (id_inv);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    CREATE UNIQUE INDEX ux_chunks_ficha_por_proyecto ON chunks (id_inv) WHERE tipo = 'ficha';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ADD CONSTRAINT ck_chunks_paginas CHECK ((tipo = 'fragmento' AND documento_id IS NOT NULL AND pagina_inicio >= 1 AND pagina_fin >= pagina_inicio) OR (tipo = 'ficha' AND documento_id IS NULL AND pagina_inicio IS NULL AND pagina_fin IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ADD CONSTRAINT ck_chunks_tipo CHECK (tipo IN ('fragmento', 'ficha'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    ALTER TABLE chunks ADD CONSTRAINT "FK_chunks_proyectos_id_inv" FOREIGN KEY (id_inv) REFERENCES proyectos (id_inv) ON DELETE CASCADE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261213213856_Paso3FichasYContexto') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261213213856_Paso3FichasYContexto', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261214000257_Paso5Indexacion') THEN
    ALTER TABLE corrida_detalle DROP CONSTRAINT ck_corrida_detalle_resultado;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261214000257_Paso5Indexacion') THEN
    ALTER TABLE documentos ADD error_indexacion boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261214000257_Paso5Indexacion') THEN
    ALTER TABLE corridas ADD fichas integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261214000257_Paso5Indexacion') THEN
    ALTER TABLE corridas ADD indexados integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261214000257_Paso5Indexacion') THEN
    ALTER TABLE corrida_detalle ADD CONSTRAINT ck_corrida_detalle_resultado CHECK (resultado IN ('nuevo', 'modificado', 'reactivado', 'sin_cambios', 'duplicado', 'baja', 'en_uso', 'ignorado', 'error', 'indexado'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261214000257_Paso5Indexacion') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261214000257_Paso5Indexacion', '10.0.16');
    END IF;
END $EF$;
COMMIT;

