using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Identity;
using Zelvo.Data.Library;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data;

/// <summary>The integration library of connector packages (module 27, task X3).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Imported connector packages, every version.</summary>
    public DbSet<LibraryPackage> LibraryPackages => Set<LibraryPackage>();

    /// <summary>Package keys installed in the tenant.</summary>
    public DbSet<LibraryInstall> LibraryInstalls => Set<LibraryInstall>();

    /// <summary>What installed packages made.</summary>
    public DbSet<LibraryItem> LibraryItems => Set<LibraryItem>();

    private static void ConfigureLibrary(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LibraryPackage>(package =>
        {
            package.ToTable("library_packages", table =>
            {
                table.HasCheckConstraint("ck_library_packages_status", EnumCheck("status", Enum.GetNames<LibraryPackageStatus>()));
                table.HasCheckConstraint("ck_library_packages_key", "key ~ '^[a-z][a-z0-9-]{1,39}$'");
                table.HasCheckConstraint("ck_library_packages_declaration", "jsonb_typeof(declaration) = 'object'");
                table.HasCheckConstraint("ck_library_packages_content", "jsonb_typeof(content) = 'object'");
                table.HasCheckConstraint("ck_library_packages_choices", "jsonb_typeof(choices) = 'object'");
            });
            package.HasKey(p => p.Id);
            package.Property(p => p.Id).ValueGeneratedNever();
            package.HasOne<Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Restrict);
            package.HasOne<UserAccount>().WithMany().HasForeignKey(p => p.ImportedById).OnDelete(DeleteBehavior.SetNull);
            package.HasOne<UserAccount>().WithMany().HasForeignKey(p => p.DecidedById).OnDelete(DeleteBehavior.SetNull);
            package.Property(p => p.Key).HasMaxLength(LibraryPackage.KeyMaxLength);
            package.Property(p => p.Version).HasMaxLength(20);
            package.Property(p => p.Publisher).HasMaxLength(100);
            package.Property(p => p.SignedBy).HasMaxLength(64);
            package.Property(p => p.FileName).HasMaxLength(LibraryPackage.FileNameMaxLength);
            package.Property(p => p.Sha256).HasMaxLength(64);
            package.ConfigureLocalizedText(p => p.Name, "name", 200);
            package.ConfigureLocalizedText(p => p.Description, "description", 2000);
            package.Property(p => p.Declaration).HasColumnType("jsonb");
            package.Property(p => p.Content).HasColumnType("jsonb");
            package.Property(p => p.Choices).HasColumnType("jsonb");
            package.Property(p => p.Result).HasColumnType("jsonb");
            package.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            package.Property(p => p.RowVersion).IsRowVersion();
            package.HasIndex(p => new { p.TenantId, p.Key, p.Status });
            package.HasIndex(p => p.ImportedById);
            package.HasIndex(p => p.DecidedById);
        });

        modelBuilder.Entity<LibraryInstall>(install =>
        {
            install.ToTable("library_installs", table =>
            {
                table.HasCheckConstraint("ck_library_installs_status", EnumCheck("status", Enum.GetNames<LibraryInstallStatus>()));
                table.HasCheckConstraint("ck_library_installs_settings", "jsonb_typeof(settings) = 'object'");
            });
            install.HasKey(i => i.Id);
            install.Property(i => i.Id).ValueGeneratedNever();
            install.HasOne<Tenant>().WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Restrict);
            install.HasOne<LibraryPackage>().WithMany().HasForeignKey(i => i.PackageId).OnDelete(DeleteBehavior.Restrict);
            install.HasOne<UserAccount>().WithMany().HasForeignKey(i => i.ConfiguredById).OnDelete(DeleteBehavior.SetNull);
            install.Property(i => i.Key).HasMaxLength(LibraryPackage.KeyMaxLength);
            install.Property(i => i.Settings).HasColumnType("jsonb");
            install.Property(i => i.Status).HasConversion<string>().HasMaxLength(30);
            install.Property(i => i.Version).IsRowVersion();
            install.HasIndex(i => new { i.TenantId, i.Key }).IsUnique();
            install.HasIndex(i => i.PackageId);
            install.HasIndex(i => i.ConfiguredById);
        });

        modelBuilder.Entity<LibraryItem>(item =>
        {
            item.ToTable("library_items", table => table.HasCheckConstraint("ck_library_items_kind", EnumCheck("kind", Enum.GetNames<LibraryItemKind>())));
            item.HasKey(i => new { i.TenantId, i.PackageKey, i.Kind, i.ItemKey });
            item.HasOne<Tenant>().WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Restrict);
            item.Property(i => i.PackageKey).HasMaxLength(LibraryPackage.KeyMaxLength);
            item.Property(i => i.ItemKey).HasMaxLength(40);
            item.Property(i => i.Kind).HasConversion<string>().HasMaxLength(20);
            item.HasIndex(i => i.EntityId);
        });
    }
}
