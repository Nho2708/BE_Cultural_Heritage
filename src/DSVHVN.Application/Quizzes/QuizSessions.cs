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

/// <summary>
/// Đợt kiểm tra của một lớp. <see cref="NeedsSchedule"/> bật khi lớp cấp 2, 3 chưa có đủ giờ mở và giờ đóng (học sinh chưa làm bài được).
/// <see cref="StudentCount"/> là số học sinh của lớp; <see cref="SubmittedCount"/>, <see cref="InProgressCount"/> là số lượt đã nộp và đang làm của đợt.
/// </summary>
public sealed record QuizSessionDto(
    long Id,
    long QuizId,
    long AssignedLessonId,
    long ClassId,
    string? ClassName,
    string? AccessCode,
    DateTime? OpenAt,
    DateTime? CloseAt,
    QuizSessionStatus Status,
    QuizOpenState OpenState,
    string OpenStateLabel,
    bool NeedsSchedule,
    int StudentCount,
    int SubmittedCount,
    int InProgressCount,
    DateTime CreatedAt);

public sealed record QuizSessionListDto(long QuizId, string? QuizName, QuizStatus? QuizStatus, IReadOnlyList<QuizSessionDto> Items);

/// <summary>Đặt giờ mở và giờ đóng riêng của một lớp (để trống là bỏ giờ đó).</summary>
public sealed record UpdateQuizSessionRequest(DateTime? OpenAt, DateTime? CloseAt);

public sealed record CloseQuizSessionResultDto(QuizSessionDto Session, int ExpiredAttempts, bool QuizClosed, string Message);

/// <summary>
/// Giữ cho mỗi lớp đã được giao bài học có đúng một đợt kiểm tra của mỗi bài kiểm tra (nháp hoặc đã phát hành) của bài. Đợt mới lấy giờ chung của bài
/// (giờ giống nhau ở mọi đợt hiện có) trừ khi bài đã phát hành mà giờ đóng chung đã qua; bài đã phát hành thì đợt mới có mã bài kiểm tra ngay.
/// </summary>
internal static class QuizSessionSync
{
    /// <summary>Thêm đợt còn thiếu cho mọi bài kiểm tra chưa xóa, chưa đóng của bài học. Người gọi tự lưu.</summary>
    public static async Task<int> EnsureForLessonAsync(IAppDbContext db, long lessonId, DateTime now, CancellationToken ct)
    {
        var quizzes = await db.Quizzes.Include(q => q.Sessions)
            .Where(q => q.LessonId == lessonId && q.DeletedAt == null && q.Status != QuizStatus.CLOSED)
            .ToListAsync(ct);
        var added = 0;
        foreach (var quiz in quizzes) added += await EnsureForQuizAsync(db, quiz, now, ct);
        return added;
    }

    /// <summary>
    /// Thêm đợt còn thiếu cho <paramref name="quiz"/> (đã nạp <see cref="Quiz.Sessions"/>). <paramref name="schedule"/> có giá trị thì đợt mới dùng đúng giờ đó.
    /// Người gọi tự lưu. Trả số đợt vừa thêm.
    /// </summary>
    public static async Task<int> EnsureForQuizAsync(IAppDbContext db, Quiz quiz, DateTime now, CancellationToken ct,
        (DateTime? OpenAt, DateTime? CloseAt)? schedule = null)
    {
        if (quiz.Status == QuizStatus.CLOSED) return 0;
        var assignments = await db.AssignedLessons.AsNoTracking()
            .Where(a => a.PlannedLesson!.LessonId == quiz.LessonId && a.Class!.DeletedAt == null)
            .OrderBy(a => a.Id).Select(a => a.Id).ToListAsync(ct);
        var have = quiz.Sessions.Select(s => s.AssignedLessonId).ToHashSet();
        var missing = assignments.Where(id => !have.Contains(id)).ToList();
        if (missing.Count == 0) return 0;

        var (open, close) = schedule ?? CommonTimes(quiz.Sessions);
        if (schedule is null && quiz.Status == QuizStatus.PUBLISHED && close is { } c && c <= now) (open, close) = (null, null);
        var codes = quiz.Status == QuizStatus.PUBLISHED ? await NewCodesAsync(db, missing.Count, ct) : null;
        for (var i = 0; i < missing.Count; i++)
        {
            var session = new QuizSession
            {
                QuizId = quiz.Id, AssignedLessonId = missing[i], OpenAt = open, CloseAt = close, AccessCode = codes?[i],
                Status = QuizSessionStatus.ACTIVE, CreatedAt = now,
            };
            quiz.Sessions.Add(session);
            db.QuizSessions.Add(session);
        }
        return missing.Count;
    }

