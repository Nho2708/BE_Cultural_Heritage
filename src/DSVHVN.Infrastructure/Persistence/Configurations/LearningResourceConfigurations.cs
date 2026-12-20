using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Resources;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DSVHVN.Infrastructure.Persistence.Configurations;

// Học liệu (ảnh, âm thanh, video, mô hình 3D) cho câu hỏi và phần bài học, thêm theo góp ý của hội đồng.

/// <summary>
/// Bảng <c>learning_resources</c>. CHECK bảo đảm: đúng một nguồn (media, mô hình 3D, tệp tải lên); mô hình 3D khi và chỉ khi nguồn là mô hình 3D;
/// ảnh và mô hình 3D có chữ thay thế; đoạn phát chỉ ở âm thanh, video và bắt đầu nhỏ hơn kết thúc; góc nhìn chỉ ở mô hình 3D.
/// Loại của dòng <c>media</c> phải khớp loại học liệu và mô hình phải đang xuất bản: hai điều này nằm ở bảng khác nên dịch vụ kiểm.
/// </summary>
internal sealed class LearningResourceConfiguration : IEntityTypeConfiguration<LearningResource>
{
    public void Configure(EntityTypeBuilder<LearningResource> b)
    {
        b.ToTable("learning_resources", t =>
        {
            t.HasEnumCheck<LearningResource, LearningResourceType>("learning_resources", "resource_type");
            t.HasCheckConstraint("CK_learning_resources_one_source",
                "(CASE WHEN [media_id] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [heritage_model_id] IS NULL THEN 0 ELSE 1 END)"
                + " + (CASE WHEN [file_url] IS NULL THEN 0 ELSE 1 END) = 1");
            t.HasCheckConstraint("CK_learning_resources_model_source",
                "([resource_type] = 'MODEL_3D' AND [heritage_model_id] IS NOT NULL) OR ([resource_type] <> 'MODEL_3D' AND [heritage_model_id] IS NULL)");
            t.HasCheckConstraint("CK_learning_resources_alt_text",
                "[resource_type] NOT IN ('IMAGE', 'MODEL_3D') OR [alt_text] IS NOT NULL");
            t.HasCheckConstraint("CK_learning_resources_clip",
                "([start_second] IS NULL AND [end_second] IS NULL) OR ([resource_type] IN ('AUDIO', 'VIDEO')"
                + " AND ([start_second] IS NULL OR [start_second] >= 0) AND ([end_second] IS NULL OR [end_second] > 0)"
                + " AND ([start_second] IS NULL OR [end_second] IS NULL OR [start_second] < [end_second]))");
            t.HasCheckConstraint("CK_learning_resources_camera_orbit",
                "[camera_orbit] IS NULL OR [resource_type] = 'MODEL_3D'");
        });
        b.Property(x => x.ResourceType).AsEnumText().IsRequired();
        b.Property(x => x.FileUrl).HasMaxLength(LearningResourceRules.UrlMaxLength);
        b.Property(x => x.Title).HasMaxLength(LearningResourceRules.TitleMaxLength).IsRequired();
        b.Property(x => x.AltText).HasMaxLength(LearningResourceRules.AltTextMaxLength);
        b.Property(x => x.Credit).HasMaxLength(LearningResourceRules.CreditMaxLength);
        b.Property(x => x.CameraOrbit).HasMaxLength(LearningResourceRules.CameraOrbitMaxLength);
        b.Property(x => x.CreatedAt).IsRequired();

        b.HasIndex(x => new { x.OrganizationId, x.DeletedAt }).HasDatabaseName("IX_learning_resources_organization");
        b.HasIndex(x => x.MediaId).HasDatabaseName("IX_learning_resources_media_id");
        b.HasIndex(x => x.HeritageModelId).HasDatabaseName("IX_learning_resources_heritage_model_id");

        b.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Media).WithMany().HasForeignKey(x => x.MediaId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.HeritageModel).WithMany().HasForeignKey(x => x.HeritageModelId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatedBy).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Bảng <c>question_resources</c>: thứ tự 1-3 và không trùng thứ tự trong một câu, nên một câu có tối đa 3 học liệu.</summary>
internal sealed class QuestionResourceConfiguration : IEntityTypeConfiguration<QuestionResource>
{
    public void Configure(EntityTypeBuilder<QuestionResource> b)
    {
        b.ToTable("question_resources", t => t.HasCheckConstraint("CK_question_resources_sort_order",
            $"[sort_order] BETWEEN 1 AND {LearningResourceRules.MaxPerQuestion}"));
        b.HasKey(x => new { x.QuestionId, x.ResourceId });
        b.HasIndex(x => new { x.QuestionId, x.SortOrder }).IsPlainUnique("UX_question_resources_question_sort_order");
        b.HasIndex(x => x.ResourceId).HasDatabaseName("IX_question_resources_resource_id");

        b.HasOne(x => x.Question).WithMany(q => q.Resources).HasForeignKey(x => x.QuestionId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Resource).WithMany().HasForeignKey(x => x.ResourceId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Bảng <c>lesson_section_resources</c>: thứ tự 1-3 và không trùng thứ tự trong một phần. Phần bài học được dựng lại mỗi lần lưu bài, nên xóa phần thì
/// CSDL xóa luôn dòng nối (CASCADE); học liệu thì giữ.
/// </summary>
internal sealed class LessonSectionResourceConfiguration : IEntityTypeConfiguration<LessonSectionResource>
{
    public void Configure(EntityTypeBuilder<LessonSectionResource> b)
    {
        b.ToTable("lesson_section_resources", t => t.HasCheckConstraint("CK_lesson_section_resources_sort_order",
            $"[sort_order] BETWEEN 1 AND {LearningResourceRules.MaxPerSection}"));
        b.HasKey(x => new { x.SectionId, x.ResourceId });
        b.HasIndex(x => new { x.SectionId, x.SortOrder }).IsPlainUnique("UX_lesson_section_resources_section_sort_order");
        b.HasIndex(x => x.ResourceId).HasDatabaseName("IX_lesson_section_resources_resource_id");

        b.HasOne(x => x.Section).WithMany(s => s.Resources).HasForeignKey(x => x.SectionId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Resource).WithMany().HasForeignKey(x => x.ResourceId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}
