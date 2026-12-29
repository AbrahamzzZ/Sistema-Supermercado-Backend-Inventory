using System;
using Domain.Migrations.Scripts;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Domain.Migrations
{
    /// <inheritdoc />
    public partial class ReservasEIdempotencia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MENSAJE_PROCESADO",
                columns: table => new
                {
                    ID_EVENTO = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TOPIC = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    FECHA_PROCESADO = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "(sysutcdatetime())")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MENSAJE_PROCESADO", x => x.ID_EVENTO);
                });

            migrationBuilder.CreateTable(
                name: "RESERVA_STOCK",
                columns: table => new
                {
                    ID_RESERVA = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    REFERENCIA = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    ESTADO = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    ID_USUARIO = table.Column<int>(type: "int", nullable: true),
                    FECHA_CREACION = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "(sysutcdatetime())"),
                    FECHA_EXPIRA = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FECHA_CIERRE = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RESERVA_STOCK", x => x.ID_RESERVA);
                    table.CheckConstraint("CK_RESERVA_STOCK_ESTADO", "ESTADO IN ('PENDIENTE', 'CONFIRMADA', 'LIBERADA')");
                });

            migrationBuilder.CreateTable(
                name: "RESERVA_STOCK_DETALLE",
                columns: table => new
                {
                    ID_RESERVA = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ID_PRODUCTO = table.Column<int>(type: "int", nullable: false),
                    CANTIDAD = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RESERVA_STOCK_DETALLE", x => new { x.ID_RESERVA, x.ID_PRODUCTO });
                    table.CheckConstraint("CK_RESERVA_STOCK_DETALLE_CANTIDAD", "CANTIDAD > 0");
                    table.ForeignKey(
                        name: "FK_RESERVA_STOCK_DETALLE_RESERVA_STOCK_ID_RESERVA",
                        column: x => x.ID_RESERVA,
                        principalTable: "RESERVA_STOCK",
                        principalColumn: "ID_RESERVA",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RESERVA_STOCK_ESTADO_EXPIRA",
                table: "RESERVA_STOCK",
                columns: new[] { "ESTADO", "FECHA_EXPIRA" });

            // Procedimientos: movimiento idempotente, reservar, confirmar y liberar
            migrationBuilder.EjecutarScript("002_RESERVAS_E_IDEMPOTENCIA.sql");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS PA_RESERVAR_STOCK;");
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS PA_CONFIRMAR_RESERVA;");
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS PA_LIBERAR_RESERVAS;");

            // Vuelve a la versión anterior del movimiento de stock (sin idempotencia)
            migrationBuilder.EjecutarScript("001_PA_REGISTRAR_MOVIMIENTO_STOCK.sql");

            migrationBuilder.DropTable(
                name: "MENSAJE_PROCESADO");

            migrationBuilder.DropTable(
                name: "RESERVA_STOCK_DETALLE");

            migrationBuilder.DropTable(
                name: "RESERVA_STOCK");
        }
    }
}
