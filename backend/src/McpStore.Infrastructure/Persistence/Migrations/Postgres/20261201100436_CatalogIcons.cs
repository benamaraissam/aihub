using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace McpStore.Infrastructure.Persistence.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class CatalogIcons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IconId",
                table: "skills",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "IconId",
                table: "servers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "catalog_icons",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Data = table.Column<byte[]>(type: "bytea", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_icons", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_icons");

            migrationBuilder.DropColumn(
                name: "IconId",
                table: "skills");

            migrationBuilder.DropColumn(
                name: "IconId",
                table: "servers");
        }
    }
}
