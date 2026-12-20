using DSVHVN.Application.Lessons;
using DSVHVN.Application.Attempts;
using DSVHVN.Application.Audit;
using DSVHVN.Application.Classes;
using DSVHVN.Application.Common;
using DSVHVN.Domain.Audit;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Quizzes;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Quizzes;

/// <summary>Dựng chi tiết bài kiểm tra cho giáo viên: thiết lập, các câu (kèm cảnh báo câu không dùng được), điều kiện phát hành, quyền thao tác.</summary>
public sealed class QuizDetailBuilder(IAppDbContext db, TimeProvider clock)
{
    /// <summary>Người gọi phải nạp sẵn <c>Lesson</c> kèm môn của khối và <c>Questions</c> kèm <c>Question</c>.</summary>
    public async Task<QuizDetailDto> BuildAsync(Quiz quiz, CancellationToken ct)
    {
        var lesson = quiz.Lesson!;
        var grade = lesson.GradeSubject!.GradeId;
        var level = SchoolClass.SchoolLevelOf(grade);
        var now = clock.GetUtcNow().UtcDateTime;

        var heritageIds = quiz.Questions.Select(x => x.Question!.HeritageId).Distinct().ToList();
        var heritageNames = await db.Heritages.AsNoTracking().Where(h => heritageIds.Contains(h.Id))
            .ToDictionaryAsync(h => h.Id, h => h.Name, ct);

        var resources = await DSVHVN.Application.Resources.LearningResourceReader.StudentForQuestionsAsync(
            db, quiz.Questions.Select(x => x.QuestionId).ToList(), ct);
        var questions = quiz.Questions.OrderBy(x => x.SortOrder).ThenBy(x => x.QuestionId).Select(x =>
        {
            var q = x.Question!;
            var reason = QuizQuestionRules.UnusableReason(q, level);
            return new QuizQuestionDto(
                q.Id, x.SortOrder ?? 0, x.Point ?? QuizRules.DefaultPoint, q.QuestionType, QuestionTypes.NameOf(q.QuestionType), q.Content ?? string.Empty,
                q.ImageUrl, q.DifficultyLevel, q.HeritageId, heritageNames.GetValueOrDefault(q.HeritageId), q.LevelMin, q.LevelMax, reason is null, reason)
            {
                Resources = resources.GetValueOrDefault(q.Id) ?? [],
            };
        }).ToList();

        var submitted = await db.Attempts.CountAsync(a => a.QuizId == quiz.Id && a.Status != AttemptStatus.IN_PROGRESS, ct);
        var classes = await ClassesOfAsync(db, lesson.Id, ct);
        var classIds = classes.Select(c => c.ClassId).ToList();
        var students = await db.MembersOf(classIds).CountAsync(ct);
        var single = classes.Count == 1 ? classes[0] : null;

        var sessions = await QuizSessionReader.ListAsync(db, quiz.Id, quiz.Status, level, now, ct);
        var (openAt, closeAt) = QuizSessionSync.CommonTimes(quiz.Sessions);
        var quizCode = sessions.Count == 1 ? sessions[0].AccessCode : null;
        var check = quiz.Status == QuizStatus.DRAFT ? Evaluate(quiz, now, sessions) : new QuizReadinessDto(true, [], []);
        var state = QuizRules.CombinedStateOf(quiz.Status, sessions.Select(x => x.OpenState).ToList());
        var draft = quiz.Status == QuizStatus.DRAFT;
        var published = quiz.Status == QuizStatus.PUBLISHED;
        var access = new QuizAccessDto(
            CanEditSettings: draft,
            CanEditCloseTime: draft || published,
            CanEditQuestions: draft,
            CanPublish: draft && check.IsReady,
            CanClose: published,
            CanDelete: draft,
            CanDuplicate: lesson.Status != ContentStatus.ARCHIVED);

        var notice = draft && check.IsReady
            ? Messages.QuizPublishNotice(ClassNamesOf(classes), quiz.Name ?? string.Empty, single?.AccessCode, openAt, closeAt)
            : null;

        return new QuizDetailDto(
            quiz.Id, quiz.Name, quiz.Description, quizCode, lesson.Id, lesson.Title, lesson.Status, single?.AccessCode, single?.ClassId, single?.ClassName,
            grade, level, SchoolLevels.NameOf(level), quiz.DifficultyLevel, quiz.TimeLimitMinutes, QuizRules.TimeLimitRuleOf(level),
            QuizRules.TimeLimitRuleText(level), openAt, closeAt, quiz.ShuffleQuestions, quiz.ShowAnswersAfterSubmit,
            questions.Sum(x => x.Point), quiz.Status, QuizRules.StatusLabel(quiz.Status), state, QuizRules.OpenStateLabel(state), quiz.PublishedAt,
            questions, questions.Count, check, access, submitted, students, notice, quiz.CreatedAt, quiz.UpdatedAt, classes)
        {
            Sessions = sessions,
        };
    }

