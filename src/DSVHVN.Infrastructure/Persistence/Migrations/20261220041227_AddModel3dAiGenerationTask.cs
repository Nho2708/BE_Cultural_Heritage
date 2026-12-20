using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddModel3dAiGenerationTask : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ai_generations_subject",
                table: "ai_generations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ai_generations_task_type",
                table: "ai_generations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ai_generations_subject",
                table: "ai_generations",
                sql: "([lesson_id] IS NOT NULL AND [heritage_id] IS NULL AND [task_type] IN ('LESSON_SUMMARY', 'QUIZ_GENERATION', 'LESSON_SECTION_REWRITE')) OR ([lesson_id] IS NULL AND [heritage_id] IS NOT NULL AND [task_type] IN ('HERITAGE_TRANSLATION', 'HERITAGE_SUMMARY', 'MODEL_3D_GENERATION'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ai_generations_task_type",
                table: "ai_generations",
                sql: "[task_type] IN ('LESSON_SUMMARY', 'QUIZ_GENERATION', 'HERITAGE_TRANSLATION', 'HERITAGE_SUMMARY', 'LESSON_SECTION_REWRITE', 'MODEL_3D_GENERATION')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ai_generations_subject",
                table: "ai_generations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ai_generations_task_type",
                table: "ai_generations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ai_generations_subject",
                table: "ai_generations",
                sql: "([lesson_id] IS NOT NULL AND [heritage_id] IS NULL AND [task_type] IN ('LESSON_SUMMARY', 'QUIZ_GENERATION', 'LESSON_SECTION_REWRITE')) OR ([lesson_id] IS NULL AND [heritage_id] IS NOT NULL AND [task_type] IN ('HERITAGE_TRANSLATION', 'HERITAGE_SUMMARY'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ai_generations_task_type",
                table: "ai_generations",
                sql: "[task_type] IN ('LESSON_SUMMARY', 'QUIZ_GENERATION', 'HERITAGE_TRANSLATION', 'HERITAGE_SUMMARY', 'LESSON_SECTION_REWRITE')");
        }
    }
}