    /// <summary>Giờ mở chung và giờ đóng chung của các đợt (mỗi giờ chỉ có giá trị khi mọi đợt giống nhau); chưa có đợt nào thì không có giờ.</summary>
    public static (DateTime? OpenAt, DateTime? CloseAt) CommonTimes(IReadOnlyCollection<QuizSession> sessions)
    {
        if (sessions.Count == 0) return (null, null);
        var opens = sessions.Select(s => s.OpenAt).Distinct().ToList();
        var closes = sessions.Select(s => s.CloseAt).Distinct().ToList();
        return (opens.Count == 1 ? opens[0] : null, closes.Count == 1 ? closes[0] : null);
    }

    /// <summary>Mã bài kiểm tra chưa dùng ở đợt nào (kể cả đợt của bài đã xóa: mã không cấp lại). Ràng buộc không trùng chặn nốt hai đợt cùng sinh một mã.</summary>
    public static async Task<string[]> NewCodesAsync(IAppDbContext db, int count, CancellationToken ct)
    {
        var codes = new string[count];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            for (var attempt = 1; ; attempt++)
            {
                if (attempt > LessonCodes.MaxGenerateAttempts) throw new InvalidOperationException("Không sinh được mã bài kiểm tra không trùng.");
                var code = QuizCodes.NewCode();
                if (used.Contains(code) || await db.QuizSessions.AnyAsync(s => s.AccessCode == code, ct)) continue;
                used.Add(code);
                codes[i] = code;
                break;
            }
        }
        return codes;
    }
}

/// <summary>Đọc các đợt kiểm tra của một bài kiểm tra kèm lớp, trạng thái và số lượt làm bài.</summary>
internal static class QuizSessionReader
{
    public static async Task<List<QuizSessionDto>> ListAsync(IAppDbContext db, long quizId, QuizStatus? quizStatus, int level, DateTime now, CancellationToken ct)
    {
        var rows = await db.QuizSessions.AsNoTracking()
            .Where(s => s.QuizId == quizId && s.AssignedLesson!.Class!.DeletedAt == null)
            .OrderBy(s => s.AssignedLesson!.Class!.Name).ThenBy(s => s.Id)
            .Select(s => new
            {
                Session = s,
                s.AssignedLesson!.ClassId,
                ClassName = s.AssignedLesson.Class!.Name,
                Students = db.Enrollments.Count(e => e.ClassId == s.AssignedLesson.ClassId && e.Status != EnrollmentStatus.TRANSFERRED
                                                     && e.Student!.DeletedAt == null && e.Student.IsActive),
                Submitted = db.Attempts.Count(a => a.QuizSessionId == s.Id && a.Status != AttemptStatus.IN_PROGRESS),
                InProgress = db.Attempts.Count(a => a.QuizSessionId == s.Id && a.Status == AttemptStatus.IN_PROGRESS),
            })
            .ToListAsync(ct);
        return rows.Select(r => ToDto(r.Session, r.ClassId, r.ClassName, quizStatus, level, now, r.Students, r.Submitted, r.InProgress)).ToList();
    }