    /// <summary>Các lớp (chưa xóa) đã được giao bài học của bài kiểm tra, xếp theo tên lớp: học sinh các lớp này làm được bài kiểm tra.</summary>
    internal static async Task<List<LessonAssignmentBriefDto>> ClassesOfAsync(IAppDbContext db, long lessonId, CancellationToken ct) =>
        await db.AssignedLessons.AsNoTracking()
            .Where(a => a.PlannedLesson!.LessonId == lessonId && a.Class!.DeletedAt == null)
            .OrderBy(a => a.Class!.Name).ThenBy(a => a.Id)
            .Select(a => new LessonAssignmentBriefDto(a.Id, a.ClassId, a.Class!.Name, a.AccessCode))
            .ToListAsync(ct);

    /// <summary>Tên các lớp trong câu báo ("8A1, 8A2"); chưa giao lớp nào thì nói chung.</summary>
    internal static string ClassNamesOf(IReadOnlyList<LessonAssignmentBriefDto> classes) =>
        classes.Count == 0 ? "được giao bài học" : string.Join(", ", classes.Select(c => c.ClassName));

    /// <summary>
    /// Điều kiện phát hành (quy tắc Phát hành, sửa và đóng quiz). <c>Missing</c> liệt kê mọi thứ còn thiếu để giáo viên sửa một lượt.
    /// Giờ mở và giờ đóng xét theo từng đợt của lớp (<paramref name="quiz"/> phải nạp sẵn <see cref="Quiz.Sessions"/>): cấp 2, 3 mọi lớp phải có đủ giờ;
    /// thiếu ở một lớp khi bài giao nhiều lớp thì nêu tên lớp. Bài học chưa giao lớp nào thì chưa có giờ nào để xét.
    /// Chỉ có ý nghĩa với bài Nháp; bài đã phát hành hoặc đã đóng báo sẵn sàng (không còn phát hành).
    /// </summary>
    public QuizReadinessDto Evaluate(Quiz quiz, DateTime now, IReadOnlyList<QuizSessionDto>? sessionViews = null)
    {
        var lesson = quiz.Lesson!;
        var level = SchoolClass.SchoolLevelOf(lesson.GradeSubject!.GradeId);
        var missing = new List<string>();
        var warnings = new List<string>();

        if (lesson.Status != ContentStatus.PUBLISHED) missing.Add("bài học của bài kiểm tra chưa xuất bản");

        var count = quiz.Questions.Count;
        if (count < QuizRules.MinQuestions) missing.Add("ít nhất một câu hỏi");
        else if (count > QuizRules.MaxQuestions) missing.Add($"không quá {QuizRules.MaxQuestions} câu hỏi");

        var unusable = quiz.Questions.Select(x => QuizQuestionRules.UnusableReason(x.Question!, level)).Where(r => r is not null).ToList();
        if (unusable.Count > 0)
        {
            var distinct = unusable.Distinct().ToList();
            missing.Add($"{unusable.Count} câu hỏi không dùng được ({string.Join(" ", distinct)}). Hãy bỏ các câu này");
        }

        var many = quiz.Sessions.Count > 1;
        string Of(QuizSession s) => many && sessionViews?.FirstOrDefault(v => v.Id == s.Id)?.ClassName is { } name ? $" của lớp {name}" : string.Empty;
        foreach (var session in quiz.Sessions.OrderBy(s => s.Id))
        {
            if (QuizRules.RequiresOpenWindow(level))
            {
                if (session.OpenAt is null) missing.Add("giờ mở" + Of(session));
                if (session.CloseAt is null) missing.Add("giờ đóng" + Of(session));
            }
            if (session.OpenAt is { } open && session.CloseAt is { } close && open >= close) missing.Add("giờ mở phải trước giờ đóng" + Of(session));
            if (session.CloseAt is { } closeAt && closeAt <= now) missing.Add("giờ đóng" + Of(session) + " phải sau thời điểm hiện tại");
        }

        if (QuizRules.CheckTimeLimit(level, quiz.TimeLimitMinutes, forPublish: true) is { } timeProblem) missing.Add(timeProblem);

        if (quiz.DifficultyLevel is null) warnings.Add("chưa chọn độ khó chung của bài kiểm tra");
        if (count > 0 && quiz.Questions.Sum(x => x.Point ?? 0m) <= 0) warnings.Add("tổng điểm bằng 0");

        return new QuizReadinessDto(missing.Count == 0, missing, warnings);
    }
}

