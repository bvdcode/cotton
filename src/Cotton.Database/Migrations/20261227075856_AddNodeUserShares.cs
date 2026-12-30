using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cotton.Database.Migrations;

/// <inheritdoc />
public partial class _20261227075856_AddNodeUserShares : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "node_user_shares",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                node_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                permission = table.Column<int>(type: "integer", nullable: false),
                integrity_mac = table.Column<byte[]>(type: "bytea", nullable: true),
                integrity_version = table.Column<int>(type: "integer", nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_node_user_shares", x => x.id);
                table.ForeignKey(
                    name: "FK_node_user_shares_nodes_node_id",
                    column: x => x.node_id,
                    principalTable: "nodes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_node_user_shares_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_node_user_shares_node_id_user_id",
            table: "node_user_shares",
            columns: new[] { "node_id", "user_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_node_user_shares_user_id",
            table: "node_user_shares",
            column: "user_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "node_user_shares");
    }
}
