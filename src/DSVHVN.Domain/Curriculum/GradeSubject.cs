using DSVHVN.Domain.Common;

namespace DSVHVN.Domain.Curriculum;

/// <summary>
/// Bảng <c>grades</c>: danh mục khối lớp 1-12. Khóa chính chính là số khối (tinyint, không tự tăng) nên cột <c>classes.grade</c> cũ
/// trở thành khóa ngoại mà không phải đổi dữ liệu. Nạp sẵn đủ 12 dòng, không có màn hình sửa.
/// </summary>
public class Grade
{
    /// <summary>Số khối 1-12.</summary>
    public byte Id { get; set; }

    /// <summary>Tên hiển thị, ví dụ "Khối 6".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Cấp học 1, 2 hoặc 3 của khối (khối 1-5 cấp 1, 6-9 cấp 2, 10-12 cấp 3).</summary>
    public byte SchoolLevel { get; set; }

    public ICollection<GradeSubject> Subjects { get; set; } = [];
}

/// <summary>
/// Bảng <c>subjects</c>: môn học theo đúng tên trong văn bản chương trình (ví dụ "Lịch sử và Địa lí", "Lịch sử"). Tên không trùng
/// (không phân biệt hoa thường và dấu). Không xóa cứng: môn ngừng dùng (<see cref="IsActive"/> = false) ẩn khỏi danh mục của giáo viên.
/// </summary>
public class Subject : IHasCreatedAt, IHasUpdatedAt
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Còn dùng không. bit NOT NULL DEFAULT 1.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Thứ tự hiển thị trong danh mục.</summary>
    public int SortOrder { get; set; }

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public ICollection<GradeSubject> Grades { get; set; } = [];
}

/// <summary>
/// Bảng <c>grade_subjects</c>: môn học của một khối (ví dụ Lịch sử và Địa lí của khối 8). Chủ đề chương trình thuộc một môn của khối;
/// về sau bài học, kế hoạch dạy học và phân công giảng dạy cũng gắn vào đây. (khối, môn) không trùng. Bỏ môn khỏi khối là ngừng dùng,
/// không xóa, vì chủ đề đã tạo vẫn trỏ tới.
/// </summary>
public class GradeSubject
{
    public int Id { get; set; }

    public byte GradeId { get; set; }
    public Grade? Grade { get; set; }

    public int SubjectId { get; set; }
    public Subject? Subject { get; set; }

    /// <summary>Còn dùng không. bit NOT NULL DEFAULT 1.</summary>
    public bool IsActive { get; set; } = true;
}
