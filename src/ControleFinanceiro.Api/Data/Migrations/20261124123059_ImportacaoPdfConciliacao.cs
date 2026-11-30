using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ImportacaoPdfConciliacao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "transferencia_par_id",
                table: "transacoes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "titular",
                table: "contas",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_transacoes_conta_id_data_valor",
                table: "transacoes",
                columns: new[] { "conta_id", "data", "valor" });

            migrationBuilder.CreateIndex(
                name: "ix_transacoes_transferencia_par_id",
                table: "transacoes",
                column: "transferencia_par_id");

            migrationBuilder.AddForeignKey(
                name: "fk_transacoes_transacoes_transferencia_par_id",
                table: "transacoes",
                column: "transferencia_par_id",
                principalTable: "transacoes",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_transacoes_transacoes_transferencia_par_id",
                table: "transacoes");

            migrationBuilder.DropIndex(
                name: "ix_transacoes_conta_id_data_valor",
                table: "transacoes");

            migrationBuilder.DropIndex(
                name: "ix_transacoes_transferencia_par_id",
                table: "transacoes");

            migrationBuilder.DropColumn(
                name: "transferencia_par_id",
                table: "transacoes");

            migrationBuilder.DropColumn(
                name: "titular",
                table: "contas");
        }
    }
}
