using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Tickets.Infrastructure.Migrations
{
    // The read-side SQL functions ship with the schema. Never point a released migration at a changed file.
    public partial class AddReadFunctions : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddReadFunctions).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("tickets.priority_rank.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.search_text.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.search_tickets.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.get_ticket.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.search_categories.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.get_automation_settings.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.get_attachment_settings.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.reports.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.get_ticket_attachments.v1.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_breached(timestamptz, timestamptz, bigint[], timestamptz);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_volume(timestamptz, timestamptz, text, bigint[]);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_times(timestamptz, timestamptz, bigint[]);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.report_sla_compliance(timestamptz, timestamptz, bigint[]);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_attachment(bigint, bigint, bigint, boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_ticket_attachments(bigint, boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_attachment_settings();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_automation_settings();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_category(bigint);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.count_categories(text, boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.search_categories(text, boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_ticket_messages(bigint, boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_ticket(bigint, bigint);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.count_tickets(bigint, text, text, bigint, boolean, text, text, boolean, bigint[], boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.search_tickets(bigint, text, text, bigint, boolean, text, text, boolean, bigint[], boolean, text, boolean, integer, integer);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.priority_rank(text);");
            migrationBuilder.Sql("DROP INDEX IF EXISTS tickets.ix_ticket_message_search;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS tickets.ix_ticket_search;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.search_query(text);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.search_vector(text);");
        }
    }
}
