using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Heritages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DSVHVN.Infrastructure.Persistence.Configurations;

/// <summary>Bảng <c>heritage_reviews</c>: mỗi phiên bản nội dung có tối đa một lượt cho mỗi loại thẩm định.</summary>
internal sealed class HeritageReviewConfiguration : IEntityTypeConfiguration<HeritageReview>
{
    public void Configure(EntityTypeBuilder<HeritageReview> b)
    {
        b.ToTable("heritage_reviews", t =>
        {
            t.HasEnumCheck<HeritageReview, HeritageReviewKind>("heritage_reviews", "kind");
            t.HasEnumCheck<HeritageReview, HeritageReviewDecision>("heritage_reviews", "decision");
            t.HasCheckConstraint("CK_heritage_reviews_reason", "[decision] = 'APPROVED' OR [reason] IS NOT NULL");
        });
        b.Property(x => x.Kind).AsEnumText().IsRequired();
        b.Property(x => x.Decision).AsEnumText().IsRequired();
        b.Property(x => x.Reason).HasMaxLength(1000);
        b.Property(x => x.ReviewerUnit).HasMaxLength(255).IsRequired();
        b.HasIndex(x => new { x.HeritageId, x.Version, x.Kind }).IsPlainUnique("UX_heritage_reviews_heritage_version_kind");
        b.HasIndex(x => x.ReviewedBy).HasDatabaseName("IX_heritage_reviews_reviewed_by");

        b.HasOne(x => x.Heritage).WithMany().HasForeignKey(x => x.HeritageId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewedBy).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Bảng <c>heritage_teaching_approvals</c>: khóa chính (di sản, phiên bản, cấp học).</summary>
internal sealed class HeritageTeachingApprovalConfiguration : IEntityTypeConfiguration<HeritageTeachingApproval>
{
    public void Configure(EntityTypeBuilder<HeritageTeachingApproval> b)
    {
        b.ToTable("heritage_teaching_approvals", t => t.HasCheckConstraint("CK_heritage_teaching_approvals_level", "[level] BETWEEN 1 AND 3"));
        b.HasKey(x => new { x.HeritageId, x.Version, x.Level });
        b.HasIndex(x => x.ApprovedBy).HasDatabaseName("IX_heritage_teaching_approvals_approved_by");

        b.HasOne(x => x.Heritage).WithMany().HasForeignKey(x => x.HeritageId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Approver).WithMany().HasForeignKey(x => x.ApprovedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
