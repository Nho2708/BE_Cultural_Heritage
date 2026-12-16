using DSVHVN.Domain.Common;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Heritages;
using DSVHVN.Domain.Identity;
using DSVHVN.Domain.Lessons;
using DSVHVN.Domain.Organizations;
using DSVHVN.Domain.Questions;

namespace DSVHVN.Domain.Resources;

/// <summary>
/// Bảng <c>learning_resources</c>: học liệu (ảnh, âm thanh, video, mô hình 3D) gắn vào câu hỏi và phần bài học. Mỗi học liệu có đúng một nguồn
/// (CHECK trong CSDL): một dòng <c>media</c> của di sản hoặc sự kiện, một mô hình 3D của di sản (<c>heritage_models</c>), hoặc một tệp giáo viên tải lên
/// kho tệp. Mô hình 3D chỉ lấy từ mô hình 3D; ảnh bắt buộc chữ thay thế, mô hình 3D bắt buộc chữ thay thế; âm thanh và video có thể chọn đoạn phát.
/// Học liệu thuộc một trường (<see cref="OrganizationId"/>); NULL là học liệu chung mọi trường dùng được. Xóa chỉ là xóa mềm: câu hỏi, phần bài học
/// đã gắn học liệu vẫn hiện học liệu đó cho học sinh.
/// </summary>
public class LearningResource : IHasCreatedAt, IHasUpdatedAt, ISoftDeletable
{
    public long Id { get; set; }

    /// <summary>Trường sở hữu; NULL là học liệu chung.</summary>
    public long? OrganizationId { get; set; }
    public Organization? Organization { get; set; }

    public LearningResourceType ResourceType { get; set; }

    /// <summary>Nguồn là ảnh, âm thanh hoặc video trong thư viện của di sản hay sự kiện.</summary>
    public long? MediaId { get; set; }
    public Media? Media { get; set; }

    /// <summary>Nguồn là mô hình 3D của di sản (chỉ với MODEL_3D).</summary>
    public long? HeritageModelId { get; set; }
    public HeritageModel? HeritageModel { get; set; }

    /// <summary>Nguồn là tệp tải lên kho tệp (đường dẫn công khai do máy chủ sinh); cũng dùng khi ảnh nguồn bị gỡ khỏi thư viện để học liệu vẫn hiện.</summary>
    public string? FileUrl { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>Chữ thay thế đọc cho học sinh không xem được hình; bắt buộc với ảnh và mô hình 3D.</summary>
    public string? AltText { get; set; }

    /// <summary>Ghi công của tệp tải lên (tác giả, nguồn); học liệu lấy từ di sản dùng ghi công của nguồn.</summary>
    public string? Credit { get; set; }

    /// <summary>Giây bắt đầu đoạn phát (âm thanh, video).</summary>
    public int? StartSecond { get; set; }

    /// <summary>Giây kết thúc đoạn phát (âm thanh, video); lớn hơn giây bắt đầu.</summary>
    public int? EndSecond { get; set; }

    /// <summary>Góc nhìn ban đầu của mô hình 3D theo cú pháp <c>camera-orbit</c> của trình xem 3D, vd <c>45deg 75deg 105%</c>.</summary>
    public string? CameraOrbit { get; set; }

    public long CreatedBy { get; set; }
    public User? Creator { get; set; }

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}

/// <summary>Bảng <c>question_resources</c>: học liệu của một câu hỏi theo thứ tự hiển thị, tối đa 3 học liệu một câu (CHECK thứ tự 1-3, không trùng thứ tự).</summary>
public class QuestionResource
{
    public long QuestionId { get; set; }
    public Question? Question { get; set; }

    public long ResourceId { get; set; }
    public LearningResource? Resource { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>Bảng <c>lesson_section_resources</c>: học liệu của một phần bài học theo thứ tự hiển thị, tối đa 3 học liệu một phần; xóa phần thì xóa luôn dòng nối.</summary>
public class LessonSectionResource
{
    public long SectionId { get; set; }
    public LessonSection? Section { get; set; }

    public long ResourceId { get; set; }
    public LearningResource? Resource { get; set; }

    public int SortOrder { get; set; }
}
