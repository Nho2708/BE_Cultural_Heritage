using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DSVHVN.Application.Questions;
using DSVHVN.Application.Resources;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Resources;
using DSVHVN.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static DSVHVN.Tests.Integration.DiscoveryTestKit;

namespace DSVHVN.Tests.Integration;

/// <summary>
/// Học liệu (ảnh, âm thanh, video, mô hình 3D) cho câu hỏi và phần bài học qua Api thật: tạo từ nguồn của di sản hoặc tải tệp lên, quy tắc một nguồn,
/// chữ thay thế, đoạn phát, góc nhìn, mô hình 3D phải đang xuất bản, kiểm chữ ký và dung lượng tệp, phạm vi theo trường, tối đa 3 học liệu một câu,
/// học liệu phải lấy từ di sản của câu; học sinh nhận học liệu khi làm bài, khi xem lại và trong phần bài học; xóa học liệu không làm hỏng bài làm.
/// </summary>
public sealed class LearningResourceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Root = "/api/v1/teacher/resources";
    private readonly AttemptTestKit _a = new(factory);
    private QuizTestKit Q => _a.Quizzes;
    private HttpClient Http => _a.Http;

    // ---- Lời gọi ----

    private async Task<(HttpResponseMessage Response, Envelope<LearningResourceDto> Body)> UploadRawAsync(string token, byte[] file,
        IDictionary<string, string>? fields = null, string fileName = "hoc-lieu.bin")
    {
        using var form = new MultipartFormDataContent();
        foreach (var (key, value) in fields ?? new Dictionary<string, string>()) form.Add(new StringContent(value), key);
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(part, "file", fileName);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Root}/upload") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await Http.SendAsync(request);
        var body = await response.Content.ReadFromJsonAsync<Envelope<LearningResourceDto>>(HttpTestExtensions.Json);
        return (response, body!);
    }

    private async Task<LearningResourceDto> UploadAsync(string token, byte[] file, IDictionary<string, string>? fields = null) =>
        await Expect(UploadRawAsync(token, file, fields ?? new Dictionary<string, string> { ["title"] = "Tệp tải lên", ["altText"] = "Mô tả" }),
            HttpStatusCode.Created);

    private Task<(HttpResponseMessage Response, Envelope<LearningResourceDto> Body)> CreateRawAsync(string token, object body) =>
        Http.PostAsync<LearningResourceDto>(Root, body, token);

    private async Task<LearningResourceDto> CreateAsync(string token, object body) => await Expect(CreateRawAsync(token, body), HttpStatusCode.Created);

    private Task<List<long>> ImageMediaAsync(long heritageId) =>
        factory.WithDbAsync(db => db.Media.AsNoTracking().Where(m => m.HeritageId == heritageId && m.MediaType == "IMAGE")
            .OrderBy(m => m.Id).Select(m => m.Id).ToListAsync());

    private async Task<LearningResourceDto> ImageResourceAsync(QuizTestKit.Setup s, int index = 0) =>
        await CreateAsync(s.Token, new { mediaId = (await ImageMediaAsync(s.Heritage.Id))[index], altText = "Cổng thành nhìn từ phía nam" });

    private static byte[] Mp4(string brand = "isom") =>
        [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', .. System.Text.Encoding.ASCII.GetBytes(brand), 0, 0, 2, 0, .. new byte[64]];

    private static byte[] WebM() =>
        [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x42, 0x82, 0x84, (byte)'w', (byte)'e', (byte)'b', (byte)'m', .. new byte[64]];

    private SaveQuestionRequest WithResources(QuizTestKit.Setup s, params long[] ids) =>
        Q.Samples(s)[QuestionType.SINGLE_CHOICE] with { ResourceIds = [.. ids] };

    // ---- Tạo học liệu ----

    [Fact]
    public async Task Sources_of_a_heritage_list_its_images_and_the_published_model_and_a_resource_takes_its_type_from_the_source()
    {
        var s = await Q.SetupAsync();
        var models = new HeritageModelTestKit(factory);
        var admin = await models.AdminAsync();
        var model = await models.UploadModelAsync(admin, s.Heritage.Id, show: true);

        var sources = await Expect(Http.GetAsync<ResourceSourcesDto>($"/api/v1/teacher/heritages/{s.Heritage.Id}/resource-sources", s.Token));
        Assert.True(sources.Images.Count >= 3);
        Assert.Equal(model.Id, sources.Model!.HeritageModelId);

        var image = await ImageResourceAsync(s);
        Assert.Equal((LearningResourceType.IMAGE, LearningResourceSource.MEDIA, s.Heritage.Id), (image.Type, image.Source, image.HeritageId));
        Assert.False(string.IsNullOrEmpty(image.Url));
        Assert.False(string.IsNullOrEmpty(image.Credit));

        var model3d = await CreateAsync(s.Token, new
        {
            heritageModelId = model.Id, title = "Khuê Văn Các xoay được", altText = "Gác hai tầng mái ngói", cameraOrbit = "45deg  75deg 105%",
        });
        Assert.Equal((LearningResourceType.MODEL_3D, "45deg 75deg 105%"), (model3d.Type, model3d.CameraOrbit));
        Assert.Equal(model.FileUrl, model3d.Url);
        Assert.Equal((ModelFormat.GLB, (string?)null), (model3d.FileFormat!.Value, model3d.SceneConfigJson));

        // Nguồn không hợp lệ: không chọn nguồn, hai nguồn, thiếu chữ thay thế, góc nhìn sai cú pháp, đoạn phát ở ảnh.
        var mediaId = (await ImageMediaAsync(s.Heritage.Id))[0];
        Assert.Equal("source", (await CreateRawAsync(s.Token, new { altText = "x" })).Body.Errors!.Keys.Single());
        Assert.Equal("source", (await CreateRawAsync(s.Token, new { mediaId, heritageModelId = model.Id, altText = "x" })).Body.Errors!.Keys.Single());
        var noAlt = await CreateRawAsync(s.Token, new { mediaId });
        Assert.Equal(HttpStatusCode.BadRequest, noAlt.Response.StatusCode);
        Assert.Contains("altText", noAlt.Body.Errors!.Keys);
        Assert.Contains("cameraOrbit", (await CreateRawAsync(s.Token, new { heritageModelId = model.Id, altText = "x", cameraOrbit = "nghiêng một chút" }))
            .Body.Errors!.Keys);
        Assert.Contains("startSecond", (await CreateRawAsync(s.Token, new { mediaId, altText = "x", startSecond = 3, endSecond = 9 })).Body.Errors!.Keys);
    }

    [Fact]
    public async Task A_model_that_is_not_published_cannot_become_a_resource_and_a_hidden_model_disappears_for_students()
    {
        var s = await Q.SetupAsync();
        var models = new HeritageModelTestKit(factory);
        var admin = await models.AdminAsync();
        var draft = await models.UploadModelAsync(admin, s.Heritage.Id, show: false);

        var refused = await CreateRawAsync(s.Token, new { heritageModelId = draft.Id, altText = "Gác hai tầng" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.Response.StatusCode);
        Assert.Contains("heritageModelId", refused.Body.Errors!.Keys);

        await models.ShowAsync(admin, draft.Id);
        var resource = await CreateAsync(s.Token, new { heritageModelId = draft.Id, altText = "Gác hai tầng" });
        await models.HideAsync(admin, draft.Id);

        var stored = await factory.WithDbAsync(db => db.LearningResources.AsNoTracking().Include(r => r.HeritageModel!).ThenInclude(m => m.Heritage)
            .SingleAsync(r => r.Id == resource.Id));
        Assert.Null(LearningResourceReader.ToStudentDto(stored));
        Assert.False((await Expect(Http.GetAsync<LearningResourceDto>($"{Root}/{resource.Id}", s.Token))).Available);
    }

    [Fact]
    public async Task A_threejs_model_carries_its_format_and_scene_to_teachers_and_students()
    {
        var s = await Q.SetupAsync();
        var admin = await Q.Questions.Lesson.Discovery.Api.AdminTokenAsync();
        const string scene = "{\"template\":\"stele-pavilion\",\"mai\":2}";
        var model = await Expect(Http.PostAsync<DSVHVN.Application.Models.HeritageModelDto>($"{DiscoveryTestKit.Admin}/heritages/{s.Heritage.Id}/models", new
        {
            title = "Nhà bia", fileFormat = "THREEJS", sceneConfigJson = scene, author = "Nhóm DiViet", license = "Mô hình nhóm tự dựng",
        }, admin), HttpStatusCode.Created);
        // Test này kiểm định dạng của học liệu; đường xuất bản qua hồ sơ dựng 3D đã có ReconstructionApiTests.
        await factory.WithDbAsync(async db =>
        {
            (await db.HeritageModels.SingleAsync(m => m.Id == model.Id)).Status = ContentStatus.PUBLISHED;
            return await db.SaveChangesAsync(CancellationToken.None);
        });

        var source = (await Expect(Http.GetAsync<ResourceSourcesDto>($"/api/v1/teacher/heritages/{s.Heritage.Id}/resource-sources", s.Token))).Model!;
        Assert.Equal((model.Id, ModelFormat.THREEJS, scene), (source.HeritageModelId, source.FileFormat, source.SceneConfigJson));
        var resource = await CreateAsync(s.Token, new { heritageModelId = model.Id, altText = "Nhà bia hai tầng mái" });
        Assert.Equal((ModelFormat.THREEJS, scene), (resource.FileFormat!.Value, resource.SceneConfigJson));
        var image = await ImageResourceAsync(s);
        Assert.Equal(((ModelFormat?)null, (string?)null), (image.FileFormat, image.SceneConfigJson));

        var lesson = await Q.Questions.Lesson.GetAsync(s.Token, s.LessonId);
        var sections = lesson.Sections.Select(LessonTestKit.ToSection).ToList<object>();
        var first = lesson.Sections[0];
        sections[0] = new { type = first.Type, title = first.Title, body = first.Body, imageUrl = first.ImageUrl, resourceIds = new[] { resource.Id, image.Id } };
        await Expect(Http.PutAsync<DSVHVN.Application.Lessons.LessonDetailDto>($"{LessonTestKit.Teacher}/{s.LessonId}", new { sections }, s.Token));
        var student = await Q.Questions.Lesson.StudentTokenAsync(s.Token, s.ClassId);
        var seen = (await Expect(Q.Questions.Lesson.OpenAsync(student, s.AccessCode!))).Sections.Single(x => x.Resources.Count > 0).Resources;
        Assert.Equal((ModelFormat.THREEJS, scene), (seen[0].FileFormat!.Value, seen[0].SceneConfigJson));
        Assert.Equal(((ModelFormat?)null, (string?)null), (seen[1].FileFormat, seen[1].SceneConfigJson));
    }

    // ---- Tải tệp lên ----

    [Fact]
    public async Task Uploads_are_recognised_by_content_and_checked_for_signature_size_alt_text_and_clip_times()
    {
        var s = await Q.SetupAsync();

        var image = await UploadAsync(s.Token, FileSamples.Jpeg(), new Dictionary<string, string> { ["title"] = "Ảnh nhóm tự chụp", ["altText"] = "Mái đình" });
        Assert.Equal((LearningResourceType.IMAGE, LearningResourceSource.FILE), (image.Type, image.Source));
        Assert.Matches(@"/files/images/[0-9a-f]{32}\.jpg$", image.Url!);
        Assert.EndsWith("-thumb.webp", image.PosterUrl);

        var audio = await UploadAsync(s.Token, FileSamples.Mp3(), new Dictionary<string, string>
        {
            ["title"] = "Tiếng chuông chùa", ["credit"] = "Nhóm thực hiện", ["startSecond"] = "2", ["endSecond"] = "12",
        });
        Assert.Equal((LearningResourceType.AUDIO, 2, 12, "Nhóm thực hiện"), (audio.Type, audio.StartSecond, audio.EndSecond, audio.Credit));
        Assert.Matches(@"/files/am-thanh/[0-9a-f]{32}\.mp3$", audio.Url!);
        Assert.True(File.Exists(Path.Combine(factory.StorageRoot, "am-thanh", Path.GetFileName(audio.Url!))));

        var mp4 = await UploadAsync(s.Token, Mp4(), new Dictionary<string, string> { ["title"] = "Video lễ hội" });
        Assert.Equal(LearningResourceType.VIDEO, mp4.Type);
        Assert.EndsWith(".mp4", mp4.Url);
        var webm = await UploadAsync(s.Token, WebM(), new Dictionary<string, string> { ["title"] = "Video ngắn" });
        Assert.EndsWith(".webm", webm.Url);
        // Họ tệp ISO gắn nhãn chung mà giáo viên chọn âm thanh thì lưu là M4A.
        var m4a = await UploadAsync(s.Token, Mp4("mp42"), new Dictionary<string, string> { ["title"] = "Bài hát", ["type"] = "AUDIO" });
        Assert.EndsWith(".m4a", m4a.Url);

        // Sai chữ ký, sai loại, quá cỡ, thiếu chữ thay thế, đoạn phát sai, mô hình 3D tải lên.
        var fake = await UploadRawAsync(s.Token, new byte[2048], new Dictionary<string, string> { ["title"] = "x", ["type"] = "AUDIO" });
        Assert.Equal(HttpStatusCode.BadRequest, fake.Response.StatusCode);
        Assert.Contains("MP3, M4A hoặc OGG", fake.Body.Errors!["file"]);
        var mp3AsVideo = await UploadRawAsync(s.Token, FileSamples.Mp3(), new Dictionary<string, string> { ["title"] = "x", ["type"] = "VIDEO" });
        Assert.Contains("MP4 hoặc WEBM", mp3AsVideo.Body.Errors!["file"]);
        var bigAudio = await UploadRawAsync(s.Token, FileSamples.Mp3(frames: 25_200), new Dictionary<string, string> { ["title"] = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, bigAudio.Response.StatusCode);
        Assert.Contains("tối đa 10 MB", bigAudio.Body.Errors!["file"]);
        var tooBig = await UploadRawAsync(s.Token, new byte[31 * 1024 * 1024], new Dictionary<string, string> { ["title"] = "x" });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.Response.StatusCode);
        var noAlt = await UploadRawAsync(s.Token, FileSamples.Png(), new Dictionary<string, string> { ["title"] = "x" });
        Assert.Contains("altText", noAlt.Body.Errors!.Keys);
        var badClip = await UploadRawAsync(s.Token, FileSamples.Mp3(), new Dictionary<string, string> { ["title"] = "x", ["startSecond"] = "9", ["endSecond"] = "3" });
        Assert.Contains("giây bắt đầu phải nhỏ hơn giây kết thúc", badClip.Body.Errors!["endSecond"]);
        var model = await UploadRawAsync(s.Token, FileSamples.Glb(), new Dictionary<string, string> { ["title"] = "x", ["type"] = "MODEL_3D" });
        Assert.Contains("type", model.Body.Errors!.Keys);

    }

    // ---- Phạm vi theo trường, quyền sửa ----

    [Fact]
    public async Task A_school_sees_and_attaches_only_its_own_resources_and_shared_ones_and_only_the_creator_edits()
    {
        var a = await Q.SetupAsync();
        var b = await Q.SetupAsync();
        var mine = await UploadAsync(a.Token, FileSamples.Mp3(), new Dictionary<string, string> { ["title"] = "Âm thanh của trường A" });

        // Trường khác: không thấy, không gắn được.
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync<LearningResourceDto>($"{Root}/{mine.Id}", b.Token)).Response.StatusCode);
        Assert.DoesNotContain((await Expect(Http.GetAsync<ResourcePageDto>(Root, b.Token))).Items, r => r.Id == mine.Id);
        var refused = await Http.PostAsync<QuestionDetailDto>(QuestionTestKit.Teacher, WithResources(b, mine.Id), b.Token);
        Assert.Equal(HttpStatusCode.BadRequest, refused.Response.StatusCode);
        Assert.Contains("không thuộc trường của bạn", refused.Body.Errors!["resourceIds"]);

        // Học liệu chung (không thuộc trường nào) mọi trường đều gắn được.
        var shared = await factory.WithDbAsync(async db =>
        {
            var r = new LearningResource
            {
                ResourceType = LearningResourceType.AUDIO, FileUrl = "/files/am-thanh/0123456789abcdef0123456789abcdef.mp3", Title = "Học liệu chung",
                CreatedBy = a.School.Teacher.Id, CreatedAt = DateTime.UtcNow,
            };
            db.LearningResources.Add(r);
            await db.SaveChangesAsync();
            return r.Id;
        });
        var question = await Q.Questions.CreateAsync(b.Token, WithResources(b, shared));
        Assert.Equal([shared], question.Resources.Select(r => r.Id));
        Assert.True(question.Resources[0].IsShared);

        // Giáo viên khác cùng trường thấy, gắn được nhưng không sửa, không xóa được.
        var (_, otherToken) = await Q.Questions.Lesson.Classroom.AnotherTeacherAsync(a.School);
        Assert.False((await Expect(Http.GetAsync<LearningResourceDto>($"{Root}/{mine.Id}", otherToken))).CanEdit);
        Assert.Equal(HttpStatusCode.Forbidden, (await Http.PutAsync<LearningResourceDto>($"{Root}/{mine.Id}", new { title = "Đổi tên" }, otherToken)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Http.DeleteAsync<DeleteResourceResultDto>($"{Root}/{mine.Id}", otherToken)).Response.StatusCode);
        var updated = await Expect(Http.PutAsync<LearningResourceDto>($"{Root}/{mine.Id}",
            new { title = "Tiếng trống hội", startSecond = 1, endSecond = 5, credit = "Nhóm thực hiện" }, a.Token));
        Assert.Equal(("Tiếng trống hội", 1, 5), (updated.Title, updated.StartSecond, updated.EndSecond));
    }

    // ---- Gắn vào câu hỏi ----

    [Fact]
    public async Task A_question_takes_at_most_three_resources_from_its_own_heritage_in_order_and_keeps_them_when_not_resent()
    {
        var s = await Q.SetupAsync();
        var images = await ImageMediaAsync(s.Heritage.Id);
        var r1 = await ImageResourceAsync(s, 0);
        var r2 = await ImageResourceAsync(s, 1);
        var r3 = await UploadAsync(s.Token, FileSamples.Mp3(), new Dictionary<string, string> { ["title"] = "Âm thanh" });
        var r4 = await ImageResourceAsync(s, 2);

        var created = await Q.Questions.CreateAsync(s.Token, WithResources(s, r3.Id, r1.Id));
        Assert.Equal([r3.Id, r1.Id], created.Resources.Select(r => r.Id));
        Assert.All(created.Resources, r => Assert.Equal((true, 1, false), (r.CanEdit, r.QuestionCount, r.InQuiz)));

        var tooMany = await Http.PostAsync<QuestionDetailDto>(QuestionTestKit.Teacher, WithResources(s, r1.Id, r2.Id, r3.Id, r4.Id), s.Token);
        Assert.Contains("tối đa 3 học liệu", tooMany.Body.Errors!["resourceIds"]);
        var twice = await Http.PostAsync<QuestionDetailDto>(QuestionTestKit.Teacher, WithResources(s, r1.Id, r1.Id), s.Token);
        Assert.Contains("chỉ gắn một lần", twice.Body.Errors!["resourceIds"]);

        // Học liệu lấy từ di sản khác với di sản của câu thì không gắn được; tệp tải lên thì gắn ở đâu cũng được.
        var other = await Q.Questions.HeritageAsync("Phố cổ Hội An", extraImages: 3);
        var otherQuestion = QuestionTestKit.Samples(other.Heritage.Id, other.Images)[QuestionType.SINGLE_CHOICE];
        var mismatch = await Http.PostAsync<QuestionDetailDto>(QuestionTestKit.Teacher, otherQuestion with { ResourceIds = [r1.Id] }, s.Token);
        Assert.Contains("phải lấy từ di sản của câu hỏi", mismatch.Body.Errors!["resourceIds"]);
        Assert.Single((await Q.Questions.CreateAsync(s.Token, otherQuestion with { ResourceIds = [r3.Id] })).Resources);

        // Sửa không gửi học liệu thì giữ nguyên; gửi danh sách mới thì thay theo thứ tự mới; mảng rỗng là gỡ hết.
        var request = WithResources(s) with { ResourceIds = null, Content = "Câu hỏi đã sửa lời?" };
        var kept = await Expect(Http.PutAsync<QuestionDetailDto>($"{QuestionTestKit.Teacher}/{created.Id}", request, s.Token));
        Assert.Equal([r3.Id, r1.Id], kept.Resources.Select(r => r.Id));
        var reordered = await Expect(Http.PutAsync<QuestionDetailDto>($"{QuestionTestKit.Teacher}/{created.Id}", request with { ResourceIds = [r1.Id, r2.Id, r3.Id] }, s.Token));
        Assert.Equal([r1.Id, r2.Id, r3.Id], reordered.Resources.Select(r => r.Id));
        var cleared = await Expect(Http.PutAsync<QuestionDetailDto>($"{QuestionTestKit.Teacher}/{created.Id}", request with { ResourceIds = [] }, s.Token));
        Assert.Empty(cleared.Resources);

        // Câu đã xóa khỏi thư viện thì không gắn mới được.
        await Expect(Http.DeleteAsync<DeleteResourceResultDto>($"{Root}/{r4.Id}", s.Token));
        var deleted = await Http.PostAsync<QuestionDetailDto>(QuestionTestKit.Teacher, WithResources(s, r4.Id), s.Token);
        Assert.Contains("đã bị xóa khỏi thư viện", deleted.Body.Errors!["resourceIds"]);
        Assert.NotEmpty(images);
    }

    [Fact]
    public async Task Duplicating_another_schools_question_copies_its_uploaded_resources_into_the_own_school_and_admins_see_them()
    {
        var a = await Q.SetupAsync();
        var b = await Q.SetupAsync();
        var audio = await UploadAsync(a.Token, FileSamples.Mp3(), new Dictionary<string, string> { ["title"] = "Âm thanh của trường A" });
        var image = await ImageResourceAsync(a);
        var question = await Q.Questions.CreateAsync(a.Token, WithResources(a, image.Id, audio.Id));

        var copy = await Expect(Http.PostAsync<QuestionDetailDto>($"{QuestionTestKit.Teacher}/{question.Id}/duplicate", null, b.Token), HttpStatusCode.Created);
        Assert.Equal(2, copy.Resources.Count);
        Assert.All(copy.Resources, r => Assert.Equal(b.School.OrgId, r.OrganizationId));
        Assert.DoesNotContain(copy.Resources, r => r.Id == audio.Id || r.Id == image.Id);
        Assert.Equal(audio.Url, copy.Resources[1].Url);

        // Trường A nhân bản câu của mình thì dùng lại đúng học liệu cũ.
        var own = await Expect(Http.PostAsync<QuestionDetailDto>($"{QuestionTestKit.Teacher}/{question.Id}/duplicate", null, a.Token), HttpStatusCode.Created);
        Assert.Equal([image.Id, audio.Id], own.Resources.Select(r => r.Id));

        var admin = await Q.Questions.Lesson.Discovery.Api.AdminTokenAsync();
        var seen = await Expect(Http.GetAsync<QuestionDetailDto>($"{QuestionTestKit.Admin}/{question.Id}", admin));
        Assert.Equal([image.Id, audio.Id], seen.Resources.Select(r => r.Id));
        var row = (await Expect(Http.GetAsync<QuestionPageDto>($"{QuestionTestKit.Admin}?keyword={Uri.EscapeDataString(question.Content!)}", admin)))
            .Items.First(x => x.Id == question.Id);
        Assert.Equal(2, row.ResourceCount);
    }

    // ---- Học sinh ----

    [Fact]
    public async Task Students_receive_resources_while_attempting_and_in_results_even_after_the_resource_is_deleted()
    {
        var s = await Q.SetupAsync();
        var image = await ImageResourceAsync(s);
        var audio = await UploadAsync(s.Token, FileSamples.Mp3(), new Dictionary<string, string>
        {
            ["title"] = "Lời kể", ["credit"] = "Nhóm thực hiện", ["startSecond"] = "0", ["endSecond"] = "8",
        });
        var question = await Q.Questions.CreateAsync(s.Token, WithResources(s, image.Id, audio.Id));
        var plain = await Q.QuestionAsync(s, QuestionType.SINGLE_CHOICE);

        var quiz = await Q.CreateAsync(s, "Kiểm tra học liệu", new
        {
            difficultyLevel = DifficultyLevel.MEDIUM, openAt = QuizTestKit.OpenSoon, closeAt = QuizTestKit.CloseLater, shuffleQuestions = false,
            showAnswersAfterSubmit = true,
        });
        await Q.AddQuestionsAsync(s.Token, quiz.Id, [question.Id, plain.Id], 2m);
        var detail = (await Q.PublishAsync(s.Token, quiz.Id)).Quiz;
        Assert.Equal(2, detail.Questions.Single(x => x.QuestionId == question.Id).Resources.Count);
        var locked = await Expect(Http.GetAsync<QuestionDetailDto>($"{QuestionTestKit.Teacher}/{question.Id}", s.Token));
        Assert.All(locked.Resources, r => Assert.Equal((false, true), (r.CanEdit, r.InQuiz)));
        await Q.SetQuizTimesAsync(quiz.Id, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(3));
        var student = await Q.Questions.Lesson.StudentTokenAsync(s.Token, s.ClassId);

        var attempt = await _a.StartAsync(student, quiz.Id);
        var shown = attempt.Questions.Single(x => x.QuestionId == question.Id);
        Assert.Equal([LearningResourceType.IMAGE, LearningResourceType.AUDIO], shown.Resources.Select(r => r.Type));
        Assert.Equal(("Cổng thành nhìn từ phía nam", image.Url), (shown.Resources[0].AltText, shown.Resources[0].Url));
        Assert.Equal((0, 8, "Nhóm thực hiện", "Lời kể"), (shown.Resources[1].StartSecond, shown.Resources[1].EndSecond, shown.Resources[1].Credit, shown.Resources[1].Title));
        Assert.Empty(attempt.Questions.Single(x => x.QuestionId == plain.Id).Resources);

        // Học liệu đang nằm trong câu của bài kiểm tra: không sửa được; xóa thì bài làm vẫn hiện học liệu.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Http.PutAsync<LearningResourceDto>($"{Root}/{audio.Id}", new { title = "Đổi" }, s.Token)).Response.StatusCode);
        var removed = await Expect(Http.DeleteAsync<DeleteResourceResultDto>($"{Root}/{audio.Id}", s.Token));
        Assert.Equal(1, removed.QuestionCount);
        Assert.Equal(2, (await _a.GetAsync(student, attempt.Id)).Questions.Single(x => x.QuestionId == question.Id).Resources.Count);

        await _a.SaveAsync(student, attempt.Id, question.Id, new QuestionSubmission(SelectedIndex: 1));
        var result = await _a.SubmitAsync(student, attempt.Id);
        var reviewed = result.Questions!.Single(x => x.Question.QuestionId == question.Id).Question;
        Assert.Equal([image.Id, audio.Id], reviewed.Resources.Select(r => r.Id));
        Assert.Equal(2, (await _a.ResultAsync(student, attempt.Id)).Questions!.Single(x => x.Question.QuestionId == question.Id).Question.Resources.Count);
    }

    // ---- Phần bài học ----

    [Fact]
    public async Task Lesson_sections_take_resources_from_the_lessons_heritages_and_students_see_them_in_the_lesson()
    {
        var s = await Q.SetupAsync();
        var image = await ImageResourceAsync(s);
        var video = await UploadAsync(s.Token, Mp4(), new Dictionary<string, string> { ["title"] = "Video lễ hội", ["startSecond"] = "5" });
        var lesson = await Q.Questions.Lesson.GetAsync(s.Token, s.LessonId);

        var sections = lesson.Sections.Select(LessonTestKit.ToSection).ToList<object>();
        var first = lesson.Sections[0];
        sections[0] = new
        {
            type = first.Type, title = first.Title, body = first.Body, imageUrl = first.ImageUrl, milestoneYear = first.MilestoneYear,
            eventId = first.EventId, sourceCitation = first.SourceCitation, resourceIds = new[] { video.Id, image.Id },
        };
        var saved = await Expect(Http.PutAsync<DSVHVN.Application.Lessons.LessonDetailDto>($"{LessonTestKit.Teacher}/{s.LessonId}", new { sections }, s.Token));
        Assert.Equal([video.Id, image.Id], saved.Sections[0].Resources.Select(r => r.Id));
        Assert.All(saved.Sections[0].Resources, r => Assert.Equal((true, 1), (r.CanEdit, r.SectionCount)));

        // Học liệu của di sản không thuộc bài: lỗi đúng ở phần đó.
        var other = await Q.Questions.HeritageAsync("Thánh địa Mỹ Sơn", extraImages: 1);
        var otherMedia = (await ImageMediaAsync(other.Heritage.Id))[0];
        var foreign = await CreateAsync(s.Token, new { mediaId = otherMedia, altText = "Tháp Chăm" });
        sections[0] = new { type = first.Type, title = first.Title, body = first.Body, imageUrl = first.ImageUrl, resourceIds = new[] { foreign.Id } };
        var refused = await Http.PutAsync<DSVHVN.Application.Lessons.LessonDetailDto>($"{LessonTestKit.Teacher}/{s.LessonId}", new { sections }, s.Token);
        Assert.Equal(HttpStatusCode.BadRequest, refused.Response.StatusCode);
        Assert.Contains("các di sản của bài", refused.Body.Errors!["sections[0].resourceIds"]);

        var student = await Q.Questions.Lesson.StudentTokenAsync(s.Token, s.ClassId);
        var opened = await Expect(Q.Questions.Lesson.OpenAsync(student, s.AccessCode!));
        var section = opened.Sections.Single(x => x.Resources.Count > 0);
        Assert.Equal([LearningResourceType.VIDEO, LearningResourceType.IMAGE], section.Resources.Select(r => r.Type));
        Assert.Equal((5, (int?)null), (section.Resources[0].StartSecond, section.Resources[0].EndSecond));
    }

    // ---- Ảnh nguồn bị gỡ khỏi thư viện di sản ----

    [Fact]
    public async Task Removing_the_source_image_from_the_heritage_library_keeps_the_resource_showing()
    {
        var s = await Q.SetupAsync();
        var mediaId = (await ImageMediaAsync(s.Heritage.Id))[2];
        var resource = await CreateAsync(s.Token, new { mediaId, altText = "Khu khảo cổ" });
        await Q.Questions.CreateAsync(s.Token, WithResources(s, resource.Id));

        var admin = await Q.Questions.Lesson.Discovery.Api.AdminTokenAsync();
        var (res, _) = await factory.WhileUnpublishedAsync(s.Heritage.Id, () => Http.DeleteAsync<object>($"{DiscoveryTestKit.Admin}/media/{mediaId}", admin));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var after = await Expect(Http.GetAsync<LearningResourceDto>($"{Root}/{resource.Id}", s.Token));
        Assert.Equal((LearningResourceSource.FILE, resource.Url, resource.Credit), (after.Source, after.Url, after.Credit));
    }
}
