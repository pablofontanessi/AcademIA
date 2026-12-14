using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academia.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class Paso5Indexacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_corrida_detalle_resultado",
                table: "corrida_detalle");

            migrationBuilder.AddColumn<bool>(
                name: "error_indexacion",
                table: "documentos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "fichas",
                table: "corridas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "indexados",
                table: "corridas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_corrida_detalle_resultado",
                table: "corrida_detalle",
                sql: "resultado IN ('nuevo', 'modificado', 'reactivado', 'sin_cambios', 'duplicado', 'baja', 'en_uso', 'ignorado', 'error', 'indexado')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_corrida_detalle_resultado",
                table: "corrida_detalle");

            migrationBuilder.DropColumn(
                name: "error_indexacion",
                table: "documentos");

            migrationBuilder.DropColumn(
                name: "fichas",
                table: "corridas");

            migrationBuilder.DropColumn(
                name: "indexados",
                table: "corridas");

            migrationBuilder.AddCheckConstraint(
                name: "ck_corrida_detalle_resultado",
                table: "corrida_detalle",
                sql: "resultado IN ('nuevo', 'modificado', 'reactivado', 'sin_cambios', 'duplicado', 'baja', 'en_uso', 'ignorado', 'error')");
        }
    }
}
