using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Curriculum;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DSVHVN.Infrastructure.Persistence.Configurations;

// Nhóm Lớp / Học sinh của CSDL v3.

internal sealed class SchoolClassConfiguration : IEntityTypeConfiguration<SchoolClass>
{
    public void Configure(EntityTypeBuilder<SchoolClass> b)
    {
        b.ToTable("classes", t => t.HasCheckConstraint("CK_classes_grade",
            $"[grade] BETWEEN {SchoolClass.MinGrade} AND {SchoolClass.MaxGrade}"));
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Grade).IsRequired();

        // Khối là khóa ngoại tới danh mục khối (khóa chính của grades chính là số khối); năm học là khóa ngoại tới năm học của trường.
        b.HasOne<Grade>().WithMany().HasForeignKey(x => x.Grade).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SchoolYear).WithMany().HasForeignKey(x => x.SchoolYearId).IsRequired().OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SchoolYearConfiguration : IEntityTypeConfiguration<SchoolYear>
{
    /// <summary>
    /// Tên năm học YYYY-YYYY với năm sau = năm trước + 1. Viết bằng SUBSTRING và CAST để chạy được trên cả SQL Server và SQLite (kiểm thử);
    /// CASE lồng nhau bảo đảm chỉ đổi sang số khi tên đúng mẫu 4 chữ số - 4 chữ số (SQLite so mẫu bằng GLOB, SQL Server bằng LIKE, chọn ở <see cref="AppDbContext"/>).
    /// </summary>
    public static string NameCheckSql(bool sqlServer)
    {
        var pattern = sqlServer
            ? "[name] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9][0-9][0-9]'"
            : "[name] GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9][0-9][0-9]'";
        return $"CASE WHEN {pattern} THEN CASE WHEN CAST(SUBSTRING([name], 6, 4) AS int) = CAST(SUBSTRING([name], 1, 4) AS int) + 1 THEN 1 ELSE 0 END ELSE 0 END = 1";
    }

    public void Configure(EntityTypeBuilder<SchoolYear> b)
    {
        b.ToTable("school_years", t =>
        {
            t.HasEnumCheck<SchoolYear, SchoolYearStatus>("school_years", "status");
            t.HasCheckConstraint("CK_school_years_name", NameCheckSql(sqlServer: true));
            t.HasCheckConstraint("CK_school_years_dates", "[end_date] > [start_date]");
        });
        b.Property(x => x.Name).HasMaxLength(SchoolYearPolicy.NameMaxLength).IsRequired();
        b.Property(x => x.StartDate).IsRequired();
        b.Property(x => x.EndDate).IsRequired();
        b.Property(x => x.Status).AsEnumText().IsRequired();

        // Mỗi trường một năm học cùng tên.
        b.HasIndex(x => new { x.OrganizationId, x.Name }).IsPlainUnique("UX_school_years_organization_name");

        b.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.ToTable("students");
        b.Property(x => x.StudentCode).HasMaxLength(20);
        b.Property(x => x.FullName).HasMaxLength(255);
        b.Property(x => x.IsActive).BitWithDefault(true);

        // Mỗi tài khoản đúng một học sinh (quan hệ một-một nhờ không trùng); mã học sinh không trùng toàn hệ thống,
        // không lọc deleted_at nên mã không bao giờ được cấp lại.
        b.HasIndex(x => x.UserId).IsPlainUnique("UX_students_user_id");
        b.HasIndex(x => x.StudentCode).IsPlainUnique("UX_students_student_code");

        b.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EnrollmentConfiguration : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> b)
    {
        b.ToTable("enrollments", t =>
        {
            t.HasEnumCheck<Enrollment, EnrollmentStatus>("enrollments", "status");
            t.HasCheckConstraint("CK_enrollments_left_after_enrolled", "[left_at] IS NULL OR [left_at] >= [enrolled_at]");
        });
        b.Property(x => x.EnrolledAt).IsRequired();
        b.Property(x => x.Status).AsEnumText().IsRequired();

        // Mỗi học sinh một ghi danh cho mỗi lớp; tối đa một ghi danh đang học (lớp hiện tại).
        b.HasIndex(x => new { x.StudentId, x.ClassId }).IsPlainUnique("UX_enrollments_student_class");
        b.HasIndex(x => x.StudentId).IsUnique().HasFilter("[status] = 'ACTIVE'").HasDatabaseName("UX_enrollments_student_active");
        b.HasIndex(x => new { x.ClassId, x.Status }).HasDatabaseName("IX_enrollments_class_status");

        b.HasOne(x => x.Student).WithMany(s => s.Enrollments).HasForeignKey(x => x.StudentId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Class).WithMany(c => c.Enrollments).HasForeignKey(x => x.ClassId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TeachingAssignmentConfiguration : IEntityTypeConfiguration<TeachingAssignment>
{
    public void Configure(EntityTypeBuilder<TeachingAssignment> b)
    {
        b.ToTable("teaching_assignments");
        b.Property(x => x.AssignedAt).IsRequired();

        // Mỗi môn của lớp một giáo viên.
        b.HasIndex(x => new { x.ClassId, x.GradeSubjectId }).IsPlainUnique("UX_teaching_assignments_class_grade_subject");
        b.HasIndex(x => x.TeacherId).HasDatabaseName("IX_teaching_assignments_teacher_id");

        b.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Class).WithMany(c => c.TeachingAssignments).HasForeignKey(x => x.ClassId).IsRequired().OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.GradeSubject).WithMany().HasForeignKey(x => x.GradeSubjectId).IsRequired().OnDelete(DeleteBehavior.Restrict);
    }
}
