using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZabanLab.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectCollaboration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_research_projects_OwnerId_Name",
                table: "research_projects");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAtUtc",
                table: "research_projects",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeletedByUserId",
                table: "research_projects",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "research_projects",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ReviewRound",
                table: "research_projects",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "project_activities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_activities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_project_activities_research_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "research_projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_project_activities_users_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "project_members",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_members", x => x.Id);
                    table.ForeignKey(
                        name: "FK_project_members_research_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "research_projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_project_members_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "project_reviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: false),
                    ReviewerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_reviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_project_reviews_research_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "research_projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_project_reviews_users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_project_reviews_users_ReviewerUserId",
                        column: x => x.ReviewerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_research_projects_DeletedByUserId",
                table: "research_projects",
                column: "DeletedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_research_projects_IsDeleted_OwnerId",
                table: "research_projects",
                columns: new[] { "IsDeleted", "OwnerId" });

            migrationBuilder.CreateIndex(
                name: "IX_research_projects_OwnerId_Name",
                table: "research_projects",
                columns: new[] { "OwnerId", "Name" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_project_activities_ActorUserId",
                table: "project_activities",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_project_activities_ProjectId_CreatedAtUtc",
                table: "project_activities",
                columns: new[] { "ProjectId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_project_members_ProjectId_UserId",
                table: "project_members",
                columns: new[] { "ProjectId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_project_members_UserId",
                table: "project_members",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_project_reviews_ProjectId_Round",
                table: "project_reviews",
                columns: new[] { "ProjectId", "Round" });

            migrationBuilder.CreateIndex(
                name: "IX_project_reviews_ProjectId_Round_ReviewerUserId",
                table: "project_reviews",
                columns: new[] { "ProjectId", "Round", "ReviewerUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_project_reviews_RequestedByUserId",
                table: "project_reviews",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_project_reviews_ReviewerUserId_Status",
                table: "project_reviews",
                columns: new[] { "ReviewerUserId", "Status" });

            migrationBuilder.AddForeignKey(
                name: "FK_research_projects_users_DeletedByUserId",
                table: "research_projects",
                column: "DeletedByUserId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Existing projects get their owner membership row. This is additive: the
            // project itself, its history and its status do not change.
            migrationBuilder.Sql(
                """
                INSERT INTO project_members ("Id", "ProjectId", "UserId", "Role", "CreatedAtUtc", "CreatedBy")
                SELECT gen_random_uuid(), p."Id", p."OwnerId", 'Owner', p."CreatedAtUtc", COALESCE(p."CreatedBy", 'system')
                FROM research_projects p
                WHERE NOT EXISTS (
                    SELECT 1 FROM project_members m
                    WHERE m."ProjectId" = p."Id" AND m."UserId" = p."OwnerId");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_research_projects_users_DeletedByUserId",
                table: "research_projects");

            migrationBuilder.DropTable(
                name: "project_activities");

            migrationBuilder.DropTable(
                name: "project_members");

            migrationBuilder.DropTable(
                name: "project_reviews");

            migrationBuilder.DropIndex(
                name: "IX_research_projects_DeletedByUserId",
                table: "research_projects");

            migrationBuilder.DropIndex(
                name: "IX_research_projects_IsDeleted_OwnerId",
                table: "research_projects");

            migrationBuilder.DropIndex(
                name: "IX_research_projects_OwnerId_Name",
                table: "research_projects");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "research_projects");

            migrationBuilder.DropColumn(
                name: "DeletedByUserId",
                table: "research_projects");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "research_projects");

            migrationBuilder.DropColumn(
                name: "ReviewRound",
                table: "research_projects");

            migrationBuilder.CreateIndex(
                name: "IX_research_projects_OwnerId_Name",
                table: "research_projects",
                columns: new[] { "OwnerId", "Name" },
                unique: true);
        }
    }
}
