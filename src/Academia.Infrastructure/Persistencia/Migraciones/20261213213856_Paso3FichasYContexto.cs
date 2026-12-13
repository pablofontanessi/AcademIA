using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Academia.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class Paso3FichasYContexto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_chunks_paginas",
                table: "chunks");


            migrationBuilder.AlterColumn<int>(
                name: "pagina_inicio",
                table: "chunks",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<int>(
                name: "pagina_fin",
                table: "chunks",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<Guid>(
                name: "documento_id",
                table: "chunks",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "contexto",
                table: "chunks",
                type: "text",
                nullable: false,
                defaultValue: "");
            // La columna generada usa contexto: se recrea despues de agregarla.
            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "tsv",
                table: "chunks",
                type: "tsvector",
                nullable: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldNullable: true)
                .Annotation("Npgsql:TsVectorConfig", "es_unaccent")
                .Annotation("Npgsql:TsVectorProperties", new[] { "contexto", "texto" })
                .OldAnnotation("Npgsql:TsVectorConfig", "es_unaccent")
                .OldAnnotation("Npgsql:TsVectorProperties", new[] { "texto" });

            migrationBuilder.AddColumn<int>(
                name: "id_inv",
                table: "chunks",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "tipo",
                table: "chunks",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "fragmento");

            migrationBuilder.CreateIndex(
                name: "IX_chunks_id_inv",
                table: "chunks",
                column: "id_inv");

            migrationBuilder.CreateIndex(
                name: "ux_chunks_ficha_por_proyecto",
                table: "chunks",
                column: "id_inv",
                unique: true,
                filter: "tipo = 'ficha'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_chunks_paginas",
                table: "chunks",
                sql: "(tipo = 'fragmento' AND documento_id IS NOT NULL AND pagina_inicio >= 1 AND pagina_fin >= pagina_inicio) OR (tipo = 'ficha' AND documento_id IS NULL AND pagina_inicio IS NULL AND pagina_fin IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_chunks_tipo",
                table: "chunks",
                sql: "tipo IN ('fragmento', 'ficha')");

            migrationBuilder.AddForeignKey(
                name: "FK_chunks_proyectos_id_inv",
                table: "chunks",
                column: "id_inv",
                principalTable: "proyectos",
                principalColumn: "id_inv",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_chunks_proyectos_id_inv",
                table: "chunks");

            migrationBuilder.DropIndex(
                name: "IX_chunks_id_inv",
                table: "chunks");

            migrationBuilder.DropIndex(
                name: "ux_chunks_ficha_por_proyecto",
                table: "chunks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_chunks_paginas",
                table: "chunks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_chunks_tipo",
                table: "chunks");

            migrationBuilder.DropColumn(
                name: "contexto",
                table: "chunks");

            migrationBuilder.DropColumn(
                name: "id_inv",
                table: "chunks");

            migrationBuilder.DropColumn(
                name: "tipo",
                table: "chunks");

            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "tsv",
                table: "chunks",
                type: "tsvector",
                nullable: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldNullable: true)
                .Annotation("Npgsql:TsVectorConfig", "es_unaccent")
                .Annotation("Npgsql:TsVectorProperties", new[] { "texto" })
                .OldAnnotation("Npgsql:TsVectorConfig", "es_unaccent")
                .OldAnnotation("Npgsql:TsVectorProperties", new[] { "contexto", "texto" });

            migrationBuilder.AlterColumn<int>(
                name: "pagina_inicio",
                table: "chunks",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "pagina_fin",
                table: "chunks",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "documento_id",
                table: "chunks",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_chunks_paginas",
                table: "chunks",
                sql: "pagina_inicio >= 1 AND pagina_fin >= pagina_inicio");
        }
    }
}
