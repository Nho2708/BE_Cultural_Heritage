using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ThemDaPhuongTienCauHoi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "audio_url",
                table: "questions",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "heritage_model_id",
                table: "questions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "video_url",
                table: "questions",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_questions_heritage_model_id",
                table: "questions",
                column: "heritage_model_id");

            migrationBuilder.AddForeignKey(
                name: "fk_questions_heritage_model_id",
                table: "questions",
                column: "heritage_model_id",
                principalTable: "heritage_models",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_questions_heritage_model_id",
                table: "questions");

            migrationBuilder.DropIndex(
                name: "IX_questions_heritage_model_id",
                table: "questions");

            migrationBuilder.DropColumn(
                name: "audio_url",
                table: "questions");

            migrationBuilder.DropColumn(
                name: "heritage_model_id",
                table: "questions");

            migrationBuilder.DropColumn(
                name: "video_url",
                table: "questions");
        }
    }
}
