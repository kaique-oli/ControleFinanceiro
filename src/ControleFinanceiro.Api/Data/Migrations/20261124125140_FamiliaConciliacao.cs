using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ControleFinanceiro.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FamiliaConciliacao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "familia_id",
                table: "usuarios",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ignorar_conciliacao",
                table: "transacoes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "familias",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    nome = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    criada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_familias", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_usuarios_familia_id",
                table: "usuarios",
                column: "familia_id");

            migrationBuilder.CreateIndex(
                name: "ix_familias_nome",
                table: "familias",
                column: "nome",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_usuarios_familias_familia_id",
                table: "usuarios",
                column: "familia_id",
                principalTable: "familias",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_usuarios_familias_familia_id",
                table: "usuarios");

            migrationBuilder.DropTable(
                name: "familias");

            migrationBuilder.DropIndex(
                name: "ix_usuarios_familia_id",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "familia_id",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "ignorar_conciliacao",
                table: "transacoes");
        }
    }
}
