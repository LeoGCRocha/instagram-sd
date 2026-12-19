using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Instagram.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFollowerCountAndIsFamous : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "follower_count",
                table: "users",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "is_famous",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_follower_count_not_negative",
                table: "users",
                sql: "follower_count >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_users_follower_count_not_negative",
                table: "users");

            migrationBuilder.DropColumn(
                name: "follower_count",
                table: "users");

            migrationBuilder.DropColumn(
                name: "is_famous",
                table: "users");
        }
    }
}
