using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coactivos_Predial.Database.EFMigrations
{
    /// <inheritdoc />
    public partial class RenameMaestroIdToPredioIdInPrediosProp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "PrediosProp"
                DROP CONSTRAINT IF EXISTS "FK_PrediosProp_Predio_MaestroId";
                """);

            migrationBuilder.RenameColumn(
                name: "MaestroId",
                table: "PrediosProp",
                newName: "PredioId");

            migrationBuilder.RenameIndex(
                name: "IX_PrediosProp_MaestroId",
                table: "PrediosProp",
                newName: "IX_PrediosProp_PredioId");

            migrationBuilder.AddForeignKey(
                name: "FK_PrediosProp_Predio_PredioId",
                table: "PrediosProp",
                column: "PredioId",
                principalTable: "Predio",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PrediosProp_Predio_PredioId",
                table: "PrediosProp");

            migrationBuilder.RenameColumn(
                name: "PredioId",
                table: "PrediosProp",
                newName: "MaestroId");

            migrationBuilder.RenameIndex(
                name: "IX_PrediosProp_PredioId",
                table: "PrediosProp",
                newName: "IX_PrediosProp_MaestroId");

            migrationBuilder.AddForeignKey(
                name: "FK_PrediosProp_Predio_MaestroId",
                table: "PrediosProp",
                column: "MaestroId",
                principalTable: "Predio",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}