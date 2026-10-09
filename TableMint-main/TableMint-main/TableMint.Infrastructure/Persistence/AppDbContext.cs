using Microsoft.EntityFrameworkCore;

namespace TableMint.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options)
{
    internal DbSet<WorkspaceRow> Workspaces => Set<WorkspaceRow>();

    internal DbSet<WorkspaceMemberRow> WorkspaceMembers => Set<WorkspaceMemberRow>();

    internal DbSet<TableRow> Tables => Set<TableRow>();

    internal DbSet<FieldRow> Fields => Set<FieldRow>();

    internal DbSet<RecordRow> Records => Set<RecordRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WorkspaceRow>(builder =>
        {
            builder.ToTable("workspaces");
            builder.HasKey(workspace => workspace.Id);
            builder.Property(workspace => workspace.Name).HasMaxLength(200);
            builder.Property(workspace => workspace.PersonalOwnerUserId).HasMaxLength(200);
            builder.HasIndex(workspace => workspace.PersonalOwnerUserId).IsUnique();
        });

        modelBuilder.Entity<WorkspaceMemberRow>(builder =>
        {
            builder.ToTable("workspace_members");
            builder.HasKey(member => new { member.WorkspaceId, member.UserId });
            builder.Property(member => member.UserId).HasMaxLength(200);
            builder.Property(member => member.Role).HasMaxLength(20);
            builder.HasIndex(member => member.UserId);
            builder.HasOne<WorkspaceRow>()
                .WithMany()
                .HasForeignKey(member => member.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TableRow>(builder =>
        {
            builder.ToTable("tables");
            builder.HasKey(table => table.Id);
            builder.Property(table => table.Name).HasMaxLength(200);
            builder.Property(table => table.Version).IsConcurrencyToken();
            builder.HasIndex(table => new { table.TenantId, table.Id });
            builder.HasOne<WorkspaceRow>()
                .WithMany()
                .HasForeignKey(table => table.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RecordRow>(builder =>
        {
            builder.ToTable("records");
            builder.HasKey(record => record.Id);
            builder.Property(record => record.Data).HasColumnType("jsonb");
            builder.Property(record => record.Version).IsConcurrencyToken();
            builder.HasIndex(record => new
            {
                record.TenantId,
                record.TableId,
                record.Id,
            });
            builder.HasOne<TableRow>()
                .WithMany()
                .HasForeignKey(record => record.TableId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FieldRow>(builder =>
        {
            builder.ToTable("fields");
            builder.HasKey(field => field.Id);
            builder.Property(field => field.FieldKey).HasMaxLength(100);
            builder.Property(field => field.Label).HasMaxLength(200);
            builder.Property(field => field.SelectOptions).HasColumnType("jsonb");
            builder.HasIndex(field => new { field.TableId, field.FieldKey })
                .IsUnique();
            builder.HasOne<TableRow>()
                .WithMany()
                .HasForeignKey(field => field.TableId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