/// <summary>Đóng bài kiểm tra: dùng chung cho giáo viên bấm đóng và tác vụ nền tự đóng khi quá giờ đóng.</summary>
internal static class QuizLifecycle
{
    /// <summary>
    /// Chuyển bài sang đã đóng, tự nộp các lượt làm bài đang dở (trạng thái hết giờ, điểm tính từ các câu đã chấm của lượt) và ghi nhật ký.
    /// <paramref name="actor"/> null nghĩa là hệ thống tự đóng. Người gọi tự lưu. Trả số lượt đã tự nộp.
    /// </summary>
    public static async Task<int> CloseAsync(IAppDbContext db, IAuditLogger audit, Quiz quiz, DateTime now, Actor? actor, CancellationToken ct)
    {
        var expired = await ExpireAsync(db, quiz, sessionId: null, now, ct);
        foreach (var session in await db.QuizSessions.Where(s => s.QuizId == quiz.Id && s.Status == QuizSessionStatus.ACTIVE).ToListAsync(ct))
            session.Status = QuizSessionStatus.CLOSED;
        MarkClosed(audit, quiz, expired, actor);
        return expired;
    }

    /// <summary>
    /// Đóng đợt của một lớp: tự nộp các lượt đang dở của đợt, đợt sang đã đóng. Không còn đợt nào đang dùng thì bài kiểm tra cũng đóng (ghi nhật ký đóng bài).
    /// Thầy cô đóng tay thì ghi nhật ký đóng đợt. Người gọi tự lưu. Trả số lượt đã tự nộp và bài kiểm tra có vừa đóng không.
    /// </summary>
    public static async Task<(int Expired, bool QuizClosed)> CloseSessionAsync(IAppDbContext db, IAuditLogger audit, Quiz quiz, QuizSession session, DateTime now,
        Actor? actor, CancellationToken ct)
    {
        var expired = await ExpireAsync(db, quiz, session.Id, now, ct);
        session.Status = QuizSessionStatus.CLOSED;
        if (actor is not null)
            audit.Record(AuditAction.QUIZ_SESSION_CLOSED, AuditTargets.QuizSessions, session.Id, actor,
                newValue: new { quizId = quiz.Id, quizName = quiz.Name, assignedLessonId = session.AssignedLessonId, expiredAttempts = expired });

        var othersOpen = await db.QuizSessions.AnyAsync(s => s.QuizId == quiz.Id && s.Id != session.Id && s.Status == QuizSessionStatus.ACTIVE, ct);
        if (othersOpen) return (expired, false);
        MarkClosed(audit, quiz, expired, actor);
        return (expired, true);
    }

    /// <summary>Tự nộp các lượt đang dở của bài (hoặc của một đợt): chấm các câu em đã lưu, ghi dòng 0 điểm cho câu bỏ trống; lúc nộp không muộn hơn hạn nộp.</summary>
    private static async Task<int> ExpireAsync(IAppDbContext db, Quiz quiz, long? sessionId, DateTime now, CancellationToken ct)
    {
        var attempts = await db.Attempts.Include(a => a.QuizSession)
            .Where(a => a.QuizId == quiz.Id && a.Status == AttemptStatus.IN_PROGRESS && (sessionId == null || a.QuizSessionId == sessionId))
            .ToListAsync(ct);
        if (attempts.Count == 0) return 0;
        var grade = await db.Lessons.Where(l => l.Id == quiz.LessonId).Select(l => l.GradeSubject!.GradeId).SingleAsync(ct);
        var level = SchoolClass.SchoolLevelOf(grade);
        var items = await AttemptFinisher.LoadQuizQuestionsAsync(db, quiz.Id, ct);
        foreach (var attempt in attempts)
        {
            var answers = await AttemptFinisher.LoadAnswersAsync(db, attempt.Id, ct);
            var deadline = AttemptFinisher.DeadlineOf(attempt, quiz, attempt.QuizSession!, level);
            AttemptFinisher.Finish(db, quiz, items, attempt, answers, AttemptStatus.EXPIRED, AttemptFinisher.SubmitTime(now, deadline), level);
        }
        return attempts.Count;
    }

