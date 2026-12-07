using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cotton.Database.Migrations;

/// <inheritdoc />
public partial class _20261205010215_AddInstanceAuthenticationPolicy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "hardware_attestation_verified",
            table: "user_passkey_credentials",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "authentication_policy",
            table: "server_settings",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "hardware_attestation_verified",
            table: "user_passkey_credentials");

        migrationBuilder.DropColumn(
            name: "authentication_policy",
            table: "server_settings");
    }
}
