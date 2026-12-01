using Microsoft.EntityFrameworkCore;
using TableMint.Application.Formulas;

namespace TableMint.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options)
{
    /// <summary>簽核觸發規則執行期間暫時不受簽核鎖限制的資料（見 IRecordRepository.ExemptFromApprovalLock）。</summary>
    internal HashSet<Guid> ApprovalExemptions { get; } = [];

    internal DbSet<WorkspaceRow> Workspaces => Set<WorkspaceRow>();

    internal DbSet<WorkspaceMemberRow> WorkspaceMembers => Set<WorkspaceMemberRow>();

    internal DbSet<WorkspaceInvitationRow> WorkspaceInvitations => Set<WorkspaceInvitationRow>();

    internal DbSet<TableRow> Tables => Set<TableRow>();

    internal DbSet<FieldRow> Fields => Set<FieldRow>();

    internal DbSet<RecordRow> Records => Set<RecordRow>();

    internal DbSet<RecordChangeRow> RecordChanges => Set<RecordChangeRow>();

    internal DbSet<FieldPresetRow> FieldPresets => Set<FieldPresetRow>();

    internal DbSet<JobRoleRow> JobRoles => Set<JobRoleRow>();

    internal DbSet<MemberJobRoleRow> MemberJobRoles => Set<MemberJobRoleRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TransferReceiptRow>(b =>
        {
            b.ToTable("transfer_receipts");
            b.HasKey(r => new { r.TenantId, r.OperationId });
            b.Property(r => r.Kind).HasMaxLength(20);
            b.Property(r => r.RequestHash).HasMaxLength(64);
        });
        modelBuilder.Entity<DashboardRow>(b =>
        {
            b.ToTable("dashboards"); b.HasKey(d => d.Id);
            b.Property(d => d.Name).HasMaxLength(100); b.Property(d => d.Widgets).HasColumnType("jsonb");
            b.Property(d => d.Version).IsConcurrencyToken(); b.HasIndex(d => d.TenantId);
            b.Property(d => d.RoleIds).HasColumnType("uuid[]");
        });
        modelBuilder.Entity<JobRoleRow>(b =>
        {
            b.ToTable("job_roles"); b.HasKey(r => r.Id);
            b.Property(r => r.Name).HasMaxLength(50); b.Property(r => r.Version).IsConcurrencyToken();
            b.HasIndex(r => new { r.TenantId, r.Name }).IsUnique();
            b.HasOne<WorkspaceRow>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<MemberJobRoleRow>(b =>
        {
            b.ToTable("workspace_member_job_roles"); b.HasKey(m => new { m.WorkspaceId, m.UserId, m.JobRoleId });
            b.Property(m => m.UserId).HasMaxLength(200);
            b.HasIndex(m => m.JobRoleId);
            b.HasOne<WorkspaceMemberRow>().WithMany().HasForeignKey(m => new { m.WorkspaceId, m.UserId }).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<JobRoleRow>().WithMany().HasForeignKey(m => m.JobRoleId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AutomationRuleRow>(b =>
        {
            b.ToTable("automation_rules"); b.HasKey(r => r.Id);
            b.Property(r => r.Name).HasMaxLength(200); b.Property(r => r.Definition).HasColumnType("jsonb");
            b.Property(r => r.Version).IsConcurrencyToken(); b.HasIndex(r => new { r.TenantId, r.TableId });
        });
        modelBuilder.Entity<InboxSettingsRow>(b =>
        {
            b.ToTable("inbox_settings"); b.HasKey(r => r.TenantId);
            b.Property(r => r.Definition).HasColumnType("jsonb");
            b.HasOne<WorkspaceRow>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<InboxItemRow>(b =>
        {
            b.ToTable("inbox_items"); b.HasKey(r => r.Id);
            b.Property(r => r.Source).HasMaxLength(100); b.Property(r => r.Text).HasMaxLength(4000);
            b.Property(r => r.Status).HasMaxLength(20);
            b.Property(r => r.Proposal).HasColumnType("jsonb"); b.Property(r => r.Written).HasColumnType("jsonb");
            b.Property(r => r.CreatedBy).HasMaxLength(200); b.Property(r => r.ResolvedBy).HasMaxLength(200);
            b.Property(r => r.Version).IsConcurrencyToken();
            b.HasIndex(r => new { r.TenantId, r.CreatedAt });
            b.HasOne<WorkspaceRow>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<InboxAliasRuleRow>(b =>
        {
            b.ToTable("inbox_alias_rules"); b.HasKey(r => r.Id);
            b.Property(r => r.Term).HasMaxLength(50); b.Property(r => r.CreatedBy).HasMaxLength(200);
            b.HasIndex(r => r.TenantId);
            b.HasOne<WorkspaceRow>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RecordChangeRow>(b =>
        {
            b.ToTable("record_changes"); b.HasKey(r => r.Id);
            b.Property(r => r.Kind).HasMaxLength(20); b.Property(r => r.Source).HasMaxLength(20);
            b.Property(r => r.ActorId).HasMaxLength(200); b.Property(r => r.ActorName).HasMaxLength(200);
            b.Property(r => r.Changes).HasColumnType("jsonb"); b.Property(r => r.SourceRef).HasMaxLength(100);
            b.HasIndex(r => new { r.TenantId, r.TableId, r.RecordId, r.At });
        });
        modelBuilder.Entity<AutomationLogRow>(b =>
        {
            b.ToTable("automation_logs"); b.HasKey(r => r.Id);
            b.Property(r => r.Outcome).HasMaxLength(20); b.Property(r => r.Error).HasMaxLength(2000);
            b.HasIndex(r => new { r.TenantId, r.TableId, r.At });
        });
        modelBuilder.Entity<SavedViewRow>(builder =>
        {
            builder.ToTable("views");
            builder.HasKey(v => v.Id);
            builder.Property(v => v.Name).HasMaxLength(200);
            builder.Property(v => v.Definition).HasColumnType("jsonb");
            builder.Property(v => v.Version).IsConcurrencyToken();
            builder.HasIndex(v => new { v.TenantId, v.TableId });
            builder.HasOne<TableRow>().WithMany().HasForeignKey(v => v.TableId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<WorkspaceRow>(builder =>
        {
            builder.ToTable("workspaces");
            builder.HasKey(workspace => workspace.Id);
            builder.Property(workspace => workspace.Name).HasMaxLength(200);
            builder.Property(workspace => workspace.PersonalOwnerUserId).HasMaxLength(200);
            builder.HasIndex(workspace => workspace.PersonalOwnerUserId).IsUnique();
            builder.Property(workspace => workspace.DeletedByUserId).HasMaxLength(200);
        });

        modelBuilder.Entity<WorkspaceMemberRow>(builder =>
        {
            builder.ToTable("workspace_members");
            builder.HasKey(member => new { member.WorkspaceId, member.UserId });
            builder.Property(member => member.UserId).HasMaxLength(200);
            builder.Property(member => member.Role).HasMaxLength(20);
            builder.Property(member => member.DisplayName).HasMaxLength(200);
            builder.HasIndex(member => member.UserId);
            builder.HasOne<WorkspaceRow>()
                .WithMany()
                .HasForeignKey(member => member.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WorkspaceInvitationRow>(builder =>
        {
            builder.ToTable("workspace_invitations");
            builder.HasKey(invitation => invitation.Id);
            builder.Property(invitation => invitation.Role).HasMaxLength(20);
            builder.Property(invitation => invitation.TokenHash).HasMaxLength(64);
            builder.Property(invitation => invitation.CreatedByUserId).HasMaxLength(200);
            builder.Property(invitation => invitation.AcceptedByUserId).HasMaxLength(200);
            builder.Property(invitation => invitation.Note).HasMaxLength(60);
            builder.HasIndex(invitation => invitation.TokenHash).IsUnique();
            builder.HasIndex(invitation => invitation.WorkspaceId);
            builder.HasOne<WorkspaceRow>()
                .WithMany()
                .HasForeignKey(invitation => invitation.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TableRow>(builder =>
        {
            builder.ToTable("tables");
            builder.HasKey(table => table.Id);
            builder.Property(table => table.Name).HasMaxLength(200);
            builder.Property(table => table.FormLayout).HasColumnType("jsonb");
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
            builder.Property(record => record.Approval).HasColumnType("jsonb");
            builder.Property(record => record.Version).IsConcurrencyToken();
            builder.HasIndex(record => new
            {
                record.TenantId,
                record.TableId,
                record.Id,
            });
            // JsonContains 等值篩選走 @>，GIN 讓單張表資料變多時不必掃全部 jsonb。
            builder.HasIndex(record => record.Data)
                .HasMethod("gin")
                .HasDatabaseName("IX_records_Data");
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
            builder.Property(field => field.Expression).HasMaxLength(FormulaExpression.MaxLength);
            builder.Property(field => field.SelectOptions).HasColumnType("jsonb");
            builder.Property(field => field.RollupOptions).HasColumnType("jsonb");
            builder.HasIndex(field => new { field.TableId, field.FieldKey })
                .IsUnique();
            builder.HasOne<TableRow>()
                .WithMany()
                .HasForeignKey(field => field.TableId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<TableRow>()
                .WithMany()
                .HasForeignKey(field => field.LinkedTableId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(field => field.LinkedTableId);
            builder.HasOne<FieldRow>()
                .WithMany()
                .HasForeignKey(field => field.LookupSourceFieldId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(field => field.LookupSourceFieldId);
            builder.HasOne<FieldRow>()
                .WithMany()
                .HasForeignKey(field => field.RollupLinkFieldId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(field => field.RollupLinkFieldId);
            builder.HasOne<FieldRow>()
                .WithMany()
                .HasForeignKey(field => field.RollupSourceFieldId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(field => field.RollupSourceFieldId);
        });

        modelBuilder.Entity<FieldPresetRow>(builder =>
        {
            builder.ToTable("field_presets");
            builder.HasKey(preset => preset.Id);
            builder.Property(preset => preset.Label).HasMaxLength(200);
            builder.Property(preset => preset.Options).HasColumnType("jsonb");
            builder.HasIndex(preset => new { preset.WorkspaceId, preset.CreatedAt });
            builder.HasOne<WorkspaceRow>()
                .WithMany()
                .HasForeignKey(preset => preset.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
