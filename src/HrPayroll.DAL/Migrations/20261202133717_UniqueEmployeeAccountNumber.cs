using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrPayroll.DAL.Migrations
{
    /// <inheritdoc />
    public partial class UniqueEmployeeAccountNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Employees_AccountNumber",
                table: "Employees",
                column: "AccountNumber",
                unique: true,
                filter: "[AccountNumber] IS NOT NULL AND [IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Employees_AccountNumber",
                table: "Employees");
        }
    }
}
