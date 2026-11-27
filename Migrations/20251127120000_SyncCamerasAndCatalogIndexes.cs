using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MonitoraUFF_API.Migrations
{
    /// <summary>
    /// Separa o Id da câmera no banco central do Id do monitor na instância (até aqui eram o
    /// mesmo valor, o que impedia duas instâncias com monitores de mesmo Id), marca câmeras
    /// removidas como inativas e cria os índices usados pela sincronização e pela busca por período.
    /// </summary>
    public partial class SyncCamerasAndCatalogIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ZmMonitorId",
                table: "Cameras",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Cameras",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: true);

            // Preserva o comportamento anterior: as câmeras já cadastradas usavam o próprio Id
            // como Id do monitor na instância.
            migrationBuilder.Sql("UPDATE `Cameras` SET `ZmMonitorId` = `Id`;");

            migrationBuilder.CreateIndex(
                name: "IX_Cameras_ZoneminderInstanceId_ZmMonitorId",
                table: "Cameras",
                columns: new[] { "ZoneminderInstanceId", "ZmMonitorId" },
                unique: true);

            // O índice composto acima já atende à chave estrangeira.
            migrationBuilder.DropIndex(
                name: "IX_Cameras_ZoneminderInstanceId",
                table: "Cameras");

            migrationBuilder.AlterColumn<string>(
                name: "EventId",
                table: "Recordings",
                type: "varchar(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "longtext")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Recordings_CameraId_EventId",
                table: "Recordings",
                columns: new[] { "CameraId", "EventId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recordings_CameraId_StartTime",
                table: "Recordings",
                columns: new[] { "CameraId", "StartTime" });

            migrationBuilder.DropIndex(
                name: "IX_Recordings_CameraId",
                table: "Recordings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Recordings_CameraId",
                table: "Recordings",
                column: "CameraId");

            migrationBuilder.DropIndex(
                name: "IX_Recordings_CameraId_StartTime",
                table: "Recordings");

            migrationBuilder.DropIndex(
                name: "IX_Recordings_CameraId_EventId",
                table: "Recordings");

            migrationBuilder.AlterColumn<string>(
                name: "EventId",
                table: "Recordings",
                type: "longtext",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(32)",
                oldMaxLength: 32)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Cameras_ZoneminderInstanceId",
                table: "Cameras",
                column: "ZoneminderInstanceId");

            migrationBuilder.DropIndex(
                name: "IX_Cameras_ZoneminderInstanceId_ZmMonitorId",
                table: "Cameras");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Cameras");

            migrationBuilder.DropColumn(
                name: "ZmMonitorId",
                table: "Cameras");
        }
    }
}
