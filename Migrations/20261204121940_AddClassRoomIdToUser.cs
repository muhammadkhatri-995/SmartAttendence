
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartAttendance.Migrations
{
    public partial class AddClassRoomIdToUser : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Drop old indexes safely
            migrationBuilder.Sql(
                "DROP INDEX IF EXISTS public.\"IX_Teachers_Email\";");

            migrationBuilder.Sql(
                "DROP INDEX IF EXISTS public.\"IX_Teachers_PhoneNumber\";");

            migrationBuilder.Sql(
                "DROP INDEX IF EXISTS public.\"IX_Subjects_SubjectCode\";");

            // Add ClassRoomId to Teachers
            migrationBuilder.AddColumn<int>(
                name: "ClassRoomId",
                table: "Teachers",
                type: "integer",
                nullable: true);

            // Add ClassRoomId to Subjects
            migrationBuilder.AddColumn<int>(
                name: "ClassRoomId",
                table: "Subjects",
                type: "integer",
                nullable: true);

            // Add ClassRoomId to AspNetUsers
            migrationBuilder.AddColumn<int>(
                name: "ClassRoomId",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            // Add CR slot
            migrationBuilder.AddColumn<int>(
                name: "CrSlot",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            // Create indexes
            migrationBuilder.CreateIndex(
                name: "IX_Teachers_ClassRoomId_PhoneNumber",
                table: "Teachers",
                columns: new[] { "ClassRoomId", "PhoneNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subjects_ClassRoomId_SubjectCode",
                table: "Subjects",
                columns: new[] { "ClassRoomId", "SubjectCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_ClassRoomId_CrSlot",
                table: "AspNetUsers",
                columns: new[] { "ClassRoomId", "CrSlot" },
                unique: true);

            // Validate CR slot
            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_CrSlot",
                table: "AspNetUsers",
                sql: "\"CrSlot\" IS NULL OR (\"CrSlot\" IN (1, 2) AND \"ClassRoomId\" IS NOT NULL)");

            // Add foreign keys
            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_ClassRooms_ClassRoomId",
                table: "AspNetUsers",
                column: "ClassRoomId",
                principalTable: "ClassRooms",
                principalColumn: "ClassRoomId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Subjects_ClassRooms_ClassRoomId",
                table: "Subjects",
                column: "ClassRoomId",
                principalTable: "ClassRooms",
                principalColumn: "ClassRoomId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Teachers_ClassRooms_ClassRoomId",
                table: "Teachers",
                column: "ClassRoomId",
                principalTable: "ClassRooms",
                principalColumn: "ClassRoomId",
                onDelete: ReferentialAction.Restrict);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Drop foreign keys
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_ClassRooms_ClassRoomId",
                table: "AspNetUsers");

            migrationBuilder.DropForeignKey(
                name: "FK_Subjects_ClassRooms_ClassRoomId",
                table: "Subjects");

            migrationBuilder.DropForeignKey(
                name: "FK_Teachers_ClassRooms_ClassRoomId",
                table: "Teachers");

            // Drop indexes
            migrationBuilder.DropIndex(
                name: "IX_Teachers_ClassRoomId_PhoneNumber",
                table: "Teachers");

            migrationBuilder.DropIndex(
                name: "IX_Subjects_ClassRoomId_SubjectCode",
                table: "Subjects");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_ClassRoomId_CrSlot",
                table: "AspNetUsers");

            // Drop constraint
            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_CrSlot",
                table: "AspNetUsers");

            // Remove columns
            migrationBuilder.DropColumn(
                name: "ClassRoomId",
                table: "Teachers");

            migrationBuilder.DropColumn(
                name: "ClassRoomId",
                table: "Subjects");

            migrationBuilder.DropColumn(
                name: "ClassRoomId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "CrSlot",
                table: "AspNetUsers");

            // Restore original indexes
            migrationBuilder.CreateIndex(
                name: "IX_Teachers_Email",
                table: "Teachers",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Teachers_PhoneNumber",
                table: "Teachers",
                column: "PhoneNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subjects_SubjectCode",
                table: "Subjects",
                column: "SubjectCode",
                unique: true);
        }
    }
}
