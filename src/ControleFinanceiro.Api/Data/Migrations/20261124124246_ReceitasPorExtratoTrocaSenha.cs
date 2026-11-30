using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReceitasPorExtratoTrocaSenha : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "receitas");

            migrationBuilder.AddColumn<bool>(
                name: "deve_trocar_senha",
                table: "usuarios",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "identificador_extrato",
                table: "financiamentos",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "deve_trocar_senha",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "identificador_extrato",
                table: "financiamentos");

            migrationBuilder.CreateTable(
                name: "receitas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conta_id = table.Column<Guid>(type: "uuid", nullable: true),
                    usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    competencia = table.Column<DateOnly>(type: "date", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    data_recebimento = table.Column<DateOnly>(type: "date", nullable: true),
                    descricao = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    observacao = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorrente = table.Column<bool>(type: "boolean", nullable: false),
                    transacao_origem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receitas", x => x.id);
                    table.ForeignKey(
                        name: "fk_receitas_contas_conta_id",
                        column: x => x.conta_id,
                        principalTable: "contas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_receitas_transacoes_transacao_origem_id",
                        column: x => x.transacao_origem_id,
                        principalTable: "transacoes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_receitas_users_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_receitas_conta_id",
                table: "receitas",
                column: "conta_id");

            migrationBuilder.CreateIndex(
                name: "ix_receitas_transacao_origem_id",
                table: "receitas",
                column: "transacao_origem_id");

            migrationBuilder.CreateIndex(
                name: "ix_receitas_usuario_id_competencia",
                table: "receitas",
                columns: new[] { "usuario_id", "competencia" });
        }
    }
}
