using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZabanLab.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalysisRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "analysis_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatasetId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatasetVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatasetVersionNumber = table.Column<int>(type: "integer", nullable: false),
                    ContentRevision = table.Column<int>(type: "integer", nullable: false),
                    AnalysisType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PipelineVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ServiceVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ConfigurationSnapshot = table.Column<string>(type: "jsonb", nullable: false),
                    ConfigurationHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    InputCount = table.Column<int>(type: "integer", nullable: false),
                    ProcessedCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    FailedCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    OutputSummary = table.Column<string>(type: "jsonb", nullable: true),
                    SummarySchemaVersion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LockedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LockedUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_analysis_runs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_analysis_runs_dataset_versions_DatasetVersionId",
                        column: x => x.DatasetVersionId,
                        principalTable: "dataset_versions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_analysis_runs_datasets_DatasetId",
                        column: x => x.DatasetId,
                        principalTable: "datasets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_analysis_runs_research_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "research_projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_analysis_runs_users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "analysis_document_results",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AnalysisRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatasetDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TextHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DocumentOrder = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RawCharacterCount = table.Column<int>(type: "integer", nullable: false),
                    RawCharacterCountWithoutWhitespace = table.Column<int>(type: "integer", nullable: false),
                    RawUtf8ByteCount = table.Column<int>(type: "integer", nullable: false),
                    NormalizedCharacterCount = table.Column<int>(type: "integer", nullable: false),
                    NormalizedCharacterCountWithoutWhitespace = table.Column<int>(type: "integer", nullable: false),
                    NormalizedUtf8ByteCount = table.Column<int>(type: "integer", nullable: false),
                    LineCount = table.Column<int>(type: "integer", nullable: false),
                    SentenceCount = table.Column<int>(type: "integer", nullable: false),
                    TokenCount = table.Column<int>(type: "integer", nullable: false),
                    WordTokenCount = table.Column<int>(type: "integer", nullable: false),
                    UniqueTokenCount = table.Column<int>(type: "integer", nullable: false),
                    UniqueWordCount = table.Column<int>(type: "integer", nullable: false),
                    AverageWordLength = table.Column<double>(type: "double precision", nullable: true),
                    PunctuationTokenCount = table.Column<int>(type: "integer", nullable: false),
                    NumberTokenCount = table.Column<int>(type: "integer", nullable: false),
                    UrlTokenCount = table.Column<int>(type: "integer", nullable: false),
                    EmailTokenCount = table.Column<int>(type: "integer", nullable: false),
                    MentionTokenCount = table.Column<int>(type: "integer", nullable: false),
                    HashtagTokenCount = table.Column<int>(type: "integer", nullable: false),
                    EmojiTokenCount = table.Column<int>(type: "integer", nullable: false),
                    SymbolTokenCount = table.Column<int>(type: "integer", nullable: false),
                    ZwnjCount = table.Column<int>(type: "integer", nullable: false),
                    DigitCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_analysis_document_results", x => x.Id);
                    table.ForeignKey(
                        name: "FK_analysis_document_results_analysis_runs_AnalysisRunId",
                        column: x => x.AnalysisRunId,
                        principalTable: "analysis_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_document_results_AnalysisRunId_DatasetDocumentId",
                table: "analysis_document_results",
                columns: new[] { "AnalysisRunId", "DatasetDocumentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_analysis_document_results_AnalysisRunId_DocumentOrder",
                table: "analysis_document_results",
                columns: new[] { "AnalysisRunId", "DocumentOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_ActiveVersionConfiguration",
                table: "analysis_runs",
                columns: new[] { "DatasetVersionId", "AnalysisType", "ConfigurationHash" },
                unique: true,
                filter: "\"Status\" IN ('Pending', 'Processing')");

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_DatasetId",
                table: "analysis_runs",
                column: "DatasetId");

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_DatasetVersionId_CreatedAtUtc",
                table: "analysis_runs",
                columns: new[] { "DatasetVersionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_ProjectId",
                table: "analysis_runs",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_RequestedByUserId",
                table: "analysis_runs",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_Status_LockedUntilUtc_CreatedAtUtc",
                table: "analysis_runs",
                columns: new[] { "Status", "LockedUntilUtc", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "analysis_document_results");

            migrationBuilder.DropTable(
                name: "analysis_runs");
        }
    }
}