    public static QuizSessionDto ToDto(QuizSession s, long classId, string? className, QuizStatus? quizStatus, int level, DateTime now,
        int students, int submitted, int inProgress)
    {
        var state = QuizRules.SessionStateOf(quizStatus, s.Status, s.OpenAt, s.CloseAt, level, now);
        var needsSchedule = s.Status == QuizSessionStatus.ACTIVE && quizStatus != QuizStatus.CLOSED && QuizRules.NeedsSchedule(level, s.OpenAt, s.CloseAt);
        return new QuizSessionDto(s.Id, s.QuizId, s.AssignedLessonId, classId, className, s.AccessCode, s.OpenAt, s.CloseAt, s.Status, state,
            needsSchedule ? "Chưa đặt giờ" : QuizRules.OpenStateLabel(state), needsSchedule, students, submitted, inProgress, s.CreatedAt);
    }
}

/// <summary>
/// Đợt kiểm tra theo lớp của bài kiểm tra (giáo viên soạn bài kiểm tra): xem các đợt, đặt giờ mở và giờ đóng riêng từng lớp, đóng một đợt.
/// <list type="bullet">
/// <item>Bài nháp: đặt giờ tùy ý (giờ mở trước giờ đóng).</item>
/// <item>Bài đã phát hành: cấp 2, 3 phải có đủ giờ mở và giờ đóng; giờ đóng mới phải sau hiện tại; đợt đã có học sinh bắt đầu làm thì không đổi giờ mở.</item>
/// <item>Đợt hoặc bài đã đóng thì không sửa được. Đóng một đợt tự nộp các lượt đang dở của lớp đó; đợt cuối cùng đóng thì bài kiểm tra đóng theo.</item>
/// </list>
/// Chỉ giáo viên soạn bài kiểm tra; đợt của bài kiểm tra người khác trả 404.
/// </summary>
public sealed class QuizSessionService(IAppDbContext db, IAuditLogger audit, TimeProvider clock)
{
    public async Task<QuizSessionListDto> ListAsync(Actor actor, long quizId, CancellationToken ct)
    {
        var quiz = await db.QuizzesOf(actor).AsNoTracking()
            .Select(q => new { q.Id, q.Name, q.Status, Grade = q.Lesson!.GradeSubject!.GradeId })
            .SingleOrDefaultAsync(q => q.Id == quizId, ct)
            ?? throw AppException.NotFound(Messages.NotFound("xem đợt kiểm tra", "bài kiểm tra của bạn"));
        var items = await QuizSessionReader.ListAsync(db, quiz.Id, quiz.Status, SchoolClass.SchoolLevelOf(quiz.Grade), Now, ct);
        return new QuizSessionListDto(quiz.Id, quiz.Name, quiz.Status, items);
    }

    public async Task<QuizSessionDto> UpdateAsync(Actor actor, long sessionId, UpdateQuizSessionRequest request, CancellationToken ct)
    {
        const string action = "đặt giờ cho lớp";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (session, quiz, level) = await FindAsync(actor, sessionId, action, ct);
        await db.LockLessonAsync(quiz.LessonId, ct);
        EnsureEditable(session, quiz, action);

        var open = request.OpenAt is { } o ? QuizRules.ToUtc(o) : (DateTime?)null;
        var close = request.CloseAt is { } c ? QuizRules.ToUtc(c) : (DateTime?)null;
        if (open is { } from && close is { } to && from >= to)
            throw AppException.Validation("closeAt", Messages.Invalid("Giờ đóng", "phải sau giờ mở"));

        var now = Now;
        if (quiz.Status == QuizStatus.PUBLISHED)
        {
            if (QuizRules.RequiresOpenWindow(level))
            {
                if (open is null) throw AppException.Validation("openAt", Messages.Required("giờ mở"));
                if (close is null) throw AppException.Validation("closeAt", Messages.Required("giờ đóng"));
            }
            if (close != session.CloseAt && close is { } newClose && newClose <= now)
                throw AppException.Validation("closeAt", Messages.Invalid("Giờ đóng", "không được sớm hơn hiện tại"));
            if (open != session.OpenAt && await db.Attempts.AnyAsync(a => a.QuizSessionId == session.Id, ct))
                throw AppException.BusinessRule(Messages.Blocked(action,
                    "Đã có học sinh của lớp bắt đầu làm bài nên không đổi được giờ mở. Thầy cô vẫn sửa được giờ đóng."));
        }

        var before = new { openAt = session.OpenAt, closeAt = session.CloseAt };
        session.OpenAt = open;
        session.CloseAt = close;
        audit.Record(AuditAction.QUIZ_SESSION_UPDATED, AuditTargets.QuizSessions, session.Id, actor, oldValue: before,
            newValue: new { quizId = quiz.Id, quizName = quiz.Name, classId = session.AssignedLesson!.ClassId, openAt = open, closeAt = close });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(session.Id, quiz.Status, level, ct);
    }

