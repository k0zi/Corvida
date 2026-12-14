using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Corvida.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentIsAiAgentAndHuman : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAiAgent",
                table: "Agents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // The built-in Human member (Corvida.Services.ReservedAgents): a real row so the tasks' assignee
            // foreign key accepts "human". ON CONFLICT keeps a row that somebody already created at that id.
            migrationBuilder.Sql(
                """
                INSERT INTO "Agents" ("Id", "Name", "Description", "Personality", "Color", "IsAiAgent")
                VALUES ('human', 'Human', 'A person. Tasks that need a human decision, answer or action are handed over here.', '', '#868E96', FALSE)
                ON CONFLICT ("Id") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The Human row stays: tasks may be assigned to it, and the column is all this migration owns.
            migrationBuilder.DropColumn(
                name: "IsAiAgent",
                table: "Agents");
        }
    }
}
