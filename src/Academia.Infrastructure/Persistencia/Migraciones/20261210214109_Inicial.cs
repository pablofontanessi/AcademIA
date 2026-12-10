using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;
using Pgvector;

#nullable disable

namespace Academia.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:unaccent", ",,")
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            // Busqueda lexica en espanol sin acentos ("investigacion" encuentra "investigación").
            // Agregado a mano: EF no genera configuraciones de busqueda de texto. Debe existir antes de chunks.tsv.
            migrationBuilder.Sql("DROP TEXT SEARCH CONFIGURATION IF EXISTS es_unaccent;");
            migrationBuilder.Sql("CREATE TEXT SEARCH CONFIGURATION es_unaccent (COPY = pg_catalog.spanish);");
            migrationBuilder.Sql("ALTER TEXT SEARCH CONFIGURATION es_unaccent ALTER MAPPING FOR hword, hword_part, word WITH unaccent, spanish_stem;");

            migrationBuilder.CreateTable(
                name: "corridas",
                columns: table => new
                {
                    corrida_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    inicio = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fin = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    modo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    candidatos = table.Column<int>(type: "integer", nullable: false),
                    nuevos = table.Column<int>(type: "integer", nullable: false),
                    modificados = table.Column<int>(type: "integer", nullable: false),
                    reactivados = table.Column<int>(type: "integer", nullable: false),
                    sin_cambios = table.Column<int>(type: "integer", nullable: false),
                    duplicados = table.Column<int>(type: "integer", nullable: false),
                    bajas = table.Column<int>(type: "integer", nullable: false),
                    en_uso = table.Column<int>(type: "integer", nullable: false),
                    ignorados = table.Column<int>(type: "integer", nullable: false),
                    errores = table.Column<int>(type: "integer", nullable: false),
                    mensaje = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_corridas", x => x.corrida_id);
                    table.CheckConstraint("ck_corridas_estado", "estado IN ('ok', 'con_errores', 'fallida')");
                    table.CheckConstraint("ck_corridas_modo", "modo IN ('manual', 'vigilancia')");
                });

            migrationBuilder.CreateTable(
                name: "proyectos",
                columns: table => new
                {
                    id_inv = table.Column<int>(type: "integer", nullable: false),
                    titulo = table.Column<string>(type: "text", nullable: false),
                    tipo_proyecto = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    codigos_carrera = table.Column<int[]>(type: "integer[]", nullable: false),
                    carreras = table.Column<string[]>(type: "text[]", nullable: false),
                    director = table.Column<string>(type: "text", nullable: true),
                    integrantes = table.Column<string[]>(type: "text[]", nullable: false),
                    palabras_clave = table.Column<string[]>(type: "text[]", nullable: false),
                    fecha_inicio = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_fin = table.Column<DateOnly>(type: "date", nullable: true),
                    convocatoria = table.Column<int>(type: "integer", nullable: true),
                    resumen = table.Column<string>(type: "text", nullable: true),
                    enlace_web = table.Column<string>(type: "text", nullable: true),
                    vigente = table.Column<bool>(type: "boolean", nullable: false),
                    fecha_sincronizacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_proyectos", x => x.id_inv);
                });

            migrationBuilder.CreateTable(
                name: "corrida_detalle",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    corrida_id = table.Column<long>(type: "bigint", nullable: false),
                    id_act = table.Column<int>(type: "integer", nullable: false),
                    documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                    nombre_archivo = table.Column<string>(type: "text", nullable: true),
                    resultado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo = table.Column<string>(type: "text", nullable: true),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_corrida_detalle", x => x.id);
                    table.CheckConstraint("ck_corrida_detalle_resultado", "resultado IN ('nuevo', 'modificado', 'reactivado', 'sin_cambios', 'duplicado', 'baja', 'en_uso', 'ignorado', 'error')");
                    table.ForeignKey(
                        name: "FK_corrida_detalle_corridas_corrida_id",
                        column: x => x.corrida_id,
                        principalTable: "corridas",
                        principalColumn: "corrida_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "documentos",
                columns: table => new
                {
                    documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id_act = table.Column<int>(type: "integer", nullable: false),
                    id_inv = table.Column<int>(type: "integer", nullable: false),
                    tipo_actividad = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    fecha_actividad = table.Column<DateOnly>(type: "date", nullable: true),
                    ruta_pdf_sitio = table.Column<string>(type: "text", nullable: false),
                    nombre_archivo = table.Column<string>(type: "text", nullable: false),
                    ruta_publica = table.Column<string>(type: "text", nullable: true),
                    ruta_copia = table.Column<string>(type: "text", nullable: true),
                    tamano_bytes = table.Column<long>(type: "bigint", nullable: false),
                    fecha_modificacion_origen = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    hash_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo = table.Column<string>(type: "text", nullable: true),
                    duplicado_de = table.Column<Guid>(type: "uuid", nullable: true),
                    idioma = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    total_paginas = table.Column<int>(type: "integer", nullable: true),
                    total_chunks = table.Column<int>(type: "integer", nullable: true),
                    modelo_embedding = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    fecha_indexacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    fecha_alta = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fecha_actualizacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_documentos", x => x.documento_id);
                    table.CheckConstraint("ck_documentos_estado", "estado IN ('pendiente', 'indexado', 'error', 'duplicado', 'baja')");
                    table.CheckConstraint("ck_documentos_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_documentos_documentos_duplicado_de",
                        column: x => x.duplicado_de,
                        principalTable: "documentos",
                        principalColumn: "documento_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_documentos_proyectos_id_inv",
                        column: x => x.id_inv,
                        principalTable: "proyectos",
                        principalColumn: "id_inv",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "chunks",
                columns: table => new
                {
                    chunk_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                    indice = table.Column<int>(type: "integer", nullable: false),
                    pagina_inicio = table.Column<int>(type: "integer", nullable: false),
                    pagina_fin = table.Column<int>(type: "integer", nullable: false),
                    seccion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    texto = table.Column<string>(type: "text", nullable: false),
                    tokens = table.Column<int>(type: "integer", nullable: false),
                    embedding = table.Column<Vector>(type: "vector(1024)", nullable: true),
                    tsv = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true)
                        .Annotation("Npgsql:TsVectorConfig", "es_unaccent")
                        .Annotation("Npgsql:TsVectorProperties", new[] { "texto" })
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chunks", x => x.chunk_id);
                    table.CheckConstraint("ck_chunks_paginas", "pagina_inicio >= 1 AND pagina_fin >= pagina_inicio");
                    table.ForeignKey(
                        name: "FK_chunks_documentos_documento_id",
                        column: x => x.documento_id,
                        principalTable: "documentos",
                        principalColumn: "documento_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "paginas",
                columns: table => new
                {
                    documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero_pagina = table.Column<int>(type: "integer", nullable: false),
                    texto = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paginas", x => new { x.documento_id, x.numero_pagina });
                    table.ForeignKey(
                        name: "FK_paginas_documentos_documento_id",
                        column: x => x.documento_id,
                        principalTable: "documentos",
                        principalColumn: "documento_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chunks_documento_id_indice",
                table: "chunks",
                columns: new[] { "documento_id", "indice" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chunks_embedding",
                table: "chunks",
                column: "embedding")
                .Annotation("Npgsql:IndexMethod", "hnsw")
                .Annotation("Npgsql:IndexOperators", new[] { "vector_cosine_ops" })
                .Annotation("Npgsql:StorageParameter:ef_construction", 64)
                .Annotation("Npgsql:StorageParameter:m", 16);

            migrationBuilder.CreateIndex(
                name: "IX_chunks_tsv",
                table: "chunks",
                column: "tsv")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_corrida_detalle_corrida_id",
                table: "corrida_detalle",
                column: "corrida_id");

            migrationBuilder.CreateIndex(
                name: "IX_corrida_detalle_id_act",
                table: "corrida_detalle",
                column: "id_act");

            migrationBuilder.CreateIndex(
                name: "IX_corridas_inicio",
                table: "corridas",
                column: "inicio");

            migrationBuilder.CreateIndex(
                name: "IX_documentos_duplicado_de",
                table: "documentos",
                column: "duplicado_de");

            migrationBuilder.CreateIndex(
                name: "IX_documentos_estado",
                table: "documentos",
                column: "estado");

            migrationBuilder.CreateIndex(
                name: "IX_documentos_hash_sha256",
                table: "documentos",
                column: "hash_sha256");

            migrationBuilder.CreateIndex(
                name: "IX_documentos_id_act",
                table: "documentos",
                column: "id_act",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_documentos_id_inv",
                table: "documentos",
                column: "id_inv");

            migrationBuilder.CreateIndex(
                name: "IX_proyectos_codigos_carrera",
                table: "proyectos",
                column: "codigos_carrera")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_proyectos_convocatoria",
                table: "proyectos",
                column: "convocatoria");

            migrationBuilder.CreateIndex(
                name: "IX_proyectos_palabras_clave",
                table: "proyectos",
                column: "palabras_clave")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_proyectos_tipo_proyecto",
                table: "proyectos",
                column: "tipo_proyecto");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chunks");

            migrationBuilder.DropTable(
                name: "corrida_detalle");

            migrationBuilder.DropTable(
                name: "paginas");

            migrationBuilder.DropTable(
                name: "corridas");

            migrationBuilder.DropTable(
                name: "documentos");

            migrationBuilder.DropTable(
                name: "proyectos");

            migrationBuilder.Sql("DROP TEXT SEARCH CONFIGURATION IF EXISTS es_unaccent;");
        }
    }
}
