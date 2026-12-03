using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coactivos_Predial.Database.EFMigrations
{
    /// <inheritdoc />
    public partial class ImportacionIca : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TipoPersona",
                table: "Propietarios",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoAgrupacion",
                table: "Contribuyentes",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoTercero",
                table: "Contribuyentes",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Departamento",
                table: "Contribuyentes",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DigitoLegacy",
                table: "Contribuyentes",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsConsorcio",
                table: "Contribuyentes",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsPatrimonioAutonomo",
                table: "Contribuyentes",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaInscripcion",
                table: "Contribuyentes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Municipio",
                table: "Contribuyentes",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Regimen",
                table: "Contribuyentes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Rit",
                table: "Contribuyentes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TipoActividad",
                table: "Contribuyentes",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Contribuyentes_CodigoAgrupacion_CodigoTercero",
                table: "Contribuyentes",
                columns: new[] { "CodigoAgrupacion", "CodigoTercero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contribuyentes_Rit",
                table: "Contribuyentes",
                column: "Rit");

            // El índice de la clave foránea figura en el modelo desde la migración inicial,
            // pero nunca se creó en la base. Se alinea aquí.
            migrationBuilder.Sql(
                """
                CREATE INDEX IF NOT EXISTS "IX_Contribuyentes_PropietarioId"
                ON "Contribuyentes" ("PropietarioId");
                """);

            // Semilla idempotente del tipo de documento usado por la importación ICA.
            // La tabla usa ids explícitos (0, 1, 4 y 5); si la secuencia quedó atrás,
            // se adelanta antes del INSERT para no chocar con la clave primaria.
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE
                    v_max integer;
                    v_last integer;
                    v_called boolean;
                BEGIN
                    SELECT COALESCE(MAX("Id"), 0) INTO v_max FROM "TiposIdentificacion";
                    SELECT last_value, is_called INTO v_last, v_called
                    FROM "TiposIdentificacion_Id_seq";
                    IF v_max > v_last OR (v_max = v_last AND NOT v_called AND v_max > 0) THEN
                        PERFORM setval('"TiposIdentificacion_Id_seq"', v_max, true);
                    END IF;
                END $$;

                INSERT INTO "TiposIdentificacion" ("Nombre")
                SELECT 'CEDULA DE EXTRANJERIA'
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM "TiposIdentificacion"
                    WHERE upper(btrim("Nombre")) = 'CEDULA DE EXTRANJERIA'
                );
                """);

            migrationBuilder.Sql(
                """
                COMMENT ON COLUMN "Contribuyentes"."Direccion"
                IS 'Dirección del tercero (domicilio registrado para industria y comercio)';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM "TiposIdentificacion" t
                WHERE upper(btrim(t."Nombre")) = 'CEDULA DE EXTRANJERIA'
                  AND NOT EXISTS (
                      SELECT 1 FROM "Propietarios" p WHERE p."TipoId" = t."Id"
                  );
                """);

            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS "IX_Contribuyentes_PropietarioId";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Contribuyentes_CodigoAgrupacion_CodigoTercero",
                table: "Contribuyentes");

            migrationBuilder.DropIndex(
                name: "IX_Contribuyentes_Rit",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "TipoPersona",
                table: "Propietarios");

            migrationBuilder.DropColumn(
                name: "CodigoAgrupacion",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "CodigoTercero",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "Departamento",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "DigitoLegacy",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "EsConsorcio",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "EsPatrimonioAutonomo",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "FechaInscripcion",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "Municipio",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "Regimen",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "Rit",
                table: "Contribuyentes");

            migrationBuilder.DropColumn(
                name: "TipoActividad",
                table: "Contribuyentes");
        }
    }
}
