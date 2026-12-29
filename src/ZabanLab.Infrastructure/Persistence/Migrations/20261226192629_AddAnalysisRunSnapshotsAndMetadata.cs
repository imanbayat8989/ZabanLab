using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZabanLab.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalysisRunSnapshotsAndMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_analysis_runs_research_projects_ProjectId",
                table: "analysis_runs");

            migrationBuilder.DropIndex(
                name: "IX_analysis_document_results_AnalysisRunId_DocumentOrder",
                table: "analysis_document_results");

            migrationBuilder.AddColumn<string>(
                name: "PythonConfigurationHash",
                table: "analysis_runs",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TokenizerAdapterVersion",
                table: "analysis_runs",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TokenizerImplementation",
                table: "analysis_runs",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TokenizerVersion",
                table: "analysis_runs",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "analysis_run_inputs",
                columns: table => new
                {
                    AnalysisRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentOrder = table.Column<int>(type: "integer", nullable: false),
                    DatasetDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TextHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_analysis_run_inputs", x => new { x.AnalysisRunId, x.DocumentOrder });
                    table.ForeignKey(
                        name: "FK_analysis_run_inputs_analysis_runs_AnalysisRunId",
                        column: x => x.AnalysisRunId,
                        principalTable: "analysis_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Stop before creating the unique index when legacy rows contain duplicate
            // document orders. The migration never deletes analysis results silently.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM analysis_document_results
                        GROUP BY "AnalysisRunId", "DocumentOrder"
                        HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION 'Cannot create unique index IX_analysis_document_results_AnalysisRunId_DocumentOrder: duplicate (AnalysisRunId, DocumentOrder) rows exist in analysis_document_results. Resolve the duplicates manually before running this migration. No rows were deleted.';
                    END IF;
                END $$;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_analysis_document_results_AnalysisRunId_DocumentOrder",
                table: "analysis_document_results",
                columns: new[] { "AnalysisRunId", "DocumentOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_analysis_run_inputs_AnalysisRunId_DatasetDocumentId",
                table: "analysis_run_inputs",
                columns: new[] { "AnalysisRunId", "DatasetDocumentId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_analysis_runs_research_projects_ProjectId",
                table: "analysis_runs",
                column: "ProjectId",
                principalTable: "research_projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_analysis_runs_research_projects_ProjectId",
                table: "analysis_runs");

            migrationBuilder.DropTable(
                name: "analysis_run_inputs");

            migrationBuilder.DropIndex(
                name: "IX_analysis_document_results_AnalysisRunId_DocumentOrder",
                table: "analysis_document_results");

            migrationBuilder.DropColumn(
                name: "PythonConfigurationHash",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "TokenizerAdapterVersion",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "TokenizerImplementation",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "TokenizerVersion",
                table: "analysis_runs");

            migrationBuilder.CreateIndex(
                name: "IX_analysis_document_results_AnalysisRunId_DocumentOrder",
                table: "analysis_document_results",
                columns: new[] { "AnalysisRunId", "DocumentOrder" });

            migrationBuilder.AddForeignKey(
                name: "FK_analysis_runs_research_projects_ProjectId",
                table: "analysis_runs",
                column: "ProjectId",
                principalTable: "research_projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