    private static void MarkClosed(IAuditLogger audit, Quiz quiz, int expired, Actor? actor)
    {
        var attempts = expired;
        var before = quiz.Status;
        quiz.Status = QuizStatus.CLOSED;
        audit.Record(AuditAction.QUIZ_CLOSED, AuditTargets.Quizzes, quiz.Id, actor,
            oldValue: new { status = before },
            newValue: new { status = QuizStatus.CLOSED, quizName = quiz.Name, lessonId = quiz.LessonId, expiredAttempts = attempts, byActor = actor is null ? "SYSTEM" : "TEACHER" });
    }
}

/// <summary>
/// Tác vụ nền tự đóng đợt kiểm tra của lớp quá giờ đóng (quy tắc Phát hành, sửa và đóng quiz): đợt sang đã đóng, tự nộp các lượt đang dở của lớp;
/// đợt cuối cùng của bài đóng thì bài kiểm tra đóng theo và ghi nhật ký với vai trò hệ thống. Chạy lặp được: đợt đã đóng không bị xử lý lần nữa.
/// </summary>
public sealed class QuizAutoCloser(IAppDbContext db, IAuditLogger audit, TimeProvider clock)
{
    private const int BatchSize = 100;

    public async Task<AutoCloseResultDto> CloseDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));

        // Em còn thêm 30 giây ân hạn đường truyền sau giờ đóng để nộp bài đang làm dở, nên bài chỉ được đóng hẳn sau đó.
        var cutoff = now.AddSeconds(-AttemptRules.GraceSeconds);
        var due = await db.QuizSessions.Include(s => s.Quiz)
            .Where(s => s.Status == QuizSessionStatus.ACTIVE && s.CloseAt != null && s.CloseAt <= cutoff
                        && s.Quiz!.DeletedAt == null && s.Quiz.Status == QuizStatus.PUBLISHED)
            .OrderBy(s => s.CloseAt).ThenBy(s => s.Id).Take(BatchSize).ToListAsync(ct);

        var expired = 0;
        var closedQuizzes = 0;
        foreach (var session in due)
        {
            if (session.Quiz!.Status != QuizStatus.PUBLISHED) continue;
            var (count, quizClosed) = await QuizLifecycle.CloseSessionAsync(db, audit, session.Quiz, session, now, actor: null, ct);
            expired += count;
            if (quizClosed) closedQuizzes++;
            // Lưu từng đợt để lần kiểm "còn đợt nào đang dùng" của đợt sau thấy đợt trước đã đóng.
            await db.SaveChangesAsync(ct);
        }
        return new AutoCloseResultDto(closedQuizzes, expired) { ClosedSessions = due.Count };
    }
}

/// <summary>
/// Độ khó của bài học, tính khi truy vấn (không lưu): mức độ khó chiếm nhiều câu nhất trong các câu của các bài kiểm tra chưa xóa của bài
/// (bài kiểm tra ở mọi trạng thái), hai mức bằng nhau lấy mức cao hơn. Bài chưa có bài kiểm tra nào có câu thì không có trong kết quả.
/// </summary>
internal static class LessonDifficultyReader
{
    public static Task<Dictionary<long, DifficultyLevel?>> ReadAsync(IAppDbContext db, IQueryable<long> lessonIds, CancellationToken ct) =>
        ReadAsync(db.QuizQuestions.AsNoTracking().Where(x => lessonIds.Contains(x.Quiz!.LessonId)), ct);

    public static Task<Dictionary<long, DifficultyLevel?>> ReadAsync(IAppDbContext db, IReadOnlyCollection<long> lessonIds, CancellationToken ct)
    {
        var ids = lessonIds.ToList();
        return ReadAsync(db.QuizQuestions.AsNoTracking().Where(x => ids.Contains(x.Quiz!.LessonId)), ct);
    }

    private static async Task<Dictionary<long, DifficultyLevel?>> ReadAsync(IQueryable<QuizQuestion> items, CancellationToken ct)
    {
        var counts = await items
            .Where(x => x.Quiz!.DeletedAt == null && x.Question!.DifficultyLevel != null)
            .GroupBy(x => new { x.Quiz!.LessonId, Level = x.Question!.DifficultyLevel })
            .Select(g => new { g.Key.LessonId, g.Key.Level, Count = g.Count() })
            .ToListAsync(ct);

        return counts.GroupBy(c => c.LessonId).ToDictionary(
            g => g.Key,
            g => LessonDifficulty.Dominant(g.ToDictionary(c => c.Level!.Value, c => c.Count)));
    }
}
