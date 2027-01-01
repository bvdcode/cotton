using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cotton.Database.Migrations;

/// <inheritdoc />
public partial class _20270101180958_AddNodeUserShareMounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "mount_name",
            table: "node_user_shares",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "mount_parent_id",
            table: "node_user_shares",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_node_user_shares_mount_parent_id",
            table: "node_user_shares",
            column: "mount_parent_id");

        migrationBuilder.AddForeignKey(
            name: "FK_node_user_shares_nodes_mount_parent_id",
            table: "node_user_shares",
            column: "mount_parent_id",
            principalTable: "nodes",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_node_user_shares_nodes_mount_parent_id",
            table: "node_user_shares");

        migrationBuilder.DropIndex(
            name: "IX_node_user_shares_mount_parent_id",
            table: "node_user_shares");

        migrationBuilder.DropColumn(
            name: "mount_name",
            table: "node_user_shares");

        migrationBuilder.DropColumn(
            name: "mount_parent_id",
            table: "node_user_shares");
    }
}
