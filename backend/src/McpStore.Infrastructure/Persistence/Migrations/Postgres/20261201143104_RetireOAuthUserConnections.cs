using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace McpStore.Infrastructure.Persistence.Migrations.Postgres
{
    /// <summary>
    /// Per-user OAuth connections (stored user tokens) were replaced by Entra On-Behalf-Of: such connections become
    /// open (managers choose the new mode) and the stored tokens are deleted.
    /// </summary>
    public partial class RetireOAuthUserConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "server_credentials" WHERE "ServerId" IN (SELECT "Id" FROM "servers" WHERE "Connection" LIKE '%"oauth_user"%');
                UPDATE "servers" SET "Connection" = NULL WHERE "Connection" LIKE '%"oauth_user"%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
