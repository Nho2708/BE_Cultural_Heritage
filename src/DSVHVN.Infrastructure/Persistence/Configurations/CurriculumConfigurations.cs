using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Curriculum;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DSVHVN.Infrastructure.Persistence.Configurations;

// Danh mục khối, môn học, môn của khối và chủ đề chương trình môn học (bản gọn). Khối và môn mặc định của mỗi khối nạp sẵn bằng HasData;
// môn của các chủ đề có sẵn được migration thêm danh mục tạo từ dữ liệu cũ. Chủ đề chỉ thuộc môn của khối 6-12 (kiểm ở tầng dịch vụ);
// chủ đề và liên kết với di sản theo slug nạp sẵn bằng chính migration tạo bảng; chủ đề của khối 4, 5 (tiểu học) đã bỏ bằng migration sau.

internal sealed class GradeConfiguration : IEntityTypeConfiguration<Grade>
{
    public void Configure(EntityTypeBuilder<Grade> b)
    {
        b.ToTable("grades", t =>
        {
            t.HasCheckConstraint("CK_grades_id", $"[id] BETWEEN {SchoolClass.MinGrade} AND {SchoolClass.MaxGrade}");
            t.HasCheckConstraint("CK_grades_school_level", "[school_level] BETWEEN 1 AND 3");
        });
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Name).HasMaxLength(20).IsRequired();
        b.Property(x => x.SchoolLevel).IsRequired();

        b.HasData(Enumerable.Range(SchoolClass.MinGrade, SchoolClass.MaxGrade - SchoolClass.MinGrade + 1).Select(g => new Grade
        {
            Id = (byte)g, Name = GradeSubjectRules.GradeName(g), SchoolLevel = (byte)SchoolClass.SchoolLevelOf((byte)g),
        }));
    }
}

internal sealed class SubjectConfiguration : IEntityTypeConfiguration<Subject>
{
    /// <summary>Môn nạp sẵn: mã cố định để môn mặc định của từng khối trỏ tới.</summary>
    public static readonly (int Id, string Name, int SortOrder)[] Seeded =
    [
        (1, GradeSubjectRules.NatureAndSociety, 10),
        (2, GradeSubjectRules.HistoryAndGeography, 20),
        (3, GradeSubjectRules.History, 30),
    ];

    public void Configure(EntityTypeBuilder<Subject> b)
    {
        b.ToTable("subjects");
        b.Property(x => x.Name).HasMaxLength(GradeSubjectRules.SubjectNameMaxLength).IsRequired();
        b.Property(x => x.IsActive).BitWithDefault(true);
        b.Property(x => x.SortOrder).IsRequired();

        // Tên môn không trùng (theo collation Vietnamese_CI_AI: không phân biệt hoa thường và dấu).
        b.HasIndex(x => x.Name).IsPlainUnique("UX_subjects_name");

        b.HasData(Seeded.Select(s => new Subject { Id = s.Id, Name = s.Name, IsActive = true, SortOrder = s.SortOrder }));
    }
}

internal sealed class GradeSubjectConfiguration : IEntityTypeConfiguration<GradeSubject>
{
    public void Configure(EntityTypeBuilder<GradeSubject> b)
    {
        b.ToTable("grade_subjects");
        b.Property(x => x.IsActive).BitWithDefault(true);

        // Mỗi khối có một môn chỉ một lần.
        b.HasIndex(x => new { x.GradeId, x.SubjectId }).IsPlainUnique("UX_grade_subjects_grade_subject");

        b.HasOne(x => x.Grade).WithMany(g => g.Subjects).HasForeignKey(x => x.GradeId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Subject).WithMany(s => s.Grades).HasForeignKey(x => x.SubjectId).IsRequired().OnDelete(DeleteBehavior.Restrict);

        // Môn mặc định của mỗi khối, mã = số khối (khối 1-3 Tự nhiên và Xã hội, 4-9 Lịch sử và Địa lí, 10-12 Lịch sử).
        b.HasData(Enumerable.Range(SchoolClass.MinGrade, SchoolClass.MaxGrade - SchoolClass.MinGrade + 1).Select(g => new GradeSubject
        {
            Id = g, GradeId = (byte)g, IsActive = true,
            SubjectId = SubjectConfiguration.Seeded.Single(s => s.Name == GradeSubjectRules.DefaultSubjectOf(g)).Id,
        }));
    }
}

internal sealed class CurriculumTopicConfiguration : IEntityTypeConfiguration<CurriculumTopic>
{
    public void Configure(EntityTypeBuilder<CurriculumTopic> b)
    {
        b.ToTable("curriculum_topics");
        b.Property(x => x.GroupTitle).HasMaxLength(255).IsRequired();
        b.Property(x => x.Title).HasMaxLength(255).IsRequired();
        b.Property(x => x.Description).HasMaxLength(1000);
        b.Property(x => x.LocalProvince).BitWithDefault(false);
        b.Property(x => x.SortOrder).IsRequired();
        b.Property(x => x.SourceUrl).HasMaxLength(500);
        b.Property(x => x.IsActive).BitWithDefault(true);

        // Mỗi (môn của khối, chủ đề lớn, nội dung) chỉ có một dòng.
        b.HasIndex(x => new { x.GradeSubjectId, x.GroupTitle, x.Title }).IsPlainUnique("UX_curriculum_topics_grade_subject_group_title");

        b.HasOne(x => x.GradeSubject).WithMany().HasForeignKey(x => x.GradeSubjectId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HeritageCurriculumTopicConfiguration : IEntityTypeConfiguration<HeritageCurriculumTopic>
{
    public void Configure(EntityTypeBuilder<HeritageCurriculumTopic> b)
    {
        b.ToTable("heritage_curriculum_topics");
        b.HasKey(x => new { x.HeritageId, x.TopicId });

        b.HasOne(x => x.Heritage).WithMany().HasForeignKey(x => x.HeritageId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        // Xóa chủ đề (chỉ qua CSDL, ứng dụng không xóa cứng) thì xóa liên kết theo.
        b.HasOne(x => x.Topic).WithMany(t => t.Heritages).HasForeignKey(x => x.TopicId).IsRequired().OnDelete(DeleteBehavior.Cascade);
    }
}