    public async Task<CloseQuizSessionResultDto> CloseAsync(Actor actor, long sessionId, CancellationToken ct)
    {
        const string action = "đóng bài kiểm tra của lớp";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (session, quiz, level) = await FindAsync(actor, sessionId, action, ct);
        await db.LockLessonAsync(quiz.LessonId, ct);
        if (quiz.Status == QuizStatus.DRAFT)
            throw AppException.BusinessRule(Messages.Blocked(action, "Bài kiểm tra chưa phát hành. Bài nháp thì xóa nếu không dùng nữa."));

        var expired = 0;
        var quizClosed = false;
        if (session.Status == QuizSessionStatus.ACTIVE && quiz.Status == QuizStatus.PUBLISHED)
        {
            (expired, quizClosed) = await QuizLifecycle.CloseSessionAsync(db, audit, quiz, session, Now, actor, ct);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);

        var view = await ViewAsync(session.Id, quiz.Status, level, ct);
        var className = view.ClassName ?? string.Empty;
        var message = expired == 0
            ? $"Đã đóng bài kiểm tra \"{quiz.Name}\" của lớp {className}."
            : $"Đã đóng bài kiểm tra \"{quiz.Name}\" của lớp {className}. {expired} lượt làm bài đang dở đã được tự nộp.";
        if (quizClosed) message += " Mọi lớp đều đã đóng nên bài kiểm tra đã đóng.";
        return new CloseQuizSessionResultDto(view, expired, quizClosed, message);
    }

    private DateTime Now
    {
        get
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        }
    }

    private async Task<(QuizSession Session, Quiz Quiz, int Level)> FindAsync(Actor actor, long sessionId, string action, CancellationToken ct)
    {
        var mine = db.QuizzesOf(actor).Select(q => q.Id);
        var session = await db.QuizSessions.Include(s => s.AssignedLesson).Include(s => s.Quiz).ThenInclude(q => q!.Lesson).ThenInclude(l => l!.GradeSubject)
                          .SingleOrDefaultAsync(s => s.Id == sessionId && mine.Contains(s.QuizId) && s.AssignedLesson!.Class!.DeletedAt == null, ct)
                      ?? throw AppException.NotFound(Messages.NotFound(action, "đợt kiểm tra của bài kiểm tra của bạn"));
        return (session, session.Quiz!, SchoolClass.SchoolLevelOf(session.Quiz!.Lesson!.GradeSubject!.GradeId));
    }

    private static void EnsureEditable(QuizSession session, Quiz quiz, string action)
    {
        if (quiz.Status == QuizStatus.CLOSED || session.Status == QuizSessionStatus.CLOSED)
            throw AppException.BusinessRule(Messages.Blocked(action, "Bài kiểm tra của lớp đã đóng. Hãy nhân bản bài kiểm tra để dùng lại."));
    }

    private async Task<QuizSessionDto> ViewAsync(long sessionId, QuizStatus? quizStatus, int level, CancellationToken ct)
    {
        var quizId = await db.QuizSessions.Where(s => s.Id == sessionId).Select(s => s.QuizId).SingleAsync(ct);
        return (await QuizSessionReader.ListAsync(db, quizId, quizStatus, level, Now, ct)).Single(s => s.Id == sessionId);
    }
}
