using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using DSVHVN.Tests.Support;
using static DSVHVN.Domain.Rules.LearningResourceRules;

namespace DSVHVN.Tests.Unit;

/// <summary>Quy tắc thuần của học liệu: góc nhìn 3D, đoạn phát, nhận dạng tệp âm thanh, video bằng chữ ký, đường dẫn nhúng, khóa tệp trong kho.</summary>
public sealed class LearningResourceRulesTests
{
    [Theory]
    [InlineData("45deg 75deg 105%", true)]
    [InlineData("  0deg   90deg  2.5m ", true)]
    [InlineData("-30deg auto auto", true)]
    [InlineData("1.2rad 0.5rad 150cm", true)]
    [InlineData("45 75 105", false)]
    [InlineData("45deg 75deg", false)]
    [InlineData("45deg 75deg -5%", false)]
    [InlineData("xoay ngang", false)]
    [InlineData("", false)]
    public void Camera_orbit_follows_the_viewer_syntax(string value, bool valid) => Assert.Equal(valid, IsValidCameraOrbit(value));

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(0, 10, null)]
    [InlineData(5, null, null)]
    [InlineData(null, 30, null)]
    [InlineData(10, 10, "giây bắt đầu phải nhỏ hơn giây kết thúc")]
    [InlineData(-1, 10, "giây bắt đầu từ 0 đến 21600")]
    [InlineData(0, 0, "giây kết thúc từ 1 đến 21600")]
    public void Clip_times_need_start_before_end(int? start, int? end, string? problem) => Assert.Equal(problem, ClipProblem(start, end));

    [Fact]
    public void Media_files_are_recognised_by_their_signature()
    {
        Assert.Equal(MediaFileFormat.Mp3, Detect(FileSamples.Mp3()));
        Assert.Equal(MediaFileFormat.Mp3, Detect(FileSamples.Mp3(withTag: false)));
        Assert.Equal(MediaFileFormat.Ogg, Detect([.. "OggS"u8.ToArray(), .. new byte[20]]));
        Assert.Equal(MediaFileFormat.M4a, Detect([0, 0, 0, 0x20, .. "ftypM4A "u8.ToArray(), .. new byte[20]]));
        Assert.Equal(MediaFileFormat.Mp4, Detect([0, 0, 0, 0x20, .. "ftypisom"u8.ToArray(), .. new byte[20]]));
        Assert.Equal(MediaFileFormat.WebM, Detect([0x1A, 0x45, 0xDF, 0xA3, .. "webm"u8.ToArray(), .. new byte[20]]));
        Assert.Equal(MediaFileFormat.Unknown, Detect([0x1A, 0x45, 0xDF, 0xA3, .. "matroska"u8.ToArray(), .. new byte[20]]));
        Assert.Equal(MediaFileFormat.Unknown, Detect(FileSamples.Jpeg()));
        Assert.Equal(MediaFileFormat.Unknown, Detect(new byte[64]));
        Assert.Equal(MediaFileFormat.Unknown, Detect([0xFF]));
    }

    [Theory]
    [InlineData(LearningResourceType.VIDEO, "https://www.youtube.com/embed/abc", true)]
    [InlineData(LearningResourceType.VIDEO, "https://example.org/le-hoi.mp4?t=3", false)]
    [InlineData(LearningResourceType.AUDIO, "/files/am-thanh/0123456789abcdef0123456789abcdef.ogg", false)]
    [InlineData(LearningResourceType.IMAGE, "https://example.org/trang", false)]
    public void Embed_pages_are_told_apart_from_playable_files(LearningResourceType type, string url, bool embed) =>
        Assert.Equal(embed, IsEmbedPage(type, url));

    [Fact]
    public void Audio_and_video_keys_are_valid_stored_keys_kept_as_raw_files()
    {
        var audio = StoredFileRules.AudioKey(Guid.NewGuid(), StoredFileRules.M4a);
        var video = StoredFileRules.VideoKey(Guid.NewGuid(), StoredFileRules.WebM);
        Assert.True(StoredFileRules.IsValidKey(audio));
        Assert.True(StoredFileRules.IsValidKey(video));
        Assert.True(StoredFileRules.IsRawKey(audio));
        Assert.True(StoredFileRules.IsRawKey(video));
        Assert.False(StoredFileRules.IsValidKey("video/0123456789abcdef0123456789abcdef.avi"));
        Assert.False(StoredFileRules.IsValidKey("am-thanh/../../web.config"));
    }
}
