using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DSVHVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddThreeJsHeritageModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_heritage_models_file_format",
                table: "heritage_models");

            migrationBuilder.AddColumn<string>(
                name: "scene_config_json",
                table: "heritage_models",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_heritage_models_file_format",
                table: "heritage_models",
                sql: "[file_format] IN ('GLB', 'THREEJS')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_heritage_models_file_format",
                table: "heritage_models");

            migrationBuilder.DropColumn(
                name: "scene_config_json",
                table: "heritage_models");

            migrationBuilder.AddCheckConstraint(
                name: "CK_heritage_models_file_format",
                table: "heritage_models",
                sql: "[file_format] IN ('GLB')");
        }
    }
}
