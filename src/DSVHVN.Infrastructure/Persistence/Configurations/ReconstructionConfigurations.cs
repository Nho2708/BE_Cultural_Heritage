using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Heritages;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DSVHVN.Infrastructure.Persistence.Configurations;

// Thẩm định sự kiện và hồ sơ dựng mô hình 3D, thêm theo góp ý của hội đồng.

/// <summary>
/// Bảng <c>event_verifications</c>. Xóa sự kiện (cùng giai đoạn của nó) thì CSDL xóa luôn các lần thẩm định (CASCADE); sự kiện đang là căn cứ của hồ sơ dựng 3D thì dịch vụ chặn xóa.
/// </summary>
internal sealed class EventVerificationConfiguration : IEntityTypeConfiguration<EventVerification>
{
    public void Configure(EntityTypeBuilder<EventVerification> b)
    {
        b.ToTable("event_verifications", t => t.HasEnumCheck<EventVerification, VerificationResult>("event_verifications", "result"));
        b.Property(x => x.ReviewerName).HasMaxLength(ReconstructionRules.ReviewerNameMaxLength).IsRequired();
        b.Property(x => x.Result).AsEnumText().IsRequired();
        b.Property(x => x.Note).HasMaxLength(ReconstructionRules.NoteMaxLength);
        b.Property(x => x.CreatedAt).IsRequired();

        b.HasIndex(x => new { x.EventId, x.VerifiedAt }).HasDatabaseName("IX_event_verifications_event_verified_at");

        b.HasOne(x => x.Event).WithMany(e => e.Verifications).HasForeignKey(x => x.EventId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Recorder).WithMany().HasForeignKey(x => x.RecordedBy).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Bảng <c>event_verification_references</c>. Xóa nguồn tham chiếu thì gỡ dòng nối (CASCADE); lần thẩm định và kết quả vẫn giữ.</summary>
internal sealed class EventVerificationReferenceConfiguration : IEntityTypeConfiguration<EventVerificationReference>
{
    public void Configure(EntityTypeBuilder<EventVerificationReference> b)
    {
        b.ToTable("event_verification_references");
        b.HasKey(x => new { x.VerificationId, x.ReferenceId });
        b.HasIndex(x => x.ReferenceId).HasDatabaseName("IX_event_verification_references_reference_id");

        b.HasOne(x => x.Verification).WithMany(v => v.References).HasForeignKey(x => x.VerificationId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Reference).WithMany().HasForeignKey(x => x.ReferenceId).IsRequired().OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// Bảng <c>reconstructions</c>. CHECK: cách dựng, trạng thái; hồ sơ đã xuất bản có thời điểm xuất bản; người duyệt và thời điểm duyệt cùng có hoặc cùng trống.
/// Người duyệt khác người lập do dịch vụ kiểm (hồ sơ xuất bản trước khi có quy tắc này không có người duyệt).
/// </summary>
internal sealed class ReconstructionConfiguration : IEntityTypeConfiguration<Reconstruction>
{
    public void Configure(EntityTypeBuilder<Reconstruction> b)
    {
        b.ToTable("reconstructions", t =>
        {
            t.HasEnumCheck<Reconstruction, ReconstructionMethod>("reconstructions", "method");
            t.HasEnumCheck<Reconstruction, ReconstructionStatus>("reconstructions", "status");
            t.HasCheckConstraint("CK_reconstructions_review",
                "([reviewed_by] IS NULL AND [reviewed_at] IS NULL) OR ([reviewed_by] IS NOT NULL AND [reviewed_at] IS NOT NULL)");
            t.HasCheckConstraint("CK_reconstructions_published_at",
                "[status] <> 'PUBLISHED' OR [published_at] IS NOT NULL");
        });
        b.Property(x => x.Title).HasMaxLength(ReconstructionRules.TitleMaxLength).IsRequired();
        b.Property(x => x.TargetPeriod).HasMaxLength(ReconstructionRules.TargetPeriodMaxLength).IsRequired();
        b.Property(x => x.Method).AsEnumText().IsRequired();
        b.Property(x => x.Status).AsEnumText().IsRequired();
        b.Property(x => x.Note).HasMaxLength(ReconstructionRules.NoteMaxLength);
        b.Property(x => x.StatusNote).HasMaxLength(ReconstructionRules.NoteMaxLength);
        b.Property(x => x.CreatedAt).IsRequired();

        b.HasIndex(x => new { x.HeritageId, x.Status }).HasDatabaseName("IX_reconstructions_heritage_status");
        b.HasIndex(x => x.HeritageModelId).HasDatabaseName("IX_reconstructions_heritage_model_id");

        b.HasOne(x => x.Heritage).WithMany().HasForeignKey(x => x.HeritageId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.HeritageModel).WithMany().HasForeignKey(x => x.HeritageModelId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatedBy).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewedBy).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Bảng <c>reconstruction_events</c>. Sự kiện đang là căn cứ của hồ sơ thì không xóa được (RESTRICT, dịch vụ báo trước).</summary>
internal sealed class ReconstructionEventConfiguration : IEntityTypeConfiguration<ReconstructionEvent>
{
    public void Configure(EntityTypeBuilder<ReconstructionEvent> b)
    {
        b.ToTable("reconstruction_events");
        b.HasKey(x => new { x.ReconstructionId, x.EventId });
        b.HasIndex(x => x.EventId).HasDatabaseName("IX_reconstruction_events_event_id");

        b.HasOne(x => x.Reconstruction).WithMany(r => r.Events).HasForeignKey(x => x.ReconstructionId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Bảng <c>reconstruction_materials</c>. CHECK: loại tư liệu; có tệp hoặc đường dẫn nguồn (ít nhất một).</summary>
internal sealed class ReconstructionMaterialConfiguration : IEntityTypeConfiguration<ReconstructionMaterial>
{
    public void Configure(EntityTypeBuilder<ReconstructionMaterial> b)
    {
        b.ToTable("reconstruction_materials", t =>
        {
            t.HasEnumCheck<ReconstructionMaterial, MaterialType>("reconstruction_materials", "material_type");
            t.HasCheckConstraint("CK_reconstruction_materials_source", "[file_url] IS NOT NULL OR [source_url] IS NOT NULL");
        });
        b.Property(x => x.MaterialType).AsEnumText().IsRequired();
        b.Property(x => x.Title).HasMaxLength(ReconstructionRules.TitleMaxLength).IsRequired();
        b.Property(x => x.FileUrl).HasMaxLength(ReconstructionRules.UrlMaxLength);
        b.Property(x => x.SourceUrl).HasMaxLength(ReconstructionRules.UrlMaxLength);
        b.Property(x => x.SourceName).HasMaxLength(ReconstructionRules.SourceNameMaxLength);
        b.Property(x => x.LicenseName).HasMaxLength(ReconstructionRules.LicenseNameMaxLength);
        b.Property(x => x.Note).HasMaxLength(ReconstructionRules.NoteMaxLength);
        b.Property(x => x.CreatedAt).IsRequired();

        b.HasOne(x => x.Reconstruction).WithMany(r => r.Materials).HasForeignKey(x => x.ReconstructionId).IsRequired().OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Bảng <c>reconstruction_steps</c>. CHECK: trạng thái; bước đã xong có thời điểm xong; thứ tự không trùng trong một hồ sơ.</summary>
internal sealed class ReconstructionStepConfiguration : IEntityTypeConfiguration<ReconstructionStep>
{
    public void Configure(EntityTypeBuilder<ReconstructionStep> b)
    {
        b.ToTable("reconstruction_steps", t =>
        {
            t.HasEnumCheck<ReconstructionStep, StepStatus>("reconstruction_steps", "status");
            t.HasCheckConstraint("CK_reconstruction_steps_completed_at",
                "([status] = 'DONE' AND [completed_at] IS NOT NULL) OR ([status] <> 'DONE' AND [completed_at] IS NULL)");
        });
        b.Property(x => x.Name).HasMaxLength(ReconstructionRules.StepNameMaxLength).IsRequired();
        b.Property(x => x.Status).AsEnumText().IsRequired();
        b.Property(x => x.ResultImageUrl).HasMaxLength(ReconstructionRules.UrlMaxLength);
        b.Property(x => x.Note).HasMaxLength(ReconstructionRules.NoteMaxLength);

        b.HasIndex(x => new { x.ReconstructionId, x.SortOrder }).IsPlainUnique("UX_reconstruction_steps_reconstruction_sort_order");

        b.HasOne(x => x.Reconstruction).WithMany(r => r.Steps).HasForeignKey(x => x.ReconstructionId).IsRequired().OnDelete(DeleteBehavior.Cascade);
    }
}
