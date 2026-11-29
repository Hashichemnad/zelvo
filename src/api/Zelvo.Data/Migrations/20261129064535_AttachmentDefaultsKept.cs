using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <summary>
    /// Task M3 (decision 24 of the Phase 3 plan): the default attachment allowlist gains the camera
    /// types mp4, mov, webm and heic for new tenants only. Tenants that exist now and never saved
    /// Settings → Attachments keep the list they had, written here as their own setting.
    /// </summary>
    public partial class AttachmentDefaultsKept : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO tenant_settings (tenant_id, key, value, updated_at)
                SELECT t.id, 'attachments.policy',
                       '{"maxSizeMb":25,"allowedExtensions":["pdf","png","jpg","jpeg","gif","webp","txt","csv","log","docx","xlsx","pptx","odt","ods","eml","msg","zip"]}'::jsonb,
                       now()
                FROM tenants t
                WHERE NOT EXISTS (SELECT 1 FROM tenant_settings s WHERE s.tenant_id = t.id AND s.key = 'attachments.policy');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The rows written here cannot be told apart from ones saved in Settings later; left as they are.
        }
    }
}
